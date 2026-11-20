#!/usr/bin/env bash
# 把 scripts/fetch-docs.sh 下載的白名單文件匯入知識庫（POST /api/knowledge/import）。
# 內容沒變的文件會回傳 Unchanged，可以重複執行。
#
# 用法：scripts/import-docs.sh [API 位址，預設 http://localhost:5080]
# 需要：curl、jq；先執行 scripts/fetch-docs.sh
set -euo pipefail

BASE_URL="${1:-http://localhost:5080}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SOURCES="$ROOT/datasets/microsoft-docs/sources.json"
DOCS="$ROOT/datasets/microsoft-docs/dotnet-docs"

command -v jq >/dev/null || { echo "❌ 需要 jq（brew install jq）" >&2; exit 1; }
[[ -d "$DOCS/.git" ]] || { echo "❌ 找不到 ${DOCS#"$ROOT"/}，請先執行 scripts/fetch-docs.sh" >&2; exit 1; }

REVISION=$(jq -r '.revision' "$SOURCES")
ACTUAL=$(git -C "$DOCS" rev-parse HEAD)
[[ "$ACTUAL" == "$REVISION" ]] || { echo "❌ 下載的版本（${ACTUAL:0:12}）與 sources.json（${REVISION:0:12}）不同，請重新執行 scripts/fetch-docs.sh" >&2; exit 1; }

# 標題：優先使用 front matter 的 title，否則使用第一個 H1。
title_of() {
  local file="$1" title
  title=$(awk 'NR==1 && $0!="---" {exit} NR>1 && $0=="---" {exit} /^title:/ {sub(/^title:[ \t]*/, ""); print; exit}' "$file")
  title="${title%\"}"; title="${title#\"}"
  [[ -n "$title" ]] || title=$(grep -m1 '^# ' "$file" | sed 's/^# //')
  printf '%s' "$title"
}

echo "匯入 $(jq '.documents | length' "$SOURCES") 份文件（commit ${REVISION:0:12}）→ ${BASE_URL}"
failed=0
while IFS=$'\t' read -r path learn_url category rule_id; do
  file="$DOCS/$path"
  payload=$(jq -n \
    --arg title "$(title_of "$file")" \
    --arg sourceUrl "$learn_url" \
    --rawfile content "$file" \
    --arg sourcePath "$path" \
    --arg sourceRevision "$REVISION" \
    --arg category "$category" \
    --arg ruleId "$rule_id" \
    '{title: $title, sourceUrl: $sourceUrl, content: $content, sourcePath: $sourcePath,
      sourceRevision: $sourceRevision, category: $category, ruleId: (if $ruleId == "" then null else $ruleId end)}')

  response=$(curl -s -w '\n%{http_code}' -X POST "$BASE_URL/api/knowledge/import" \
    -H 'Content-Type: application/json' --data-binary "$payload")
  status="${response##*$'\n'}"
  body="${response%$'\n'*}"

  if [[ "$status" == "200" ]]; then
    printf '  ✅ %-9s %3s 塊  %s\n' "$(jq -r '.outcome' <<<"$body")" "$(jq -r '.chunkCount' <<<"$body")" "$path"
  else
    printf '  ❌ HTTP %s  %s\n     %s\n' "$status" "$path" "$body" >&2
    failed=1
  fi
done < <(jq -r '.documents[] | [.path, .learnUrl, .category, (.ruleId // "")] | @tsv' "$SOURCES")

[[ $failed -eq 0 ]] || { echo "❌ 部分文件匯入失敗" >&2; exit 1; }
echo "✅ 匯入完成"
