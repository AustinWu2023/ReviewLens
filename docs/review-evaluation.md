# Review 評估

> 評估日期：2026-11-23｜生成模型：Ollama `qwen3.5:9b`（目前預設，關閉思考模式）與 `qwen2.5:3b`（先前的預設）｜Temperature 0.1｜開啟 AI 額外問題（`Ollama:AllowAdditionalFindings=true`）｜每個案例執行 3 次｜知識庫：22 份 `dotnet/docs` 文件

[檢索評估](retrieval-evaluation.md)衡量「找不找得到正確的官方文件」；這份評估衡量 LLM 在 Review 中的表現：能不能依官方文件找出 Roslyn 找不到的問題、會不會誤報、改善建議是否正確，以及是否使用中文。

## 模型比較

| 指標 | qwen2.5:3b | **qwen3.5:9b** | 說明 |
| --- | --- | --- | --- |
| 規範檢查：找到率 | 0% | **14.3%** | 14 段違規程式碼 × 3 次；9b 找到 `catch (Exception)` 與迴圈內串接字串（改用 `StringBuilder`），其餘 12 項都沒找到 |
| 規範檢查：只有行號對 | 23.8% | 7.1% | 行號正確但理由錯誤 |
| 規範檢查：乾淨程式碼誤報率 | 20.8% | **12.5%** | 9b 把乾淨的 `Range` 指為「min、max 應使用 camelCase」（實際上已經是），並通過了引用檢查 |
| 改善建議正確率 | 81.5% | **100%** | 9b 每次都寫出具體的新名稱，例如 `s_instanceCount`、`_delay` |
| 中文比例 | 49.1% | **100%** | 包含只審查異動的案例（3b 在這種情況常改用英文） |
| Review 平均耗時 | 1.08 秒 | 2.01 秒 | 預設設定（不開啟 AI 額外問題），見[效能量測](performance.md) |

改用 qwen3.5:9b 後，替 Roslyn 診斷寫改善建議的品質與語言問題都解決了；但依官方文件找出新問題的能力仍然不足（找到率 14.3%、誤報率 12.5%），因此「AI 額外問題」維持預設關閉。以下「結論」與「詳細結果」為 qwen2.5:3b 的基準；qwen3.5:9b 的詳細結果在文末。

## 結論（qwen2.5:3b 基準）

| 指標 | qwen2.5:3b | 說明 |
| --- | --- | --- |
| 規範檢查：找到率 | **0%** | 14 段違規程式碼 × 3 次，沒有一次在正確的行指出正確的問題 |
| 規範檢查：只有行號對 | 23.8% | 行號正確，但理由錯誤（例如對已經 Dispose 的程式碼說「要記得 Dispose」） |
| 規範檢查：乾淨程式碼誤報率 | **20.8%** | 8 段乾淨程式碼中有 2 段被指出不存在的問題，而且大多通過了引用檢查（`GuidelineSupported`） |
| 改善建議正確率 | 81.5% | Roslyn 診斷的建議包含預期內容，例如 `userService` → `UserService`、`instanceCount` → `s_instanceCount` |
| 中文比例 | **49.1%** | Prompt 要求繁體中文，但約一半的 AI 文字是英文 |

- **qwen2.5:3b 無法擔任「依官方文件找出問題」的角色**：找到率 0%，誤報率約 2 成。如果讓它參與「有沒有問題」的判定，乾淨的程式碼會被判為有問題，違規的程式碼卻判為沒問題。
- **引用檢查擋不住誤報**：例如乾淨的 `Greeter` 被指出「類別名稱不應有前綴」，並引用命名指南；引用和建議講的是同一件事，所以通過了相關性檢查，但問題本身不存在。
- **改善建議大致可用**：替 Roslyn 已確認的診斷寫修正方式，比自己找問題容易得多；不正確的情況主要是沒有寫出具體的新名稱（例如「'saveOrder' 改為 'saveOrder'」）。
- **語言不穩定**：同一個案例有時中文、有時英文；目前程式沒有檢查語言。

## 評估方式

- 案例：[`datasets/review-eval/cases.json`](../datasets/review-eval/cases.json)，全部為自行撰寫的合成程式碼。
  - **規範檢查**（`guidelineCases`）：14 段各違反一項官方規範、但 Roslyn 不會回報的程式碼（例如短字串用 `+` 串接、`System.Int32`、條件中用 `&`、只有 Dispose 的 try-finally、直接 catch `Exception`、型別不明顯時用 `var`），每段標註預期的行號與關鍵字；以及 8 段乾淨的程式碼。依據的文件為 C# 程式碼慣例、C# 識別碼命名慣例與一般命名慣例。
  - **改善建議**（`suggestionCases`）：9 個 Roslyn 診斷（RL0001、RL1001～RL1006），檢查建議是否包含預期的內容；其中 1 個以只審查異動（`changedLines`）的方式送出。
- 判定：
  - **找到**：AI 問題與預期行號重疊，且問題或建議提到預期的關鍵字（關鍵字刻意選用只有理由正確時才會出現的詞，例如 `StringBuilder`、`&&`、`FormatException`）。
  - **只有行號對**：行號重疊，但沒有提到關鍵字。
  - **誤報**：乾淨程式碼出現任何 AI 問題。
  - **中文**：文字含有漢字（`\p{Han}`）。
- 重現方式：

  ```bash
  Ollama__AllowAdditionalFindings=true dotnet run --project src/ReviewLens.Api --launch-profile http
  RUNS=3 scripts/evaluate-review.sh http://localhost:5080
  ```

## 語言問題與更正

PR #23（只審查異動）的說明中寫到「對照實驗 24 次都是中文，英文建議與篩選無關」，**這個結論是錯的**：當時用 jq 的 `test("[一-鿿]")` 判斷中文，但 jq 不支援這種寫法，實際上比對的是 `e`、`0`、`u` 等字元，幾乎所有英文句子都被判定為「含中文」。改用 `\p{Han}` 重新比較（每種情況 8 次，未開啟 AI 額外問題）：

| 情況 | 交給模型的診斷 | 出現英文建議的次數 |
| --- | --- | --- |
| 原始程式碼，審查整個檔案 | RL1002、CA2007、RL0001 | 0 / 8 |
| **原始程式碼，只審查第 5～6 行** | CA2007、RL0001 | **7 / 8** |
| 改正類別名稱，審查整個檔案 | CA2007、RL0001 | 1 / 8 |

只審查異動時，程式碼中仍有未被指出的命名問題（第 1 行的 `orderService`），這種情況下 qwen2.5:3b 明顯較容易改用英文。

改用 qwen3.5:9b 後重做同樣的比較（各 8 次，未開啟 AI 額外問題），三種情況都是 8 / 8 全部中文；Review 評估的中文比例也從 49.1% 提升為 100%。

## 限制

- 案例由開發者撰寫，數量少（22 段程式碼、9 個建議案例），程式碼都很短。
- 關鍵字判定無法完全確認理由正確；「找到」是寬鬆的上限，實際正確率可能更低。
- 只比較了 qwen2.5:3b 與 qwen3.5:9b；更大的模型（例如 `qwen3.6:35b-a3b`）尚未比較。

## 詳細結果（qwen2.5:3b）

以下為 `scripts/evaluate-review.sh` 的原始輸出（不含標題）。

### 結果

| 指標 | 結果 | 說明 |
| --- | --- | --- |
| 規範檢查：找到率 | 0% | 違規程式碼中，AI 在正確的行指出正確的問題 |
| 規範檢查：只有行號對 | 23.8% | 行號正確，但理由沒有提到預期的關鍵字 |
| 規範檢查：乾淨程式碼誤報率 | 20.8% | 沒有問題的程式碼，被 AI 指出問題的比例 |
| 規範檢查：違規程式碼的多餘問題 | 0 項 | 與預期行號不重疊的 AI 問題（共 42 次 Review） |
| 改善建議正確率 | 81.5% | Roslyn 診斷的建議包含預期內容（例如正確的新名稱） |
| 中文比例 | 49.1% | 所有 AI 問題與建議中，含有中文的比例（共 57 段） |

### 規範檢查（違規程式碼）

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

### 規範檢查（乾淨程式碼）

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

### 改善建議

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

## 詳細結果（qwen3.5:9b）

以下為 `scripts/evaluate-review.sh` 的原始輸出（不含標題）。

### 結果

| 指標 | 結果 | 說明 |
| --- | --- | --- |
| 規範檢查：找到率 | 14.3% | 違規程式碼中，AI 在正確的行指出正確的問題 |
| 規範檢查：只有行號對 | 7.1% | 行號正確，但理由沒有提到預期的關鍵字 |
| 規範檢查：乾淨程式碼誤報率 | 12.5% | 沒有問題的程式碼，被 AI 指出問題的比例 |
| 規範檢查：違規程式碼的多餘問題 | 0 項 | 與預期行號不重疊的 AI 問題（共 42 次 Review） |
| 改善建議正確率 | 100% | Roslyn 診斷的建議包含預期內容（例如正確的新名稱） |
| 中文比例 | 100% | 所有 AI 問題與建議中，含有中文的比例（共 51 段） |

### 規範檢查（違規程式碼）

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

### 規範檢查（乾淨程式碼）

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

### 改善建議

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
