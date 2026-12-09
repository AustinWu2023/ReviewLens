#!/usr/bin/env bash
# Smoke test：對已啟動的 ReviewLens API 執行基本檢查，確認實際部署的組合能正常運作。
# 需要：curl、jq；API 與 PostgreSQL 必須已啟動，並已執行 scripts/fetch-docs.sh 下載白名單文件。
# 用法：scripts/smoke-test.sh [BASE_URL]   （預設 http://localhost:5080）
set -euo pipefail

BASE_URL="${1:-http://localhost:5080}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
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
request POST /api/reviews '{"fileName":"SmokeTest.cs","code":"public class SmokeTest { public async void Save() { await Task.Delay(1); } }","targetFramework":"net10.0"}'
expect_status 201 "POST /api/reviews"
expect_json '.status == "Completed"' "Review 沒有完成分析"
expect_json '[.findings[].diagnosticId] | index("RL0001") != null' "沒有偵測到 async void（RL0001）"
REVIEW_ID=$(jq -r '.reviewId' <<<"$BODY")
request GET "/api/reviews/$REVIEW_ID"
expect_status 200 "GET /api/reviews/{id}"
expect_json '.fileName == "SmokeTest.cs"' "取得的 Review 內容不符"
pass "建立並取得 Code Review（Roslyn 偵測到 async void）"

# 4. 輸入驗證
request POST /api/reviews '{"fileName":"../evil.txt","code":""}'
expect_status 400 "POST /api/reviews（不合法輸入）"
pass "不合法輸入回傳 400"

# 5. 匯入白名單內的官方文件並查詢知識庫（可重複執行：內容沒變的文件回傳 Unchanged）
"$ROOT/scripts/import-docs.sh" "$BASE_URL" >/dev/null || fail "匯入官方文件失敗（請先執行 scripts/fetch-docs.sh）"
pass "匯入 $(jq '.documents | length' "$ROOT/datasets/microsoft-docs/sources.json") 份官方文件"

CA2007_URL="https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2007"
request GET "/api/knowledge/search?query=ConfigureAwait&topK=5"
expect_status 200 "GET /api/knowledge/search"
expect_json "[.results[].sourceUrl] | index(\"$CA2007_URL\") != null" "查詢 ConfigureAwait 沒有找到 CA2007"
pass "查詢知識庫（$(jq -r '.retrievalMode' <<<"$BODY")）：ConfigureAwait → CA2007"

# 6. 不在白名單內的文件會被拒絕
request POST /api/knowledge/import '{"title":"x","sourceUrl":"https://learn.microsoft.com/dotnet/x","content":"# x","sourcePath":"docs/not-in-whitelist.md","sourceRevision":"x"}'
expect_status 400 "POST /api/knowledge/import（不在白名單）"
pass "不在白名單內的文件回傳 400"

echo "Smoke test 全部通過"
