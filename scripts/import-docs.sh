#!/usr/bin/env bash
# 把 scripts/fetch-docs.sh 下載的白名單文件（可能來自多個官方 Repository）匯入知識庫（POST /api/knowledge/import）。
# 內容沒變的文件會回傳 Unchanged，可以重複執行。每份文件顯示 API 回應耗時，最後顯示片段數與耗時合計。
#
# 用法：scripts/import-docs.sh [API 位址，預設 http://localhost:5080]
# 需要：curl、jq；先執行 scripts/fetch-docs.sh
set -euo pipefail

BASE_URL="${1:-http://localhost:5080}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SOURCES="$ROOT/datasets/microsoft-docs/sources.json"

command -v jq >/dev/null || { echo "❌ 需要 jq（brew install jq）" >&2; exit 1; }

# 每個 Repository 都要已下載，而且是 sources.json 記錄的 commit。
while IFS=$'\t' read -r name revision directory; do
  docs="$ROOT/datasets/microsoft-docs/$directory"
  [[ -d "$docs/.git" ]] || { echo "❌ 找不到 datasets/microsoft-docs/${directory}，請先執行 scripts/fetch-docs.sh" >&2; exit 1; }
  actual=$(git -C "$docs" rev-parse HEAD)
  [[ "$actual" == "$revision" ]] || { echo "❌ ${name} 下載的版本（${actual:0:12}）與 sources.json（${revision:0:12}）不同，請重新執行 scripts/fetch-docs.sh" >&2; exit 1; }
done < <(jq -r '.repositories[] | [.name, .revision, .directory] | @tsv' "$SOURCES")

# 標題：優先使用 front matter 的 title，否則使用第一個 H1。
title_of() {
  local file="$1" title
  title=$(awk 'NR==1 && $0!="---" {exit} NR>1 && $0=="---" {exit} /^title:/ {sub(/^title:[ \t]*/, ""); print; exit}' "$file")
  title="${title%\"}"; title="${title#\"}"
  [[ -n "$title" ]] || title=$(grep -m1 '^# ' "$file" | sed 's/^# //')
  printf '%s' "$title"
}

echo "匯入 $(jq '.documents | length' "$SOURCES") 份文件（$(jq '.repositories | length' "$SOURCES") 個 Repository）→ ${BASE_URL}"
failed=0
total_ms=0
total_chunks=0
# ruleId、targetFramework 可能沒有值，以 "-" 代替：read 會把連續的 tab 視為一個分隔，空欄位會讓後面的欄位錯位。
while IFS=$'\t' read -r path learn_url category kind directory revision rule_id target_framework; do
  file="$ROOT/datasets/microsoft-docs/$directory/$path"
  payload=$(jq -n \
    --arg title "$(title_of "$file")" \
    --arg sourceUrl "$learn_url" \
    --rawfile content "$file" \
    --arg sourcePath "$path" \
    --arg sourceRevision "$revision" \
    --arg category "$category" \
    --arg ruleId "$rule_id" \
    --arg kind "$kind" \
    --arg targetFramework "$target_framework" \
    '{title: $title, sourceUrl: $sourceUrl, content: $content, sourcePath: $sourcePath,
      sourceRevision: $sourceRevision, category: $category, kind: $kind,
      ruleId: (if $ruleId == "-" then null else $ruleId end),
      targetFramework: (if $targetFramework == "-" then null else $targetFramework end)}')

  response=$(curl -s -w '\n%{http_code} %{time_total}' -X POST "$BASE_URL/api/knowledge/import" \
    -H 'Content-Type: application/json' --data-binary "$payload")
  read -r status seconds <<<"${response##*$'\n'}"
  body="${response%$'\n'*}"
  ms=$(awk -v s="$seconds" 'BEGIN { printf "%.0f", s * 1000 }')
  total_ms=$((total_ms + ms))

  if [[ "$status" == "200" ]]; then
    chunks=$(jq -r '.chunkCount' <<<"$body")
    total_chunks=$((total_chunks + chunks))
    printf '  ✅ %-9s %3s 塊 %6s ms  %s\n' "$(jq -r '.outcome' <<<"$body")" "$chunks" "$ms" "$path"
  else
    printf '  ❌ HTTP %s  %s\n     %s\n' "$status" "$path" "$body" >&2
    failed=1
  fi
done < <(jq -r '(.repositories | map({key: .name, value: .}) | from_entries) as $repos
  | .documents[] | [.path, .learnUrl, .category, .kind, $repos[.repository].directory, $repos[.repository].revision, (.ruleId // "-"), (.targetFramework // "-")] | @tsv' "$SOURCES")

[[ $failed -eq 0 ]] || { echo "❌ 部分文件匯入失敗" >&2; exit 1; }
echo "✅ 匯入完成：${total_chunks} 個片段，API 耗時合計 ${total_ms} ms"
