#!/usr/bin/env bash
# Review 評估：以 datasets/review-eval/cases.json 衡量 LLM 在 Review 中的表現，輸出 Markdown。
#
#   1. 規範檢查（guidelineCases）：違反官方規範、但 Roslyn 不會回報的程式碼，以及乾淨的程式碼。
#      - 找到：AI 提出的問題與預期行號重疊，且訊息或建議提到預期的關鍵字。
#      - 只有行號對：行號重疊，但沒有提到預期的關鍵字（理由可能不對）。
#      - 誤報：乾淨程式碼出現 AI 問題，或違規程式碼出現與預期行號不重疊的 AI 問題。
#   2. 改善建議（suggestionCases）：Roslyn 診斷的 AI 建議是否包含預期的內容（例如正確的新名稱）；
#      案例可指定 changedLines，以只審查異動的方式送出。
#   3. 語言：所有 AI 文字（問題、建議）是否含有中文（\p{Han}）。
#
# 用法：scripts/evaluate-review.sh [API 位址，預設 http://localhost:5080]
#   RUNS  每個案例的執行次數（預設 3；Temperature 為 0.1，結果大致固定）
# 規範檢查需要 API 開啟 AI 額外問題，例如：Ollama__AllowAdditionalFindings=true dotnet run ...
# 需要：curl、jq。
set -euo pipefail

BASE_URL="${1:-http://localhost:5080}"
RUNS="${RUNS:-3}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
CASES="$ROOT/datasets/review-eval/cases.json"
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

fail() { echo "❌ $1" >&2; exit 1; }
command -v jq >/dev/null || fail "需要 jq（brew install jq）"
[[ $RUNS =~ ^[1-9][0-9]*$ ]] || fail "RUNS 必須是正整數：${RUNS}"
HEALTH=$(curl -fsS "$BASE_URL/health") || fail "API 無法連線或狀態不是 Healthy：${BASE_URL}"
MODEL=$(jq -r '.dependencies.Ollama.data.chatModel // empty' <<<"$HEALTH")
[[ -n $MODEL ]] || fail "API 沒有設定 Ollama，無法評估 LLM"

review() { # review <種類> <案例 JSON> <第幾次>：送出 Review，把案例與回應合併成一行 JSON
  local payload
  payload=$(jq -c '{fileName: "Sample.cs", code: (.code | join("\n")), targetFramework: "net10.0"}
    + (if .changedLines then {changedLines} else {} end)' <<<"$2")
  curl -fsS -X POST "$BASE_URL/api/reviews" -H 'Content-Type: application/json' --data "$payload" \
    | jq -c --arg kind "$1" --argjson case "$2" --argjson run "$3" '{kind: $kind, run: $run, case: $case, response: .}' \
    || fail "$(jq -r .id <<<"$2")：Review 失敗"
}

for ((run = 1; run <= RUNS; run++)); do
  while IFS= read -r c; do review guideline "$c" "$run"; done < <(jq -c '.guidelineCases[]' "$CASES")
  while IFS= read -r c; do review suggestion "$c" "$run"; done < <(jq -c '.suggestionCases[]' "$CASES")
done >"$WORK/results.jsonl"

jq -e -s '[.[] | select(.kind == "guideline") | .response.summary | test("AI 另提出|AI（")] | any' "$WORK/results.jsonl" >/dev/null \
  || echo "⚠️  回應中沒有 AI 的結果，請確認 Ollama 已啟動且 Ollama__AllowAdditionalFindings=true" >&2

jq -r -s --arg model "$MODEL" --argjson runs "$RUNS" --arg date "$(date '+%Y-%m-%d')" '
  def pct(a; b): if b == 0 then "-" else "\((a / b * 1000 | round) / 10)%" end;
  def overlaps(f; e): f.startLine <= e.endLine and f.endLine >= e.startLine;
  def mentions(f; words): ((f.message + " " + (f.suggestion // "")) | ascii_downcase) as $t
    | any(words[]; . as $w | $t | contains($w | ascii_downcase));
  def chinese: test("\\p{Han}");

  # 每次 Review 的評分
  map(. as $r
    | ($r.response.findings | map(select(.source != "RoslynConfirmed"))) as $ai
    | ($r.response.findings | map(select(.source == "RoslynConfirmed"))) as $roslyn
    | if $r.kind == "guideline" then
        $r.case.expected as $e
        | {kind, id: $r.case.id, run, violation: ($e != null),
           roslyn: ($roslyn | map(.diagnosticId)),
           result: (if $e == null then (if ($ai | length) == 0 then "通過" else "誤報" end)
                    elif any($ai[]; overlaps(.; $e) and mentions(.; $e.keywords)) then "找到"
                    elif any($ai[]; overlaps(.; $e)) then "只有行號對"
                    else "沒找到" end),
           extra: (if $e == null then ($ai | length) else ($ai | map(select(overlaps(.; $e) | not)) | length) end),
           texts: ($ai | map(.message, (.suggestion // empty))),
           sample: ($ai | map("第 \(.startLine) 行（\(.source)）\(.message)") | first // "")}
      else
        ($roslyn | map(select(.diagnosticId == $r.case.diagnosticId and .startLine == $r.case.line)) | first) as $f
        | {kind, id: $r.case.id, run,
           result: (if $f == null then "沒有診斷"
                    elif $f.suggestion == null then "沒有建議"
                    elif any($r.case.mustContainAny[]; . as $w | $f.suggestion | contains($w)) then "正確"
                    else "不正確" end),
           texts: [($f.suggestion // empty)],
           sample: ($f.suggestion // "")}
      end) as $all

  | ($all | map(select(.kind == "guideline" and .violation))) as $v
  | ($all | map(select(.kind == "guideline" and (.violation | not)))) as $c
  | ($all | map(select(.kind == "suggestion"))) as $s
  | ($all | map(.texts[])) as $texts

  | "# Review 評估",
    "",
    "> 日期：\($date)｜生成模型：`\($model)`｜每個案例執行 \($runs) 次｜案例：[`datasets/review-eval/cases.json`](../datasets/review-eval/cases.json)",
    "",
    "## 結果",
    "",
    "| 指標 | 結果 | 說明 |",
    "| --- | --- | --- |",
    "| 規範檢查：找到率 | \(pct($v | map(select(.result == "找到")) | length; $v | length)) | 違規程式碼中，AI 在正確的行指出正確的問題 |",
    "| 規範檢查：只有行號對 | \(pct($v | map(select(.result == "只有行號對")) | length; $v | length)) | 行號正確，但理由沒有提到預期的關鍵字 |",
    "| 規範檢查：乾淨程式碼誤報率 | \(pct($c | map(select(.result == "誤報")) | length; $c | length)) | 沒有問題的程式碼，被 AI 指出問題的比例 |",
    "| 規範檢查：違規程式碼的多餘問題 | \($v | map(.extra) | add // 0) 項 | 與預期行號不重疊的 AI 問題（共 \($v | length) 次 Review） |",
    "| 改善建議正確率 | \(pct($s | map(select(.result == "正確")) | length; $s | length)) | Roslyn 診斷的建議包含預期內容（例如正確的新名稱） |",
    "| 中文比例 | \(pct($texts | map(select(chinese)) | length; $texts | length)) | 所有 AI 問題與建議中，含有中文的比例（共 \($texts | length) 段） |",
    "",
    "## 規範檢查（違規程式碼）",
    "",
    "| 案例 | 結果 | AI 的第一個問題 |",
    "| --- | --- | --- |",
    ($v | group_by(.id)[] | "| `\(.[0].id)` | \(map(.result) | group_by(.) | map("\(.[0]) \(length)") | join("、")) | \(.[0].sample | gsub("\\|"; "\\\\|") | gsub("\n"; " ")) |"),
    "",
    "## 規範檢查（乾淨程式碼）",
    "",
    "| 案例 | 結果 | AI 的第一個問題 |",
    "| --- | --- | --- |",
    ($c | group_by(.id)[] | "| `\(.[0].id)` | \(map(.result) | group_by(.) | map("\(.[0]) \(length)") | join("、"))\(if any(.[]; .roslyn | length > 0) then "（⚠️ Roslyn 也有回報：\(.[0].roslyn | join(", "))）" else "" end) | \(.[0].sample | gsub("\\|"; "\\\\|") | gsub("\n"; " ")) |"),
    "",
    "## 改善建議",
    "",
    "| 案例 | 結果 | 中文 | 第一次的建議 |",
    "| --- | --- | --- | --- |",
    ($s | group_by(.id)[] | "| `\(.[0].id)` | \(map(.result) | group_by(.) | map("\(.[0]) \(length)") | join("、")) | \(map(.texts[]) | "\(map(select(chinese)) | length)/\(length)") | \(.[0].sample | gsub("\\|"; "\\\\|") | gsub("\n"; " ")) |")
' "$WORK/results.jsonl"
