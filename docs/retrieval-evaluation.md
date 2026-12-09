# 知識庫檢索評估

> 評估日期：2026-11-20（2026-11-23 加入第 22 份文件後重新評估，結果相同）｜知識庫：22 份 `dotnet/docs` 文件（commit `8d8e9f14169b`），187 個片段｜Embedding：Ollama `bge-m3`（1024 維）

## 結論

| 檢索模式 | Hit@1 | Hit@5 | MRR@5 | 平均耗時 |
| --- | --- | --- | --- | --- |
| **Vector（預設）** | **92.3%** | **100%** | **0.962** | 17 ms |
| Hybrid（RRF） | 84.6% | 100% | 0.923 | 18 ms |
| Keyword（全文檢索） | 42.3% | 65.4% | 0.538 | 3 ms |

- 計畫書 Phase 3 的驗收目標為 Top-5 命中率 ≥ 80%：**Vector 與 Hybrid 都達到 100%**。
- Vector 的第一名命中率比 Hybrid 高，因此預設使用 Vector；Hybrid 與 Keyword 可用 `mode` 參數指定。
- Keyword 表現差的主因是題目多為中文，而文件是英文：全文檢索只能比對題目中的英文詞，中文的部分完全派不上用場。
- Hybrid 沒有改善的原因：bge-m3 本身就能處理 `CA2007`、`IDE1006`、`dotnet_naming_rule` 這類識別字（另外測試 8 個識別字查詢，Vector 與 Hybrid 的第一名完全相同），而關鍵字結果有時會把只是剛好提到同一個詞的文件往前推（例如「LINQ 查詢的撰寫慣例」被拉到 async 文章中「LINQ 裡的非同步 lambda」那一節）。

## 評估方式

- 題目：[`datasets/retrieval-eval/questions.json`](../datasets/retrieval-eval/questions.json)，共 26 題，涵蓋非同步、Dispose、命名、程式碼樣式與分析器設定；以中文為主，混合識別字與英文。
- 每題列出可接受的文件（`expected`），Top-K 中出現任一份即算命中；同一份文件的多個片段只算一次。
- 指標：Hit@1（第一名就是預期文件）、Hit@5（前五名內有預期文件）、MRR@5（預期文件名次倒數的平均）、平均耗時（API 回應時間，本機）。
- 重現方式：

  ```bash
  scripts/fetch-docs.sh && scripts/import-docs.sh
  scripts/evaluate-retrieval.sh http://localhost:5080 Vector Keyword Hybrid
  ```

- 切塊調整紀錄：PR #15 起，切塊時略過「See also」、「Related links」等只有連結清單的章節（片段從 198 個減為 179 個）。重新評估後 Vector 與 Hybrid 不變。
- 排序修正紀錄（2026-11-23）：全新環境重建驗證時，Keyword 的結果和原本的報告不同。原因是同分的片段以隨機產生的片段 Id 排序，重新匯入後順序就會改變；例如「Do not directly await a Task」的第 5、6 名同分（4.0），預期的 CA2007 片段在原本的資料庫排第 5 名（文件名次 3），在新資料庫排第 6 名，掉出 Top-5。改為同分時依文件與片段順序排序後，兩個環境的結果完全相同；Keyword 的 Hit@5 由 69.2% 更正為 65.4%、MRR@5 由 0.551 更正為 0.538。Vector 與 Hybrid 不受影響。
- 題目調整紀錄：「在 async 方法裡面呼叫同步版本的方法，例如 Thread.Sleep」原本只接受 CA1849，但 CA1849 頁面沒有提到 `Thread.Sleep`，而 `async-scenarios` 的「Yield for tasks in a nonblocking manner」正好說明它的替代方式，因此把 `async-scenarios` 也列為可接受的文件。
- 加入文件紀錄（2026-11-23）：為了 RL1006（私有欄位命名）的官方引用，白名單加入 `identifier-names.md`（C# 識別碼命名規則與慣例）。重新評估時，「private 欄位用底線開頭，例如 _camelCase」的第一名變成這份文件的「Camel case」一節，而這一節正是明文規定私有欄位使用 `_camelCase` 的段落；「PascalCase 和 camelCase 分別用在哪裡？」也排進這份文件的「Pascal case」與「Camel case」兩節。原本的預期文件是在這份文件加入前訂的，因此把 `identifier-names.md` 也列為這兩題可接受的文件（原本的預期文件保留）。調整後三種模式的 Hit@1、Hit@5、MRR@5 與逐題名次都和加入前相同；不調整時 Vector 的 Hit@1 會是 88.5%。

## 限制與後續

- 題目數量少（26 題），而且由開發者撰寫，結果可能偏樂觀；之後可以加入 Phase 4 由 Roslyn 診斷產生的實際查詢。
- 文件只有 22 份，彼此主題差異大。文件增加後（例如加入更多 CA 規則頁），相似頁面變多，識別字比對可能變得重要，屆時應重新評估 Hybrid。
- 沒有調整 RRF 權重，以免針對這 26 題過度擬合。

## 詳細結果

以下為 `scripts/evaluate-retrieval.sh` 的原始輸出。

## 檢索模式：Vector（26 題，Top-5）
| 指標 | 結果 |
| --- | --- |
| Hit@1 | 92.3% |
| Hit@5 | 100% |
| MRR@5 | 0.962 |
| 平均耗時 | 17 ms |

第一名不是預期文件的題目：

| 題目 | 預期文件名次 | 實際第一名 |
| --- | --- | --- |
| 類別名稱應該用名詞還是動詞？ | 2 | `standard/design-guidelines/names-of-type-members.md` |
| PascalCase 和 camelCase 分別用在哪裡？ | 2 | `fundamentals/code-analysis/style-rules/naming-rules.md` |

## 檢索模式：Keyword（26 題，Top-5）
| 指標 | 結果 |
| --- | --- |
| Hit@1 | 42.3% |
| Hit@5 | 65.4% |
| MRR@5 | 0.538 |
| 平均耗時 | 3 ms |

第一名不是預期文件的題目：

| 題目 | 預期文件名次 | 實際第一名 |
| --- | --- | --- |
| Do not directly await a Task | 未進入 Top-5 | `csharp/asynchronous-programming/async-return-types.md` |
| 在 async 方法裡面呼叫同步版本的方法，例如 Thread.Sleep | 2 | `csharp/asynchronous-programming/async-return-types.md` |
| 非同步方法名稱要加 Async 後綴嗎？ | 2 | `csharp/asynchronous-programming/async-return-types.md` |
| 物件超出範圍之前沒有呼叫 Dispose | 2 | `fundamentals/code-analysis/quality-rules/ca1001.md` |
| 類別裡有 IDisposable 的欄位，這個類別也要實作 IDisposable 嗎？ | 未進入 Top-5 | `-` |
| GC.SuppressFinalize 要怎麼正確呼叫？ | 未進入 Top-5 | `-` |
| 介面名稱要加 I 前綴嗎？ | 未進入 Top-5 | `-` |
| 類別名稱應該用名詞還是動詞？ | 未進入 Top-5 | `-` |
| 方法名稱應該使用動詞或動詞片語 | 未進入 Top-5 | `-` |
| 布林屬性應該怎麼命名？ | 未進入 Top-5 | `-` |
| 縮寫字的大小寫規則，例如 IO 和 Html | 未進入 Top-5 | `csharp/asynchronous-programming/async-scenarios.md` |
| 避免使用匈牙利命名法 | 未進入 Top-5 | `-` |
| 如何在 .editorconfig 設定命名規則？ | 2 | `csharp/fundamentals/coding-style/coding-conventions.md` |
| 什麼時候可以使用 var 隱含型別？ | 2 | `fundamentals/code-analysis/style-rules/index.md` |
| LINQ 查詢的撰寫慣例 | 2 | `csharp/asynchronous-programming/async-scenarios.md` |

## 檢索模式：Hybrid（26 題，Top-5）
| 指標 | 結果 |
| --- | --- |
| Hit@1 | 84.6% |
| Hit@5 | 100% |
| MRR@5 | 0.923 |
| 平均耗時 | 18 ms |

第一名不是預期文件的題目：

| 題目 | 預期文件名次 | 實際第一名 |
| --- | --- | --- |
| 在 async 方法裡面呼叫同步版本的方法，例如 Thread.Sleep | 2 | `csharp/asynchronous-programming/async-return-types.md` |
| 類別名稱應該用名詞還是動詞？ | 2 | `standard/design-guidelines/names-of-type-members.md` |
| PascalCase 和 camelCase 分別用在哪裡？ | 2 | `fundamentals/code-analysis/style-rules/naming-rules.md` |
| LINQ 查詢的撰寫慣例 | 2 | `csharp/asynchronous-programming/async-scenarios.md` |
