# Review 評估

[檢索評估](retrieval-evaluation.md)衡量「找不找得到正確的官方文件」；這份評估衡量 LLM 在 Review 中的表現：能不能依官方文件找出 Roslyn 找不到的問題、會不會誤報、改善建議是否正確，以及是否使用中文。

- [目前結果](#目前結果)
- [評估方式](#評估方式)
- [調整歷程](#調整歷程)
- [語言問題與更正](#語言問題與更正)
- [限制](#限制)
- [附錄：早期模型的原始輸出](#附錄早期模型的原始輸出)

## 目前結果

> 2026-12-06｜`qwen3.6:35b-a3b`（關閉思考模式）＋獨立規範檢查＋LLM 挑選規範｜開啟 AI 額外問題｜每個案例 3 次、整輪重跑兩輪｜develop `dd83cdb`（#98～#100）｜Apple M5 Pro 64 GB

| 指標 | 結果 | 計畫目標 |
| --- | --- | --- |
| 規範檢查：找到率（121 段） | **79.6%**（兩輪 78.5%／80.7%；上一次 77.3%） | ≥ 60% |
| 其中：非驗證的 100 段 | 88.2%（上一次 83.5%） | — |
| 驗證案例找到率（21 段） | 38.9%（33.3%／44.4%；上一次 47.6%） | — |
| 驗證案例：預期條目送給模型的比例 | 57.1% | — |
| 送出預期條目後的找到率 | 88.9%（88.4%／89.4%） | — |
| 預期條目送給模型的比例 | 85.6%（85.4%／85.7%；上一次 79.1%） | — |
| 乾淨程式碼誤報率（141 段） | **7.3%**（6.9%／7.6%；上一次 7.7%） | ≤ 5% |
| 其中：非驗證的 101 段 | 2.8%（上一次 4.8%） | — |
| 其中：乾淨驗證案例誤報率（40 段） | 18.3%（17.5%／19.2%；上一次 15.0%） | — |
| 乾淨程式碼有爭議（不計入誤報） | 1.1%（1.2%／0.9%） | — |
| 改善建議正確率 | 100%（100%／100%） | — |
| 中文比例 | 100% | — |
| Roslyn 確定性案例 | 100%（23 段都在預期行號回報） | — |

上一次為 develop `2f6c227`（#92～#96）的兩輪評估，案例相同。#98、#100 把用於調整的案例改為一般案例，「上一次」的驗證／非驗證數字都以目前的分組重新計算。

判讀：

- **#98、#99 處理的第五批 7 段違規案例大多找到**：兩輪合計由 1/42 次變成 36/42 次，見[補上第五批驗證案例的檢索漏抓](#補上第五批驗證案例的檢索漏抓2026-12-04)。其餘 93 段非驗證違規案例由 500 次變成 493 次，變動 2 次以上的有升有降（`async-lambda-list-foreach` 4 → 0、`dbcontext-parallel-queries` 6 → 3，`class-verb-name` 2 → 6、`cache-stale-after-update` 4 → 6）；其中 `dbcontext-parallel-queries` 是 LLM 挑選的 DbContext 章節不同。
- **#100 針對的誤報大多消失**：用於歸納規則的 4 段乾淨案例由 15 次變成 2 次，非驗證的 101 段乾淨案例由 29 次變成 17 次。
- **驗證案例變差**：違規 21 段由 60 次降為 49 次，主要是 `hybrid-cache-reused-object-modified` 6 → 0（這次送出了預期條目 Reuse objects，取代原本的記憶體快取章節，模型卻判斷沒有違反）與 `ef-save-changes-not-awaited` 6 → 2（LLM 挑選的 DbContext 章節不同）。乾淨 40 段由 36 次增加到 44 次，主要是 `clean-public-product-catalog` 0 → 5（說控制器沒有套用 `[Authorize]`）、`clean-memory-cache-entry-size` 2 → 6（說外部輸入不應當作快取金鑰）、`clean-parallel-outer-loop-only` 1 → 4（說應改用 `ThreadLocal`）；前兩段送給模型的片段與上一次相同，屬於模型的變動。「AI 額外問題」維持預設關閉。

## 評估方式

案例：[`datasets/review-eval/cases.json`](../datasets/review-eval/cases.json)，全部為自行撰寫的合成程式碼。

| 類別 | 數量 | 說明 |
| --- | --- | --- |
| 違規程式碼：Roslyn 確定性檢查（`roslynRule`） | 23 段 | 驗證 Roslyn 在預期行號回報該規則，不計入 LLM 的指標 |
| 違規程式碼：需要語意判斷 | 121 段 | 其中 21 段是驗證案例（`holdout`） |
| 乾淨程式碼 | 141 段 | 其中 38 段是驗證案例，5 段標註了有爭議的範圍（`disputed`） |
| 改善建議（`suggestionCases`） | 15 個 | Roslyn 診斷的建議是否包含預期內容，其中 1 個以只審查異動的方式送出。RL1001～RL1006 的 7 個案例自 2026-12-02 起由規則直接產生新名稱；由 LLM 撰寫的有 RL0001 的 2 個與 CA 規則的 6 個（CA2007、CA1849、CA2000、CA2100、CA1816、CA1031，2026-12-03 加入） |

- **驗證案例**：調整完成、查詢與 Prompt 固定之後才撰寫的案例，另外統計，用來檢查是否只針對調整用的案例最佳化。驗證案例一旦用於調整，就改為一般案例，再撰寫新的一批。
- **有爭議**：程式碼依規範字面可以說是違反，但 .NET 官方 API 或更具體的規範採用同樣的寫法（例如布林屬性 `Expires` 符合 .NET 的 `Cookie.Expires`）。AI 的問題都落在標註範圍內時記為「有爭議」，不計入誤報。

判定方式：

| 指標 | 判定 |
| --- | --- |
| 找到 | AI 問題與預期行號重疊，且問題或建議提到預期的關鍵字（關鍵字刻意選用只有理由正確時才會出現的詞，例如 `StringBuilder`、`&&`、`FormatException`） |
| 只有行號對 | 行號重疊，但沒有提到關鍵字 |
| 誤報 | 乾淨程式碼出現 AI 問題（不含有爭議），或違規程式碼出現與預期行號不重疊的問題 |
| 預期條目送出（Retrieval Recall@K） | 以 `debug=true` 取得送給 LLM 的片段，片段包含案例標註的規範條目原文才算送出；同一條規範也寫在其他文件或章節時，案例以 `guideline.alsoAccepted` 列出，送出其中任一處都算 |
| 送出預期條目後的找到率 | 預期條目已送出時，AI 找到問題的比例，用來區分瓶頸在檢索還是模型 |
| 中文 | 文字含有漢字（`\p{Han}`） |

重現方式：

```bash
Ollama__AllowAdditionalFindings=true dotnet run --project src/ReviewLens.Api --launch-profile http
RUNS=3 scripts/evaluate-review.sh http://localhost:5080
```

`RESULTS=<路徑>` 可保存原始回應；檔案已存在時只重新計分，不呼叫 API。

### 驗證器回歸測試（CI）

完整評估需要本機的 Ollama，兩輪約 6～7 小時，無法在每個 PR 執行。驗證器（`ReviewAdviceValidator`）擋誤報的規則則可以不呼叫模型就確認：
[`datasets/review-eval/advice-regression.json`](../datasets/review-eval/advice-regression.json) 收錄過去完整評估中 AI 實際提出的問題與當時的程式碼，
單元測試 `AdviceRegressionTests` 以 Roslyn 解析宣告後逐筆重放，隨 CI 的單元測試執行（約 4 秒）。

| 標記 | 意義 | 測試 |
| --- | --- | --- |
| `reject` | 乾淨案例上的誤報，驗證器已能捨棄 | 必須捨棄 |
| `keep` | 違規案例上命中預期違規的問題（與「找到」相同判定，每個案例最多 5 筆） | 必須保留 |
| `knownFalsePositive` | 驗證器目前還擋不住的誤報 | 只記錄；修好後改為 `reject` |

只檢查 AI 說法本身：不提供 Roslyn 診斷與文件片段，「與 Roslyn 重複」與引用相關的檢查不在範圍內。案例的程式碼後來修改過時，違規案例的舊程式碼仍有同一個違規，命中的問題照樣收錄；乾淨案例的舊程式碼不收（改程式碼通常是因為原本其實有問題，舊的誤報可能是對的）。完整評估後以新結果更新：

```bash
ls -t <結果檔...> | xargs scripts/build-advice-regression.py --keep-labels datasets/review-eval/advice-regression.json \
  > /tmp/advice-regression.json && mv /tmp/advice-regression.json datasets/review-eval/advice-regression.json
```

新收錄的誤報預設為 `reject`；測試失敗的那幾筆若是驗證器還擋不住的，改為 `knownFalsePositive`。

## 調整歷程

| 日期 | PR | 調整 | 語意案例 | 找到率 | 誤報率 |
| --- | --- | --- | --- | --- | --- |
| 11-23 | — | qwen2.5:3b → qwen3.5:9b | 14 段 | 0% → 14.3% | 20.8% → 12.5% |
| 11-24 | #33 | 改用 qwen3.6:35b-a3b＋獨立規範檢查 | 16 段 | 62.5% | 0% |
| 11-24 | #34 | 擴充驗證案例 | 28 段 | 44%／38.1% | 1.2%／2.4% |
| 11-24 | #35 | 以規範條目切塊、逐條產生查詢 | 38 段 | 61.4%／59.6% | 7%／5.3% |
| 11-26 | #36 | 逐條判定、以 Roslyn 宣告資訊排除誤報 | 48 段 | 81.6% | 6.9% |
| 11-26 | #37 | 以條目計算檢索、補上漏抓的尾碼與列舉查詢 | 57 段 | 89.5% | 4.3% |
| 11-26 | #38 | 先拆字判斷詞性、排除布林屬性與通用縮寫 | 67 段 | 89.8% | 4.9% |
| 11-27 | #39 | 附上宣告清單、新增 RL1007、名稱種類驗證 | 66 段 | 93.4% | 5.6%（重新計分 4.4%） |
| 11-27 | #40 | 新增 RL1008（匈牙利命名） | 61 段 | 93.7%（重新計算） | 不受影響 |
| 11-29 | #41～#45 | 多個 repo 的文件來源、安全規則（完整評估） | 61 段 | 93.7% | 6.2% |
| 11-29 | #46～#50 | 修正誤報，加入 SQL Injection、N+1 與授權案例 | 65 段 | 93.1% | 2.3% |
| 11-30 | #52、#53 | 排除剩下的宣告誤報 | 65 段 | 93.9% | 0.9% |
| 11-30 | #56～#61 | 執行緒與快取、實際專案的誤報修正、長檔案 | 71 段 | 91.3% | 3.85% |
| 12-01 | #62 | 修正乾淨案例的誤報 | 71 段 | 94.2% | 1.1% |

案例數量每次都不同，數字只適合看趨勢。以下依時間順序記錄每次調整的內容與結果。

### 改用 qwen3.5:9b（2026-11-23）

評估集為 14 段違規與 8 段乾淨的程式碼，依據 C# 程式碼慣例、C# 識別碼命名慣例與一般命名慣例。

| 指標 | qwen2.5:3b | **qwen3.5:9b** | 說明 |
| --- | --- | --- | --- |
| 規範檢查：找到率 | 0% | **14.3%** | 9b 找到 `catch (Exception)` 與迴圈內串接字串，其餘 12 項都沒找到 |
| 規範檢查：只有行號對 | 23.8% | 7.1% | 行號正確但理由錯誤 |
| 乾淨程式碼誤報率 | 20.8% | **12.5%** | 9b 把乾淨的 `Range` 指為「min、max 應使用 camelCase」（實際上已經是），並通過了引用檢查 |
| 改善建議正確率 | 81.5% | **100%** | 9b 每次都寫出具體的新名稱，例如 `s_instanceCount`、`_delay` |
| 中文比例 | 49.1% | **100%** | 包含只審查異動的案例（3b 在這種情況常改用英文） |
| Review 平均耗時 | 1.08 秒 | 2.01 秒 | 預設設定（不開啟 AI 額外問題），見[效能量測](performance.md) |

- **qwen2.5:3b 無法擔任「依官方文件找出問題」的角色**：找到率 0%，誤報率約 2 成。
- **引用檢查擋不住誤報**：例如乾淨的 `Greeter` 被指出「類別名稱不應有前置詞」，並引用命名指南；引用和建議講的是同一件事，所以通過了相關性檢查，但問題本身不存在。
- **改善建議大致可用**：替 Roslyn 已確認的診斷寫修正方式，比自己找問題容易得多。
- 改用 qwen3.5:9b 後，改善建議的品質與語言問題都解決了；但找出新問題的能力仍然不足，因此「AI 額外問題」維持預設關閉。

### 模型比較（2026-11-24）

評估集擴充為 28 段違規程式碼（12 段由 Roslyn 規則確定性回報，16 段需要語意判斷，其中 5 段是驗證案例）、16 段乾淨程式碼與 9 個改善建議案例。「單一呼叫」：同一次呼叫寫建議並找問題；「獨立檢查」：`SeparateGuidelineCheck=true`，每個官方片段各問一次。

| 指標 | qwen2.5:3b 單一呼叫 | qwen2.5:3b 獨立檢查 | qwen3.5:9b 單一呼叫 | qwen3.5:9b 獨立檢查 | qwen3.6:35b-a3b 單一呼叫 | **qwen3.6:35b-a3b 獨立檢查** |
| --- | --- | --- | --- | --- | --- | --- |
| 規範檢查：找到率（16 段） | 20.8% | 50% | 33.3% | 54.2% | 77.1% | **62.5%** |
| 驗證案例找到率（5 段） | 20% | 40% | 26.7% | 6.7% | 66.7% | **60%** |
| 送出正確章節後的找到率 | 17.9% | 46.2% | 33.3% | 66.7% | 84.6% | **69.2%** |
| 乾淨程式碼誤報率（16 段） | 87.5% | 87.5% | 20.8% | 33.3% | 81.3% | **0%** |
| 改善建議正確率 | 100% | 92.6% | 100% | 100% | 96.3% | **100%** |
| 中文比例 | 41% | 8.4% | 100% | 100% | 100% | **100%** |
| 整輪評估耗時 | 202 秒 | 483 秒 | 316 秒 | 855 秒 | 486 秒 | **422 秒** |

| Review 平均耗時（Demo 5 個檔案 × 3 次） | qwen3.5:9b | **qwen3.6:35b-a3b** |
| --- | --- | --- |
| 預設設定（不開啟額外問題） | 2.03 秒 | **1.46 秒** |
| 開啟額外問題＋獨立檢查 | 9.63 秒 | **3.20 秒** |

- **預設改用 qwen3.6:35b-a3b，並預設使用獨立檢查**：只有這個組合同時達到計畫的目標（找到率 ≥ 60%、誤報率 ≤ 5%）。它是 MoE 模型（每個 token 只啟用約 3B 參數），所以反而比 9B 快。
- **單一呼叫容易誤報**：35B 在單一呼叫時幾乎對每段乾淨程式碼都提出問題，而且常是「符合規範但仍建議確認」這類自相矛盾的內容；改成一次只問一段規範、並要求附上規範原文後，誤報降為 0%。
- **小模型不適合找問題**：qwen2.5:3b 不論哪種方式，乾淨程式碼都有 87.5% 被指出問題，而且大多改用英文；qwen3.5:9b 的獨立檢查雖然提高找到率，但會把「方法名稱應為動詞」套到 `GetLength`、`Contains` 等已合規的名稱上。
- **檢索與模型無關**：三個模型的正確規範章節送出率都是 81.3%（調整用案例 100%、驗證案例 40%）；12 段交給 Roslyn 的案例都在預期行號回報。
- **每次執行仍有差異**：Temperature 為 0.1，同一設定重跑時數字會變動（例如 qwen3.5:9b 單一呼叫兩次分別為找到率 29.2%／33.3%、誤報率 12.5%／20.8%）。

### 擴充驗證案例（2026-11-24）

再加入 12 段違規與 12 段乾淨的驗證案例（涵蓋屬性與事件命名、`Attribute`／`EventArgs` 尾碼、列舉、縮寫、`Async` 尾碼等），共 28 段語意案例（17 段驗證案例）與 28 段乾淨程式碼，重跑兩輪：

| 指標 | 第一輪 | 第二輪 | 計畫目標 |
| --- | --- | --- | --- |
| 規範檢查：找到率（28 段） | 44% | 38.1% | ≥ 60% |
| 驗證案例找到率（17 段） | 33.3% | 23.5% | — |
| 乾淨程式碼誤報率（28 段） | 1.2% | 2.4% | ≤ 5% |
| 正確章節送給模型的比例（全部／驗證案例） | 75%／58.8% | 75%／58.8% | — |
| 改善建議正確率 | 92.6% | 100% | — |

- **誤報率穩定，找到率沒有達標**：擴充後找到率降到 4 成左右，而且兩輪之間差異很大（例如「方法名稱不是動詞」先前 3 / 3 找到，這兩輪都是 0 / 3）。
- **檢索沒命中**：`Attribute`／`EventArgs`／`Exception` 子類別的尾碼、`async` 方法缺少 `Async` 尾碼、`Ex` 尾碼、`.Result` 封鎖等待，都沒有對應的規範查詢。
- **送出但沒指出**：類別名稱是動詞、列舉值加前置詞、`[Flags]` 列舉用單數、事件名稱是名詞、少見的縮寫；這些規範與其他條目在同一個章節片段中，模型容易漏看。

### 以規範條目切塊並逐條產生查詢（2026-11-24）

知識庫改以規範條目切塊，查詢產生器改為一條查詢對一條規範，並加入基底型別尾碼、`Async` 尾碼、`.Result`／`.Wait()`、`[Flags]` 列舉、列舉值前置詞、`Ex` 尾碼、匈牙利命名法等結構。上述 17 段驗證案例因為參與了這次調整，改為一般案例；調整完成後再撰寫 10 段違規與 10 段乾淨的新驗證案例，共 38 段語意案例與 38 段乾淨程式碼：

| 指標 | 第一輪 | 第二輪 | 計畫目標 |
| --- | --- | --- | --- |
| 規範檢查：找到率（38 段） | 61.4% | 59.6% | ≥ 60% |
| 新驗證案例找到率（10 段） | 50% | 50% | — |
| 送出正確章節後的找到率 | 63.8% | 61.9% | — |
| 乾淨程式碼誤報率（38 段） | 7% | 5.3% | ≤ 5% |
| 正確章節送給模型的比例（全部／新驗證案例） | 92.1%／90% | 92.1%／90% | — |
| 改善建議正確率 | 88.9% | 88.9% | — |

- **檢索已大致解決**：新驗證案例的正確章節有 90% 送給模型（先前只有 58.8%），找到率由約 4 成提升為約 6 成。
- **仍未穩定達標**：誤報幾乎都是同一種錯誤：名稱已經是複數的 `[Flags]` 列舉（`Permissions`、`Options`），模型仍回報「應使用複數名稱」。
- **模型仍會漏看**：送出正確規範後的找到率約 62～64%，例如 `Length()` 方法名稱不是動詞、`NameCollection` 屬性、`Qty` 縮寫都送出了正確條目卻沒有指出。

### 以 Roslyn 宣告資訊排除誤報（2026-11-26）

規範檢查改為對每條送出的條目回傳 `checks[]`（只採用 `violates=true`）；Roslyn 另外提供程式碼中的宣告（名稱、種類、`[Flags]`、參數型別），AI 對名稱的說法若與宣告矛盾就不採用（見 [LLM 改善建議](llm-review.md#額外問題的驗證)）。評估集再加入 10 段違規與 10 段乾淨的新驗證案例，共 48 段語意案例（20 段驗證案例）與 48 段乾淨程式碼：

| 指標 | 第一輪 | 第二輪 | 平均 | 計畫目標 |
| --- | --- | --- | --- | --- |
| 規範檢查：找到率（48 段） | 81.9% | 81.3% | **81.6%** | ≥ 60% |
| 驗證案例找到率（20 段） | 76.7% | 73.3% | **75%** | — |
| 送出正確章節後的找到率 | 84.5% | 83.7% | 84.1% | — |
| 乾淨程式碼誤報率（48 段） | 6.3% | 7.6% | **6.9%** | ≤ 5% |
| 違規程式碼的多餘問題（144 次 Review） | 2 項 | 0 項 | 1 項 | — |
| 正確章節送給模型的比例（全部／驗證案例） | 89.6%／85% | 89.6%／85% | 89.6%／85% | — |
| 改善建議正確率 | 88.9% | 88.9% | 88.9% | — |

- **找到率達標**：兩輪都在 81% 以上；沒參與調整的驗證案例也有 73～77%。
- **誤報率仍略高於目標**：288 次乾淨程式碼 Review 有 20 次誤報，其中 12 次來自 `ParseOrZero`（被說成名詞片語）與布林屬性 `Expires`（被說成動詞）。「依型別命名」是最後加入的排除規則，加入前同一套案例的誤報率為 11.1%。
- **驗證案例對誤報率不完全獨立**：事件時態與「依型別命名」兩條排除規則，是看過部分驗證案例的誤報後才加入的，誤報率可能偏樂觀。`clean-orders` 的方法名稱由 `Total` 改為 `CalculateTotal`，是為了修正它與驗證案例 `method-noun-total` 的標註矛盾。
- **耗時約 8 秒**：開啟額外問題時，Review 平均約 8.3 秒（Demo 7 個案例 × 10 次，P95 約 10.5 秒），目標的 5 秒沒有達到。嘗試過的做法：
  - 規範檢查由 6 條減為 3 條：平均降為 6 秒，但找到率由 85.1% 降為 72.8%，不採用。
  - 把所有條目合併成一次呼叫：平均 8.8 秒、P95 15.5 秒，而且常回傳無效的 JSON，不採用。
  - 調高 `OLLAMA_NUM_PARALLEL`：qwen3.6:35b-a3b 在 Ollama 的 MLX runner 上一次只處理一個請求，沒有效果。

### 提高召回率（2026-11-26）

上一版漏抓的原因，約一半是正確的章節有送出、但章節中預期的那一條規範沒有送出（例如「非 `[Flags]` 列舉用單數」的位置被「列舉值不加前置詞」佔走、繼承 `MemoryStream` 沒有對應到 `Stream` 尾碼、實作 `IEnumerable<T>` 沒有對應到 `Collection` 尾碼）。因此修改：

- 查詢產生器：加入基底型別、集合介面與列舉的查詢（見 [LLM 改善建議](llm-review.md#官方文件片段的找法)）；每個查詢只取第 1 名。
- 驗證層：名稱已經有基底型別（或集合介面）預期的尾碼時，不採用「缺少尾碼」的說法；非 `[Flags]` 列舉被說成「位元欄位應使用複數」時不採用。
- 評估方式：檢索改以「條目」計算；加入「有爭議」標註（`disputed`）。
- 評估集：移除 `swallowed-exception`（規範只說避免攔截一般例外，案例攔截的 `IOException` 已是特定例外，標註有誤）；先前的驗證案例改為一般案例，再撰寫 10 段違規與 10 段乾淨的新驗證案例。共 57 段語意案例與 58 段乾淨程式碼：

| 指標 | 第一輪 | 第二輪 | 平均 | 計畫目標 |
| --- | --- | --- | --- | --- |
| 規範檢查：找到率（57 段） | 87.7% | 91.2% | **89.5%** | ≥ 60% |
| 驗證案例找到率（10 段） | 76.7% | 80% | **78.4%** | — |
| 送出預期條目後的找到率 | 86.5% | 90.4% | 88.5% | — |
| 預期條目送給模型的比例（全部／驗證案例） | 91.2%／90% | 91.2%／90% | 91.2%／90% | — |
| 乾淨程式碼誤報率（58 段） | 4% | 4.6% | **4.3%** | ≤ 5% |
| 其中：乾淨驗證案例誤報率（10 段） | 13.3% | 16.7% | **15%** | — |
| 乾淨程式碼有爭議（不計入誤報） | 3.4% | 4.6% | 4% | — |
| 改善建議正確率 | 88.9% | 88.9% | 88.9% | — |

- **剩下的漏抓是模型判斷錯誤**：條目已送出仍沒指出的，集中在 `ProcessOrders` 類別被說成名詞片語（0 / 6）、陣列屬性的 `Array` 尾碼（0 / 6）、繼承 `Dictionary` 的類別缺少尾碼（1 / 6）。
- **誤報率整體達標，但新案例沒有達標**：調整用的 48 段只有 `ParseOrZero` 6 次誤報；沒參與調整的 10 段新案例有 9 次，來自 `IConverter`、`CanResize` 與參數 `client`。
- **評估的限制**：`clean-profile-client` 的 `Uri uri` 是第一輪評估後才標註為有爭議；「有爭議」的判定依關鍵字比對，標註範圍由開發者決定。

### 先拆字再判斷（2026-11-26）

上一版剩下的漏抓與誤報，多半是模型把名稱的詞性看錯（`ProcessOrders`、`ParseOrZero` 被說成名詞片語，`CanResize` 被說成動詞片語）。因此修改：

- Prompt：規範檢查的每個名稱先填 `words`（拆成單字、標註詞性、說出整個名稱是哪一種片語），判斷依拆字結果；規範允許多種形式時，符合任一種就算符合。範例使用評估集以外的名稱。輸出上限由 1,200 調為 1,400 token。
- 驗證層：以肯定前置詞開頭的布林屬性被說成動詞時不採用；加入廣為接受的縮寫清單（拆字後模型開始把 `Html`、`Sms` 說成縮寫）。
- 評估集：上一版的驗證案例改為一般案例，修改完成後再撰寫 10 段違規與 10 段乾淨的新驗證案例並**凍結**，之後的調整都不使用。共 67 段語意案例與 68 段乾淨程式碼：

| 指標 | 第一輪 | 第二輪 | 平均 | 計畫目標 |
| --- | --- | --- | --- | --- |
| 規範檢查：找到率（67 段） | 88.6% | 91% | **89.8%** | ≥ 60% |
| 驗證案例找到率（10 段） | 80% | 80% | **80%** | — |
| 送出預期條目後的找到率 | 88.3% | 90.6% | 89.5% | — |
| 預期條目送給模型的比例（全部／驗證案例） | 89.6%／80% | 89.6%／80% | 89.6%／80% | — |
| 乾淨程式碼誤報率（68 段） | 3.9% | 5.9% | **4.9%** | ≤ 5% |
| 其中：乾淨驗證案例誤報率（10 段） | 13.3% | 13.3% | **13.3%** | — |
| 乾淨程式碼有爭議（不計入誤報） | 3.9% | 2.9% | 3.4% | — |
| 改善建議正確率 | 88.9% | 88.9% | 88.9% | — |

- **詞性錯誤大多修正**：`ProcessOrders` 類別、陣列屬性的 `Array` 尾碼由 0 / 6 變為 6 / 6，`ParseOrZero` 的誤報消失；`CanResize` 仍有 2 / 6 被說成動詞片語，`IConverter` 有 5 / 6 被說成「介面應使用形容詞」。
- **驗證案例的誤報集中在一個名稱**：`OrderShippedEventArgs` 兩輪都被說成「`Args` 是縮寫」（3 / 3）。`EventArgs` 是 .NET 的標準尾碼，但這批案例已凍結，不針對它調整。
- **仍會漏抓**：`abbreviated-property`、`property-matches-get-method` 與驗證案例 `hungarian-bool-parameter` 兩輪都沒找到。
- **評估的限制**：縮寫清單是看到 `clean-html-encoder` 的誤報後加入的；兩輪的誤報率差 2 個百分點，單輪數字不穩定。

### 附上宣告清單、新增 RL1007（2026-11-27）

上一版還有 `IConverter` 的誤報，以及模型送出正確條目後仍漏看名稱的情況（例如縮寫條目只檢查了類別名稱 `OrderLine`，沒有檢查屬性 `Qty`）。因此修改：

- Prompt：規範檢查附上 Roslyn 解析出的宣告清單，要求逐一判斷每個名稱。
- Roslyn：新增 `RL1007`（屬性 `X` 與方法 `GetX` 同時存在），`property-matches-get-method` 改為 Roslyn 確定性案例，語意案例由 67 段變為 66 段。
- 驗證層：介面名稱被說成「應使用形容詞片語」時不採用；參數 `input` 加入慣用名稱清單；兩輪評估之後再加入「名稱種類講錯」的驗證。

| 指標 | 第一輪 | 第二輪 | 平均 | 上一版平均 | 計畫目標 |
| --- | --- | --- | --- | --- | --- |
| 規範檢查：找到率（66 段） | 93.4% | 93.4% | **93.4%** | 89.8%（67 段） | ≥ 60% |
| 其中：不含驗證案例（56 段） | — | — | **95.8%** | 93.2%¹ | — |
| 驗證案例找到率（10 段） | 80% | 80% | **80%** | 80% | — |
| 送出預期條目後的找到率 | 95.5% | 95.5% | 95.5% | 89.5% | — |
| 預期條目送給模型的比例（全部／驗證案例） | 89.4%／80% | 89.4%／80% | 89.4%／80% | 89.6%／80% | — |
| 乾淨程式碼誤報率（68 段） | 4.4% | 6.9% | **5.6%** | 4.9% | ≤ 5% |
| 其中：乾淨驗證案例誤報率（10 段） | 3.3% | 6.7% | **5%** | 13.3% | — |
| 乾淨程式碼有爭議（不計入誤報） | 2.5% | 0.5% | 1.5% | 3.4% | — |
| 誤報率：加入「名稱種類」驗證後重新計分² | 3.4% | 5.4% | **4.4%** | — | ≤ 5% |
| 改善建議正確率 | 92.6% | 88.9% | 90.7% | 88.9% | — |

¹ 上一版去掉 `property-matches-get-method` 後重新計算，與這次是同一批 56 段案例。
² 以兩輪保存的回應重播，只排除 `clean-text-tools` 的 5 次誤報（方法 `CountWords` 被說成類別名稱），沒有讓違規案例漏抓；還沒有經過完整評估。

- **找到率提高來自模型端**：預期條目送出的比例沒有變，送出後的找到率由 89.5% 提高到 95.5%。`abbreviated-property`（`Qty`）由 0 / 6 變為 6 / 6；匈牙利命名的 3 個案例也明顯增加，這部分沒有另外調整，是宣告清單帶來的效果。
- **誤報的組成改變**：`IConverter`、`clean-file-store`、`clean-mailer`、`clean-limiter` 與驗證案例 `clean-feature-switch` 的誤報消失；新的誤報來自 `clean-text-tools`（已由名稱種類驗證排除）、`clean-download`（類別 `Download` 被說成動詞，5 / 6）與 `clean-coupon`（`ExpiresAt` 被說成動詞加介系詞，使原本有爭議的 `bool Expires` 變成誤報，4 / 6）。後兩者屬於規範的灰色地帶，這次不處理。
- **驗證案例的退步**：`exception-quota-suffix`（5 / 6 → 0 / 6）與 `collection-voucher-suffix`（5 / 6 → 2 / 6）的行號都對，但訊息只說「衍生類別名稱應以基底類別名稱結尾」，沒有指出應加上 `Exception`／`Collection` 尾碼。這批案例已凍結，不針對它們調整。
- **評估的限制**：`input` 是看到 `clean-generic-converter` 的誤報後才加入；`abbreviated-property` 在完整評估中是 6 / 6，但小量重跑時有時只有 0～2 / 6，單一案例的結果仍不穩定。

### 匈牙利命名改由 Roslyn 判斷（2026-11-27）

新增 `RL1008`，前置詞與宣告型別對得上的匈牙利命名改為確定性檢查（見 [Roslyn 規則](rules.md)）。`hungarian-*` 4 段與 `type-in-variable-name`（`string strName`）改為 Roslyn 確定性案例，5 段都在預期行號回報。LLM 語意案例由 66 段變為 61 段，驗證案例由 10 段變為 9 段。沒有重跑評估，以上一輪保存的回應重新計算：

| 指標 | 第一輪 | 第二輪 | 平均 |
| --- | --- | --- | --- |
| 規範檢查：找到率（61 段） | 93.4% | 94% | **93.7%** |
| 驗證案例找到率（9 段） | 77.8% | 77.8% | **77.8%** |

- 驗證案例找到率下降，是因為移出的 `hungarian-bool-parameter` 原本 6 / 6 都找到；剩下的 9 段結果沒有變化。乾淨程式碼沒有 `RL1008` 的診斷，誤報率不受影響。
- 前置詞與型別對不上的匈牙利命名（例如宣告成 `object` 的 `strName`）仍由模型判斷，評估集目前沒有這類案例。

### 多個 repo 的文件來源後的完整評估（2026-11-29）

#41～#45 加入 ASP.NET Core、EF Core 等 repo 的文件來源與安全類 Roslyn 規則，評估案例沒有變（Roslyn 18 段、語意 61 段、乾淨 68 段）。這是 #39、#40 之後的第一次完整評估：

| 指標 | 第一輪 | 第二輪 | 平均 |
| --- | --- | --- | --- |
| 規範檢查：找到率（61 段） | 94.5% | 92.9% | **93.7%** |
| 驗證案例找到率（9 段） | 88.9% | 85.2% | **87%** |
| 送出預期條目後的找到率 | 94.4% | 92.6% | 93.5% |
| 乾淨程式碼誤報率（68 段） | 5.9% | 6.4% | **6.2%** |
| 乾淨程式碼有爭議（不計入誤報） | 4.9% | 5.9% | 5.4% |

- 找到率與先前重新計算的 93.7% 相同；誤報率高於先前重新計分的 4.4%，乾淨驗證案例的誤報率為 11.7%。
- 主要的誤報：參數名稱被說成「太籠統」（`id`、`message`、`path` 等，包含驗證案例 `clean-order-store-async` 的 `id`，6 次中 3 次）、布林屬性 `IsVisible`／`CanResize` 被說成「不是肯定詞組」，以及驗證案例 `clean-order-shipped-event-args` 的 `Args`。

### 修正誤報並加入安全與 N+1 案例（2026-11-29）

依上一次評估的誤報與漏抓修改：

- 驗證層：參數慣用名稱清單加入 `id`、`message`、`innerException`、`buffer`、`path`、`from`、`to`、`text`；布林屬性只要已是 `Is`／`Can`／`Has` 等肯定詞組，說它「詞性不對」或「不是肯定詞組」都不採用；Controller action 被說成「應使用動詞」時不採用；縮寫清單加入 `Db`。
- 驗證層：AI 問題與 Roslyn 診斷在同一行時原本一律視為重複；改為 Roslyn 診斷是 Info、且兩者引用不同文件時保留 AI 問題（例如 Dapper 的 SQL 字串串接與同一行的 Info 樣式診斷）。
- 規範檢查：EF Core 載入規範附上 Roslyn 找到的「迴圈內逐筆載入」行號。
- Roslyn：新增 `RL3001`～`RL3005`（DbContext 生命週期）與 `RL4001`（`[AllowAnonymous]` 讓 `[Authorize]` 失效）。
- 案例：語意案例加入 SQL Injection（`FromSqlRaw`、Dapper）與 N+1（迴圈內查詢、存取導覽屬性）4 段；Roslyn 案例加入 `CA2100` 與 `RL4001` 2 段；乾淨案例加入參數化命令、`FromSql`、`Include`、授權 Controller、`Login` 加 `[AllowAnonymous]` 與 Controller action 的 `id` 6 段。

| 指標 | 第一輪 | 第二輪 | 平均 | 上一次平均 | 計畫目標 |
| --- | --- | --- | --- | --- | --- |
| 規範檢查：找到率（65 段） | 92.8% | 93.3% | **93.1%** | 93.7%（61 段） | ≥ 60% |
| 驗證案例找到率（9 段） | 77.8% | 88.9% | **83.3%** | 87% | — |
| 送出預期條目後的找到率 | 93.7% | 94.3% | 94% | 93.5% | — |
| 預期條目送給模型的比例 | 89.2% | 89.2% | 89.2% | 88.5% | — |
| 乾淨程式碼誤報率（74 段） | 1.4% | 3.2% | **2.3%** | 6.2%（68 段） | ≤ 5% |
| 其中：乾淨驗證案例誤報率（10 段） | 3.3% | 10% | **6.7%** | 11.7% | — |
| 乾淨程式碼有爭議（不計入誤報） | 3.6% | 4.1% | 3.9% | 5.4% | — |
| 改善建議正確率 | 88.9% | 88.9% | 88.9% | 88.9% | — |

- **新案例**：`FromSqlRaw`、Dapper、迴圈內查詢與存取導覽屬性兩輪都 6 / 6 找到（Dapper 在修改同一行重複判斷前是 0 / 3，迴圈內查詢在附上行號前是 0 / 5）；`CA2100` 與 `RL4001` 都在預期行號回報。6 段新的乾淨案例 36 次中誤報 1 次（`Login` 加 `[AllowAnonymous]` 時，模型說 `Logout` 應加 `[Authorize]`，但 Controller 已經加了）。
- **剩下的誤報**（兩輪共 10 次）：驗證案例 `EventArgs` 的 `Args`（4 次）、列舉 `ShipmentStatus` 被說成「語序不好」（2 次）、`IConverter` 被說成應使用形容詞片語（2 次）、`DateTime? ExpiresAt` 被說成「布林屬性」（1 次），以及上述的 `Logout`。
- **驗證案例**：找到率下降主要來自 `exception-quota-suffix`（2 / 6 → 0 / 6，行號都對，但沒有說出應加上 `Exception` 尾碼），以及第一輪 `collection-voucher-suffix` 有 1 次只有行號對；`enum-plural-delivery-speeds` 兩次評估都不穩定（3 / 6 → 4 / 6）。
- **評估的限制**：參數慣用名稱與布林屬性的規則是看過上一次評估的誤報後才加入的，驗證案例 `clean-order-store-async` 的 `id` 誤報因此消失，這個案例已不再獨立；授權案例改為 `RL4001` 確定性檢查，不計入 LLM 指標。

### 排除剩下的宣告誤報（2026-11-30）

針對上一次評估剩下的誤報，在驗證層加入四條規則（#52、#53），評估案例沒有變：

- 把非布林的屬性說成「布林屬性」（`DateTime? ExpiresAt`）時不採用；名稱像布林的（`string IsActive`）仍採用。
- 說應加上 `[Authorize]`，但 Controller 或 action 已經要求授權（有 `[Authorize]`、且沒有 `[AllowAnonymous]`）時不採用；提到 `Roles`、`Policy` 的說法仍採用。Roslyn 宣告資訊因此新增 `RequiresAuthorization`。
- 說介面名稱應使用形容詞片語時，原本提到「動詞」就保留；模型寫「`IConverter` 是名詞（動詞轉名詞）」也被保留。現在「動詞轉名詞」「動名詞」等說法視為在說名詞。
- 說名稱語序不好讀，建議的名稱只是把單字換順序，而原本名稱不是以形容詞結尾時不採用（`ShipmentStatus` → `StatusShipment`）；`AlignmentHorizontal` → `HorizontalAlignment` 仍採用。

| 指標 | 第一輪 | 第二輪 | 平均 | 上一次平均 | 計畫目標 |
| --- | --- | --- | --- | --- | --- |
| 規範檢查：找到率（65 段） | 93.3% | 94.4% | **93.9%** | 93.1% | ≥ 60% |
| 驗證案例找到率（9 段） | 81.5% | 85.2% | **83.3%** | 83.3% | — |
| 送出預期條目後的找到率 | 94.3% | 94.8% | 94.6% | 94% | — |
| 預期條目送給模型的比例 | 89.2% | 89.2% | 89.2% | 89.2% | — |
| 乾淨程式碼誤報率（74 段） | 0.9% | 0.9% | **0.9%** | 2.3% | ≤ 5% |
| 其中：乾淨驗證案例誤報率（10 段） | 3.3% | 6.7% | **5%** | 6.7% | — |
| 乾淨程式碼有爭議（不計入誤報） | 3.6% | 3.6% | 3.6% | 3.9% | — |
| 改善建議正確率 | 88.9% | 88.9% | 88.9% | 88.9% | — |

- **目標的誤報都消失了**：`ShipmentStatus`、`IConverter`、`ExpiresAt`、`Logout` 兩輪都沒有再出現；找到率沒有下降，新規則沒有排除真正的問題。
- **剩下的誤報**（兩輪共 4 次）：驗證案例 `EventArgs` 的 `Args`（3 次），以及 `clean-coupon` 的 `Expires` 被說成動詞（1 次，另外 5 次落在標註的有爭議範圍）。`Args` 是驗證案例，不針對它調整。
- **驗證案例**：`exception-quota-suffix` 仍是 0 / 6（行號對 3 次，但沒有說出應加上 `Exception` 尾碼），`enum-plural-delivery-speeds` 4 / 6、`collection-voucher-suffix` 5 / 6，與上一次相近。
- **評估的限制**：這四條規則都是看過上一次評估的誤報後才加入的，誤報率的下降有一部分是針對評估集修正的結果。

### 加入執行緒與快取並修正乾淨案例的誤報（2026-12-01）

上一次評估之後合併了幾個影響 AI 規範檢查的 PR：

- #56、#57：執行緒與快取的官方文件、規範查詢與評估案例（違規 6 段、乾淨 8 段）。
- #58～#60：以實際專案與開源專案測試時發現的誤報，在驗證層排除（測試方法、lambda 與 override 的參數、Roslyn 已負責的慣例等），另外加入 9 段乾淨案例。
- #61：程式碼長度上限 8,000 → 24,000 字元，模型的 context 8,192 → 16,384 token。

第一次完整評估（#56～#61）的誤報率升到 3.85%，來自固定幾段案例，在 #62 修正後重新評估：

- `clean-limiter`（6 / 6）：建構子中的 `s_created++` 被指出有競爭條件。加入執行緒規範後這個說法是對的，且與違規案例 `static-counter-increment` 的寫法相同，是案例本身的標註錯誤；案例改用 `Interlocked.Increment`（這段案例要測的是 `s_` 欄位命名）。
- `options`（6 / 6）、`min`／`max`（2 / 6）被說成太通用：補進 .NET 慣用參數名稱（`DbContext(DbContextOptions options)`、`JsonSerializer.Serialize(value, options)`、`Math.Clamp(value, min, max)`）。
- `number`（3 / 6）被說成太通用：建構子參數與檔案中的屬性同名（`Number = number`）時不採用這個說法，依據設計指南 Constructor Design「參數只用來設定屬性時，使用與屬性相同的名稱」。

| 指標 | 第一輪 | 第二輪 | 平均 | #56～#61 平均 | 上一次平均 | 計畫目標 |
| --- | --- | --- | --- | --- | --- | --- |
| 規範檢查：找到率 | 94.4% | 93.9% | **94.2%** | 91.3% | 93.9%（65 段） | ≥ 60% |
| 驗證案例找到率（9 段） | 88.9% | 88.9% | **88.9%** | 81.5% | 83.3% | — |
| 送出預期條目後的找到率 | 94.3% | 93.8% | 94.1% | 91.2% | 94.6% | — |
| 預期條目送給模型的比例 | 90.1% | 90.1% | 90.1% | 90.1% | 89.2% | — |
| 乾淨程式碼誤報率 | 1.5% | 0.7% | **1.1%** | 3.85% | 0.9%（74 段） | ≤ 5% |
| 其中：乾淨驗證案例誤報率（10 段） | 10% | 6.7% | **8.3%** | 6.7% | 5% | — |
| 乾淨程式碼有爭議（不計入誤報） | 3.3% | 3.3% | 3.3% | 3.5% | 3.6% | — |
| 改善建議正確率 | 92.6% | 88.9% | 90.8% | 90.8% | 88.9% | — |

- **目標的誤報都消失了**：`clean-limiter`、`clean-dbcontext-model-creating`、`clean-static-counter-interlocked` 兩輪都沒有再出現，`clean-range` 只剩標註的有爭議範圍；違規案例 `parameter-named-by-type`、`static-counter-increment` 仍 6 / 6 找到。
- **剩下的誤報**（兩輪共 6 次）：驗證案例 `EventArgs` 的 `Args`（5 次，不針對它調整），以及 `clean-download` 的類別名稱 `Download` 被說成動詞（1 次）。
- **找到率**：#62 只改了驗證層排除「名稱太通用」的條件與一段乾淨案例，找到率由 91.3% 回到 94.2%，主要是模型本身的變動（兩次評估的程式除此之外相同），不是修正的效果。仍不穩定的是 `abbreviated-property`（1 / 6）、`dictionary-base-suffix`（3 / 6）、`language-specific-method-name`（0 / 6，行號都對，但沒有說出應使用語意名稱）。
- **評估的限制**：`options`、`min`／`max` 與建構子參數的規則是看過評估的誤報後才加入的；`clean-limiter` 的修改是更正案例，不是調整模型。

### 修正驗證案例的檢索漏抓（2026-12-02）

驗證案例的 Retrieval Recall 為 77.8%（9 段中 2 段沒有送出預期條目）。逐一重現後，兩段的原因都不是切塊或向量：

- `event-args-shipped-info`：送出的是 Names of Type Members › Names of Events 的「DO name event argument classes with the "EventArgs" suffix」，與預期的 Names of Common Types 表格列是同一條規範、寫在兩份文件。模型 6 / 6 找到問題，是案例只接受一個出處。案例加入 `alsoAccepted`，計分改為送出任一處都算。
- `collection-voucher-suffix`（`Vouchers : Collection<string>`）：查詢產生器只看語法，只在直接寫出 `IEnumerable`／`ICollection`／`IList` 時才查詢 `Collection` 尾碼，繼承 `Collection<T>` 沒有查詢。手動送出這個查詢時，第一名就是預期條目。修正：常見的 BCL 集合基底類別也對應到尾碼查詢——`Collection`、`ReadOnlyCollection`、`ObservableCollection`、`KeyedCollection`、`List`、`CollectionBase` 等對應 `Collection`，`Dictionary`、`SortedDictionary`、`ConcurrentDictionary`、`DictionaryBase` 等對應 `Dictionary`。`Queue`、`Stack`、`HashSet` 不列入（以它們為基底時，名稱以 Queue、Stack、Set 結尾也是慣用寫法）。

依驗證案例的規則，參與這次調整的 `event-args-shipped-info`、`collection-voucher-suffix` 與成對的乾淨案例 `clean-voucher-collection` 改為一般案例，驗證案例剩下違規 7 段、乾淨 9 段。

這次沒有執行完整評估。以 pr65 兩輪的原始回應依新標註重新計分：預期條目送出比例 90.1% → 91.5%，剩下 7 段驗證案例的條目都有送出（100%）；這個數字不能當作未看過資料的結果。受查詢產生器影響的 4 段案例各跑 3 次：

| 案例 | 修正前（pr65 兩輪） | 修正後 |
| --- | --- | --- |
| `collection-voucher-suffix` | 條目沒有送出 | 條目送出 3 / 3、找到 3 / 3 |
| `dictionary-base-suffix`（`PriceTable : Dictionary<string, decimal>`） | 3 / 6 | 條目送出 3 / 3、找到 3 / 3 |
| `clean-voucher-collection`、`clean-price-dictionary` | 通過 | 通過 3 / 3 |

`dictionary-base-suffix` 原本只直接寫出 `IDictionary` 時才查詢 `Dictionary` 尾碼，繼承 `Dictionary<TKey, TValue>` 同樣沒有查詢，是同一個問題。

### 新一批驗證案例（2026-12-02）

原有的驗證案例全部是命名規範，且經過 #74 後只剩違規 7 段、乾淨 9 段。在查詢產生器、驗證規則與 Prompt 都固定之後（develop `6e92178`），新增違規 10 段、乾淨 10 段。每段違規案例都搭配一段寫法相近但正確的乾淨案例，同時檢查找到率與誤報率：

| 主題 | 違規案例 | 乾淨案例 |
| --- | --- | --- |
| 平行迴圈 | `parallel-dictionary-word-count`：`Parallel.ForEach` 寫入 `Dictionary` | `clean-concurrent-word-count`：`ConcurrentDictionary.AddOrUpdate` |
| 共用的 static 狀態 | `static-list-unsynchronized`：實例方法修改 static `List` | `clean-static-queue-locked`：以專用的 `Lock` 保護 |
| 快取 | `memory-cache-stale-after-delete`：刪除資料後沒有移除 `IMemoryCache` | `clean-memory-cache-removed-after-delete` |
| EF Core | `lazy-loading-customer-in-loop`：迴圈中存取 `invoice.Customer` | `clean-include-customer`：`Include` |
| SQL Injection | `sql-injection-execute-sql-raw`：`ExecuteSqlRaw` 串接輸入 | `clean-execute-sql-interpolated`：`ExecuteSql` 內插字串（自動參數化） |
| 非同步 | `blocking-wait-all`：`Task.WaitAll` | `clean-when-all`：`await Task.WhenAll` |
| 授權 | `admin-controller-without-authorize`：刪除使用者的管理 API 沒有 `[Authorize]` | `clean-public-product-catalog`：公開的商品清單 |
| 列舉 | `enum-value-prefix-payment`：`PmCash`、`PmCard` | `clean-payment-method` |
| 方法名稱 | `method-noun-description`：`Description(int code)` | `clean-error-catalog`：`GetDescription` |
| 縮寫 | `abbreviated-mailer`：`SendMsg(recip, subj, …)` | `clean-mailer-full-words` |

- 撰寫時只查了知識庫的章節與條目原文作為標註，沒有對照查詢產生器的觸發條件，也沒有先跑過這些案例；評估之後不針對它們調整，用於調整的案例改為一般案例。
- 同一條規範寫在兩個章節的，以 `alsoAccepted` 列出（平行迴圈的 Non-Thread-Safe／Shared Memory、static 狀態的 class library 建議／Race conditions、EF Core 的 lazy／eager loading）。
- 乾淨案例都通過「沒有任何 Roslyn 診斷」的單元測試，違規案例只由 AI 判斷。

### 新一批驗證案例的完整評估（2026-12-02）

develop `c75d8ad`（#72～#75：驗證層修正、知識庫 metadata、集合基底類別的查詢、新一批驗證案例）的兩輪完整評估。和上一次完整評估（#65）比較：

| 指標 | 第一輪 | 第二輪 | 平均 | 上一次平均 |
| --- | --- | --- | --- | --- |
| 規範檢查：找到率 | 88.5% | 89.3% | **88.9%**（81 段） | 93.0%（71 段） |
| 其中：與上一次共同的 71 段 | — | — | **94.4%** | 93.0% |
| 驗證案例找到率 | 64.7% | 64.7% | **64.7%**（17 段） | 79.7%（9 段） |
| 送出預期條目後的找到率 | 91.8% | 93.2% | 92.5% | — |
| 預期條目送給模型的比例 | 90.1% | 90.1% | 90.1% | 90.1% |
| 乾淨程式碼誤報率 | 2.3% | 1.7% | **2.0%**（101 段） | 1.1%（91 段） |
| 其中：乾淨驗證案例誤報率 | 8.8% | 7.0% | 7.9%（19 段） | 5.0% |
| 乾淨程式碼有爭議（不計入誤報） | 1.3% | 1.7% | 1.5% | — |
| 改善建議正確率 | 88.9% | 88.9% | 88.9% | 90.8% |

- **原有案例沒有退步**：共同的 71 段兩輪 426 次中找到 402 次（上一次 396 次）。`dictionary-base-suffix` 3 / 6 → 6 / 6（#74 的集合基底類別查詢），`enum-plural-delivery-speeds` 4 / 6 → 6 / 6（#72 修正「單數」說法被誤判）；其餘差異在 ±2 次以內，屬於模型本身的變動。
- **新驗證案例**：違規 10 段中 5 段 6 / 6 找到（平行迴圈寫入 `Dictionary`、`ExecuteSqlRaw` 串接、列舉值前綴、名詞方法名稱、縮寫）。沒找到的 5 段：

| 案例 | 預期條目送出 | 找到 | 瓶頸 |
| --- | --- | --- | --- |
| `lazy-loading-customer-in-loop` | 0 / 6 | 0 / 6 | 檢索：沒有對應「迴圈中存取導覽屬性」的查詢 |
| `static-list-unsynchronized` | 0 / 6 | 0 / 6 | 檢索：沒有對應「實例方法修改 static 集合」的查詢 |
| `blocking-wait-all` | 0 / 6（只送到同一份文件） | 0 / 6 | 檢索：`Task.WaitAll` 沒有送到同步等待的條目 |
| `admin-controller-without-authorize` | 6 / 6 | 0 / 6 | 模型：規範已送出，沒有指出 |
| `memory-cache-stale-after-delete` | 6 / 6 | 0 / 6 | 模型：規範已送出，沒有指出 |

- **誤報**（兩輪共 12 次）：驗證案例 9 次——`clean-order-shipped-event-args` 的 `Args` 被說成縮寫（5 次）、`clean-public-product-catalog` 被要求加上 `[Authorize]`（2 次）、`clean-error-catalog`（2 次），不針對它們調整。一般案例 3 次與上一次相同：`clean-download` 的類別名稱 `Download` 被說成動詞（2 次）、`clean-coupon` 的 `Expires` 超出標註的有爭議範圍（1 次）。
- 這次評估的檢索使用 #73 的知識庫 metadata（以資料庫的 `ruleId`、文件類型篩選）；規範強度（DO／DO NOT 等）目前只用於搜尋 API 的篩選，還沒有影響 Review。
- 依驗證案例的規則，之後若針對上表的檢索或模型問題調整，參與調整的案例改為一般案例，再撰寫新的一批。

### 補上非命名問題的查詢（2026-12-02）

上一次完整評估中，新驗證案例有 3 段的預期條目從未送給模型。原因都是查詢產生器沒有對應的觸發條件，不是切塊或向量：

| 案例 | 原本的觸發條件 | 修正 |
| --- | --- | --- |
| `blocking-wait-all` | 只比對 `.Result`、`.Wait()`、`.GetResult()` | 加入 `Task.WaitAll`／`WaitAny` |
| `lazy-loading-customer-in-loop` | 迴圈內再走訪導覽集合，或在迴圈內執行查詢 | 讀取迴圈變數的參考導覽屬性（`invoice.Customer.Name`）也算；已用 `Include` 載入的屬性、方法呼叫與 `Length`／`Value` 等值的成員不算 |
| `static-list-unsynchronized` | 在 `lock` 外修改 static 欄位，且是 `++` 或在 static 方法中 | 實例方法修改 static 欄位（例如對 static `List` 呼叫 `Add`）時，查詢「Make static data thread safe by default」 |

- 以 Roslyn 對全部 205 段案例產生查詢並比較，只有這 3 段的查詢改變，其他案例（包括乾淨案例 `clean-include-customer`）不受影響。
- 6 段案例各跑 3 次：3 段違規案例的預期條目都送出、找到 3 / 3；成對的乾淨案例 `clean-when-all`、`clean-include-customer`、`clean-static-queue-locked` 通過 3 / 3。
- 依驗證案例的規則，這 6 段改為一般案例，驗證案例剩下違規 14 段、乾淨 16 段。沒有執行完整評估。

### 再一批驗證案例（2026-12-02）

#77 補上查詢後，驗證案例剩下違規 14 段、乾淨 16 段，非命名的只有授權、快取、平行迴圈與 SQL 幾段。在查詢產生器、驗證規則與 Prompt 都固定之後（develop `2bdceed`），再新增違規 10 段、乾淨 10 段，全部是非命名問題，並涵蓋之前沒有案例的 DI 與鎖定範圍：

| 主題 | 違規案例 | 乾淨案例 |
| --- | --- | --- |
| 非同步 | `async-lambda-list-foreach`：`List<T>.ForEach` 傳入 async lambda（變成 `async void`） | `clean-await-each-notification`：`foreach` 逐一 `await` |
| EF Core 執行緒 | `dbcontext-parallel-queries`：同一個 `DbContext` 以 `Task.WhenAll` 同時查詢 | `clean-dbcontext-sequential-queries`：依序 `await` |
| EF Core 投影 | `ef-load-entities-for-one-column`：取回整個 `Customer` 只用 `Email` | `clean-project-recipient-emails`：查詢中 `Select` |
| EF Core 筆數 | `ef-search-without-limit`：搜尋沒有限制筆數 | `clean-search-with-limit`：`Take(50)` |
| DI 生命週期 | `singleton-captures-scoped-repository`：singleton 持有 scoped 的 repository | `clean-scoped-shipment-tracker`：兩者都是 scoped |
| DI 用法 | `service-locator-email-sender`：從 `IServiceProvider` 取得服務 | `clean-injected-email-sender`：建構子注入 |
| DI factory | `async-di-factory-result`：factory 以 `.Result` 等待非同步方法 | `clean-rates-loaded-by-hosted-service`：同步註冊，由 hosted service 載入 |
| 記憶體快取 | `memory-cache-user-input-key`：以使用者輸入作為快取 key | `clean-memory-cache-fixed-key`：固定的 key |
| 鎖定範圍 | `lock-held-during-remote-call`：持有 `lock` 時呼叫外部服務 | `clean-lock-only-dictionary-update`：只在更新字典時鎖定 |
| 例外資訊 | `sql-exception-message-to-client`：把 `SqlException` 的訊息回傳給客戶端 | `clean-sql-exception-logged`：記錄例外，回傳一般訊息 |

- 撰寫時只查了知識庫的章節與條目原文作為標註，沒有對照查詢產生器的觸發條件，也沒有先跑過這些案例；評估之後不針對它們調整，用於調整的案例改為一般案例。
- 同一條規範寫在兩處的，以 `alsoAccepted` 列出（captive dependency 與 Recommendations 的 scope validation、async DI factory 與「Keep DI factories fast and synchronous」、結果筆數與 Efficient pagination）。
- 乾淨案例都通過「沒有任何 Roslyn 診斷」的單元測試，違規案例只由 AI 判斷。

### 命名診斷的新名稱改由規則產生（2026-12-02）

改善建議正確率 88.9% 來自 9 個案例中固定 1 個錯誤：`private-static-field` 兩輪 6 次都把 static 欄位 `instanceCount` 建議為 `_instanceCount`，正確是 `s_instanceCount`（C# 識別碼命名慣例）。

RL1001～RL1006 的新名稱是機械式轉換（大小寫、底線、前置詞），改由規則直接產生 `suggestion`，與 RL1007、RL2001 等規則相同，不交給模型：

- 以 Roslyn 對 9 個建議案例重新分析：7 個命名案例的規則建議都包含預期名稱（包括 `s_instanceCount`），RL0001 的 2 個案例仍由 LLM 撰寫。
- 轉換後不是合法識別碼或變成關鍵字時（例如參數 `Class` → `class`），不提供規則建議，改由 LLM 撰寫。
- 這個指標之後主要反映規則的正確性；要衡量 LLM 撰寫建議的能力，需要另外加入 CA 規則、`async void` 等由 LLM 撰寫的建議案例。

### 由 LLM 挑選規範（2026-12-02）

新一批驗證案例（#78）的檢索結果：以聊天模型不存在的 API 只取送出的片段（證據在呼叫 LLM 前記錄），驗證案例的預期條目送出比例只有 58.3%，新的 10 段全部沒有送出。查詢產生器只涵蓋寫好的寫法，因此試了幾種不需要逐一加規則的做法。以下為原型實驗（Python 腳本，未修改程式），以 91 段違規案例比對送出的片段：

| 做法 | 全部（91 段） | 驗證案例（24 段） |
| --- | --- | --- |
| 目前的檢索（基準） | 76.9% | 54.2% |
| Doc2Query：每個片段由 LLM 產生 2 段違規程式碼，以程式碼比對（單獨、前 3 名） | 38.5% | 25.0% |
| 基準＋Doc2Query 1 個名額 | 79.1% | 58.3% |
| 基準＋LLM 描述問題後直接檢索 1 個名額 | 78.0% | 54.2% |
| 基準＋**重新排序**（LLM 描述問題、各檢索 10 個候選，再由 LLM 挑一段）1 個名額 | 80.2% | 66.7% |
| 基準＋**章節目錄**（LLM 從章節目錄挑章節，再在章節內檢索）1 個名額 | 79.1% | 62.5% |
| 基準＋重新排序＋章節目錄，**加在後面**（最多 8 個片段） | **82.4%** | **75.0%** |

- 比對方式比評估腳本嚴格（item 必須在同一章節的片段內），基準因此是 76.9%，而不是評估腳本的 83.5%；各做法使用同一套比對。
- Doc2Query 與直接檢索效果有限：LLM 常正確描述問題，但向量檢索找不到對應的條目（例如「Prefer Select projection…」的前 3 名是字串常值、less-stateful code 與 HybridCache）。Doc2Query 前幾名也常被「什麼程式都像」的片段佔據（介紹、Reuse objects、Singleton），排除介紹段落與 hubness 修正都沒有改善。
- 給 2 個以上名額並**取代**原本的片段時，會擠掉原本命中的縮寫類規範；**加在後面**則沒有任何原本命中的條目被擠掉。
- 兩種挑選方式補到的寫法不重疊（見 [LLM 挑選的規範](llm-review.md#llm-挑選的規範)），因此兩者各取第一名一起使用。

正式實作（`Ollama:SelectGuidelines`，預設開啟）只在開啟 AI 額外問題時執行。以 API 實際執行 6 段案例：5 段原本沒有送出的違規案例都送出預期條目並找到問題；乾淨案例 `clean-dbcontext-sequential-queries` 收到「The DbContext lifetime」後被說成沒有處置 DbContext（誤報）。LLM 一定會挑出片段，乾淨程式碼也會多 2 段規範，需以完整評估確認誤報率。每次 Review 約 13～16 秒（原本約 11 秒）。

依驗證案例的規則，參與判斷的 24 段違規驗證案例改為一般案例；乾淨驗證案例沒有參與，維持驗證案例。之後要再撰寫新的一批違規驗證案例。

### 第三批驗證案例（2026-12-02）

#80 之後沒有違規驗證案例（原有的 24 段已用於判斷「由 LLM 挑選規範」）。在查詢產生器、LLM 挑選規範、驗證規則與 Prompt 都固定之後（develop `06263b2`），新增違規 10 段、乾淨 10 段，涵蓋之前沒有案例的規範：

| 主題 | 違規案例 | 乾淨案例 |
| --- | --- | --- |
| EF Core 載入 | `ef-include-two-collections`：一次 `Include` 兩個集合（cartesian explosion） | `clean-include-two-collections-split`：`AsSplitQuery` |
| EF Core 追蹤 | `ef-read-only-report-tracking`：唯讀報表載入追蹤的實體再加總 | `clean-sales-report-sum-in-database`：在資料庫 `SumAsync` |
| EF Core 緩衝 | `ef-export-buffers-all-rows`：匯出前把全部資料載入記憶體 | `clean-export-streams-rows`：`AsAsyncEnumerable` |
| DI 設計 | `di-new-mailer-in-service`：服務內直接 `new` 相依的類別 | `clean-injected-mailer` |
| DI 用法 | `static-service-provider`：以 static 屬性保存 `IServiceProvider` | `clean-audit-trail-injected-clock` |
| 鎖定 | `monitor-enter-without-finally`：`Monitor.Enter` 與 `Exit` 之間可能擲回例外 | `clean-wallet-lock-statement`：`lock` |
| 記憶體快取 | `memory-cache-size-limit-without-entry-size`：設定 `SizeLimit` 但項目沒有指定大小 | `clean-memory-cache-entry-size`：`SetSize(1)` |
| 參數命名 | `operator-parameters-numbered`：運算子參數 `m1`、`m2` | `clean-operator-left-right` |
| 事件命名 | `event-noun-payment`：事件名稱是名詞 `Payment` | `clean-event-payment-received` |
| 資料存取安全 | `connection-string-hardcoded-password`：連線字串寫死 `sa` 帳號密碼 | `clean-connection-string-from-configuration` |

- 撰寫時只查了知識庫的章節與條目原文作為標註，沒有對照查詢產生器與 LLM 挑選的結果，也沒有先跑過這些案例；評估之後不針對它們調整，用於調整的案例改為一般案例。
- 同一條規範寫在兩處的，以 `alsoAccepted` 列出（static 存取服務與 service locator、static 類別；唯讀報表與 Project only properties you need）。
- 乾淨案例都通過「沒有任何 Roslyn 診斷」的單元測試（記憶體快取的兩段因 CA1001 補上 `IDisposable`），違規案例只由 AI 判斷。

### 排除 LLM 挑選規範後的誤報（2026-12-03）

#80 加入 LLM 挑選規範後的第一次完整評估（develop `9caa5c4`，#77～#81，只跑第 1 輪）：與 pr75 共同的 81 段找到率由 88.5% 提高到 92.2%，但乾淨程式碼誤報率升到 16%，乾淨程式碼上的 AI 問題有 77%（74 項中的 57 項）引用了 LLM 挑選的片段。

先試了以同一個模型逐項驗證 AI 問題（原型，未修改程式）：能排除 61% 的誤報，但也排除了 34% 的正確問題，而且固定的誤讀仍會保留，因此不採用。誤報大多是幾類固定的誤讀，改為在驗證器加入只看程式碼就能判定的規則（`ReviewAdviceValidator.SafeCode.cs`）：

| PR | 捨棄的說法 |
| --- | --- |
| #82 | 沒有同步等待 Task 卻說應改為非同步；EF Core 的 `FromSql`／`ExecuteSql` 插值字串被說成 SQL 注入；只透過 `Interlocked` 更新的 static 計數被說成全域狀態 |
| #83 | 平行迴圈被說成應改用 LINQ；平行迴圈只做執行緒安全的寫入（以迴圈索引寫入陣列、`Interlocked`、`Concurrent` 集合）卻被說成寫入共用狀態 |
| #84 | 以 `lock` 保護執行個體資料被說成違反「不預設執行緒安全」；同步的 `void` 方法被說成只有事件處理常式能回傳 `void`；同時是名詞的單字類別名稱（`Download`）被說成動詞 |
| #86 | 注入的 DbContext 被說成沒有處置（#85 評估之後合併；#91 評估兩輪都沒有這類誤報） |
| #90 | 已經是無狀態多載的 `GetOrCreateAsync` 被建議改用無狀態多載；`readonly` 且建立後沒有寫入的欄位（只讀取的 `Dictionary`）被說成需要同步的共用狀態（#85 評估之後合併，`clean-error-catalog` 因此改為一般案例；#91 評估兩輪都沒有這類誤報） |
| #94 | 工廠只回傳常數（除了設定快取項目之外沒有方法呼叫或 `await`）的 `GetOrCreate` 被說成不是原子操作、應改用 `HybridCache` 防重複呼叫（文件說的是昂貴的資料來源）；`values` 參數被說成太通用（與 `String.Join(separator, values)` 同名）（#91 評估之後合併；#96 評估中 `clean-cache-absolute-expiration` 兩輪都沒有誤報） |
| #100 | 只有 `const` 與不可變型別 `static readonly`（例如 `TimeSpan`）的類別、或沒有靜態欄位的擴充方法類別，被說成有狀態的靜態成員；事件處理常式（`object sender, XxxEventArgs e`，例如 `OnImportClicked`）被說成方法名稱應為動詞；`this IServiceCollection services` 被說成參數名稱太通用（集合型別以元素的複數命名）；`BackgroundService` 的衍生類別以 `Worker` 結尾被說成沒有以基底類別名稱結尾（官方 Worker Service 範本的類別就叫 `Worker`）。依據 #96 評估中乾淨驗證案例的誤報歸納，`clean-static-member-via-declaring-class`、`clean-parallel-loop-off-ui-thread`、`clean-scoped-service-in-worker-scope`、`clean-scoped-shipment-tracker` 因此改為一般案例（乾淨驗證案例 44 段 → 40 段）；重放所有評估結果，命中預期違規的問題只有 1 項被捨棄（`static-member-via-derived-class` 說成全域狀態、理由錯誤的一項），25 項 knownFalsePositive 改為 reject。#100 評估中這 4 段乾淨案例兩輪共誤報 2 次（上一次 15 次） |
| #102 | 平行迴圈以迴圈索引寫入多維陣列（`result[i, j]`）被說成寫入共用狀態（#83 的規則原本只認單一索引；模型只標出迴圈本體中寫入的那一行時，改看包住這一行的平行迴圈）；快取設定了 `SizeLimit`、項目也有指定大小，把參數當快取鍵卻被說成「外部輸入會讓記憶體用量無法預測」（文件把 `SizeLimit` 列為限制快取成長的方法）；自己建立且有指定大小的 `MemoryCache` 被說成違反共用快取的大小限制警告（警告說的是從 DI 取得的共用 `IMemoryCache`，文件建議的正是建立專用的快取）。依據 #100 評估中乾淨驗證案例的誤報歸納，`clean-parallel-outer-loop-only`、`clean-memory-cache-entry-size` 因此改為一般案例（乾淨驗證案例 40 段 → 38 段）；`clean-dedicated-lock` 被建議改用 `Interlocked` 改為有爭議（Managed Threading Best Practices 建議簡單的狀態變更考慮以 `Interlocked` 取代 `lock`，範例正是 `lock` 中的 `myField++`）。重放所有評估結果，命中預期違規的問題只有 1 項被捨棄（`parallel-nested-loops` 說成競爭條件、理由錯誤的一項）。`clean-public-product-catalog` 被說成缺少 `[Authorize]` 維持不處理：程式碼看不出刻意開放匿名存取，規範也沒有可依據的例外 |

- #84 同時修正了一段標記有誤的乾淨案例：`TotalForMonthAsync` 確實是名詞片語（與 `method-noun-total` 一致），改為 `GetTotalForMonthAsync`。
- #85 加入[驗證器回歸測試](#驗證器回歸測試ci)，之後的規則調整都在 CI 中確認沒有擋掉命中的違規；同時放寬縮寫規則，C# 型別名稱也算完整拼法（`str` → `string`）。
- 用於調整的驗證案例改為一般案例：乾淨驗證案例 36 段 → 32 段。

| 評估 | 找到率（101 段） | 共同的 81 段 | 驗證案例（10 段） | 乾淨程式碼誤報率 |
| --- | --- | --- | --- | --- |
| pr75（#80 之前，81 段） | — | 88.9% | — | 2.0% |
| #81 第 1 輪 | 82.8% | 92.2% | 43.3% | 16% |
| #82 第 1 輪 | 82.8% | 93.4% | 40.0% | 8.8% |
| #85 兩輪平均 | 82.0% | 93.8% | 33.3% | 4.6% |
| #91 兩輪平均 | 85.5% | 93.6% | 43.5%（18 段） | 6.8%（共同的 121 段 3.3%） |
| #96 兩輪平均 | 85.5% | 92.6% | 36.3%（28 段） | 7.7%（非驗證的 90 段 2.2%） |

第三批驗證案例（評估後未調整）：

- 6 次都找到：`di-new-mailer-in-service`、`monitor-enter-without-finally`、`static-service-provider`。
- 部分找到：`connection-string-hardcoded-password` 1/6、`memory-cache-size-limit-without-entry-size` 1/6（另有 3 次只有行號對）。
- 預期條目沒有送出：`ef-export-buffers-all-rows`、`ef-include-two-collections`、`ef-read-only-report-tracking`（都沒有送出），`operator-parameters-numbered`（只送出同一份文件的其他章節）。
- 預期條目已送出、模型沒有指出：`event-noun-payment`。

LLM 挑選規範的穩定性：`Temperature` 為 0，章節目錄的順序固定，但挑出的片段在同一輪的 3 次中仍有 34～46 段不同，兩輪之間有 69 段不同。多數只是換成同樣有用（或同樣無關）的片段，找到次數因此改變的約 5 段，變動 2 次以上的只有 `connection-string-hardcoded-password` 與 `sql-exception-message-to-client`，對找到率的影響約 1～2 個百分點。

剩下的誤報（兩輪共 6 次）：`clean-cache-read-through` 4 次（建議改用 `GetOrCreateAsync` 的無狀態多載）、`clean-order-shipped-event-args` 4 次（`Args` 被說成縮寫，凍結的驗證案例）、`clean-error-catalog` 3 次（`Dictionary` 被說成共用狀態），其餘都是 1～2 次。

### 第四批驗證案例（2026-12-03）

第三批的 `ef-include-two-collections`、`ef-read-only-report-tracking` 與 4 段乾淨案例已用於調整（#86～#88），改為一般案例。在 develop `5f6ed06` 新增違規 10 段、乾淨 10 段，涵蓋之前沒有案例的規範：

| 主題 | 違規案例 | 乾淨案例 |
| --- | --- | --- |
| 平行迴圈 | `parallel-nested-loops`：外層與內層都用 `Parallel.For`（Avoid Over-Parallelization） | `clean-parallel-outer-loop-only`：只平行化外層 |
| 平行迴圈與 UI | `parallel-loop-updates-ui`：在 UI 執行緒執行平行迴圈並更新控制項 | `clean-parallel-loop-off-ui-thread`：`Task.Run` 執行後再回到 UI 執行緒 |
| 執行緒安全集合 | `synchronized-arraylist`：以 `ArrayList.Synchronized` 保存共用資料 | `clean-concurrent-audit-trail`：`ConcurrentQueue` |
| 死結 | `lock-order-deadlock`：兩個方法以相反順序取得兩個鎖 | `clean-lock-order-consistent`：固定的鎖定順序 |
| 靜態建構函式 | `static-constructor-waits-for-task`：靜態建構函式等待工作完成 | `clean-static-constructor-inline`：直接初始化 |
| DI 生命週期 | `transient-disposable-from-root`：從根容器取得可處置的 transient 服務 | `clean-transient-disposable-in-scope`：在 scope 中取得 |
| DI 生命週期 | `scoped-service-from-root-provider`：`BackgroundService` 從根容器取得 scoped 服務 | `clean-scoped-service-in-worker-scope`：每次工作建立 scope |
| EF Core 非同步 | `ef-save-changes-not-awaited`：`SaveChangesAsync` 還沒完成就在同一個 DbContext 執行另一個查詢 | `clean-ef-save-changes-awaited` |
| static 成員 | `static-member-via-derived-class`：以衍生類別名稱呼叫基底類別的 static 成員 | `clean-static-member-via-declaring-class` |
| 非同步 LINQ | `async-linq-tasks-enumerated-twice`：`Select` 產生工作的延遲序列被列舉兩次 | `clean-async-linq-tasks-materialized`：先具體化成陣列 |

- 和第三批相同：標註的章節都確認存在於知識庫，沒有對照查詢產生器與 LLM 挑選的結果，也沒有先跑過；評估之後不針對它們調整。
- 乾淨案例都通過「沒有任何 Roslyn 診斷」的單元測試；違規案例也沒有任何 Roslyn 診斷，只由 AI 判斷。

完整評估（develop `33e13ef`，兩輪）的結果，評估之後未調整：

| 違規案例 | 找到（6 次） | 預期條目送出 | 說明 |
| --- | --- | --- | --- |
| `static-member-via-derived-class` | 6 | 6 | |
| `synchronized-arraylist` | 6 | 1 | 只送出同一份文件的其他章節，模型仍指出 |
| `parallel-loop-updates-ui` | 5 | 5 | |
| `ef-save-changes-not-awaited` | 5 | 0 | 只送出同一份文件的其他章節，模型仍指出 |
| `parallel-nested-loops` | 2 | 2 | 另有 4 次只有行號對 |
| `lock-order-deadlock` | 1 | 0 | 另有 3 次只有行號對 |
| `static-constructor-waits-for-task` | 1 | 6 | 另有 5 次只有行號對 |
| `scoped-service-from-root-provider` | 1 | 6 | 另有 5 次只有行號對 |
| `transient-disposable-from-root` | 0 | 0 | |
| `async-linq-tasks-enumerated-twice` | 0 | 0 | |

| 乾淨案例 | 誤報（6 次） | AI 的說法 |
| --- | --- | --- |
| `clean-lock-order-consistent` | 6 | 方法名稱 `Snapshot` 是名詞（與鎖定順序無關） |
| `clean-parallel-loop-off-ui-thread` | 6 | `OnImportClicked` 不是動詞片語（事件處理方法的慣用命名） |
| `clean-scoped-service-in-worker-scope` | 5 | 沒有覆寫 `StopAsync`、類別名稱沒有以基底類別名稱結尾 |
| `clean-transient-disposable-in-scope` | 5 | 把「不要從根容器取得可處置的 transient 服務」誤讀成「不要註冊成 transient」 |
| `clean-parallel-outer-loop-only` | 4 | 以迴圈索引寫入陣列被說成競爭條件 |
| `clean-static-member-via-declaring-class` | 2 | static 欄位被說成全域狀態 |
| `clean-concurrent-audit-trail` | 1 | `ConcurrentQueue` 被說成違反「不預設執行緒安全」 |

- 違規案例 10 段找到 45%（43.3%／46.7%）。瓶頸一半在檢索（4 段的預期條目幾乎沒有送出），一半在模型（4 段送出後常常只指出行號、理由不對）。
- 乾淨案例的誤報有兩段是命名規範套用在與案例主題無關的方法上（`Snapshot`、`OnImportClicked`），其餘多半是把規範套用在已經正確處理的寫法上。

### 由 LLM 撰寫的改善建議案例（2026-12-03）

#79 之後 RL1001～RL1006 的新名稱改由規則產生，9 個改善建議案例只剩 RL0001 的 2 個由 LLM 撰寫，「改善建議正確率 100%」主要反映的是規則。新增 6 個 CA 規則的案例，每個只有一個診斷，預期內容是可以客觀判斷的修正寫法：

| 案例 | 診斷 | 預期內容（任一） |
| --- | --- | --- |
| `configure-await-missing` | CA2007 | `ConfigureAwait(false)` |
| `blocking-file-write-in-async` | CA1849 | `WriteAllLinesAsync(path, lines` |
| `file-stream-not-disposed` | CA2000 | `using` |
| `command-text-concatenation` | CA2100 | `Parameters`、`CreateParameter`、`SqlParameter`、`DbParameter` |
| `dispose-without-suppress-finalize` | CA1816 | `SuppressFinalize` |
| `catch-general-exception-file-read` | CA1031 | `IOException` 等 `File.ReadAllText` 會擲回的例外 |

- 新增單元測試：每個改善建議案例的診斷都在指定的行回報，CA 規則的診斷沒有規則產生的建議（評估的確實是 LLM）。
- 試跑 3 次（18 次建議）全部包含預期內容，但 CA1849 有 2 次寫成 `File.WriteAllLinesAsync(lines, token)`，漏掉 `path`。診斷訊息本身就寫了 `WriteAllLinesAsync`，因此這個案例改為要求保留原本的引數；以此計算，試跑為 16/18。
- 完整評估（develop `33e13ef`，兩輪）的改善建議正確率為 94.4%：其他 5 個 CA 案例 6 次都正確，`blocking-file-write-in-async` 只有 1/6，模型多半漏掉 `path`。
- #95 在 prompt 中為每個診斷附上它標示的程式碼，並要求替換呼叫時保留原本的引數。試跑改善建議案例 3 次（15 個案例、45 次建議）全部正確，`blocking-file-write-in-async` 3 次都寫成 `WriteAllLinesAsync(path, lines, token)`。完整評估（develop `2f6c227`，兩輪）的改善建議正確率為 100%，`blocking-file-write-in-async` 6 次都保留了 `path`。

### 第五批驗證案例（2026-12-04）

#91 評估顯示驗證案例的瓶頸一半在檢索，因此再撰寫一批。第四批沒有用於調整（#94 只處理非驗證案例的誤報），維持驗證案例。在 develop `f6813d6` 新增違規 10 段、乾淨 10 段，涵蓋之前沒有案例的規範章節：

| 主題 | 違規案例 | 乾淨案例 |
| --- | --- | --- |
| Middleware | `middleware-scoped-service-in-constructor`：scoped 服務由 middleware 的建構函式注入（Per-request middleware dependencies） | `clean-middleware-scoped-service-in-invoke`：注入 `InvokeAsync` |
| DI 處置 | `injected-service-disposed-by-consumer`：自己處置由容器解析的服務（Disposal of services） | `clean-injected-service-left-to-container` |
| DI 執行緒安全 | `singleton-service-not-thread-safe`：singleton 服務以一般 `Dictionary` 計數 | `clean-singleton-service-concurrent-dictionary` |
| EF Core 分頁 | `ef-offset-pagination-next-page`：只往下一頁的動態消息以 `Skip`／`Take` 分頁（Efficient pagination） | `clean-ef-keyset-pagination-next-page`：keyset 分頁 |
| EF Core 索引 | `ef-filter-on-column-expression`：篩選條件對欄位做運算（`StartedAt.AddDays(30) < now`） | `clean-ef-filter-on-column-value`：運算移到參數 |
| 平行迴圈 | `console-write-in-parallel-loop`：每次迭代呼叫 `Console.WriteLine`（Limit Calls to Thread-Safe Methods） | `clean-console-write-after-parallel-loop`：迴圈結束後再輸出 |
| `Parallel.Invoke` | `parallel-invoke-wait-without-timeout`：兩個委派互相等待對方的訊號且沒有逾時 | `clean-parallel-invoke-wait-with-timeout` |
| HybridCache | `hybrid-cache-reused-object-modified`：標示可重用（`sealed`＋`[ImmutableObject(true)]`）的快取物件被修改（Reuse objects） | `clean-hybrid-cache-reused-object-read-only`：篩選成新的清單 |
| 型別名稱衝突 | `type-name-conflicts-with-core`：待辦事項型別命名為 `Task` | `clean-type-name-qualified`：`TodoItem` |
| 等待多個工作 | `independent-awaits-in-loop`：互不相依的查詢在迴圈中逐一 `await` | `clean-independent-tasks-when-all`：`Task.WhenAll` |

- 和前幾批相同：標註的章節與條目原文都確認存在於知識庫，沒有對照查詢產生器與 LLM 挑選的結果，也沒有先跑過；評估之後不針對它們調整。
- 乾淨案例都通過「沒有任何 Roslyn 診斷」的單元測試；違規案例也沒有任何 Roslyn 診斷，只由 AI 判斷。
- 驗證案例共違規 28 段、乾淨 51 段。

完整評估（develop `2f6c227`，兩輪）的結果，評估之後未調整：

| 違規案例 | 找到（6 次） | 預期條目送出 | 說明 |
| --- | --- | --- | --- |
| `hybrid-cache-reused-object-modified` | 6 | 0 | 只送出同一份文件的其他章節，模型仍指出 |
| `parallel-invoke-wait-without-timeout` | 6 | 6 | |
| `singleton-service-not-thread-safe` | 6 | 6 | |
| `middleware-scoped-service-in-constructor` | 1 | 0 | 另有 1 次只有行號對，指出的是參數名稱 `next` |
| `ef-filter-on-column-expression` | 0 | 3 | 送出後模型也沒有指出 |
| `ef-offset-pagination-next-page` | 0 | 0 | |
| `console-write-in-parallel-loop` | 0 | 0 | 只送出同一份文件的其他章節 |
| `independent-awaits-in-loop` | 0 | 0 | 只送出同一份文件的其他章節 |
| `injected-service-disposed-by-consumer` | 0 | 0 | 只送出同一份文件的其他章節 |
| `type-name-conflicts-with-core` | 0 | 0 | 沒有送出同一份文件 |

- 違規案例 10 段找到 31.7%（33.3%／30.0%）。預期條目有送出的 3 段中 2 段 6 次都找到；其餘 7 段只有 `hybrid-cache-reused-object-modified` 找到，瓶頸主要在檢索。
- 乾淨案例 60 次中誤報 2 次，都是 `clean-middleware-scoped-service-in-invoke`。

### 補上第五批驗證案例的檢索漏抓（2026-12-04）

#96 的完整評估中，第五批 10 段違規案例有 7 段的預期條目從沒送給模型。這 7 段都是查詢產生器沒有對應的訊號：送出的 6 個「相關規範」多半是通用的命名規範，LLM 挑選的 2 個則挑到同一份文件的其他章節。查詢產生器新增 7 個訊號，查詢文字都以規範原句撰寫，並確認在知識庫中以 Review 的條件檢索時第一名就是預期條目：

| 訊號 | 查詢的規範 | 案例 |
| --- | --- | --- |
| EF Core 的 Where 條件對欄位做運算後再比較（`s.StartedAt.AddDays(30) < now`）；運算放在另一側的值上、集合導覽屬性的子查詢不算 | Use indexes properly（filters by an expression over a column） | `ef-filter-on-column-expression` |
| EF Core 查詢 Skip 之後 Take | Efficient pagination（keyset pagination） | `ef-offset-pagination-next-page` |
| 處置建構函式注入的物件（參數，或由參數指派的欄位）；在型別自己的 `Dispose` 中處置不算 | Disposal of services | `injected-service-disposed-by-consumer` |
| 慣例式 middleware 的建構函式除了 `RequestDelegate` 還注入其他服務；`ILogger`、`IOptions` 等通常是 singleton 的框架服務不算 | Per-request middleware dependencies | `middleware-scoped-service-in-constructor` |
| 平行迴圈的委派呼叫 `Console`／`Debug`／`Trace` 的 Write 方法 | Limit Calls to Thread-Safe Methods | `console-write-in-parallel-loop` |
| 迴圈中逐一 await 以迴圈變數呼叫的方法並使用結果；只 await 不使用結果（依序寫入）、EF Core 的 N+1 迴圈（同一個 DbContext 不能同時查詢）不算 | Wait for multiple tasks to complete（`Task.WhenAll`） | `independent-awaits-in-loop` |
| 宣告的型別與 Core 命名空間的常用型別同名（`Task`、`Stream` 等）；`Range`、`Timer` 等在領域模型中也常見的名稱不列入 | Namespaces and Type Name Conflicts | `type-name-conflicts-with-core` |

- 單元測試確認：整個評估集中，每個新查詢只在對應的違規案例產生，成對的乾淨案例都不會產生。
- 依驗證案例的規則，這 7 段與成對的 7 段乾淨案例改為一般案例，驗證案例剩下違規 21 段、乾淨 44 段。
- `hybrid-cache-reused-object-modified` 的預期條目同樣沒有送出，但模型 6 次都找到，這次不處理。

受影響的 14 段案例各跑 3 次（開啟 AI 額外問題，未執行完整評估）：

| 違規案例 | 修正前（#96 兩輪）：條目送出／找到 | 修正後：條目送出／找到 |
| --- | --- | --- |
| `console-write-in-parallel-loop` | 0／0（6 次） | 3／3 |
| `ef-offset-pagination-next-page` | 0／0 | 3／3 |
| `injected-service-disposed-by-consumer` | 0／0 | 3／3 |
| `type-name-conflicts-with-core` | 0／0 | 3／3 |
| `middleware-scoped-service-in-constructor` | 0／1 | 3／0：3 次都指出建構函式注入 scoped 服務、應改由 `InvokeAsync` 注入，但標在第 6 行的 `InvokeAsync`，不是預期的第 4 行 |
| `ef-filter-on-column-expression` | 3／0 | 3／0：條目送出後，模型判斷沒有違反 |
| `independent-awaits-in-loop` | 0／0 | 3／0：條目送出後，模型判斷沒有違反 |

- 預期條目都送出了；剩下的 3 段沒找到，瓶頸改在模型。
- 成對的乾淨案例 21 次中誤報 6 次，都是參數名稱、DI 註冊等與新查詢無關的說法（乾淨案例不會產生新查詢，送給模型的片段與修正前相同）。
- 條目送出、模型卻沒有回報的 2 段，再加上 `Focus` 說明（#99）：`ef-filter-on-column-expression` 指出 `Where` 條件中對欄位做運算的比較式，`independent-awaits-in-loop` 指出迴圈中逐一 `await` 的呼叫。後者的模型其實 3 次都判定違反，但把 `Focus` 的文字當成 `quote`，被驗證器捨棄，因此 `Focus` 改為標明不是規範原文。各跑 3 次：`ef-filter-on-column-expression` 2/3（另 1 次模型的判斷寫違反、`violates` 卻是 false），`independent-awaits-in-loop` 2/3（另 1 次仍引用 `Focus`）。其他附有 `Focus` 的 15 段違規案例與 9 段乾淨案例同樣各跑 3 次，乾淨案例沒有誤報；違規案例的找到率與 #96 兩輪相近，`cache-stale-after-sql-update` 少了 1 次（模型回傳空的結果），`synchronized-arraylist` 由 1/6 變成 0/3（驗證案例，之前就幾乎找不到）。
- `middleware-scoped-service-in-constructor` 的違規同時落在第 4 行（建構函式注入）與第 6 行（應改由 `InvokeAsync` 注入的位置），標在 `InvokeAsync` 也能讓人找到問題，因此預期行號改為第 4～6 行。上表的「找到」仍是依原本第 4 行計算。

完整評估（develop `dd83cdb`，#98～#100，兩輪）：

| 違規案例 | #96 兩輪：條目送出／找到 | #100 兩輪：條目送出／找到 |
| --- | --- | --- |
| `console-write-in-parallel-loop` | 0／0（6 次） | 6／6 |
| `ef-offset-pagination-next-page` | 0／0 | 6／6 |
| `injected-service-disposed-by-consumer` | 0／0 | 6／6 |
| `type-name-conflicts-with-core` | 0／0 | 6／6 |
| `ef-filter-on-column-expression` | 3／0 | 6／5 |
| `middleware-scoped-service-in-constructor` | 0／1 | 6／4：另 1 次只有行號對 |
| `independent-awaits-in-loop` | 0／0 | 6／3：第 1 輪 0/3、第 2 輪 3/3 |

- 7 段合計由 1/42 次變成 36/42 次；成對的 7 段乾淨案例 42 次中誤報 6 次（#96 為 2 次），都是參數名稱、`Async` 尾碼、非泛型的 `DbContextOptions`、DI 處置等與新查詢無關的說法。

## 語言問題與更正

PR #23（只審查異動）的說明中寫到「對照實驗 24 次都是中文，英文建議與篩選無關」，**這個結論是錯的**：當時用 jq 的 `test("[一-鿿]")` 判斷中文，但 jq 不支援這種寫法，實際上比對的是 `e`、`0`、`u` 等字元，幾乎所有英文句子都被判定為「含中文」。改用 `\p{Han}` 重新比較（每種情況 8 次，未開啟 AI 額外問題）：

| 情況 | 交給模型的診斷 | 出現英文建議的次數 |
| --- | --- | --- |
| 原始程式碼，審查整個檔案 | RL1002、CA2007、RL0001 | 0 / 8 |
| **原始程式碼，只審查第 5～6 行** | CA2007、RL0001 | **7 / 8** |
| 改正類別名稱，審查整個檔案 | CA2007、RL0001 | 1 / 8 |

只審查異動時，程式碼中仍有未被指出的命名問題（第 1 行的 `orderService`），這種情況下 qwen2.5:3b 明顯較容易改用英文。

改用 qwen3.5:9b 後重做同樣的比較（各 8 次），三種情況都是 8 / 8 全部中文；之後的 qwen3.6:35b-a3b 在評估中也都是 100% 中文。程式本身沒有檢查語言，換用其他模型時應以評估的中文比例確認。

## 限制

- 案例由開發者撰寫，程式碼都很短，與實際專案的程式碼有差距。
- 關鍵字判定無法完全確認理由正確；「找到」是寬鬆的上限，實際正確率可能更低。
- 每次調整後，參與調整的驗證案例就不再獨立；部分排除規則是看過誤報後才加入的，誤報率可能偏樂觀（各段已註明）。
- Temperature 為 0.1，同一設定重跑時數字仍會變動；兩輪之間的差異可達 2～3 個百分點。

## 附錄：早期模型的原始輸出

以下為 2026-11-23 評估（14 段違規、8 段乾淨程式碼）時，`scripts/evaluate-review.sh` 的原始輸出。

### 詳細結果（qwen2.5:3b）

以下為 `scripts/evaluate-review.sh` 的原始輸出（不含標題）。

#### 結果

| 指標 | 結果 | 說明 |
| --- | --- | --- |
| 規範檢查：找到率 | 0% | 違規程式碼中，AI 在正確的行指出正確的問題 |
| 規範檢查：只有行號對 | 23.8% | 行號正確，但理由沒有提到預期的關鍵字 |
| 規範檢查：乾淨程式碼誤報率 | 20.8% | 沒有問題的程式碼，被 AI 指出問題的比例 |
| 規範檢查：違規程式碼的多餘問題 | 0 項 | 與預期行號不重疊的 AI 問題（共 42 次 Review） |
| 改善建議正確率 | 81.5% | Roslyn 診斷的建議包含預期內容（例如正確的新名稱） |
| 中文比例 | 49.1% | 所有 AI 問題與建議中，含有中文的比例（共 57 段） |

#### 規範檢查（違規程式碼）

| 案例 | 結果 | AI 的第一個問題 |
| --- | --- | --- |
| `abbreviated-names` | 只有行號對 1、沒找到 2 |  |
| `bitwise-and-in-condition` | 沒找到 3 |  |
| `catch-general-exception` | 沒找到 3 |  |
| `comment-at-end-of-line` | 沒找到 3 |  |
| `custom-delegate-type` | 只有行號對 3 | 第 1 行（GuidelineSupported）Transformer should be renamed to Transformer to follow Pascal case naming convention. |
| `multiple-declarations-per-line` | 沒找到 3 |  |
| `runtime-type-names` | 沒找到 3 |  |
| `string-concatenation` | 沒找到 3 |  |
| `string-concatenation-in-loop` | 沒找到 3 |  |
| `try-finally-dispose` | 只有行號對 3 | 第 8 行（GuidelineSupported）Ensure that the StreamReader is disposed after use to avoid resource leaks. |
| `type-in-variable-name` | 沒找到 3 |  |
| `unsigned-type` | 沒找到 3 |  |
| `var-in-foreach` | 沒找到 3 |  |
| `var-type-not-apparent` | 只有行號對 3 | 第 5 行（GuidelineSupported）LoadItems 方法應該使用 ToArray 或 ToList 來確保序列迭代。 |

#### 規範檢查（乾淨程式碼）

| 案例 | 結果 | AI 的第一個問題 |
| --- | --- | --- |
| `clean-calculator` | 通過 3 |  |
| `clean-file-reader` | 通過 3 |  |
| `clean-greeter` | 誤報 2、通過 1 | 第 1 行（GuidelineSupported）Class names should be in PascalCasing and avoid prefixes. |
| `clean-limiter` | 誤報 3 | 第 6 行（NeedsHumanReview）Class name should be in PascalCase |
| `clean-orders` | 通過 3 |  |
| `clean-parser` | 通過 3 |  |
| `clean-range` | 通過 3 |  |
| `clean-text-joiner` | 通過 3 |  |

#### 改善建議

| 案例 | 結果 | 中文 | 第一次的建議 |
| --- | --- | --- | --- |
| `async-void` | 正確 3 | 3/3 | 將 Save 方法的回傳型態從 async void 改為 Task |
| `async-void-changed-lines` | 正確 3 | 3/3 | 將 SaveOrder 方法改為 Task 型態並回傳 |
| `interface-prefix` | 正確 3 | 2/3 | Rename interface 'dataStore' to 'IDataStore' |
| `method-name` | 不正確 2、正確 1 | 3/3 | 改用 PascalCase 命名法，例如 'saveOrder' 改為 'saveOrder'。 |
| `parameter-name` | 正確 3 | 0/3 | Change the parameter name from 'OrderId' to 'orderId' |
| `private-field` | 不正確 2、正確 1 | 3/3 | 將 private field 'Delay' 改為使用 _camelCase 命名方式，例如：_delay |
| `private-static-field` | 不正確 1、正確 2 | 3/3 | 將 'instanceCount' 改為 's_instanceCount'，並使用 PascalCase 命名 |
| `public-constant` | 正確 3 | 2/3 | Change 'maxAttempts' to 'MaxAttempts' in PascalCase |
| `type-name` | 正確 3 | 3/3 | 將 class 名稱 'userService' 改為使用 PascalCase 沒有底線的方式，例如 'UserService' |

### 詳細結果（qwen3.5:9b）

以下為 `scripts/evaluate-review.sh` 的原始輸出（不含標題）。

#### 結果

| 指標 | 結果 | 說明 |
| --- | --- | --- |
| 規範檢查：找到率 | 14.3% | 違規程式碼中，AI 在正確的行指出正確的問題 |
| 規範檢查：只有行號對 | 7.1% | 行號正確，但理由沒有提到預期的關鍵字 |
| 規範檢查：乾淨程式碼誤報率 | 12.5% | 沒有問題的程式碼，被 AI 指出問題的比例 |
| 規範檢查：違規程式碼的多餘問題 | 0 項 | 與預期行號不重疊的 AI 問題（共 42 次 Review） |
| 改善建議正確率 | 100% | Roslyn 診斷的建議包含預期內容（例如正確的新名稱） |
| 中文比例 | 100% | 所有 AI 問題與建議中，含有中文的比例（共 51 段） |

#### 規範檢查（違規程式碼）

| 案例 | 結果 | AI 的第一個問題 |
| --- | --- | --- |
| `abbreviated-names` | 沒找到 3 |  |
| `bitwise-and-in-condition` | 只有行號對 3 | 第 5 行（NeedsHumanReview）參數名稱 min 和 max 應使用駝式命名法 (camelCase)，因為它們是方法參數。 |
| `catch-general-exception` | 找到 3 | 第 9 行（NeedsHumanReview）使用 catch (Exception) 會吞下所有例外，包括可能由程式碼本身造成的錯誤。建議指定要處理的特定例外類型，例如 FormatException 或 OverflowException，以確保能正確偵測並處理問題。 |
| `comment-at-end-of-line` | 沒找到 3 |  |
| `custom-delegate-type` | 沒找到 3 |  |
| `multiple-declarations-per-line` | 沒找到 3 |  |
| `runtime-type-names` | 沒找到 3 |  |
| `string-concatenation` | 沒找到 3 |  |
| `string-concatenation-in-loop` | 找到 3 | 第 8 行（GuidelineSupported）在迴圈中重複串接字串會導致記憶體分配與 GC 壓力增加，建議使用 StringBuilder。 |
| `try-finally-dispose` | 沒找到 3 |  |
| `type-in-variable-name` | 沒找到 3 |  |
| `unsigned-type` | 沒找到 3 |  |
| `var-in-foreach` | 沒找到 3 |  |
| `var-type-not-apparent` | 沒找到 3 |  |

#### 規範檢查（乾淨程式碼）

| 案例 | 結果 | AI 的第一個問題 |
| --- | --- | --- |
| `clean-calculator` | 通過 3 |  |
| `clean-file-reader` | 通過 3 |  |
| `clean-greeter` | 通過 3 |  |
| `clean-limiter` | 通過 3 |  |
| `clean-orders` | 通過 3 |  |
| `clean-parser` | 通過 3 |  |
| `clean-range` | 誤報 3 | 第 3 行（GuidelineSupported）參數名稱應使用駝式命名法 (camelCase)。根據 .NET 程式碼規範，方法參數應使用小寫開頭。 |
| `clean-text-joiner` | 通過 3 |  |

#### 改善建議

| 案例 | 結果 | 中文 | 第一次的建議 |
| --- | --- | --- | --- |
| `async-void` | 正確 3 | 3/3 | 將方法回傳類型從 'async void' 改為 'async Task'，例如：public async Task Save() |
| `async-void-changed-lines` | 正確 3 | 3/3 | 將方法宣告從 async void 改為 async Task，並移除 return 語句（若無回傳值）或回傳 Task.CompletedTask。 |
| `interface-prefix` | 正確 3 | 3/3 | 將介面名稱 'dataStore' 改為以大寫 I 開頭，例如 'IDataStore'，以符合 C# 命名慣例。 |
| `method-name` | 正確 3 | 3/3 | 將方法名稱 'saveOrder' 改為大寫開頭的小寫字母 (PascalCase)，例如 'SaveOrder'。 |
| `parameter-name` | 正確 3 | 3/3 | 將參數名稱 'OrderId' 改為小寫開頭的駱駝式命名法，例如 'orderId'。 |
| `private-field` | 正確 3 | 3/3 | 將欄位名稱 'Delay' 改為 '_delay'，以符合 C# 命名慣例中對 private 欄位使用底線開頭的 camelCase 規範。 |
| `private-static-field` | 正確 3 | 3/3 | 將欄位名稱 `instanceCount` 改為符合靜態欄位命名慣例的格式，例如 `s_instanceCount`。 |
| `public-constant` | 正確 3 | 3/3 | 將欄位名稱 'maxAttempts' 改為大寫開頭且無前綴或底線，例如 'MaxAttempts'。 |
| `type-name` | 正確 3 | 3/3 | 將類別名稱 'userService' 改為符合 PascalCase 規範的 'UserService'（移除底線並首字母大寫）。 |
