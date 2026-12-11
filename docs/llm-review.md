# LLM 改善建議與規範檢查

設定 Ollama 時，Roslyn 分析完成後會再呼叫本機 LLM（預設 `qwen3.6:35b-a3b`）。LLM 有兩個用途：

| 用途 | 設定 | 預設 |
| --- | --- | --- |
| 為 Roslyn 診斷寫改善建議（`suggestion`） | 有設定 Ollama 就會執行 | 開啟 |
| 找出 Roslyn 找不到的額外問題（規範檢查） | `Ollama:AllowAdditionalFindings`；每次請求可用 `additionalFindings` 覆寫 | **關閉** |

規範檢查可以在每次請求個別開啟或關閉：`POST /api/reviews` 與 `/api/reviews/batch` 加上 `"additionalFindings": true`（或 `false`），省略時沿用 `Ollama:AllowAdditionalFindings`。網頁介面的「AI 規範檢查」開關就是送出這個欄位。所有規範檢查都失敗（例如連不上 Ollama）時，摘要註明 AI 呼叫失敗；沒有檢索到相關規範時，註明沒有進行規範檢查，不會寫成「沒有發現問題」。

整體摘要（`summary`）只使用 Roslyn 已確認診斷的數量與嚴重程度產生，不採用模型文字；`modelName` 記錄使用的模型。

## 改善建議

交給模型的內容：加上行號的程式碼、診斷（代號 D1、D2…）與官方文件片段（代號 E1、E2…）。每個診斷附上它標示的程式碼（3 行以內），並要求替換呼叫時保留原本的引數：只給行號時，模型常寫出少了引數的呼叫（例如 CA1849 的 `File.WriteAllLinesAsync(lines, token)` 漏掉 `path`）。

- 規則已經直接產生修正方式的診斷（見 [Roslyn 規則](rules.md#修正方式)）不交給模型。
- 所有診斷都有規則提供的修正方式、且沒有開啟額外問題時，不呼叫模型。

模型的輸出不直接採用：

| 檢查 | 做法 |
| --- | --- |
| 格式 | Ollama 結構化輸出，JSON Schema 依診斷數量產生：建議數量必須等於診斷數、代號只能是 D1～DN |
| 長度 | 輸出上限 1,500 token（避免結構化輸出偶爾不停輸出空白而逾時）；程式碼超過 24,000 字元不送給模型（context 16,384 token；實測 C# 約 4 個字元一個 token） |
| 用語 | 模型常混用中國大陸用語與簡體字，輸出後先把簡體字轉成繁體字，再統一換成台灣用語（例如類型→型別、表達式→運算式、上下文→前後文、依賴注入→相依性注入） |
| 程式碼 | 建議中的程式碼片段（程式碼區塊、行內程式碼）以 Roslyn 在建議所在的位置推測繫結（不執行程式碼），一定無法編譯時不採用：以 `new` 建立抽象類別、介面或靜態類別（例如 `new DbParameter()`），或呼叫 .NET 型別沒有的方法、成員（例如 `DbParameterCollection.AddWithValue`）。診斷的建議整個不採用（診斷與引用仍保留），AI 額外問題只移除建議；`summary` 會註明略過的數量。型別無法解析、型別定義在使用者的程式碼中、檔案有無法解析的 `using`（可能有擴充方法）、名稱與參考的 .NET 程式庫或 Dapper、EF Core 的擴充方法相同時，視為沒有問題。重放過去評估的 4,933 個建議，738 個含有程式碼，不採用 6 個，都是真正無法編譯的寫法 |
| 失敗 | 逾時、連不上或格式錯誤時，仍回傳 Roslyn 的結果，並在 `summary` 註明 |

## 官方文件片段的找法

每次最多送出 6 個片段：先放診斷引用的片段，再補上「相關規範」。開啟 AI 額外問題時，最後再加上最多 2 個「LLM 挑選的規範」，見[下一節](#llm-挑選的規範)。

相關規範**不直接拿程式碼檢索**。程式碼與規範文字的寫法差異很大，正確的章節很少排進前幾名。做法是：

1. 由 Roslyn 語法樹找出程式碼中的結構，轉成規範用語的查詢，例如：
   - 方法 → 「give methods names that are verbs」
   - Boolean 屬性 → 「name Boolean properties with an affirmative phrase」
   - `throw` → 「Use specific exception types」
   - `.Result`、`.Wait()`、`Task.WaitAll`／`WaitAny`、`GetResult()` → 「use await instead of Task.Wait or Task.Result」
   - 用到 EF Core，且在迴圈中逐筆載入資料（巢狀 `foreach` 走訪迴圈變數的導覽屬性、在迴圈內執行查詢，或讀取迴圈變數的參考導覽屬性如 `invoice.Customer.Name`；已用 `Include` 載入的屬性、方法呼叫與 `Length`／`Value` 等值的成員不算）→ 「Load related entities eagerly when possible」「Beware of lazy loading」（N+1 查詢）
   - 平行迴圈（`Parallel.For`／`ForEach`／`ForEachAsync`／`Invoke`、PLINQ `ForAll`）的委派寫入外部的變數、欄位或集合 → 「Avoid writing to shared memory locations」「Avoid calls to non-thread-safe methods」，呼叫 `Add` 等集合方法時再加上「use the concurrent collection classes」（以 `lock` 保護、`Interlocked`、`Concurrent` 集合、依索引寫入陣列不算）
   - 在 `lock` 外修改 static 欄位 → `++`、`+=` 時「Race condition: … use Interlocked.Increment」，在 static 方法中修改時「Avoid providing static methods that alter static state」，在實例方法中修改（例如對 static `List` 呼叫 `Add`）時「Make static data thread safe by default」（static 建構函式、`[ThreadStatic]` 欄位、`Concurrent` 集合不算）
   - 類別持有快取（`IDistributedCache`、`HybridCache`、`IMemoryCache`、Redis 的 `IDatabase`），方法寫入資料（`SaveChanges`、`ExecuteUpdate`、`ExecuteNonQuery`、Dapper 的 `Execute` 等），卻沒有移除或更新快取 → 「When the underlying data for a cache entry changes before it expires, remove the entry explicitly」（呼叫同一個類別中會移除快取的方法也算）
   - Controller 沒有 `[Authorize]`，或有 `[AllowAnonymous]` → 「Apply the [Authorize] attribute to a controller or action」
   - 以串接或插值組合的 SQL 指令 → 「Use parameterized commands to guard against SQL injection attacks」（依 SQL 的結構判斷，例如 `SELECT 欄位 FROM`、`UPDATE … SET`；EF Core 會把插值轉成參數的 `FromSql` 等方法不算）
2. 知識庫以規範條目切塊，所以每個查詢都對應一條規範。例如列舉分成「單數名稱」「不加 Enum 尾碼」「列舉值不加前置詞」「`[Flags]` 用複數」各一個查詢。
3. 特殊情況：
   - 基底型別尾碼依繼承鏈判斷（例如繼承 `MemoryStream` 也算 `Stream`）。
   - 實作 `IDictionary` 或 `IEnumerable`／`ICollection`／`IList` 的型別，另外查詢 `Dictionary`／`Collection` 尾碼；只看語法、看不到繼承鏈，因此繼承常見的 BCL 集合類別（例如 `Collection<T>`、`List<T>`、`Dictionary<TKey, TValue>`）也算。`Queue`、`Stack`、`HashSet` 不列入。
   - 列舉只在名稱有對應特徵時（例如以 `Flags` 或 `Enum` 結尾），才查詢尾碼與列舉值前置詞。
4. 每個查詢只取第 1 名（取前 2 名時，第 2 名常是同一章節中相鄰但無關的條目，造成誤報），以 RRF 合併（最多 10 個查詢），同一章節最多保留 2 個片段。
5. 只在規則類型為 `DesignGuideline`、`CodingStyle` 的文件內檢索：`AnalyzerRule`（CA／IDE 規則頁）由分析器檢查、引用已隨診斷提供，不放進相關規範。Review 指定 `targetFramework` 時，排除最低適用版本比它新的文件（例如 net8.0 不參考 HybridCache）。
6. 找不到可辨識的結構時，才以程式碼內容檢索。

用 `POST /api/reviews?debug=true` 可以看到實際送出的片段，見 [API：除錯資訊](api.md#除錯資訊debugtrue)。

### LLM 挑選的規範

規則查詢只涵蓋寫好的寫法。開啟 `Ollama:AllowAdditionalFindings`（且 `Ollama:SelectGuidelines=true`，預設）時，另外由 LLM 讀程式碼挑選可能違反的規範，各取第一名，加在相關規範之後（不取代，最多 2 個）：

1. **重新排序**：LLM 以規範的口吻寫出最多 3 個可能的問題（例如「Prefer Select projection over materializing entities」），每個問題檢索 10 個候選片段，再由 LLM 從所有候選中挑出程式碼最可能違反的一段。
2. **章節目錄**：把知識庫的章節目錄（約 240 個「文件 › 章節」）交給 LLM，挑出程式碼最可能違反的章節與問題描述，再以問題描述在該章節內找出最接近的片段。

- 不直接採用 LLM 問題描述的檢索結果：bge-m3 的向量檢索對改寫過的說法排序不準，例如「Select projection」的前 3 名沒有「Project only properties you need」。規則查詢有效，是因為查詢直接使用規範原文。
- 兩種方式補到的寫法不同：重新排序補到 EF Core 投影、service locator、例外訊息外洩；章節目錄補到 DbContext 平行查詢、非同步 DI factory。
- 只在官方建議與程式碼風格文件內挑選，並依 `targetFramework` 排除版本不適用的文件；兩種方式依序執行（檢索共用同一個 DbContext）。
- 每次 Review 多 3 次 LLM 呼叫，挑到的片段也各多一次規範檢查；任一步驟失敗時只略過該方式。
- 除錯資訊中，這些片段的 `source` 為 `Selected`。
- 原型實驗與評估結果見 [Review 評估](review-evaluation.md#由-llm-挑選規範2026-12-02)。

## 額外問題（規範檢查）

開啟 `Ollama:AllowAdditionalFindings` 後，預設使用**獨立的規範檢查**（`Ollama:SeparateGuidelineCheck=true`）：

- 主要呼叫只寫診斷的改善建議。
- 再對每個官方片段（最多 `MaxGuidelineChecks` 個，預設 8：相關規範 6 個加上 LLM 挑選的 2 個）各呼叫一次，只問「程式碼是否違反這段規範」，並要求模型附上規範原文。
- 每次檢查都附上 Roslyn 解析出的宣告清單（行號、種類、名稱與型別），要求模型逐一判斷規範適用的每個名稱，避免只看第一個名稱就停下。
- 規範講的是程式寫法而不是名稱時（例如 SQL 命令或檔案路徑怎麼組），要檢查對應的敘述、運算式與 attribute，即使用的 API 和規範範例不同（例如規範以 ADO.NET 為例，程式碼用 EF Core 的 `FromSqlRaw`）。
- 官方文件是在說明安全性或效能的做法、而不是寫成 DO／DO NOT 規則時（例如 EF Core 的延遲載入、ASP.NET Core 的 `[Authorize]`），把這個做法當成規則來檢查。
- 片段是 EF Core 的 eager／lazy loading 規範時，另外附上 Roslyn 找到的「每個項目各讀一次資料」的迴圈行號（`Focus`）；片段是執行緒的規範時，附上寫入共用狀態的行號（平行迴圈中的寫入，或在 `lock` 外修改 static 欄位）；片段是快取的「Remove cache entries by key」時，附上寫入資料、但沒有移除快取的行號；片段是 EF Core 的「Use indexes properly」時，附上 `Where` 條件中對欄位做運算後再比較的行號；片段是「Wait for multiple tasks to complete」時，附上迴圈中逐一 `await` 並使用結果的呼叫。說明這段規範是因為哪幾行被選中；只陳述程式碼結構，是否違反仍由模型依片段判斷。`Focus` 標明不是規範原文、不可當成 `quote`：模型曾引用它，被驗證器以「規範原文不符」捨棄。
- 判斷名稱時，模型要先把名稱拆成單字並標註詞性（例如 `SendInvoice` → 動詞＋名詞＝動詞片語），再依拆字結果判斷；規範允許多種形式時（例如「名詞、名詞片語或形容詞」），符合任一種就算符合。
- 單一片段的檢查失敗時，只略過那一段。

`SeparateGuidelineCheck` 設為 `false` 時，改回在同一次呼叫中一併找問題（誤報明顯較多，見 [Review 評估](review-evaluation.md#模型比較2026-11-24)）。

## 額外問題的驗證

每項額外問題都要通過以下驗證才會採用：

| 驗證 | 不採用的情況 |
| --- | --- |
| 行號 | 超出程式碼範圍，或與 Roslyn 診斷的行重疊（避免把診斷換句話說再提一次）。例外：同一行只有 Info 等級的風格診斷（例如 `RL2003` 的 `var`），而問題引用的官方文件與診斷不同時，是另一個問題，仍會採用（例如同一行的 SQL Injection） |
| Roslyn 負責的慣例 | 說法屬於 Roslyn 規則確定性檢查的慣例：ConfigureAwait（`CA2007`）、`var` 與明確型別（`RL2003`、`RL2004`）、註解放在單獨一行（`RL2010`）、語言關鍵字（`RL2001`）、一行只宣告一個變數（`RL2009`）。是否回報已由 Roslyn 決定；Roslyn 沒回報（例如型別無法解析）時，模型補上的說法同樣無法確認。提到 `.Result`、`.Wait()` 阻塞等待的說法是另一個問題，仍會採用 |
| 命名大小寫 | 談 PascalCase、camelCase 等大小寫的問題。大小寫已由 `RL1001`～`RL1006` 確定性檢查，沒有對應的診斷就代表識別碼沒有問題（模型常把已經正確的名稱說成錯的）。縮寫、動詞、複數、前置詞等需要語意判斷的命名問題仍會採用 |
| 規範原文 | 附上的原文不在引用的官方片段中（以單字比對，容許 Markdown 連結與標點的差異；至少 4 個單字、80% 以上出現在片段中） |
| 與宣告矛盾 | 對名稱的說法與 Roslyn 的宣告資訊矛盾，見下表 |
| 廣為接受的縮寫 | 說名稱使用縮寫，但點名的單字都是 .NET API 本身就在使用的縮寫（`Html`、`Xml`、`Id`、`Sms`、`Db` 等） |

「與宣告矛盾」的情況（說法沒有寫出名稱時，改用規範檢查回報的 `identifier` 判斷點名的宣告）：

| 模型的說法 | 實際的宣告 |
| --- | --- |
| `[Flags]` 列舉應使用複數 | 名稱已經是複數 |
| 一般列舉應使用單數 | 名稱已經是單數 |
| 非 `[Flags]` 列舉是位元欄位，應使用複數 | 列舉沒有 `[Flags]` |
| 缺少 `Async`／`Attribute`／`EventArgs`／`Exception` 等尾碼 | 名稱已經有該尾碼（基底型別依繼承鏈判斷） |
| 事件名稱不是動詞 | 名稱已使用 -ed／-ing |
| 布林屬性是動詞片語，或不是名詞／形容詞 | 名稱以 `Is`／`Can`／`Has`／`Should`／`Supports`／`Allows` 開頭的肯定說法（後面接 `Not`／`No`／`Never` 的否定說法不算；提到「否定」的說法仍會採用） |
| 介面名稱應使用形容詞片語 | 規範同樣允許名詞（說名稱是動詞的仍會採用；「動詞轉名詞」仍算是在說名詞） |
| 方法名稱應為動詞 | 方法是 ASP.NET Core Controller 的 action（public、非 static、沒有 `[NonAction]`）：action 名稱對應路由與 View，官方文件以 `Index`、`Details`、`Edit` 命名 |
| 方法名稱應為動詞 | 方法是事件處理常式（參數為 `object sender` 與 `XxxEventArgs e`）：名稱依事件命名（例如 `OnImportClicked`、`SaveButton_Click`） |
| 參數名稱太籠統 | `value`、`item`、`key`、`input`、`id`、`message`、`buffer`、`path`、`to` 等 .NET 官方 API 慣用的名稱（例如 `Exception(string message)`、`Stream.Read(byte[] buffer, ...)`、`File.ReadAllText(string path)`、`MailMessage(string from, string to)`；`id` 依 ASP.NET Core 官方文件 Controller 動作的寫法） |
| 參數依型別命名 | 名稱不像它的型別（例如 `string message`） |
| 參數名稱太籠統 | 集合型別的參數以元素的複數命名（例如 `this IServiceCollection services`，官方擴充方法與範本都以 `services` 命名） |
| 名稱的種類講錯（例如說「類別名稱」） | 點名的識別碼其實是另一種宣告（例如方法 `CountWords`） |
| 布林屬性應使用肯定說法 | 點名的屬性不是 `bool`（例如 `DateTime? ExpiresAt`）；名稱像布林的（例如 `string IsActive`）仍會採用 |
| 名稱語序不好讀 | 建議的名稱只是把單字換順序，而原本名稱不是以形容詞結尾（例如 `ShipmentStatus` → `StatusShipment`）；`AlignmentHorizontal` → `HorizontalAlignment` 仍會採用 |
| Controller 或 action 應加上 `[Authorize]` | 已經要求授權：Controller 或 action 有 `[Authorize]`，而且兩者都沒有 `[AllowAnonymous]`（提到 `Roles`、`Policy` 的說法仍會採用） |
| 方法或參數的名稱不好（太籠統、依型別命名、不是動詞、缺少 `Async` 尾碼等） | 名稱不是作者自己取的，或不適用 API 的命名規範：lambda 參數（例如 EF Core 設定的 `x => x.Name`）、override／明確介面實作的方法與其參數（例如 `OnModelCreating(ModelBuilder modelBuilder)`）、程式進入點的 `Main` 與 `args`（含頂層陳述式），以及由測試框架呼叫的方法（`[Fact]`、`[Test]`、`[OneTimeSetUp]` 等） |
| 類別名稱應為名詞（說它是動詞片語） | 名稱的最後一個字是常見的名詞結尾（`Response`、`Request`、`ViewModel`、`Dto`、`Command`、`Handler`、`Tests` 等），整個名稱就是名詞片語（例如 `DeleteItemResponse`） |
| 不應攔截一般例外 | 這幾行的 `catch` 區塊會重新丟出（`throw;`），沒有吞掉例外，CA1031 也不回報 |
| 應使用更具體的例外 | 這幾行丟出的已是特定的例外（例如物件狀態不對時的 `InvalidOperationException`）；程式碼慣例針對的是丟出 `Exception`、`SystemException`、`ApplicationException` |
| 衍生類別應以基底名稱結尾 | 只實作介面，或基底是以 `Base` 開頭、整個分層共用的超型別（例如 `Device : BaseEntity`）；基底是 `XxxBase` 時，名稱以 `Xxx` 或複數 `Xxxs` 結尾都算（例如 `CreateItemTests : TestBase`）；`BackgroundService` 的衍生類別以 `Worker` 結尾也算（官方 Worker Service 範本的類別就叫 `Worker`） |

通過驗證的問題：

- 引用的 E 代號必須真的存在，且建議內容與片段的 bge-m3 相似度至少 0.47（以 11 組配對校正）。通過的歸為 `GuidelineSupported`，沒有有效引用的歸為 `NeedsHumanReview`。
- 嚴重程度最高只到 Warning（官方建議不等於編譯錯誤）。
- **合併重複的問題**：規範檢查對每個片段各問一次模型，同一段程式碼同時違反兩個相關的片段時會各回報一次（例如 N+1 同時對到 Efficient Querying 的「Load related entities eagerly」與「Beware of lazy loading」）。符合以下條件時合併為一項，保留有官方佐證、嚴重程度較高的說法，行號取兩者的範圍，**引用全部保留**；摘要會註明「已合併重複的 AI 建議 N 項」：
  - 行號範圍幾乎相同（重疊的行數至少是合併後的一半）。整個方法的「過度平行化」和其中一行的「寫入共享記憶體」雖然引用同一份文件，仍是兩個問題。
  - 點名同一個程式碼元素（規範檢查回報的 `identifier`，或訊息中以引號標出的名稱，例如 `CalcTtl` 與其中的 `Ttl`）；沒有點名時，看是否引用同一份文件。
  - 兩邊點名的是不同的識別字時不合併，例如同一行的參數 `qty` 和 `prc`。
  - 行號不重疊，但**引用同一段規範**、中間最多隔 2 行，而且沒有點名不同的識別字（這裡名稱要完全相同）：例如 N+1 的 lazy loading 規範分別點出第 8 行讀取客戶與第 11 行在迴圈內查詢訂單。相鄰兩行的列舉值 `ClrRed` 與 `ClrGreen`、屬性 `Expires` 與 `ExpiresAt` 不合併。
  - 合併後範圍變大，可能又和其他建議符合上述條件（第 8～11 行與 eager loading 的第 9～13 行重疊一半），所以重複比對到沒有可合併的為止。

  以 PR #100 的兩輪評估結果（1,710 次 Review）模擬：AI 建議從 1,139 項減為 935 項，評估結果（找到、誤報）沒有任何改變。加上「同一段規範、相鄰的行」之後再合併 78 項，評估結果仍然沒有改變。

## 為什麼額外問題預設關閉

- 找到率已達計畫目標：最新評估 79.6%（目標 ≥ 60%，非驗證的 100 段為 88.2%），但調整完成後才撰寫的驗證案例只有 38.9%。
- 誤報率超過目標：兩輪平均 7.3%（目標 ≤ 5%）。非驗證的 101 段乾淨程式碼為 2.8%，但多條驗證規則是看過評估的誤報後才加入的；乾淨驗證案例的誤報率為 18.3%。
- 耗時較長：開啟後 Review 平均約 15 秒，不開啟約 0.8 秒（見[效能量測](performance.md)）。

開啟後找到的問題大多正確，但不能當成「沒有問題」的依據；改善建議本身也可能有錯，請當成參考。詳細數字見 [Review 評估](review-evaluation.md)。
