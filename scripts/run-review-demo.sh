#!/usr/bin/env bash
# Runs the self-authored public demo cases against a running ReviewLens API.
# Requires: curl, jq. The API must be running; Ollama is optional.
# Usage: scripts/run-review-demo.sh [BASE_URL]
set -euo pipefail

BASE_URL="${1:-http://localhost:5080}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
MANIFEST="$ROOT/datasets/review-demo/expected-results.json"

fail() { printf '  ❌ %s\n' "$1" >&2; exit 1; }
pass() { printf '  ✅ %s\n' "$1"; }

curl -fsS "$BASE_URL/health" >/dev/null || fail "API 無法連線：$BASE_URL"
echo "Review demo → $BASE_URL"

jq -c '.cases[]' "$MANIFEST" | while IFS= read -r test_case; do
  file=$(jq -r '.file' <<<"$test_case")
  code=$(jq -Rs . < "$ROOT/datasets/review-demo/$file")
  payload=$(jq -n --arg file "$file" --argjson code "$code" --arg framework "$(jq -r '.targetFramework' "$MANIFEST")" \
    --argjson changed "$(jq -c '.changedLines // null' <<<"$test_case")" \
    '{fileName: $file, code: $code, targetFramework: $framework} + (if $changed == null then {} else {changedLines: $changed} end)')
  label=$(jq -r 'if .changedLines then "\(.file)，只審查第 \(.changedLines | map("\(.start)-\(.end)") | join("、")) 行" else .file end' <<<"$test_case")
  response=$(mktemp)
  status=$(curl -sS -o "$response" -w '%{http_code}' -X POST "$BASE_URL/api/reviews" \
    -H 'Content-Type: application/json' --data "$payload")
  [[ $status == 201 ]] || fail "${file}：預期 HTTP 201，實際 ${status}。$(<"$response")"

  while IFS= read -r diagnostic_id; do
    [[ -z $diagnostic_id ]] && continue
    jq -e --arg id "$diagnostic_id" '[.findings[].diagnosticId] | index($id) != null' "$response" >/dev/null \
      || fail "${file}：預期找到 ${diagnostic_id}。$(<"$response")"
  done < <(jq -r '.mustContainDiagnosticIds[]? // empty' <<<"$test_case")

  while IFS= read -r diagnostic_id; do
    [[ -z $diagnostic_id ]] && continue
    jq -e --arg id "$diagnostic_id" '[.findings[].diagnosticId] | index($id) == null' "$response" >/dev/null \
      || fail "${file}：不應找到 ${diagnostic_id}。$(<"$response")"
  done < <(jq -r '.mustNotContainDiagnosticIds[]? // empty' <<<"$test_case")

  while IFS= read -r diagnostic_id; do
    [[ -z $diagnostic_id ]] && continue
    jq -e --arg id "$diagnostic_id" '[.findings[] | select(.diagnosticId == $id) | (.references | length == 0)] | all' "$response" >/dev/null \
      || fail "${file}：${diagnostic_id} 不應附官方引用。$(<"$response")"
  done < <(jq -r '.diagnosticIdsWithoutReferences[]? // empty' <<<"$test_case")

  findings=$(jq '.findings | length' "$response")
  pass "${label}（${findings} 項 finding）"
  rm -f "$response"
done

echo "Demo 全部通過"
