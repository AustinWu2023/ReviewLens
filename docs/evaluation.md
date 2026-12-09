# 評估與效能

[← 回到 README](../README.md)

所有量測都在 Apple M5 Pro（64 GB）本機進行，評估用的案例都是自行撰寫的合成程式碼。

## 檢索評估

用 26 題（以中文為主，混合識別字）比較三種檢索策略，詳見 [`docs/retrieval-evaluation.md`](retrieval-evaluation.md)：

| 檢索模式 | Hit@1 | Hit@5 | MRR@5 | 平均耗時 |
| --- | --- | --- | --- | --- |
| **Vector（預設）** | **92.3%** | **100%** | **0.962** | 18 ms |
| Hybrid | 84.6% | 100% | 0.923 | 18 ms |
| Keyword | 42.3% | 69.2% | 0.551 | 3 ms |

評估時文件只有 23 份，bge-m3 本身就能處理 `CA2007` 這類識別字，混合檢索沒有帶來改善，因此預設使用 Vector。

檢索指標衡量官方文件是否被找出與排序；Review 指標衡量模型是否依據這些文件指出正確的程式碼問題，兩者不合併計算。本機 LLM judge 的 4.31 / 5.00 只用來比較同一模型下的檢索趨勢，不代表 Review 正確率。

除了文件是否命中，也可以執行獨立的 `ReviewLens.Evaluation` 工具，輸出排序品質指標：`NDCG@K`（相關片段是否排在前面）、`Fidelity@K`（已找回的人工標註相關資料比例）與 `Holes@K`（尚未找回的相關資料數）。工具只呼叫既有的知識庫搜尋 API，不會加入 API 的 production dependency，也不需要 Azure 或 LLM judge：

```bash
dotnet run --project tools/ReviewLens.Evaluation -- \
  --api http://localhost:5080 --mode Vector --top-k 5

# 等同上面的 CLI，適合在比較多個模式時使用
scripts/evaluate-retrieval-ranking.sh http://localhost:5080 Vector 5

# 選用：以本機 Ollama 作為結構化 judge（不影響確定性指標）
JUDGE_URL=http://localhost:11434 JUDGE_MODEL=qwen3.6:35b-a3b \
  scripts/evaluate-retrieval-ranking.sh http://localhost:5080 Vector 5
```

- [`questions.json`](../datasets/retrieval-eval/questions.json) 是查詢；[`qrels.json`](../datasets/retrieval-eval/qrels.json) 是人工相關性標註（`3` 為直接答案、`1` 為補充資料）。尚未標註的題目暫時沿用 `questions.json` 的 `expected` 文件作為相關資料，應逐步補成檔案／章節層級標註。
- 結果預設寫入被 Git 忽略的 `artifacts/evaluation/`；用 `--output <路徑>` 可指定檔案，便於比較不同 embedding、chunking 或檢索模式。
- 設定 `--judge-url` 與 `--judge-model`（或 `JUDGE_URL`／`JUDGE_MODEL`）後，工具會用本機 Ollama 跑 ReviewLens 的結構化 JSON judge。它強制關閉思考模式、上限 120 token，輸出 1～5 分與繁中理由；baseline（`qwen3.6:35b-a3b`、Vector、Top-5）為 **4.31 / 5.00**（26 / 26 題可解析）。
- 本機 judge 用於同一模型下的趨勢比較，不作為 CI 合併門檻。未來使用 GPT-4o 等遠端模型時，另以 `Microsoft.Extensions.AI.Evaluation.Quality` 的 `RetrievalEvaluator` 作為校準路徑，兩者結果不可直接混合。
- 所有評估案例都是自行撰寫的合成程式碼；Holdout 找到率 38.9% 顯示對新案例仍需人工確認，不能把「沒有 finding」解讀成程式碼沒有問題。

## Review 評估

用 [`datasets/review-eval/cases.json`](../datasets/review-eval/cases.json) 衡量 AI 規範檢查（開啟額外問題）的表現，詳見 [`docs/review-evaluation.md`](review-evaluation.md)：

| 指標 | 結果 | 計畫目標 |
| --- | --- | --- |
| 找到率（Recall）：需要語意判斷的違規程式碼 | **79.6%** | ≥ 60% |
| 驗證案例找到率（Holdout Recall）：調整完成後才撰寫的案例 | 38.9% | — |
| 乾淨程式碼誤報率（False Positive Rate） | **7.3%** | ≤ 5% |
| 改善建議正確率（Suggestion Accuracy） | 100% | — |
| 中文比例（Traditional Chinese Output Rate） | 100% | — |
| Roslyn 確定性案例（Deterministic Rule Cases） | 23 / 23 在預期行號回報 | — |

- 2026-12-06，`qwen3.6:35b-a3b`＋獨立規範檢查＋LLM 挑選規範，每個案例 3 次、整輪兩輪；評估集包含 SQL Injection、EF Core N+1、授權、執行緒、快取與 DI 的案例。案例與上一次相同（上一次找到率 77.3%、誤報率 7.7%）。
- #98、#99 為第五批 7 段漏抓的違規案例補上查詢與 `Focus` 說明，兩輪合計由 1/42 次變成 36/42 次；#100 針對的 4 段乾淨案例誤報由 15 次變成 2 次，非驗證的 101 段乾淨案例誤報率由 4.8% 降為 2.8%。
- 驗證案例變差：同樣的 21 段違規案例找到率由 47.6% 降為 38.9%，40 段乾淨驗證案例誤報率由 15.0% 升為 18.3%，主要是少數案例送出的片段改變或模型的變動。
- 多條驗證規則是看過評估的誤報後才加入的，非驗證案例的數字可能偏樂觀；乾淨驗證案例的誤報率比較接近實際使用時的情況。
- 改善建議正確率 100%，兩輪都是 45/45。
- 誤報率超過目標，AI 額外問題維持預設關閉。各次調整的過程與結果見[調整歷程](review-evaluation.md#調整歷程)。
- 完整評估需要本機 Ollama、兩輪約 6～7 小時，不在 CI 執行。CI 改以[驗證器回歸測試](review-evaluation.md#驗證器回歸測試ci)重放過去評估中 AI 實際提出的問題（[`advice-regression.json`](../datasets/review-eval/advice-regression.json)），確認擋誤報的規則沒有被改壞、命中的違規沒有被誤刪，不需要呼叫模型。

## 效能

| 項目 | 平均 | P95 |
| --- | --- | --- |
| 文件匯入（33 份、569 個片段，2026-11-29） | 約 11 秒 | — |
| 檢索 Vector（預設，940 個片段） | 19 ms | 24 ms |
| Code Review（預設設定，Demo 7 個案例） | 0.84 秒 | 1.45 秒 |
| Code Review（開啟額外問題） | 15.2 秒 | 23.7 秒 |

- Review 的耗時大多花在 LLM，Roslyn 分析、Embedding 與資料庫合計約 0.1 秒；改善建議全部由規則產生的檔案不呼叫 LLM（約 50～80 ms）。開啟額外問題時，每次 Review 要多呼叫最多 8 次規範檢查，以及挑選規範的呼叫（平均共約 10.5 次）。
- 模型端一次只處理一個請求，提高 `OLLAMA_NUM_PARALLEL` 沒有明顯幫助（4 時只快 2.5%）。
- 模型閒置 5 分鐘後 Ollama 會卸載模型，之後的第一次 Review 約 5 秒、開啟額外問題約 24 秒（載入模型）。
- 量測方式見 [`docs/performance.md`](performance.md)：

  ```bash
  ROUNDS=5 scripts/measure-performance.sh http://localhost:5080
  ```

## 公開 Demo 範例

[`datasets/review-demo/`](../datasets/review-demo/) 內的程式碼均為本專案自行撰寫的合成範例，預期診斷記錄在 [`expected-results.json`](../datasets/review-demo/expected-results.json)：

```bash
scripts/run-review-demo.sh http://localhost:5080
```

| 範例 | 驗證重點 |
| --- | --- |
| `UserService.cs` | `RL1002`、`RL0001`、`CA2007` 與官方引用 |
| `NamingExamples.cs` | `RL1001`～`RL1004` 命名規範 |
| `EventHandlerExample.cs` | 合法事件處理常式不回報 `RL0001` |
| `CompilerWarningExample.cs` | `CS0168` 沒有對應官方規範時不附引用 |
| `FieldNamingExample.cs` | `RL1005`、`RL1006` 欄位命名；使用 `string?` 不會出現 CS8632 |
| `CodingConventionExample.cs` | `RL2011` 自訂委派、`RL2005` 比較時用 `&`、`RL2008` 迴圈內串接字串、`RL2006` try-finally 只有 Dispose、`CA1031` catch `Exception` |
| `UserService.cs`（只審查第 4～7 行） | 只回報異動行上的 `RL0001`，不回報第 2 行的 `RL1002` |
