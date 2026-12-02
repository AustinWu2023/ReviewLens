#!/usr/bin/env bash
# 檢索排序評估：以 datasets/retrieval-eval/qrels.json 的人工相關性標註，
# 計算 NDCG、Fidelity 與 Holes。需要已啟動、已匯入文件的 ReviewLens API。
#
# 用法：scripts/evaluate-retrieval-ranking.sh [API 位址] [檢索模式] [Top-K]
# 例：scripts/evaluate-retrieval-ranking.sh http://localhost:5080 Vector 5
set -euo pipefail

BASE_URL="${1:-http://localhost:5080}"
MODE="${2:-Vector}"
TOP_K="${3:-5}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
JUDGE_ARGS=()

# 設定兩者時才啟用本機結構化 LLM judge；預設只跑確定性排序指標。
if [[ -n "${JUDGE_URL:-}" || -n "${JUDGE_MODEL:-}" ]]; then
  [[ -n "${JUDGE_URL:-}" && -n "${JUDGE_MODEL:-}" ]] || { echo "JUDGE_URL 與 JUDGE_MODEL 必須一起設定" >&2; exit 1; }
  JUDGE_ARGS=(--judge-url "$JUDGE_URL" --judge-model "$JUDGE_MODEL")
fi

dotnet run --project "$ROOT/tools/ReviewLens.Evaluation" -- \
  --api "$BASE_URL" --mode "$MODE" --top-k "$TOP_K" ${JUDGE_ARGS[@]+"${JUDGE_ARGS[@]}"}
