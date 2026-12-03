#!/usr/bin/env python3
"""從完整評估的結果（evaluate-review.sh 的 RESULTS 檔）產生 AI 建議驗證器的回歸資料。

用法：
  scripts/build-advice-regression.py results-new.jsonl [results-old.jsonl ...] > datasets/review-eval/advice-regression.json

結果檔請由新到舊排列：每個案例的 keep 最多收 --max-keep 筆（預設 5），先收較新的結果。

收錄兩種 AI 問題（Roslyn 確認的診斷不收），並附上當時的程式碼，讓資料不受日後案例修改影響：
  - reject：乾淨案例上的 AI 問題（誤報，且不在案例的 disputed 中）。
  - keep：違規案例上命中預期違規的 AI 問題（行號重疊且提到關鍵字，與 evaluate-review.sh 的「找到」相同）。
同一個案例、同一段程式碼、同樣行號與訊息的問題只收一次。
案例的程式碼後來修改過時（以目前的 datasets/review-eval/cases.json 為準）：
  - 違規案例：舊程式碼仍有同一個違規，命中的問題照樣收為 keep（例如只改了方法名稱）。
  - 乾淨案例：不收。乾淨案例改程式碼通常是因為原本其實有問題（例如 static 計數沒有同步），舊的誤報可能是對的。

驗證器目前還擋不住的誤報，請在產生後改為 "knownFalsePositive"（測試只記錄、不檢查），
修好之後再改回 "reject"。可用 --keep-labels 沿用既有檔案的標記。
"""
import argparse
import json
import sys


def overlaps(f, e):
    return f["startLine"] <= e["endLine"] and f["endLine"] >= e["startLine"]


def mentions(f, words):
    text = (f["message"] + " " + (f.get("suggestion") or "")).lower()
    return any(w.lower() in text for w in words)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("results", nargs="+")
    parser.add_argument("--max-keep", type=int, default=5, help="每個案例最多收幾筆 keep")
    parser.add_argument("--cases", default="datasets/review-eval/cases.json")
    parser.add_argument("--keep-labels", help="既有的 advice-regression.json，沿用其中每筆問題的 expect 標記")
    args = parser.parse_args()

    previous = {}
    if args.keep_labels:
        with open(args.keep_labels, encoding="utf-8") as f:
            for case in json.load(f)["cases"]:
                for item in case["findings"]:
                    previous[(case["id"], "\n".join(case["code"]), item["startLine"], item["endLine"], item["message"])] = item["expect"]

    with open(args.cases, encoding="utf-8") as f:
        current_cases = {c["id"]: c for c in json.load(f)["guidelineCases"]}
    current = {(i, "\n".join(c["code"])) for i, c in current_cases.items()}

    cases = {}
    for path in args.results:
        with open(path, encoding="utf-8") as f:
            for line in f:
                record = json.loads(line)
                if record.get("kind") != "guideline" or not record.get("response"):
                    continue

                case = record["case"]
                expected = case.get("expected")
                disputed = case.get("disputed") or []
                code = case["code"]
                key = (case["id"], "\n".join(code))
                changed = key not in current
                if changed and (expected is None or current_cases.get(case["id"], {}).get("expected") is None):
                    continue
                entry = cases.setdefault(key, {"id": case["id"], "code": code, "findings": {}})

                for finding in record["response"].get("findings", []):
                    if finding.get("source") == "RoslynConfirmed":
                        continue

                    if expected is None:
                        if any(overlaps(finding, d) and mentions(finding, d["keywords"]) for d in disputed):
                            continue
                        expect = "reject"
                    elif overlaps(finding, expected) and mentions(finding, expected["keywords"]):
                        expect = "keep"
                    else:
                        continue

                    item_key = (finding["startLine"], finding["endLine"], finding["message"])
                    expect = previous.get(key + item_key, expect)
                    kept = sum(1 for i in entry["findings"].values() if i["expect"] == "keep")
                    if expect == "keep" and item_key not in entry["findings"] and kept >= args.max_keep:
                        continue
                    entry["findings"].setdefault(item_key, {
                        "startLine": finding["startLine"],
                        "endLine": finding["endLine"],
                        "category": finding.get("category") or "",
                        "message": finding["message"],
                        "suggestion": finding.get("suggestion"),
                        "expect": expect,
                    })

    output = {
        "description": "AI 建議驗證器的回歸資料：過去評估中 AI 實際提出的問題。reject 必須被驗證器捨棄，keep 必須保留，"
                       "knownFalsePositive 是驗證器目前還擋不住的誤報（只記錄）。由 scripts/build-advice-regression.py 產生。",
        "cases": [
            {"id": c["id"], "code": c["code"], "findings": list(c["findings"].values())}
            for c in sorted(cases.values(), key=lambda c: c["id"])
            if c["findings"]
        ],
    }
    json.dump(output, sys.stdout, ensure_ascii=False, indent=2)
    sys.stdout.write("\n")


if __name__ == "__main__":
    main()
