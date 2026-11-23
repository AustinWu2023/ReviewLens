#!/usr/bin/env bash
# 只審查 Git 異動：以 git diff -U0 找出檔案中新增或修改的行，送到 POST /api/reviews 的 changedLines。
# 工作目錄中的檔案內容與比較基準（預設 HEAD）比較，包含已暫存與尚未暫存的修改。
# 只有刪除、沒有新增或修改的行時不送出；尚未加入 Git 的新檔案會審查整個檔案。
#
# 用法：scripts/review-changes.sh <C# 檔案> [比較基準，預設 HEAD] [API 位址，預設 http://localhost:5080]
#   例：scripts/review-changes.sh src/Orders/OrderService.cs origin/develop
# 需要：git、curl、jq；API 必須已啟動。
set -euo pipefail

FILE="${1:?用法：scripts/review-changes.sh <C# 檔案> [比較基準] [API 位址]}"
BASE="${2:-HEAD}"
BASE_URL="${3:-http://localhost:5080}"

fail() { echo "❌ $1" >&2; exit 1; }
command -v jq >/dev/null || fail "需要 jq（brew install jq）"
[[ -f $FILE ]] || fail "找不到檔案：$FILE"
[[ $FILE == *.cs ]] || fail "只支援 .cs 檔案：$FILE"

if git ls-files --error-unmatch -- "$FILE" >/dev/null 2>&1; then
  # 每個 hunk 的標頭為 @@ -舊起始,舊行數 +新起始,新行數 @@；新行數省略時為 1，為 0 時表示只有刪除。
  ranges=$(git diff -U0 "$BASE" -- "$FILE" | awk '
    /^@@ / {
      split($3, part, ",")
      start = substr(part[1], 2) + 0
      count = (2 in part) ? part[2] + 0 : 1
      if (count > 0) printf "{\"start\":%d,\"end\":%d}\n", start, start + count - 1
    }' | jq -s -c '.')
  if [[ $ranges == "[]" ]]; then
    echo "與 ${BASE} 相比沒有新增或修改的行：$FILE"
    exit 0
  fi
else
  echo "⚠️  $FILE 尚未加入 Git，審查整個檔案" >&2
  ranges=null
fi

payload=$(jq -n --arg fileName "$(basename "$FILE")" --rawfile code "$FILE" --argjson changedLines "$ranges" \
  '{fileName: $fileName, code: $code} + (if $changedLines == null then {} else {changedLines: $changedLines} end)')

response=$(mktemp)
trap 'rm -f "$response"' EXIT
status=$(curl -sS -o "$response" -w '%{http_code}' -X POST "$BASE_URL/api/reviews" \
  -H 'Content-Type: application/json' --data "$payload") || fail "API 無法連線：$BASE_URL"
[[ $status == 201 ]] || fail "API 回傳 HTTP ${status}：$(<"$response")"

echo "檔案：${FILE}（比較基準：${BASE}）"
[[ $ranges == null ]] || echo "異動行：$(jq -r 'map(if .start == .end then "\(.start)" else "\(.start)-\(.end)" end) | join(", ")' <<<"$ranges")"
echo
jq -r '.summary' "$response"
jq -r '.findings[] |
  "\n[\(.severity)] 第 \(.startLine) 行 \(.diagnosticId // .source)：\(.message)" +
  (if .suggestion then "\n  建議：\(.suggestion)" else "" end) +
  (if (.references | length) > 0 then "\n  官方文件：\(.references[0].url)" else "" end)' "$response"
echo
echo "Review：$BASE_URL/api/reviews/$(jq -r '.reviewId' "$response")"
