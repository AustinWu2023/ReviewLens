#!/usr/bin/env bash
# Review 評估：以 datasets/review-eval/cases.json 衡量 LLM 在 Review 中的表現，輸出 Markdown。
#
#   1. 規範檢查（guidelineCases）：違反官方規範的程式碼，以及乾淨的程式碼。
#      - 標註 roslynRule 的案例已改由 Roslyn 確定性檢查：驗證 Roslyn 在預期行號回報該規則，不計入 LLM 的指標。
#      - 其餘案例需要語意判斷，衡量 LLM：
#        - holdout：查詢產生器固定之後才撰寫的驗證案例，另外統計，用來檢查是否只針對調整用的案例最佳化。
#        - 找到：AI 提出的問題與預期行號重疊，且訊息或建議提到預期的關鍵字。
#        - 只有行號對：行號重疊，但沒有提到預期的關鍵字（理由可能不對）。
#        - 誤報：乾淨程式碼出現 AI 問題，或違規程式碼出現與預期行號不重疊的 AI 問題。
#   2. 改善建議（suggestionCases）：Roslyn 診斷的 AI 建議是否包含預期的內容（例如正確的新名稱）；
#      案例可指定 changedLines，以只審查異動的方式送出。
#   3. 語言：所有 AI 文字（問題、建議）是否含有中文（\p{Han}）。
#   4. 檢索（以 debug=true 取得送給 LLM 的官方片段）：
#      - Retrieval Recall@K：違規程式碼的 Review 中，預期的規範章節（guideline.path + section）有送給 LLM 的比例。
#      - Precision@K：送給 LLM 的片段中，屬於預期章節的比例（平均）。
#      - 條件式 Review Recall：已送出預期章節時，AI 找到問題的比例；用來區分瓶頸在檢索還是模型。
#
# 用法：scripts/evaluate-review.sh [API 位址，預設 http://localhost:5080]
#   RUNS  每個案例的執行次數（預設 3；Temperature 為 0.1，結果大致固定）
# 規範檢查需要 API 開啟 AI 額外問題與除錯資訊，例如：
#   Ollama__AllowAdditionalFindings=true Reviews__AllowDebug=true dotnet run ...（Development 環境已預設開啟 AllowDebug）
# 需要：curl、jq。
set -euo pipefail

BASE_URL="${1:-http://localhost:5080}"
RUNS="${RUNS:-3}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
CASES="$ROOT/datasets/review-eval/cases.json"
SOURCES="$ROOT/datasets/microsoft-docs/sources.json"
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
  curl -fsS -X POST "$BASE_URL/api/reviews?debug=true" -H 'Content-Type: application/json' --data "$payload" \
    | jq -c --arg kind "$1" --argjson case "$2" --argjson run "$3" '{kind: $kind, run: $run, case: $case, response: .}' \
    || fail "$(jq -r .id <<<"$2")：Review 失敗（若回傳 400，請設定 Reviews__AllowDebug=true）"
}

for ((run = 1; run <= RUNS; run++)); do
  while IFS= read -r c; do review guideline "$c" "$run"; done < <(jq -c '.guidelineCases[]' "$CASES")
  while IFS= read -r c; do review suggestion "$c" "$run"; done < <(jq -c '.suggestionCases[]' "$CASES")
done >"$WORK/results.jsonl"

jq -e -s '[.[] | select(.kind == "guideline") | .response.summary | test("AI 另提出|AI（")] | any' "$WORK/results.jsonl" >/dev/null \
  || echo "⚠️  回應中沒有 AI 的結果，請確認 Ollama 已啟動且 Ollama__AllowAdditionalFindings=true" >&2

jq -r -s --arg model "$MODEL" --argjson runs "$RUNS" --arg date "$(date '+%Y-%m-%d')" \
  --argjson urlToPath "$(jq -c '[.documents[] | {key: .learnUrl, value: .path}] | from_entries' "$SOURCES")" '
  def pct(a; b): if b == 0 then "-" else "\((a / b * 1000 | round) / 10)%" end;
  def overlaps(f; e): f.startLine <= e.endLine and f.endLine >= e.startLine;
  def mentions(f; words): ((f.message + " " + (f.suggestion // "")) | ascii_downcase) as $t
    | any(words[]; . as $w | $t | contains($w | ascii_downcase));
  def chinese: test("\\p{Han}");
  def norm: ascii_downcase | gsub("`"; "") | gsub("^\\s+|\\s+$"; "");
  def section_hit(ev; g): ($urlToPath[ev.url] // ev.url) == g.path and ((ev.heading // "") | norm) == (g.section | norm);
  def doc_hit(ev; g): ($urlToPath[ev.url] // ev.url) == g.path;

  # 每次 Review 的評分
  map(. as $r
    | ($r.response.findings | map(select(.source != "RoslynConfirmed"))) as $ai
    | ($r.response.findings | map(select(.source == "RoslynConfirmed"))) as $roslyn
    | if $r.kind == "guideline" then
        $r.case.expected as $e
        | ($r.response.debug.evidence // []) as $ev
        | {kind, id: $r.case.id, run, violation: ($e != null), roslynRule: $r.case.roslynRule, holdout: ($r.case.holdout // false),
           roslynHit: ($e != null and $r.case.roslynRule != null
                       and any($roslyn[]; .diagnosticId == $r.case.roslynRule and overlaps(.; $e))),
           evidence: ($ev | length),
           retrieval: (if $e == null then null
                       elif any($ev[]; section_hit(.; $r.case.guideline)) then "章節"
                       elif any($ev[]; doc_hit(.; $r.case.guideline)) then "只有文件"
                       else "沒有" end),
           precision: (if $e == null or ($ev | length) == 0 then null
                       else ($ev | map(select(section_hit(.; $r.case.guideline))) | length) / ($ev | length) end),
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

  | ($all | map(select(.kind == "guideline" and .violation and .roslynRule == null))) as $v
  | ($all | map(select(.kind == "guideline" and .violation and .roslynRule != null))) as $d
  | ($v | map(select(.holdout))) as $h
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
    "| 規範檢查：Roslyn 確定性回報 | \(pct($d | map(select(.roslynHit)) | length; $d | length)) | 標註 roslynRule 的違規案例（\($d | map(.id) | unique | length) 個），Roslyn 在預期行號回報該規則 |",
    "| 規範檢查：找到率 | \(pct($v | map(select(.result == "找到")) | length; $v | length)) | 需要語意判斷的違規案例（\($v | map(.id) | unique | length) 個）中，AI 在正確的行指出正確的問題；以下 LLM 指標都只計這些案例 |",
    "| 檢索：Retrieval Recall@K（章節） | \(pct($v | map(select(.retrieval == "章節")) | length; $v | length)) | 違規程式碼的預期規範章節有送給 LLM 的比例（K = 送出的片段數，最多 6） |",
    "| 驗證案例：Retrieval Recall@K（章節） | \(pct($h | map(select(.retrieval == "章節")) | length; $h | length)) | holdout 案例（\($h | map(.id) | unique | length) 個），調整查詢時沒有使用 |",
    "| 驗證案例：找到率 | \(pct($h | map(select(.result == "找到")) | length; $h | length)) | 同上 |",
    "| 檢索：Retrieval Recall@K（文件） | \(pct($v | map(select(.retrieval != "沒有")) | length; $v | length)) | 至少送出預期文件的任一章節 |",
    "| 檢索：Precision@K（章節） | \(pct($v | map(.precision // 0) | add // 0; $v | length)) | 送給 LLM 的片段中屬於預期章節的比例（平均） |",
    "| 條件式 Review Recall | \(pct($v | map(select(.retrieval == "章節" and .result == "找到")) | length; $v | map(select(.retrieval == "章節")) | length)) | 已送出預期章節時，AI 找到問題的比例（\($v | map(select(.retrieval == "章節")) | length) 次） |",
    "| 未送出章節時的 Review Recall | \(pct($v | map(select(.retrieval != "章節" and .result == "找到")) | length; $v | map(select(.retrieval != "章節")) | length)) | 沒有送出預期章節，AI 仍找到問題的比例（\($v | map(select(.retrieval != "章節")) | length) 次） |",
    "| 規範檢查：只有行號對 | \(pct($v | map(select(.result == "只有行號對")) | length; $v | length)) | 行號正確，但理由沒有提到預期的關鍵字 |",
    "| 規範檢查：乾淨程式碼誤報率 | \(pct($c | map(select(.result == "誤報")) | length; $c | length)) | 沒有問題的程式碼，被 AI 指出問題的比例 |",
    "| 規範檢查：違規程式碼的多餘問題 | \($v | map(.extra) | add // 0) 項 | 與預期行號不重疊的 AI 問題（共 \($v | length) 次 Review） |",
    "| 改善建議正確率 | \(pct($s | map(select(.result == "正確")) | length; $s | length)) | Roslyn 診斷的建議包含預期內容（例如正確的新名稱） |",
    "| 中文比例 | \(pct($texts | map(select(chinese)) | length; $texts | length)) | 所有 AI 問題與建議中，含有中文的比例（共 \($texts | length) 段） |",
    "",
    "## 規範檢查（Roslyn 確定性檢查）",
    "",
    "| 案例 | 規則 | 結果 |",
    "| --- | --- | --- |",
    ($d | group_by(.id)[] | "| `\(.[0].id)` | `\(.[0].roslynRule)` | \(map(if .roslynHit then "回報" else "沒有回報" end) | group_by(.) | map("\(.[0]) \(length)") | join("、")) |"),
    "",
    "## 規範檢查（需要語意判斷的違規程式碼）",
    "",
    "| 案例 | 檢索 | 結果 | AI 的第一個問題 |",
    "| --- | --- | --- | --- |",
    ($v | group_by(.id)[] | "| `\(.[0].id)`\(if .[0].holdout then "（驗證）" else "" end) | \(map(.retrieval) | group_by(.) | map("\(.[0]) \(length)") | join("、")) | \(map(.result) | group_by(.) | map("\(.[0]) \(length)") | join("、")) | \(.[0].sample | gsub("\\|"; "\\\\|") | gsub("\n"; " ")) |"),
    "",
    "## 規範檢查（乾淨程式碼）",
    "",
    "| 案例 | 結果 | AI 的第一個問題 |",
    "| --- | --- | --- |",
    ($c | group_by(.id)[] | "| `\(.[0].id)`\(if .[0].holdout then "（驗證）" else "" end) | \(map(.result) | group_by(.) | map("\(.[0]) \(length)") | join("、"))\(if any(.[]; .roslyn | length > 0) then "（⚠️ Roslyn 也有回報：\(.[0].roslyn | join(", "))）" else "" end) | \(.[0].sample | gsub("\\|"; "\\\\|") | gsub("\n"; " ")) |"),
    "",
    "## 改善建議",
    "",
    "| 案例 | 結果 | 中文 | 第一次的建議 |",
    "| --- | --- | --- | --- |",
    ($s | group_by(.id)[] | "| `\(.[0].id)` | \(map(.result) | group_by(.) | map("\(.[0]) \(length)") | join("、")) | \(map(.texts[]) | "\(map(select(chinese)) | length)/\(length)") | \(.[0].sample | gsub("\\|"; "\\\\|") | gsub("\n"; " ")) |")
' "$WORK/results.jsonl"
