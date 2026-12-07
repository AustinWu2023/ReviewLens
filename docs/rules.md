# Roslyn 規則

ReviewLens 的 Finding 都來自 Roslyn 可以確認的診斷（`source: RoslynConfirmed`），共有三個來源。每個診斷都會依規則編號，找出對應的官方文件段落作為引用。

## 規則來源

| 來源 | 規則 | 說明 |
| --- | --- | --- |
| C# 編譯器 | `CSxxxx` | 語法錯誤與編譯器警告 |
| 官方分析器 | `CAxxxx` | Microsoft.CodeAnalysis.NetAnalyzers 的 Warning 以上規則，另外啟用知識庫有文件的 CA1001、CA1031、CA1816、CA1849、CA2000、CA2002、CA2100、CA3001、CA3003、CA3006（Warning）與 CA2007（Info，主要適用於類別庫），見[注入類漏洞](#注入類漏洞) |
| ReviewLens 規則 | `RLxxxx` | 官方分析器沒有涵蓋、但知識庫有對應官方文件的規範，見下方各表 |

規則的嚴重程度可以用一起提交的 `.editorconfig` 調整（例如 `dotnet_diagnostic.CA2007.severity = none`），或以 `.csproj` 的 `NoWarn` 關閉，見 README 的[專案設定](../README.md#專案設定projectfileeditorconfig)。

編譯器診斷的例外：

- 單檔分析時，因缺少其他檔案而必然出現的錯誤（例如 CS0246 找不到型別）會略過，並在 `summary` 註明略過幾項。
- 型別無法解析的連帶錯誤也會略過：錯誤所在的陳述式或成員用到了無法解析的型別（例如繼承其他檔案的 `BaseEntity` 後存取 `Id`、EF Core 設定的 `HasConversion` 因型別不明而無法選擇多載）。只看錯誤所在的陳述式或成員，同一個類別中與其他檔案無關的錯誤仍會回報。
- 有頂層陳述式的檔案（`Program.cs`）以可執行檔編譯，不會出現 CS8805。
- 含有測試方法（`[Fact]`、`[Test]`、`[TestMethod]` 等）的類別不回報 `CA2007`：ConfigureAwait 主要針對類別庫，xUnit 也建議測試不要呼叫 `ConfigureAwait(false)`（xUnit1030）。
- Source Generator 產生實作的 partial 成員（例如 `[GeneratedRegex]`、`[LibraryImport]`、`[LoggerMessage]` 的 CS8795）也會略過。
- 新版 C# 編譯器已不再回報 CS1998（async 方法沒有 await），因此這類情況不會出現在結果中。

## 非同步與命名（RL0001、RL1001～RL1008）

| 規則 | 嚴重程度 | 檢查內容 | 不回報的情況 |
| --- | --- | --- | --- |
| `RL0001` | Warning | `async void` 方法 | 事件處理常式 |
| `RL1001` | Warning | 介面名稱沒有 `I` 前置詞 | — |
| `RL1002` | Warning | 型別名稱不是 PascalCase | — |
| `RL1003` | Warning | 方法、屬性、事件名稱不是 PascalCase | 覆寫、明確介面實作、建構子與運算子、編譯器產生的名稱（頂層陳述式的 `<Main>$`）；測試方法（`[Fact]`、`[Theory]`、`[Test]`、`[TestCase]`、`[TestMethod]`）依[單元測試最佳做法](https://learn.microsoft.com/dotnet/core/testing/unit-testing-best-practices#follow-test-naming-standards)以「受測方法_情境_預期行為」命名，底線不回報 |
| `RL1004` | Warning | 參數名稱不是 camelCase | 名稱為 `_` |
| `RL1005` | Warning | public／protected 欄位與常數不是 PascalCase，或加了前置詞（設計指南） | — |
| `RL1006` | Info | 私有／內部欄位不是 `_camelCase`、static 不是 `s_`、thread static 不是 `t_`、常數不是 PascalCase | 自動屬性的支援欄位、列舉成員 |
| `RL1007` | Warning | 同一型別中同時有屬性 `X` 與方法 `GetX`（設計指南 Names of Properties：通常代表屬性其實應該是方法） | 索引子、覆寫、明確介面實作 |
| `RL1008` | Warning | 匈牙利命名法（設計指南 Word Choice）：參數、區域變數與欄位的小寫前置詞與宣告型別對得上，例如 `int iWeight`、`bool bExpress`、`string strName`、`decimal dRate` | 前置詞與型別對不上（例如 `string iPhone`，交給 AI 判斷）、覆寫、明確介面實作、P/Invoke 的參數 |

`RL1006` 依據的是 C# 識別碼命名慣例，這是 dotnet/docs 與 .NET Runtime 團隊的慣例，各團隊可以採用不同慣例，因此列為 Info。

## 程式碼慣例（RL2001～RL2011）

依據 [C# 程式碼慣例](https://learn.microsoft.com/dotnet/csharp/fundamentals/coding-style/coding-conventions)。這份文件同樣是 dotnet/docs 團隊的慣例，因此風格類規則列為 Info；可能造成執行階段錯誤或效能問題的列為 Warning。

| 規則 | 嚴重程度 | 檢查內容 | 不回報的情況 |
| --- | --- | --- | --- |
| `RL2001` | Info | 使用語言關鍵字（`int`、`string`），而不是 `Int32`、`System.String` | `using` 別名、`nameof`、XML 文件註解；`IntPtr`／`UIntPtr`（Interop 常用） |
| `RL2002` | Info | 宣告使用 `uint`、`ulong`、`ushort` | 覆寫、介面實作、`extern`／`DllImport` 方法、`StructLayout` 結構 |
| `RL2003` | Info | 型別無法從右側看出時使用 `var`（文件只認 `new`、明確轉型與常值） | 匿名型別、LINQ 查詢結果、`for` 迴圈變數、無法解析的型別 |
| `RL2004` | Info | `foreach` 的迴圈變數使用 `var` | 匿名型別 |
| `RL2005` | Warning | 比較時使用 `&`、`\|`（不會短路） | 兩邊都不是比較運算（例如刻意兩邊都要執行的 `StepOne() & StepTwo()`）、整數的位元運算 |
| `RL2006` | Info | `try-finally` 的 `finally` 只呼叫區域變數的 `Dispose`，應改用 `using` | 有 `catch`、`finally` 還有其他程式碼、處置的是欄位 |
| `RL2007` | Info | 以 `+` 串接字串常值與其他值，應改用字串插值 | 全部是常數的串接（例如把長字串拆成多行）；組合 SQL 指令的串接；與注入類診斷同一行的串接 |
| `RL2008` | Warning | 在迴圈中以 `s += x` 或 `s = s + x` 累加字串，應改用 `StringBuilder` | 在迴圈內宣告的變數（每次都重新開始） |
| `RL2009` | Info | 同一行宣告多個變數或欄位 | `for` 迴圈的初始化、分成多行的宣告 |
| `RL2010` | Info | 註解放在程式碼同一行的後面 | XML 文件註解、前置處理指示詞後的註解 |
| `RL2011` | Info | 自訂委派型別，應改用 `Func<>`／`Action<>` | 參數有 `ref`／`out`／`in`／`params`、指標、超過 16 個參數、`UnmanagedFunctionPointer` |

直接 catch `Exception` 由官方的 CA1031 回報。需要語意判斷的慣例（例如不使用縮寫）不在規則範圍內，由選用的 [AI 規範檢查](llm-review.md#額外問題規範檢查)處理。

## DbContext 生命週期與相依性注入（RL3001～RL3005）

依據 .NET 的[服務生命週期](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection/service-lifetimes)、[相依性注入指引](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection/guidelines)、[在 BackgroundService 使用 scoped 服務](https://learn.microsoft.com/dotnet/core/extensions/scoped-service)、EF Core 的 [DbContext 生命週期](https://learn.microsoft.com/ef/core/dbcontext-configuration/)與 ASP.NET Core 的[撰寫自訂 middleware](https://learn.microsoft.com/aspnet/core/fundamentals/middleware/write)。違反時會在執行階段讓 `DbContext` 被多個請求或執行緒共用（狀態錯誤、並行存取例外），因此都列為 Warning。

| 規則 | 嚴重程度 | 檢查內容 | 不回報的情況 |
| --- | --- | --- | --- |
| `RL3001` | Warning | 繼承 `BackgroundService` 或實作 `IHostedService` 的類別從建構子注入 `DbContext`（hosted service 註冊為 singleton） | 注入 `IServiceScopeFactory`、`IDbContextFactory<T>`；一般類別 |
| `RL3002` | Warning | 傳統 middleware（建構子有 `RequestDelegate`、有 `Invoke`／`InvokeAsync`）從建構子注入 `DbContext`（middleware 只建構一次） | `DbContext` 放在 `InvokeAsync` 的參數；實作 `IMiddleware` 的 middleware（由 DI 依註冊的生命週期建立） |
| `RL3003` | Warning | `AddDbContext` 的 `contextLifetime` 為 `ServiceLifetime.Singleton`，或以 `AddSingleton<XxxDbContext>()` 註冊 | `optionsLifetime` 為 singleton；預設的 scoped |
| `RL3004` | Warning | 設定服務時對 `builder.Services` 或 `IServiceCollection` 參數（`ConfigureServices`、`AddXxx(this IServiceCollection services)`）呼叫 `BuildServiceProvider()` | 對區域變數呼叫（例如主控台程式 `new ServiceCollection()` 之後建立容器） |
| `RL3005` | Warning | `static` 的 `DbContext` 欄位或屬性 | 執行個體成員 |

- 單檔分析時，使用者的 `DbContext` 衍生類別通常定義在別的檔案、無法解析，因此依名稱判斷：名稱以 `DbContext` 結尾，或檔案有 `using Microsoft.EntityFrameworkCore` 且名稱以 `Context` 結尾；型別能解析時則確認是否繼承 `Microsoft.EntityFrameworkCore.DbContext`。
- 只檢查 `DbContext`：其他自訂服務註冊為 scoped 還是 singleton 寫在 `Program.cs` 等其他檔案，單檔分析看不到。
- 同時對同一個 `DbContext` 執行多個查詢（例如 `Task.WhenAll`）需要追蹤變數的來源，目前不檢查。

## 授權（RL4001）

依據 ASP.NET Core [MVC 簡單授權](https://learn.microsoft.com/aspnet/core/mvc/security/authorization/simple)的 Warning：「If you combine `[AllowAnonymous]` and one or more `[Authorize]` attributes, the `[Authorize]` attributes are ignored.」

| 規則 | 嚴重程度 | 檢查內容 | 不回報的情況 |
| --- | --- | --- | --- |
| `RL4001` | Warning | Controller 加了 `[AllowAnonymous]`，Controller 本身或其中 action 的 `[Authorize]`；同一個 action 同時有 `[AllowAnonymous]` 與 `[Authorize]` | Controller 加 `[Authorize]`、個別 action（例如 `Login`）加 `[AllowAnonymous]`：這是文件說明的用法 |

這個組合已由規則確定性回報，因此不再把授權規範送給 AI 規範檢查重述。

## 快取（RL5001）

依據 ASP.NET Core [記憶體快取](https://learn.microsoft.com/aspnet/core/performance/caching/memory)：「A cached item set with only a sliding expiration is at risk of never expiring.」

| 規則 | 嚴重程度 | 檢查內容 | 不回報的情況 |
| --- | --- | --- | --- |
| `RL5001` | Warning | 同一個快取項目或選項物件設定了 `SlidingExpiration`（含 `SetSlidingExpiration`），卻沒有設定 `AbsoluteExpiration`／`AbsoluteExpirationRelativeToNow`（含 `SetAbsoluteExpiration`） | 同時設定了絕對期限；`DistributedCacheEntryOptions`（分散式快取，文件沒有這項要求） |

- 只看同一個成員中的設定（例如 `GetOrCreate` 的 `entry`、`new MemoryCacheEntryOptions()` 的串接呼叫或物件初始設定式）；在 DI 設定預設選項等其他檔案中的設定看不到。
- 更新資料後沒有移除或更新快取，沒有確定性的規則，由選用的 AI 規範檢查處理，依據 [HybridCache](https://learn.microsoft.com/aspnet/core/performance/caching/hybrid) 的「Remove cache entries by key」，見[官方文件片段的找法](llm-review.md#官方文件片段的找法)。
- Redis 與資料庫整體的一致性策略（交易、先寫資料庫還是先刪快取、多個實例之間的同步）需要執行期與架構資訊，官方 .NET 文件也沒有涵蓋，不在範圍內。Azure Architecture Center 的 Cache-Aside 模式不在公開的 GitHub repo，不列入知識庫。

## 修正方式

- `RL1001`～`RL1008`、`RL2001`～`RL2011`、`RL3001`～`RL3005`、`RL4001` 與 `RL5001` 的修正方式是機械式的（例如 `var` 改為明確型別、`"Hello, " + name` 改為 `$"Hello, {name}"`、static 欄位 `instanceCount` 改為 `s_instanceCount`），由規則直接產生 `suggestion`，**不交給模型**：結果固定，也不會因為診斷變多而拖慢 Review。`summary` 會註明有幾項由規則提供。
- `RL1001`～`RL1006` 的新名稱只轉換大小寫、底線與前置詞，不改變單字：`user_service` → `UserService`、`MAX_ATTEMPTS` → `MaxAttempts`、參數 `OrderId` → `orderId`、`m_total` → `_total`、開頭的縮寫整段轉小寫（`IOStream` → `ioStream`）。轉換後不是合法識別碼或變成關鍵字時（例如參數 `Class` → `class`），改由 LLM 撰寫建議。
- 其他診斷的修正方式由 LLM 撰寫，見 [LLM 改善建議](llm-review.md)。

## 注入類漏洞

| 規則 | 檢查內容 | 備註 |
| --- | --- | --- |
| `CA2100` | SQL 命令字串（例如 `DbCommand.CommandText`）包含非常數的值 | 依語法判斷，不需要知道資料來源 |
| `CA3001` | 外部輸入流入 SQL 命令 | 以資料流追蹤，例如 Controller 的參數 |
| `CA3003` | 外部輸入流入檔案路徑 | 同上 |
| `CA3006` | 外部輸入流入程序命令 | 同上 |

- 這些診斷的那一行，`RL2007` 不會建議改用字串插值：插值一樣會把外部輸入直接放進 SQL、路徑或命令，應改用參數化命令或驗證輸入。組合 SQL 指令的串接（例如 `"SELECT * FROM Users WHERE Name = '" + name + "'"`）即使沒有觸發 CA2100，也不會建議改用插值。
- Roslyn 抓不到的寫法（例如 EF Core 的 `FromSqlRaw`、Dapper 的 `Query`）由選用的 AI 規範檢查處理，依據是 [Secure Data Access](https://learn.microsoft.com/dotnet/framework/data/adonet/secure-data-access) 的「Parameterized Commands and SQL Injection」，見[官方文件片段的找法](llm-review.md#官方文件片段的找法)。
- 權限相關的官方規則（例如 CA5391 防偽 token、CA5395 HttpVerb）在單檔分析下不會觸發。`[AllowAnonymous]` 讓 `[Authorize]` 失效由 [`RL4001`](#授權rl4001) 回報；Controller 沒有 `[Authorize]` 等其他授權寫法由選用的 AI 規範檢查處理，依據 ASP.NET Core 官方的 MVC 授權文件。

## 執行緒

| 規則 | 檢查內容 | 備註 |
| --- | --- | --- |
| `CA2002` | 鎖定識別不明確的物件：`lock (this)`、`lock (typeof(...))`、`lock ("...")` 等 | 其他程式碼可能鎖定同一個物件而造成死結；鎖定專用的私有物件（例如 `System.Threading.Lock`）不回報 |
| `SYSLIB0006` | 呼叫 `Thread.Abort` | 編譯器的過時 API 警告；管理執行緒的最佳做法也要求不要用 `Thread.Abort` 結束其他執行緒 |

- 一般的競爭問題沒有官方的 Roslyn 規則，由選用的 AI 規範檢查處理：平行迴圈（`Parallel.For`／`ForEach`、PLINQ `ForAll`）的委派寫入外部的變數或集合，依據[平行程式設計的潛在問題](https://learn.microsoft.com/dotnet/standard/parallel-programming/potential-pitfalls-in-data-and-task-parallelism)與[執行緒安全的集合](https://learn.microsoft.com/dotnet/standard/collections/thread-safe/)；在 `lock` 外修改 static 欄位，依據[管理執行緒的最佳做法](https://learn.microsoft.com/dotnet/standard/threading/managed-threading-best-practices)。見[官方文件片段的找法](llm-review.md#官方文件片段的找法)。
- 單檔分析看不到程式實際怎麼被多執行緒呼叫，只能指出這些常見的寫法；跨檔案的共用狀態、死結的鎖定順序等不在範圍內。

## 官方文件引用

1. 由規則編號決定文件：CA／IDE 規則找知識庫中 `ruleId` 相同的規則頁（來自白名單 [`sources.json`](../datasets/microsoft-docs/sources.json)，匯入時存進資料庫），RL 規則依規則本身指定的設計指南或慣例文件。
2. 在這幾份文件內檢索最相關的段落，作為 Finding 的 `references`。
3. 沒有對應文件的診斷（例如 CS 編譯器警告）不附引用。
