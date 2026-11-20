#!/usr/bin/env bash
# 檢索評估：對 datasets/retrieval-eval/questions.json 的每一題呼叫 /api/knowledge/search，
# 計算 Hit@1、Hit@K、MRR@K 與平均耗時（以文件為單位：同一份文件的多個片段只算一次）。
#
# 用法：scripts/evaluate-retrieval.sh [API 位址] [檢索模式...]
#   例：scripts/evaluate-retrieval.sh http://localhost:5080 Vector Keyword Hybrid
#   沒有指定模式時使用 API 的預設模式。環境變數 TOP_K 可調整 K（預設 5）。
# 需要：curl、jq；知識庫需先匯入官方文件（scripts/import-docs.sh）
set -euo pipefail

BASE_URL="${1:-http://localhost:5080}"
shift || true
MODES=("$@")
[[ ${#MODES[@]} -gt 0 ]] || MODES=("")
TOP_K="${TOP_K:-5}"

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
QUESTIONS="$ROOT/datasets/retrieval-eval/questions.json"
SOURCES="$ROOT/datasets/microsoft-docs/sources.json"
URL_TO_PATH=$(jq -c '[.documents[] | {key: .learnUrl, value: .path}] | from_entries' "$SOURCES")
COUNT=$(jq '.questions | length' "$QUESTIONS")

for mode in "${MODES[@]}"; do
  results=$(mktemp)
  actual_mode=""

  while IFS=$'\t' read -r id query expected; do
    response=$(curl -s -G -w '\n%{time_total}' "$BASE_URL/api/knowledge/search" \
      --data-urlencode "query=$query" --data-urlencode "topK=$TOP_K" \
      ${mode:+--data-urlencode "mode=$mode"})
    seconds="${response##*$'\n'}"
    body="${response%$'\n'*}"
    jq -e '.results' >/dev/null 2>&1 <<<"$body" || { echo "❌ ${id}：${body}" >&2; exit 1; }
    actual_mode=$(jq -r '.retrievalMode' <<<"$body")

    # 依排名列出不重複的文件路徑，找出第一份預期文件的名次（從 1 開始，沒找到為 0）
    jq -c --argjson map "$URL_TO_PATH" --argjson expected "$expected" \
       --arg id "$id" --arg query "$query" --argjson seconds "$seconds" '
      [.results[].sourceUrl | $map[.] // .] as $all
      | (reduce $all[] as $p ([]; if index([$p]) then . else . + [$p] end)) as $docs
      | ([$docs | to_entries[] | select(.value as $v | $expected | index($v)) | .key + 1] | first // 0) as $rank
      | {id: $id, query: $query, rank: $rank, top: ($docs[0] // "-"), ms: ($seconds * 1000)}' <<<"$body" >>"$results"
  done < <(jq -r '.questions[] | [.id, .query, (.expected | tojson)] | @tsv' "$QUESTIONS")

  echo
  echo "## 檢索模式：${actual_mode}（${COUNT} 題，Top-${TOP_K}）"
  jq -rs --argjson k "$TOP_K" '
    def pct: (. * 1000 | round / 10 | tostring) + "%";
    length as $n |
    "| 指標 | 結果 |", "| --- | --- |",
    "| Hit@1 | \((map(select(.rank == 1)) | length) / $n | pct) |",
    "| Hit@\($k) | \((map(select(.rank > 0)) | length) / $n | pct) |",
    "| MRR@\($k) | \((map(if .rank > 0 then 1 / .rank else 0 end) | add) / $n * 1000 | round / 1000) |",
    "| 平均耗時 | \((map(.ms) | add) / $n | round) ms |",
    "",
    (map(select(.rank != 1)) | if length == 0 then "所有題目的第一名都是預期文件。" else
      "第一名不是預期文件的題目：", "",
      "| 題目 | 預期文件名次 | 實際第一名 |", "| --- | --- | --- |",
      (.[] | "| \(.query) | \(if .rank == 0 then "未進入 Top-\($k)" else .rank end) | `\(.top | sub("^docs/"; ""))` |")
    end)' "$results"
  rm -f "$results"
done
