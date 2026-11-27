#!/usr/bin/env bash
# 效能量測：對已啟動的 ReviewLens API 量測檢索與 Code Review 的回應耗時，輸出 Markdown 表格。
# 文件索引的耗時請看 scripts/import-docs.sh 的輸出（每份文件的耗時與總耗時）。
#
# 用法：scripts/measure-performance.sh [API 位址，預設 http://localhost:5080]
# 環境變數：
#   ROUNDS      每題／每個檔案重複的次數（預設 5）
#   COLD_START  1：先請 Ollama 卸載模型，量測第一次請求（含模型載入）的耗時（預設 1；設為 0 略過）
#   OLLAMA_URL  Ollama 位址，卸載模型時使用（預設 http://localhost:11434）
#   OLLAMA_LOG  Ollama server log；檔案存在時，另外統計 API 呼叫 Ollama（/api/embed、/api/chat）的耗時
#               （預設 ~/.ollama/logs/server.log，macOS 原生 Ollama 的位置）
# 需要：curl、jq；知識庫需先匯入官方文件（scripts/import-docs.sh）。
# 耗時為 API 的端對端回應時間（curl time_total），不含 script 本身的處理。
set -euo pipefail

BASE_URL="${1:-http://localhost:5080}"
ROUNDS="${ROUNDS:-5}"
COLD_START="${COLD_START:-1}"
OLLAMA_URL="${OLLAMA_URL:-http://localhost:11434}"
OLLAMA_LOG="${OLLAMA_LOG:-$HOME/.ollama/logs/server.log}"

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
QUESTIONS="$ROOT/datasets/retrieval-eval/questions.json"
DEMO="$ROOT/datasets/review-demo"
MANIFEST="$DEMO/expected-results.json"
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

fail() { echo "❌ $1" >&2; exit 1; }
command -v jq >/dev/null || fail "需要 jq（brew install jq）"
[[ $ROUNDS =~ ^[1-9][0-9]*$ ]] || fail "ROUNDS 必須是正整數：${ROUNDS}"

HEALTH=$(curl -fsS "$BASE_URL/health") || fail "API 無法連線或狀態不是 Healthy：$BASE_URL"
EMBED_MODEL=$(jq -r '.dependencies.Ollama.data.embeddingModel // empty' <<<"$HEALTH")
CHAT_MODEL=$(jq -r '.dependencies.Ollama.data.chatModel // empty' <<<"$HEALTH")
[[ -n $EMBED_MODEL && -n $CHAT_MODEL ]] || fail "/health 沒有回報 Ollama 模型，請確認 API 已設定 Ollama"

# 毫秒數（每行一個）→「平均 | P50 | P95 | 最大」；百分位數採 nearest-rank。
stats() {
  jq -rs 'sort as $s | length as $n
    | [($s | add / $n), $s[((0.5 * $n) | ceil) - 1], $s[((0.95 * $n) | ceil) - 1], $s[-1]]
    | map(round | tostring) | join(" | ")' "$1"
}

# 送出請求並把耗時（毫秒）印出；回應內容寫到 $WORK/body，HTTP 狀態寫到 $WORK/status。
timed() { # timed <curl 參數...>
  local out
  out=$(curl -sS -o "$WORK/body" -w '%{http_code} %{time_total}' "$@")
  echo "${out%% *}" >"$WORK/status"
  awk -v s="${out##* }" 'BEGIN { printf "%.1f\n", s * 1000 }'
}

search() { # search <mode> <query>
  timed -G "$BASE_URL/api/knowledge/search" --data-urlencode "query=$2" --data-urlencode "topK=5" --data-urlencode "mode=$1"
}

review() { # review <檔名> [changedLines JSON]
  local payload
  payload=$(jq -n --arg file "$1" --rawfile code "$DEMO/$1" --arg tf "$(jq -r '.targetFramework' "$MANIFEST")" \
    --argjson changed "${2:-null}" \
    '{fileName: $file, code: $code, targetFramework: $tf} + (if $changed == null then {} else {changedLines: $changed} end)')
  timed -X POST "$BASE_URL/api/reviews" -H 'Content-Type: application/json' --data "$payload"
}

expect_status() { # expect_status <HTTP 狀態> <說明>
  [[ $(<"$WORK/status") == "$1" ]] || fail "$2：預期 HTTP $1，實際 $(<"$WORK/status")。$(<"$WORK/body")"
}

# Ollama server log：記下目前行數，之後只統計新增的請求。
log_mark() { if [[ -f $OLLAMA_LOG ]]; then wc -l <"$OLLAMA_LOG" | tr -d ' '; else echo 0; fi; }

# 輸出「| 端點 | 次數 | 平均 | P50 | P95 | 最大 |」（毫秒），來源為 GIN 存取記錄，例如 "| 200 |  1.234s | ... | POST "/api/chat""。
log_report() { # log_report <log_mark 的行數>
  [[ -f $OLLAMA_LOG ]] || return 0
  local endpoint file
  for endpoint in /api/embed /api/chat; do
    file="$WORK/ollama-${endpoint##*/}"
    tail -n +"$(($1 + 1))" "$OLLAMA_LOG" | awk -F'|' -v ep="\"$endpoint\"" '
      /^\[GIN\]/ && index($NF, ep) && $NF ~ /POST/ {
        d = $3; gsub(/ /, "", d); ms = 0
        if (match(d, /^[0-9.]+m[0-9]/)) { split(d, p, "m"); ms += p[1] * 60000; d = substr(d, index(d, "m") + 1) }
        if (d ~ /ms$/) ms += d + 0; else if (d ~ /µs$/) ms += d / 1000; else if (d ~ /ns$/) ms += d / 1000000; else if (d ~ /s$/) ms += d * 1000
        printf "%.1f\n", ms
      }' >"$file"
    [[ -s $file ]] && echo "| Ollama \`$endpoint\` | $(wc -l <"$file" | tr -d ' ') | $(stats "$file") |"
  done
  return 0
}

unload_models() {
  local model
  for model in "$EMBED_MODEL" "$CHAT_MODEL"; do
    curl -fsS "$OLLAMA_URL/api/generate" -d "$(jq -n --arg m "$model" '{model: $m, keep_alive: 0}')" >/dev/null \
      || fail "無法請 Ollama 卸載 ${model}（${OLLAMA_URL}）；可設定 COLD_START=0 略過"
  done
}

QUESTION_COUNT=$(jq '.questions | length' "$QUESTIONS")
FIRST_QUESTION=$(jq -r '.questions[0].query' "$QUESTIONS")
FIRST_DEMO=$(jq -r '.cases[0].file' "$MANIFEST")

echo "# ReviewLens 效能量測"
echo
echo "- 時間：$(date '+%Y-%m-%d %H:%M %z')"
echo "- API：${BASE_URL}（版本 $(jq -r '.version' <<<"$HEALTH")）"
echo "- 模型：Embedding \`$EMBED_MODEL\`、生成 \`$CHAT_MODEL\`"
if [[ $(uname) == Darwin ]]; then
  echo "- 機器：$(sysctl -n machdep.cpu.brand_string)，記憶體 $(( $(sysctl -n hw.memsize) / 1073741824 )) GB"
else
  echo "- 機器：$(uname -m)，$(nproc) 核心"
fi
echo "- 重複次數：檢索每題 ${ROUNDS} 次（${QUESTION_COUNT} 題），Review 每個檔案 ${ROUNDS} 次；單位皆為毫秒"

if [[ $COLD_START == 1 ]]; then
  unload_models
  echo
  echo "## 冷啟動（模型未載入時的第一次請求）"
  echo
  echo "| 請求 | 耗時 |"
  echo "| --- | --- |"
  ms=$(search Vector "$FIRST_QUESTION"); expect_status 200 "冷啟動檢索"
  echo "| 第一次檢索（載入 \`$EMBED_MODEL\`） | $(printf '%.0f' "$ms") |"
  ms=$(review "$FIRST_DEMO"); expect_status 201 "冷啟動 Review"
  echo "| 第一次 Review \`$FIRST_DEMO\`（載入 \`$CHAT_MODEL\`） | $(printf '%.0f' "$ms") |"
fi

# 暖機：確保兩個模型都已載入，後面的數字都是熱啟動。
search Vector "$FIRST_QUESTION" >/dev/null; expect_status 200 "暖機檢索"
review "$FIRST_DEMO" >/dev/null; expect_status 201 "暖機 Review"

echo
echo "## 檢索（GET /api/knowledge/search，Top-5）"
echo
echo "| 模式 | 次數 | 平均 | P50 | P95 | 最大 |"
echo "| --- | --- | --- | --- | --- | --- |"
mark=$(log_mark)
for mode in Vector Keyword Hybrid; do
  : >"$WORK/times"
  for ((round = 1; round <= ROUNDS; round++)); do
    while IFS= read -r query; do
      search "$mode" "$query" >>"$WORK/times"
      expect_status 200 "檢索（${mode}）"
    done < <(jq -r '.questions[].query' "$QUESTIONS")
  done
  echo "| $mode | $(wc -l <"$WORK/times" | tr -d ' ') | $(stats "$WORK/times") |"
done
breakdown=$(log_report "$mark")
if [[ -n $breakdown ]]; then
  echo
  echo "其中 API 呼叫 Ollama 產生查詢向量（Vector 與 Hybrid 每次一次）："
  echo
  echo "| 呼叫 | 次數 | 平均 | P50 | P95 | 最大 |"
  echo "| --- | --- | --- | --- | --- | --- |"
  echo "$breakdown"
fi

echo
echo "## Code Review（POST /api/reviews，含 Roslyn、官方引用與 LLM 建議）"
echo
echo "| 檔案 | 診斷數 | 有 AI 建議（最後一次） | 次數 | 平均 | P50 | P95 | 最大 |"
echo "| --- | --- | --- | --- | --- | --- | --- | --- |"
: >"$WORK/all"
mark=$(log_mark)
while IFS=$'\t' read -r file changed; do
  : >"$WORK/times"
  for ((round = 1; round <= ROUNDS; round++)); do
    review "$file" "$changed" >>"$WORK/times"
    expect_status 201 "Review ${file}"
  done
  cat "$WORK/times" >>"$WORK/all"
  findings=$(jq '.findings | length' "$WORK/body")
  advised=$(jq '[.findings[] | select(.suggestion != null)] | length' "$WORK/body")
  label="\`$file\`"
  [[ $changed == null ]] || label+="（只審查第 $(jq -r 'map("\(.start)～\(.end)") | join("、")' <<<"$changed") 行）"
  echo "| $label | $findings | $advised | $ROUNDS | $(stats "$WORK/times") |"
done < <(jq -r '.cases[] | [.file, (.changedLines // null | tojson)] | @tsv' "$MANIFEST")
echo "| **全部** | | | $(wc -l <"$WORK/all" | tr -d ' ') | $(stats "$WORK/all") |"
breakdown=$(log_report "$mark")
if [[ -n $breakdown ]]; then
  echo
  echo "其中 API 呼叫 Ollama 的耗時（\`/api/embed\`：引用檢索的查詢向量與引用相關性檢查；\`/api/chat\`：產生改善建議）："
  echo
  echo "| 呼叫 | 次數 | 平均 | P50 | P95 | 最大 |"
  echo "| --- | --- | --- | --- | --- | --- |"
  echo "$breakdown"
fi
