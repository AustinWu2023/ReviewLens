#!/usr/bin/env bash
# Smoke test：對已啟動的 ReviewLens API 執行基本檢查，確認實際部署的組合能正常運作。
# 需要：curl、jq；API 與 PostgreSQL 必須已啟動。
# 用法：scripts/smoke-test.sh [BASE_URL]   （預設 http://localhost:5080）
set -euo pipefail

BASE_URL="${1:-http://localhost:5080}"
STATUS=""
BODY=""

pass() { printf '  ✅ %s\n' "$1"; }
fail() { printf '  ❌ %s\n' "$1" >&2; exit 1; }

request() { # request <method> <path> [json-body]
  local method=$1 path=$2 data=${3:-} tmp
  tmp=$(mktemp)
  if [[ -n $data ]]; then
    STATUS=$(curl -sS -o "$tmp" -w '%{http_code}' -X "$method" -H 'Content-Type: application/json' --data "$data" "$BASE_URL$path")
  else
    STATUS=$(curl -sS -o "$tmp" -w '%{http_code}' -X "$method" "$BASE_URL$path")
  fi
  BODY=$(cat "$tmp")
  rm -f "$tmp"
}

expect_status() { [[ $STATUS == "$1" ]] || fail "${2}：預期 HTTP ${1}，實際 ${STATUS}。回應：${BODY}"; }
expect_json() { jq -e "$1" >/dev/null <<<"$BODY" || fail "${2}。回應：${BODY}"; }

echo "Smoke test → $BASE_URL"

# 0. 等待 API 啟動（最多 60 秒）
for _ in $(seq 1 60); do
  curl -s -o /dev/null "$BASE_URL/health" && break
  sleep 1
done
curl -s -o /dev/null "$BASE_URL/health" || fail "API 在 60 秒內沒有回應"
pass "API 已啟動"

# 1. 健康檢查：資料庫必須真的連得上，且已啟用 pgvector
request GET /health
expect_status 200 "GET /health"
expect_json '.status == "Healthy"' "整體狀態不是 Healthy"
expect_json '.dependencies.PostgreSQL.status == "Healthy"' "PostgreSQL 不是 Healthy"
expect_json '.dependencies.PostgreSQL.data.pgvector != null and .dependencies.PostgreSQL.data.pgvector != "not installed"' "pgvector 未啟用"
pass "健康檢查：PostgreSQL $(jq -r '.dependencies.PostgreSQL.data.serverVersion' <<<"$BODY")、pgvector $(jq -r '.dependencies.PostgreSQL.data.pgvector' <<<"$BODY")"

# 2. Swagger 文件
request GET /swagger/v1/swagger.json
expect_status 200 "GET /swagger/v1/swagger.json"
expect_json '.paths | has("/api/reviews") and has("/api/knowledge/search")' "Swagger 缺少 API"
pass "Swagger 文件可取得"

# 3. 建立並取得 Code Review
request POST /api/reviews '{"fileName":"SmokeTest.cs","code":"public class SmokeTest { }","targetFramework":"net10.0"}'
expect_status 201 "POST /api/reviews"
REVIEW_ID=$(jq -r '.reviewId' <<<"$BODY")
request GET "/api/reviews/$REVIEW_ID"
expect_status 200 "GET /api/reviews/{id}"
expect_json '.fileName == "SmokeTest.cs"' "取得的 Review 內容不符"
pass "建立並取得 Code Review"

# 4. 輸入驗證
request POST /api/reviews '{"fileName":"../evil.txt","code":""}'
expect_status 400 "POST /api/reviews（不合法輸入）"
pass "不合法輸入回傳 400"

# 5. 匯入文件並查詢知識庫
SOURCE_URL="https://learn.microsoft.com/dotnet/smoke-test/$(date +%s)"
request POST /api/knowledge/import "{\"title\":\"Smoke Test\",\"sourceUrl\":\"$SOURCE_URL\",\"content\":\"# Smoke\\n\\n## Async void\\n\\nAvoid async void methods except for event handlers.\"}"
expect_status 200 "POST /api/knowledge/import"
expect_json '.outcome == "Imported"' "匯入結果不是 Imported"
request GET "/api/knowledge/search?query=async%20void&topK=5"
expect_status 200 "GET /api/knowledge/search"
expect_json "[.results[].sourceUrl] | index(\"$SOURCE_URL\") != null" "查詢結果沒有剛匯入的文件"
pass "匯入文件並查詢知識庫"

echo "Smoke test 全部通過"
