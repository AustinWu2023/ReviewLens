#!/usr/bin/env bash
# 只審查 Git 異動：以 git diff -U0 找出新增或修改的行，一次送到 POST /api/reviews/batch（同一個專案的檔案一起分析，
# 彼此的型別都能解析）。工作目錄中的檔案內容與比較基準（預設 HEAD）比較，包含已暫存與尚未暫存的修改。
#
# 用法：scripts/review-changes.sh [選項] [C# 檔案…]
#   不指定檔案時，審查與比較基準相比所有新增或修改的 .cs 檔案，以及尚未加入 Git 的新 .cs 檔案。
#
# 選項：
#   --base <參考>    比較基準，預設 HEAD（例如 PR 的目標分支 origin/develop）
#   --url <位址>     API 位址，預設 $REVIEWLENS_URL 或 http://localhost:5080
#   --html <檔案>    改為輸出 HTML 報告到這個檔案（終端機只顯示摘要）；分成多批送出時，第 2 批起為 <檔名>-2.html…
#   -h, --help       顯示說明
#
# 例：
#   scripts/review-changes.sh                                      # 這次修改的所有 .cs 檔案（含尚未 commit 的修改）
#   scripts/review-changes.sh --base origin/develop                # 整個 PR 相對於目標分支的異動
#   scripts/review-changes.sh --base origin/develop --html review.html && open review.html
#   scripts/review-changes.sh src/Orders/OrderService.cs           # 只審查指定的檔案
#   scripts/review-changes.sh src/Orders/OrderService.cs origin/develop   # 舊的用法：<檔案> [比較基準] [API 位址] 仍可使用
#
# 規則：
#   - 只有刪除、沒有新增或修改的行的檔案不送出；尚未加入 Git 的新檔案審查整個檔案。
#   - 超過 API 上限（每批 20 個檔案、總長 300,000 字元）或有同名檔案（不同資料夾的 Program.cs）時自動分批，
#     同一批的檔案一起分析，不同批之間看不到彼此的型別。超過 100,000 字元的檔案略過。
# 需要：git、curl、jq；API 必須已啟動。只使用 bash 3.2 的語法（macOS 內建的 /bin/bash）。
set -euo pipefail

MAX_FILES=20
MAX_TOTAL_CHARS=300000
MAX_FILE_CHARS=100000

fail() { echo "❌ $1" >&2; exit 1; }
warn() { echo "⚠️  $1" >&2; }
usage() { sed -n '2,/^set -euo/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//'; exit "${1:-0}"; }

command -v jq >/dev/null || fail "需要 jq（brew install jq）"
command -v git >/dev/null || fail "需要 git"
git rev-parse --git-dir >/dev/null 2>&1 || fail "目前的目錄不在 Git 儲存庫中"

BASE="HEAD"
BASE_URL="${REVIEWLENS_URL:-http://localhost:5080}"
HTML=""
FILES=()

while [[ $# -gt 0 ]]; do
  case "$1" in
    --base) [[ $# -ge 2 ]] || fail "--base 需要比較基準"; BASE="$2"; shift 2 ;;
    --url) [[ $# -ge 2 ]] || fail "--url 需要 API 位址"; BASE_URL="$2"; shift 2 ;;
    --html) [[ $# -ge 2 ]] || fail "--html 需要輸出檔名"; HTML="$2"; shift 2 ;;
    -h|--help) usage 0 ;;
    --) shift; FILES+=("$@"); break ;;
    -*) fail "不認得的選項：$1（--help 顯示說明）" ;;
    *)
      # 相容舊用法 <檔案> [比較基準] [API 位址]：依內容判斷是檔案、API 位址還是 Git 參考。
      if [[ -f $1 ]]; then
        FILES+=("$1")
      elif [[ $1 =~ ^https?:// ]]; then
        BASE_URL="$1"
      elif git rev-parse --verify --quiet "$1^{commit}" >/dev/null; then
        BASE="$1"
      else
        fail "找不到檔案，也不是 Git 參考：$1"
      fi
      shift ;;
  esac
done

git rev-parse --verify --quiet "$BASE^{commit}" >/dev/null || fail "找不到比較基準：$BASE"
BASE_URL="${BASE_URL%/}"

WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

# 沒有指定檔案：與比較基準相比新增或修改的 .cs 檔案（排除已刪除的），加上尚未加入 Git 的新檔案。路徑轉為相對於目前目錄。
if [[ ${#FILES[@]} -eq 0 ]]; then
  TOP=$(git rev-parse --show-toplevel)
  while IFS= read -r path; do
    [[ -n $path ]] && FILES+=("$TOP/$path")
  done < <({ git -C "$TOP" diff --name-only --diff-filter=d "$BASE" -- '*.cs'; git -C "$TOP" ls-files --others --exclude-standard -- '*.cs'; } | sort -u)
  [[ ${#FILES[@]} -gt 0 ]] || { echo "與 ${BASE} 相比沒有新增或修改的 .cs 檔案。"; exit 0; }
fi

# 顯示用的路徑：相對於儲存庫根目錄。
display_path() {
  local absolute
  absolute="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
  echo "${absolute#"$(git rev-parse --show-toplevel)"/}"
}

# 每個要送出的檔案一行 JSON：{ path, fileName, code, changedLines? }。
ENTRIES="$WORK/entries.jsonl"
: > "$ENTRIES"
for file in ${FILES[@]+"${FILES[@]}"}; do
  [[ -f $file ]] || fail "找不到檔案：$file"
  [[ $file == *.cs ]] || fail "只支援 .cs 檔案：$file"
  shown=$(display_path "$file")

  chars=$(jq -Rs 'length' < "$file")
  if [[ $chars -gt $MAX_FILE_CHARS ]]; then
    warn "$shown 超過 ${MAX_FILE_CHARS} 字元（${chars}），略過"
    continue
  fi

  if git ls-files --error-unmatch -- "$file" >/dev/null 2>&1; then
    # 每個 hunk 的標頭為 @@ -舊起始,舊行數 +新起始,新行數 @@；新行數省略時為 1，為 0 時表示只有刪除。
    ranges=$(git diff -U0 "$BASE" -- "$file" | awk '
      /^@@ / {
        split($3, part, ",")
        start = substr(part[1], 2) + 0
        count = (2 in part) ? part[2] + 0 : 1
        if (count > 0) printf "{\"start\":%d,\"end\":%d}\n", start, start + count - 1
      }' | jq -s -c '.')
    if [[ $ranges == "[]" ]]; then
      echo "與 ${BASE} 相比沒有新增或修改的行，略過：$shown" >&2
      continue
    fi
  else
    warn "$shown 尚未加入 Git，審查整個檔案"
    ranges=null
  fi

  jq -n -c --arg path "$shown" --arg fileName "$(basename "$file")" --rawfile code "$file" --argjson changedLines "$ranges" \
    '{path: $path, fileName: $fileName, code: $code} + (if $changedLines == null then {} else {changedLines: $changedLines} end)' >> "$ENTRIES"
done

[[ -s $ENTRIES ]] || { echo "沒有需要審查的檔案。"; exit 0; }

# 分批（first-fit）：每個檔案放進第一個還放得下的批次：不超過檔案數與總長度上限，且這一批沒有同名檔案
# （API 不允許同一批的檔名重複，不分大小寫）。不同批之間看不到彼此的型別，所以盡量少分批。
BATCH=0
COUNTS=()
TOTALS=()
NAMES=()
while IFS= read -r entry; do
  name=$(jq -r '.fileName | ascii_downcase' <<<"$entry")
  chars=$(jq -r '.code | length' <<<"$entry")
  target=0
  for ((b = 1; b <= BATCH; b++)); do
    if [[ ${COUNTS[b]} -lt $MAX_FILES && $((TOTALS[b] + chars)) -le $MAX_TOTAL_CHARS && ${NAMES[b]} != *"|$name|"* ]]; then
      target=$b
      break
    fi
  done
  if [[ $target -eq 0 ]]; then
    BATCH=$((BATCH + 1))
    target=$BATCH
    COUNTS[target]=0
    TOTALS[target]=0
    NAMES[target]="|"
  fi
  echo "$entry" >> "$WORK/batch-$target.jsonl"
  COUNTS[target]=$((COUNTS[target] + 1))
  TOTALS[target]=$((TOTALS[target] + chars))
  NAMES[target]="${NAMES[target]}$name|"
done < "$ENTRIES"

FILE_TOTAL=$(wc -l < "$ENTRIES" | tr -d ' ')
SPLIT=""
[[ $BATCH -gt 1 ]] && SPLIT="（分 ${BATCH} 批送出，不同批之間看不到彼此的型別）"
echo "比較基準：${BASE}，審查 ${FILE_TOTAL} 個檔案${SPLIT}"

# 第 n 批的 HTML 檔名：第 1 批用指定的檔名，之後為 <檔名>-n.html。
html_path() {
  if [[ $1 -eq 1 ]]; then echo "$HTML"; else echo "${HTML%.html}-$1.html"; fi
}

FINDINGS=0
for ((n = 1; n <= BATCH; n++)); do
  jq -s '{files: map({fileName, code} + (if .changedLines then {changedLines} else {} end))}' "$WORK/batch-$n.jsonl" > "$WORK/payload-$n.json"
  format="json"
  output="$WORK/response-$n.json"
  if [[ -n $HTML ]]; then
    format="html"
    output=$(html_path "$n")
  fi

  status=$(curl -sS -o "$output" -w '%{http_code}' -X POST "$BASE_URL/api/reviews/batch?format=$format" \
    -H 'Content-Type: application/json' --data-binary "@$WORK/payload-$n.json") || fail "API 無法連線：$BASE_URL"
  [[ $status == 200 ]] || fail "API 回傳 HTTP ${status}：$(head -c 2000 "$output")"

  if [[ -n $HTML ]]; then
    echo
    jq -r '"  " + .path' "$WORK/batch-$n.jsonl"
    echo "HTML 報告：$output"
    continue
  fi

  # 終端機輸出：每個檔案的異動行、摘要與問題。回應的 reviews 與送出的檔案順序相同。
  jq -r --slurpfile entries "$WORK/batch-$n.jsonl" --arg url "$BASE_URL" '
    .reviews | to_entries[] | .key as $i | .value as $review | $entries[$i] as $entry |
    "\n━━ \($entry.path)" +
    (if $entry.changedLines then
       "\n異動行：" + ($entry.changedLines | map(if .start == .end then "\(.start)" else "\(.start)-\(.end)" end) | join(", "))
     else "" end) +
    "\n" + $review.summary +
    ($review.findings | map(
      "\n[\(.severity)] 第 \(.startLine) 行 \(.diagnosticId // .source)：\(.message)" +
      (if .suggestion then "\n  建議：\(.suggestion)" else "" end) +
      (if (.references | length) > 0 then "\n  官方文件：\(.references[0].url)" else "" end)) | join("")) +
    "\nReview：\($url)/api/reviews/\($review.reviewId)"' "$WORK/response-$n.json"
  FINDINGS=$((FINDINGS + $(jq '[.reviews[].findings[]] | length' "$WORK/response-$n.json")))
done

if [[ -z $HTML ]]; then
  echo
  echo "共 ${FILE_TOTAL} 個檔案，${FINDINGS} 項問題。"
fi
