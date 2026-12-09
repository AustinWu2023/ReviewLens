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
#   --post-pr [編號] 把問題留言到 GitHub PR 對應的行（一則 PR review，類型為 Comment）；不指定編號時用目前分支的 PR
#   --dry-run        搭配 --post-pr：只顯示會留言的內容，不實際留言
#   --no-settings    不送出專案設定（.csproj 與 .editorconfig）
#   --ai             開啟 AI 規範檢查（LLM 依官方文件找出 Roslyn 以外的問題，每個檔案約多 15 秒）；預設沿用 API 的設定
#   -h, --help       顯示說明
#
# 例：
#   scripts/review-changes.sh                                      # 這次修改的所有 .cs 檔案（含尚未 commit 的修改）
#   scripts/review-changes.sh --base origin/develop                # 整個 PR 相對於目標分支的異動
#   scripts/review-changes.sh --base origin/develop --html review.html && open review.html
#   scripts/review-changes.sh src/Orders/OrderService.cs           # 只審查指定的檔案
#   scripts/review-changes.sh src/Orders/OrderService.cs origin/develop   # 舊的用法：<檔案> [比較基準] [API 位址] 仍可使用
#   scripts/review-changes.sh --post-pr --dry-run                  # 預覽要留言到目前分支 PR 的內容
#   scripts/review-changes.sh --post-pr                            # 審查目前分支的 PR，並留言到對應的行
#   scripts/review-changes.sh --base origin/develop --ai           # 一併開啟 AI 規範檢查（需要 API 接上 Ollama）
#
# 規則：
#   - 只有刪除、沒有新增或修改的行的檔案不送出；尚未加入 Git 的新檔案審查整個檔案。
#   - 超過 API 上限（每批 20 個檔案、總長 300,000 字元）或有同名檔案（不同資料夾的 Program.cs）時自動分批，
#     同一批的檔案一起分析，不同批之間看不到彼此的型別。超過 100,000 字元的檔案略過。
#   - 專案設定：每個檔案從所在的資料夾往上（到儲存庫根目錄為止）找最近的 .csproj，以及沿路的 .editorconfig
#     （遇到 root = true 為止，由外而內合併），一起送出。不同專案（或 .editorconfig 不同）的檔案分在不同批。
#     .editorconfig 中指定子資料夾的區段（例如 [tests/**.cs]）不會套用：API 收到的檔案名稱不含路徑。
#   - --post-pr：比較基準固定為 PR 目標分支與 HEAD 的 merge-base（與 GitHub 的 PR 差異相同），因此不能再指定 --base；
#     本機 HEAD 必須與 PR 最新的 commit 相同，且沒有尚未 commit 的 .cs 修改（行號才會與 GitHub 上的一致），
#     尚未加入 Git 的檔案不審查。重新執行時，已經留言過的問題（同一個檔案、規則與行號）不會重複留言。
#     問題跨越多行時，留言標在範圍內第一個有異動的行。留言中的 @ 與 #數字 會加上零寬字元，避免通知使用者或連到 Issue。
#   - --ai：送出 additionalFindings: true。AI 找到的問題標示「AI・有官方依據」或「AI・需要人工確認」，可與 --html、--post-pr 一起使用；
#     API 沒有接上 Ollama 時不影響結果，摘要會註明沒有 AI 建議。
# 需要：git、curl、jq（--post-pr 另需已登入的 gh）；API 必須已啟動。只使用 bash 3.2 的語法（macOS 內建的 /bin/bash）。
set -euo pipefail

MAX_FILES=20
MAX_TOTAL_CHARS=300000
MAX_FILE_CHARS=100000
MAX_SETTINGS_CHARS=100000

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
BASE_SET=false
POST_PR=false
PR_NUMBER=""
DRY_RUN=false
SETTINGS=true
AI=false

while [[ $# -gt 0 ]]; do
  case "$1" in
    --base) [[ $# -ge 2 ]] || fail "--base 需要比較基準"; BASE="$2"; BASE_SET=true; shift 2 ;;
    --url) [[ $# -ge 2 ]] || fail "--url 需要 API 位址"; BASE_URL="$2"; shift 2 ;;
    --html) [[ $# -ge 2 ]] || fail "--html 需要輸出檔名"; HTML="$2"; shift 2 ;;
    --post-pr)
      POST_PR=true
      shift
      if [[ $# -gt 0 && $1 =~ ^[0-9]+$ ]]; then PR_NUMBER="$1"; shift; fi ;;
    --dry-run) DRY_RUN=true; shift ;;
    --no-settings) SETTINGS=false; shift ;;
    --ai) AI=true; shift ;;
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
        BASE_SET=true
      else
        fail "找不到檔案，也不是 Git 參考：$1"
      fi
      shift ;;
  esac
done

$DRY_RUN && ! $POST_PR && fail "--dry-run 只能搭配 --post-pr 使用"

# --post-pr：確認 PR 的狀態，比較基準改為 PR 目標分支與 HEAD 的 merge-base（與 GitHub 顯示的 PR 差異相同）。
if $POST_PR; then
  [[ -z $HTML ]] || fail "--post-pr 不能與 --html 一起使用"
  $BASE_SET && fail "--post-pr 會以 PR 的目標分支為比較基準，不能再指定比較基準"
  command -v gh >/dev/null || fail "--post-pr 需要 gh（brew install gh）"
  gh auth status >/dev/null 2>&1 || fail "gh 尚未登入（gh auth login）"

  PR_JSON=$(gh pr view ${PR_NUMBER:+"$PR_NUMBER"} --json number,state,baseRefName,headRefOid,url 2>/dev/null) ||
    fail "找不到 PR${PR_NUMBER:+ #$PR_NUMBER}（不指定編號時，目前的分支必須已經開 PR）"
  PR_NUMBER=$(jq -r '.number' <<<"$PR_JSON")
  PR_HEAD=$(jq -r '.headRefOid' <<<"$PR_JSON")
  PR_BASE_REF=$(jq -r '.baseRefName' <<<"$PR_JSON")
  [[ $(jq -r '.state' <<<"$PR_JSON") == OPEN ]] || fail "PR #$PR_NUMBER 不是開啟中的 PR"
  [[ $(git rev-parse HEAD) == "$PR_HEAD" ]] ||
    fail "本機 HEAD（$(git rev-parse --short HEAD)）與 PR #$PR_NUMBER 最新的 commit（${PR_HEAD:0:7}）不同：請先 push 或 pull，行號才會一致"
  [[ -z $(git -C "$(git rev-parse --show-toplevel)" status --porcelain -- '*.cs') ]] ||
    fail "有尚未 commit 或尚未加入 Git 的 .cs 檔案：留言的行號以 PR 的 commit 為準，請先 commit 或 stash"

  git fetch -q origin "$PR_BASE_REF" || fail "無法取得 PR 的目標分支：origin/$PR_BASE_REF"
  BASE=$(git merge-base "origin/$PR_BASE_REF" HEAD) || fail "找不到 origin/$PR_BASE_REF 與 HEAD 的 merge-base"
  echo "PR #${PR_NUMBER}：$(jq -r '.url' <<<"$PR_JSON")（比較基準：origin/$PR_BASE_REF 的 merge-base ${BASE:0:7}）"
fi

git rev-parse --verify --quiet "$BASE^{commit}" >/dev/null || fail "找不到比較基準：$BASE"
BASE_URL="${BASE_URL%/}"

WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

TOP=$(git rev-parse --show-toplevel)

# 沒有指定檔案：與比較基準相比新增或修改的 .cs 檔案（排除已刪除的），加上尚未加入 Git 的新檔案。路徑轉為相對於目前目錄。
if [[ ${#FILES[@]} -eq 0 ]]; then
  while IFS= read -r path; do
    [[ -n $path ]] && FILES+=("$TOP/$path")
  done < <({
    git -C "$TOP" diff --name-only --diff-filter=d "$BASE" -- '*.cs'
    $POST_PR || git -C "$TOP" ls-files --others --exclude-standard -- '*.cs'
  } | sort -u)
  [[ ${#FILES[@]} -gt 0 ]] || { echo "與 ${BASE} 相比沒有新增或修改的 .cs 檔案。"; exit 0; }
fi

# 顯示用的路徑：相對於儲存庫根目錄。
display_path() {
  local absolute
  absolute="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
  echo "${absolute#"$(git rev-parse --show-toplevel)"/}"
}

# 檔案所屬的專案：從檔案所在的資料夾往上到儲存庫根目錄，第一個有 .csproj 的資料夾（路徑相對於儲存庫根目錄）。
# 同一個資料夾有多個 .csproj 時無法判斷是哪一個，不送出。
find_project() {
  local dir=$1 found
  while :; do
    found=$(find "$dir" -maxdepth 1 -type f -name '*.csproj' 2>/dev/null)
    if [[ -n $found ]]; then
      if [[ $(printf '%s\n' "$found" | wc -l) -eq 1 ]]; then
        echo "${found#"$TOP"/}"
      else
        warn "${dir#"$TOP"/} 有多個 .csproj，無法判斷檔案屬於哪一個專案，不送出 .csproj"
      fi
      return
    fi
    [[ $dir == "$TOP" || $dir == / ]] && return
    dir=$(dirname "$dir")
  done
}

# 套用到檔案的 .editorconfig：從檔案所在的資料夾往上到儲存庫根目錄，遇到 root = true 為止；由外而內，以 : 分隔。
find_editorconfigs() {
  local dir=$1 list="" relative
  while :; do
    if [[ -f $dir/.editorconfig ]]; then
      relative=${dir#"$TOP"}
      relative=${relative#/}
      list="${relative:+$relative/}.editorconfig${list:+:$list}"
      grep -qiE '^[[:space:]]*root[[:space:]]*=[[:space:]]*true[[:space:]]*$' "$dir/.editorconfig" && break
    fi
    [[ $dir == "$TOP" || $dir == / ]] && break
    dir=$(dirname "$dir")
  done
  echo "$list"
}

# 每個要送出的檔案一行 JSON：{ path, fileName, code, changedLines?, project, editorConfigs }。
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
    $POST_PR && fail "$shown 尚未加入 Git，不在 PR 中"
    warn "$shown 尚未加入 Git，審查整個檔案"
    ranges=null
  fi

  project=""
  configs=""
  if $SETTINGS; then
    dir=$(cd "$(dirname "$file")" && pwd -P)
    project=$(find_project "$dir")
    configs=$(find_editorconfigs "$dir")
  fi

  jq -n -c --arg path "$shown" --arg fileName "$(basename "$file")" --rawfile code "$file" --argjson changedLines "$ranges" \
    --arg project "$project" --arg configs "$configs" \
    '{path: $path, fileName: $fileName, code: $code, project: $project, editorConfigs: $configs}
     + (if $changedLines == null then {} else {changedLines: $changedLines} end)' >> "$ENTRIES"
done

[[ -s $ENTRIES ]] || { echo "沒有需要審查的檔案。"; exit 0; }

# 分批（first-fit）：每個檔案放進第一個還放得下的批次：專案設定相同（同一個 .csproj 與 .editorconfig）、
# 不超過檔案數與總長度上限，且這一批沒有同名檔案（API 不允許同一批的檔名重複，不分大小寫）。
# 不同批之間看不到彼此的型別，所以盡量少分批。
BATCH=0
COUNTS=()
TOTALS=()
NAMES=()
KEYS=()
while IFS= read -r entry; do
  name=$(jq -r '.fileName | ascii_downcase' <<<"$entry")
  chars=$(jq -r '.code | length' <<<"$entry")
  key=$(jq -r '.project + "|" + .editorConfigs' <<<"$entry")
  target=0
  for ((b = 1; b <= BATCH; b++)); do
    if [[ ${KEYS[b]} == "$key" && ${COUNTS[b]} -lt $MAX_FILES && $((TOTALS[b] + chars)) -le $MAX_TOTAL_CHARS && ${NAMES[b]} != *"|$name|"* ]]; then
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
    KEYS[target]=$key
  fi
  echo "$entry" >> "$WORK/batch-$target.jsonl"
  COUNTS[target]=$((COUNTS[target] + 1))
  TOTALS[target]=$((TOTALS[target] + chars))
  NAMES[target]="${NAMES[target]}$name|"
done < "$ENTRIES"

FILE_TOTAL=$(wc -l < "$ENTRIES" | tr -d ' ')
SPLIT=""
[[ $BATCH -gt 1 ]] && SPLIT="（分 ${BATCH} 批送出，不同批之間看不到彼此的型別；不同專案的檔案分在不同批）"
echo "比較基準：${BASE}，審查 ${FILE_TOTAL} 個檔案${SPLIT}"

# 第 n 批的 HTML 檔名：第 1 批用指定的檔名，之後為 <檔名>-n.html。
html_path() {
  if [[ $1 -eq 1 ]]; then echo "$HTML"; else echo "${HTML%.html}-$1.html"; fi
}

# 合併 .editorconfig（由外而內）：只取第一個區段之後的內容（區段之前只有 root = true 這類設定），
# 內層的區段排在後面，與 .editorconfig 的規則相同：同一個設定以較內層（較後面）的為準。
# 檔案開頭的 BOM 先去掉，否則第一行的區段標頭不會被認出來。
merge_editorconfigs() {
  local config
  local IFS=:
  for config in $1; do
    printf '# ── %s ──\n' "$config"
    LC_ALL=C awk 'NR == 1 && index($0, "\357\273\277") == 1 { $0 = substr($0, 4) }
      found || /^[[:space:]]*\[/ { found = 1; print }' "$TOP/$config"
    echo
  done
}

# 第 n 批的專案設定：寫入 project-n.txt 與 editorconfig-n.txt（沒有時為空檔），並顯示送出的設定。
prepare_settings() {
  local n=$1 project configs shown=()
  project=$(head -1 "$WORK/batch-$n.jsonl" | jq -r '.project')
  configs=$(head -1 "$WORK/batch-$n.jsonl" | jq -r '.editorConfigs')
  : > "$WORK/project-$n.txt"
  : > "$WORK/editorconfig-$n.txt"

  if [[ -n $project ]]; then
    if [[ $(jq -Rs 'length' < "$TOP/$project") -gt $MAX_SETTINGS_CHARS ]]; then
      warn "$project 超過 ${MAX_SETTINGS_CHARS} 字元，不送出"
    else
      cp "$TOP/$project" "$WORK/project-$n.txt"
      shown+=("$project")
    fi
  fi

  if [[ -n $configs ]]; then
    merge_editorconfigs "$configs" > "$WORK/editorconfig-$n.txt"
    if [[ $(jq -Rs 'length' < "$WORK/editorconfig-$n.txt") -gt $MAX_SETTINGS_CHARS ]]; then
      warn "合併後的 .editorconfig 超過 ${MAX_SETTINGS_CHARS} 字元，不送出"
      : > "$WORK/editorconfig-$n.txt"
    else
      shown+=("${configs//:/、}")
    fi
  fi

  if [[ ${#shown[@]} -gt 0 ]]; then
    local joined
    joined=$(printf '%s、' "${shown[@]}")
    echo "專案設定：${joined%、}"
  fi
}

$AI && echo "AI 規範檢查：開啟（每個檔案約多 15 秒，依序處理）"

FINDINGS=0
for ((n = 1; n <= BATCH; n++)); do
  [[ $BATCH -gt 1 ]] && echo && echo "── 第 ${n} 批"
  prepare_settings "$n"
  jq -s --rawfile projectFile "$WORK/project-$n.txt" --rawfile editorConfig "$WORK/editorconfig-$n.txt" --argjson ai "$AI" '
    {files: map({fileName, code} + (if .changedLines then {changedLines} else {} end))}
    + (if $projectFile != "" then {projectFile: $projectFile} else {} end)
    + (if $editorConfig != "" then {editorConfig: $editorConfig} else {} end)
    + (if $ai then {additionalFindings: true} else {} end)' "$WORK/batch-$n.jsonl" > "$WORK/payload-$n.json"
  format="json"
  output="$WORK/response-$n.json"
  if [[ -n $HTML ]]; then
    format="html"
    output=$(html_path "$n")
  fi

  status=$(curl -sS -o "$output" -w '%{http_code}' -X POST "$BASE_URL/api/reviews/batch?format=$format" \
    -H 'Content-Type: application/json' --data-binary "@$WORK/payload-$n.json") || fail "API 無法連線：$BASE_URL"
  if [[ $status != 200 ]]; then
    [[ $status == 400 && ( -s $WORK/project-$n.txt || -s $WORK/editorconfig-$n.txt ) ]] &&
      warn "若是專案設定無法解析，可以加上 --no-settings 不送出 .csproj 與 .editorconfig"
    fail "API 回傳 HTTP ${status}：$(head -c 2000 "$output")"
  fi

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
      "\n[\(.severity)] 第 \(.startLine) 行 \(.diagnosticId // ({"GuidelineSupported": "AI・有官方依據", "NeedsHumanReview": "AI・需要人工確認"}[.source] // .source))：\(.message)" +
      (if .suggestion then "\n  建議：\(.suggestion)" else "" end) +
      (if (.references | length) > 0 then "\n  官方文件：\(.references[0].url)" else "" end)) | join("")) +
    "\nReview：\($url)/api/reviews/\($review.reviewId)"' "$WORK/response-$n.json"
  FINDINGS=$((FINDINGS + $(jq '[.reviews[].findings[]] | length' "$WORK/response-$n.json")))
done

if [[ -z $HTML ]]; then
  echo
  echo "共 ${FILE_TOTAL} 個檔案，${FINDINGS} 項問題。"
fi

$POST_PR || exit 0

# ── 留言到 GitHub PR ──────────────────────────────────────────────────────────────
# 每個問題一則行內留言，標在問題範圍內第一個有異動的行（GitHub 只接受 PR 差異中的行）。
# 留言最後的隱藏標記 <!-- reviewlens:路徑:規則:起始-結束 --> 用來避免重新執行時重複留言。
COMMENTS="$WORK/comments.jsonl"
: > "$COMMENTS"
MODEL=""
for ((n = 1; n <= BATCH; n++)); do
  jq -c --slurpfile entries "$WORK/batch-$n.jsonl" '
    # 避免 @名稱 通知使用者、#數字 連到 Issue：在程式碼區段（反引號）之外插入零寬空格，顯示上看不出差別。
    # 程式碼區段內 GitHub 本來就不會通知，也不加，以免複製出來的程式碼（例如 SQL 參數 @Name）多了看不見的字元。
    def neutralize: split("`") | to_entries
      | map(if .key % 2 == 0 then .value | gsub("@"; "@\u200b") | gsub("#(?<n>[0-9])"; "#\u200b\(.n)") else .value end)
      | join("`");
    def changed($ranges; $line): any($ranges[]; .start <= $line and $line <= .end);
    def source_label: {"RoslynConfirmed": "Roslyn 確認", "GuidelineSupported": "AI・有官方依據", "NeedsHumanReview": "AI・需要人工確認"}[.] // .;
    .reviews | to_entries[] | .key as $i | .value as $review | $entries[$i] as $entry |
    $review.findings[] | . as $f |
    ([range($f.startLine; $f.endLine + 1)] | map(select(changed($entry.changedLines // []; .))) | first) as $anchor |
    (if $f.startLine == $f.endLine then "第 \($f.startLine) 行" else "第 \($f.startLine)-\($f.endLine) 行" end) as $lines |
    "reviewlens:\($entry.path):\($f.diagnosticId // $f.source):\($f.startLine)-\($f.endLine)" as $key |
    {
      key: $key,
      path: $entry.path,
      line: $anchor,
      model: $review.modelName,
      summary: "[\($f.severity)] \($entry.path) \($lines) \($f.diagnosticId // "AI")：\($f.message)",
      body: (
        "**\($f.severity)** · `\($f.diagnosticId // "AI")` · \($f.source | source_label) · \($lines)\n\n" +
        ($f.message | neutralize) +
        (if $f.suggestion then "\n\n**建議**：" + ($f.suggestion | neutralize) else "" end) +
        (if ($f.references | length) > 0
         then "\n\n官方文件：" + ($f.references | map("[\(.title | neutralize)](\(.url))") | join("、"))
         else "" end) +
        "\n\n<!-- \($key) -->")
    }' "$WORK/response-$n.json" >> "$COMMENTS"
  MODEL=${MODEL:-$(jq -r '[.reviews[].modelName | select(. != null)] | first // empty' "$WORK/response-$n.json")}
done

# PR 上已經有的 ReviewLens 留言（以隱藏標記比對）。
gh api --paginate "repos/{owner}/{repo}/pulls/$PR_NUMBER/comments" --jq '.[].body' > "$WORK/existing.txt" 2> "$WORK/gh-err.txt" ||
  { cat "$WORK/gh-err.txt" >&2; fail "無法讀取 PR #${PR_NUMBER} 的留言"; }
grep -oE '<!-- reviewlens:[^>]* -->' "$WORK/existing.txt" | sed -E 's/^<!-- (.*) -->$/\1/' | sort -u > "$WORK/existing-keys.txt" || true

KNOWN='($existing | split("\n")) as $keys | (.key as $k | any($keys[]; . == $k))'
jq -c --rawfile existing "$WORK/existing-keys.txt" "select(.line != null and ($KNOWN | not))" "$COMMENTS" > "$WORK/new.jsonl"
jq -c --rawfile existing "$WORK/existing-keys.txt" "select(.line == null and ($KNOWN | not))" "$COMMENTS" > "$WORK/unplaced.jsonl"
NEW=$(wc -l < "$WORK/new.jsonl" | tr -d ' ')
UNPLACED=$(wc -l < "$WORK/unplaced.jsonl" | tr -d ' ')
ALREADY=$(jq -c --rawfile existing "$WORK/existing-keys.txt" "select($KNOWN)" "$COMMENTS" | wc -l | tr -d ' ')

echo
echo "PR #${PR_NUMBER}：新的留言 ${NEW} 則，先前已留言 ${ALREADY} 則$([[ $UNPLACED -gt 0 ]] && echo "，無法標在異動行上 ${UNPLACED} 則（列在摘要中）" || true)。"
if [[ $NEW -eq 0 && $UNPLACED -eq 0 ]]; then
  echo "沒有需要新增的留言。"
  exit 0
fi

jq -r '(if .line then "  → 留言在第 \(.line) 行：" else "  → 列在摘要中：" end) + .summary' "$WORK/new.jsonl" "$WORK/unplaced.jsonl"

if $DRY_RUN; then
  echo "（--dry-run：沒有留言）"
  exit 0
fi

# 一則 PR review（COMMENT，不核准也不要求修改）：摘要加上所有行內留言。
jq -n \
  --arg commit "$PR_HEAD" \
  --arg base "origin/$PR_BASE_REF" \
  --arg baseSha "${BASE:0:7}" \
  --arg model "$MODEL" \
  --argjson files "$FILE_TOTAL" \
  --argjson findings "$FINDINGS" \
  --argjson already "$ALREADY" \
  --slurpfile new "$WORK/new.jsonl" \
  --slurpfile unplaced "$WORK/unplaced.jsonl" '
  {
    commit_id: $commit,
    event: "COMMENT",
    body: (
      "### ReviewLens\n\n" +
      "審查 \($files) 個異動的檔案，共 \($findings) 項問題；本次新增 \($new | length) 則留言" +
      (if $already > 0 then "，先前已留言 \($already) 則" else "" end) + "。\n\n" +
      "- 比較基準：`\($base)` 與 HEAD 的 merge-base（`\($baseSha)`）\n" +
      "- " + (if $model != "" then "AI 模型：`\($model)`（AI 的說法與建議僅供參考）" else "只有 Roslyn 診斷（沒有 AI 建議）" end) +
      (if ($unplaced | length) > 0
       then "\n\n無法標在異動行上的問題：\n" + ($unplaced | map("- " + (.summary | gsub("@"; "@\u200b"))) | join("\n"))
       else "" end) +
      "\n\n<sub>由 ReviewLens 在本機執行後留言。</sub>"),
    comments: ($new | map({path, line, side: "RIGHT", body}))
  }' > "$WORK/review.json"

gh api --method POST "repos/{owner}/{repo}/pulls/$PR_NUMBER/reviews" --input "$WORK/review.json" --jq '.html_url' > "$WORK/posted.txt" 2> "$WORK/gh-err.txt" ||
  { cat "$WORK/gh-err.txt" >&2; fail "留言失敗（PR #${PR_NUMBER}）"; }
echo "已留言：$(cat "$WORK/posted.txt")"
