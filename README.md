# ReviewLens

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/overview-dark.svg">
    <img src="docs/images/overview-light.svg" width="900" alt="ReviewLens 運作概念：C# 原始碼經 Roslyn 靜態分析，並從 dotnet/docs 官方文件檢索相關規範，再由本機 LLM 產生附官方引用的 Code Review 報告；證據不足時標示需要人工確認。">
  </picture>
</p>

以 Microsoft 官方 .NET 文件為知識來源，結合 Roslyn 靜態分析與本機 LLM（Ollama）的 **C# AI Code Review 系統**。所有元件都可以在本機執行，程式碼不需要送到外部服務。

> **開發狀態：Phase 1～4 完成，Phase 5（測試與交付）進行中。目前一次只能 Review 一個 C# 檔案，見[限制](#限制)。**
> API、Swagger、PostgreSQL + pgvector（EF Core 儲存、bge-m3 語意檢索，Top-5 命中率 100%）、Roslyn 靜態分析（附官方文件引用）、本機 LLM（qwen3.6:35b-a3b）改善建議與規範檢查、CI 都已就緒；摘要只由 Roslyn 已確認診斷產生，LLM 輸出會先驗證行號與引用才採用（依設計，不預填假資料）。詳見 [Roadmap](#roadmap)。

---

## 目錄

- [功能目標](#功能目標)
- [技術棧](#技術棧)
- [架構](#架構)
- [快速開始](#快速開始)
- [API 一覽](#api-一覽)
- [專案結構](#專案結構)
- [測試](#測試)
- [開發流程](#開發流程)
- [限制](#限制)
- [Roadmap](#roadmap)
- [未來改善方向](#未來改善方向)
- [知識來源與授權](#知識來源與授權)

---

## 功能目標

1. 從官方 GitHub Repository [`dotnet/docs`](https://github.com/dotnet/docs) 匯入經挑選的 Markdown 文件，建立可追溯來源的 RAG 知識庫（**不爬取網站**）。
2. 對提交的 C# 原始碼執行 Roslyn 靜態分析。
3. 依程式碼與分析結果檢索相關的官方規範。
4. 透過本機 Ollama LLM 產生 Code Review 建議。
5. 回傳問題類型、嚴重程度、行號、原因、改善建議，以及官方文件引用。
6. 找不到足夠依據時，標示「需要人工確認」，不捏造規則或網址。

**第一版（MVP）範圍外**：自動修改或執行使用者的程式碼、跨專案的完整 Solution 分析、GitHub PR 自動留言、多租戶與權限系統。

## 技術棧

| 類別 | 技術 | 狀態 |
| --- | --- | --- |
| Framework | .NET 10 / C# 14 | ✅ |
| API | ASP.NET Core + [FastEndpoints](https://fast-endpoints.com/) 9 | ✅ |
| API 文件 | FastEndpoints Swagger（NSwag） | ✅ |
| 資料庫 | PostgreSQL 17 + [pgvector](https://github.com/pgvector/pgvector)（HNSW 索引、cosine 距離） | ✅ |
| 資料存取 | EF Core 10 + Npgsql + Pgvector.EntityFrameworkCore（Migration） | ✅ |
| Embedding | Ollama `bge-m3`（1024 維）+ Microsoft.Extensions.AI / OllamaSharp | ✅ |
| 生成模型 | Ollama `qwen3.6:35b-a3b`（MoE，每個 token 只啟用約 3B 參數；Microsoft.Extensions.AI，JSON Schema 結構化輸出，關閉思考模式） | ✅ 改善建議（摘要由 Roslyn 確定性產生） |
| 靜態分析 | Roslyn（Microsoft.CodeAnalysis.CSharp）+ 官方 CA 規則（Microsoft.CodeAnalysis.NetAnalyzers） | ✅ |
| 測試 | xUnit、WebApplicationFactory | ✅ |
| CI | GitHub Actions | ✅ |

## 架構

採用 **Clean Architecture + Screaming Architecture + DDD 戰術模式**。

- **Clean Architecture**：相依方向只能由外往內。
- **Screaming Architecture**：每一層的第一層資料夾都是功能領域（`Reviews`、`Knowledge`），看資料夾就知道系統在做什麼；Application 每個 use case 一個 Handler。
- **DDD**：Aggregate 自己保護不變條件（例如 Review 的狀態只能 `Pending → Completed / Failed`），並使用 Value Object 與強型別 Id。

```mermaid
flowchart TB
    API[ReviewLens.Api<br/>FastEndpoints、Request/Response、驗證]
    APP[ReviewLens.Application<br/>Use Case Handler、結果 DTO、介面]
    DOM[ReviewLens.Domain<br/>Aggregate、Entity、Value Object]
    INF[ReviewLens.Infrastructure<br/>EF Core + pgvector、Markdown 切塊、Ollama]
    API --> APP
    APP --> DOM
    INF --> APP
    INF --> DOM
    API -.->|DI 註冊| INF
```

資料在各層之間透過各自的 DTO 傳遞，API 不直接使用 Domain：

```text
Domain entity ──▶ Application DTO (record) ──▶ API Response (record)
```

這些規則由 [`ArchitectureTests`](tests/ReviewLens.IntegrationTests/Architecture/ArchitectureTests.cs) 在 CI 上自動檢查，例如：Application 只能相依於 Domain、Api 不得引用 Domain、Request/Response 必須是 record、第一層命名空間不得使用 `Services`、`Abstractions` 等技術性名稱。

## 快速開始

### 需要的環境

- [.NET 10 SDK](https://dotnet.microsoft.com/download)（版本由 [`global.json`](global.json) 鎖定為 10.0.x）
- Docker（Docker Desktop 或 OrbStack 皆可），用來啟動 PostgreSQL
- [Ollama](https://ollama.com/)（選用），用來產生 Embedding 與 Review
- `git`、`curl`、`jq`：下載官方文件與執行 `scripts/` 內的腳本（macOS 可用 `brew install jq` 安裝 jq）

### 1. 取得原始碼

```bash
git clone https://github.com/AustinWu2023/ReviewLens.git
cd ReviewLens
git config core.hooksPath .githooks   # 啟用 pre-push hook（見「開發流程」）
```

### 2. 啟動 PostgreSQL + pgvector

```bash
docker compose up -d --wait   # 等到資料庫狀態為 healthy 才結束
docker compose ps             # STATUS 應顯示 (healthy)
```

- 只允許本機（`127.0.0.1:5432`）連線，不對外開放。
- 資料庫第一次初始化時會自動執行 `CREATE EXTENSION vector`。
- 資料表由 EF Core Migration 建立；Development 環境設定了 `Database:MigrateOnStartup=true`，啟動 API 時會自動套用，不需要手動執行。
- 預設密碼僅供本機開發；要修改時，把 [`.env.example`](.env.example) 複製為 `.env` 再編輯（`.env` 不會進版控），並同步修改 `src/ReviewLens.Api/appsettings.Development.json` 的連線字串。

### 3. 啟動 Ollama（選用）

```bash
ollama pull bge-m3            # Embedding 模型（1024 維）
ollama pull qwen3.6:35b-a3b   # 產生 Review 的模型（約 23 GB，執行時約需 25 GB 記憶體）
ollama list                   # 確認兩個模型都已下載
```

- 記憶體不足時，可以改用較小的 `qwen3.5:9b`（約 6.6 GB）：把 `Ollama:ChatModel` 設為 `qwen3.5:9b`。兩者的差異見 [Review 評估](#review-評估)。

- Ollama 預設在 `http://localhost:11434` 提供服務；Development 環境的設定在 `src/ReviewLens.Api/appsettings.Development.json` 的 `Ollama` 區段（`BaseUrl`、`EmbeddingModel`、`EmbeddingDimensions`、`ChatModel`、`AllowAdditionalFindings`；另可調整 `ChatContextLength`（預設 8192）、`MaxOutputTokens`（預設 1500）、`ChatThink`（預設 `false`，關閉推理模型的思考模式；不支援思考模式的模型請設為 `null`）、`SeparateGuidelineCheck`（預設 `true`，見 [LLM 改善建議](#llm-改善建議)）、`MaxGuidelineChecks`（預設 6）、`TimeoutSeconds`（預設 120））。
- 沒有設定 `Ollama:BaseUrl` 時不會接上 Ollama，`/health` 會顯示 `NotConfigured`。

### 4. 啟動 API

```bash
dotnet run --project src/ReviewLens.Api --launch-profile http
```

開啟 Swagger UI：**http://localhost:5080/swagger**

> 第一次啟動（資料庫還是空的）時，log 會出現一筆查詢 `__ef_migrations_history` 失敗的 `fail:` 訊息。這是 EF Core 在 Migration 紀錄表建立之前的正常檢查，接著就會套用 Migration，不需要處理。

確認服務狀態：

```bash
curl http://localhost:5080/health
```

PostgreSQL 與 Ollama 都正常時回傳 `"status": "Healthy"`：

| 情況 | 該相依服務的狀態 | HTTP |
| --- | --- | --- |
| 連線正常（Ollama 還要兩個模型都已下載） | `Healthy` | 200 |
| Ollama 已連線，但缺少模型 | `Degraded`（`data.missingModels` 列出缺少的模型） | 200 |
| 連不上 | `Unhealthy` | 503 |
| 沒有設定 | `NotConfigured` | 不影響整體狀態 |

> 不啟動 PostgreSQL 或 Ollama 也可以使用其他 API，只是 `/health` 會回報該服務 Unhealthy。

依設定決定資料存在哪裡：

| 設定 | Code Review | 知識庫 | `retrievalMode` |
| --- | --- | --- | --- |
| PostgreSQL + Ollama（Development 預設） | PostgreSQL | PostgreSQL + pgvector，預設以 bge-m3 做語意檢索 | `Vector`（可用 `mode` 改為 `Keyword`、`Hybrid`） |
| 只有 PostgreSQL | PostgreSQL | 記憶體，關鍵字比對 | `InMemoryKeyword` |
| 都沒有（例如測試環境） | 記憶體 | 記憶體，關鍵字比對 | `InMemoryKeyword` |

> 記憶體中的資料在 API 重啟後會清空。

### 5. 匯入官方文件

知識庫只接受白名單（[`datasets/microsoft-docs/sources.json`](datasets/microsoft-docs/sources.json)）內的 `dotnet/docs` Markdown。用 git sparse-checkout 只下載這些檔案，再透過 API 匯入：

```bash
scripts/fetch-docs.sh                          # 下載 23 份文件，固定在 sources.json 記錄的 commit（需要 git、jq）
scripts/import-docs.sh http://localhost:5080   # 匯入知識庫，可重複執行
```

- 下載的文件放在 `datasets/microsoft-docs/dotnet-docs/`，不會進版控（避免重新散布原始文件）。
- 本機約 10 秒下載、9 秒匯入（PostgreSQL + Ollama，共 454 個片段，見[效能量測](docs/performance.md)）；內容沒變的文件回傳 `Unchanged`，全部合計約 40 ms。
- 要更新文件時，修改 `sources.json` 的 `revision` 後重新執行這兩個腳本。

試著查詢（中文也可以找到英文規範）：

```bash
curl -G http://localhost:5080/api/knowledge/search \
  --data-urlencode "query=private field 命名用底線" --data-urlencode "topK=3"
```

### 資料庫 Migration

修改 EF Core 對應設定後，用專案內建的 dotnet-ef 工具（版本記錄在 [`dotnet-tools.json`](dotnet-tools.json)）新增 Migration：

```bash
dotnet tool restore
dotnet ef migrations add <名稱> \
  --project src/ReviewLens.Infrastructure \
  --output-dir Database/Migrations
```

不需要啟動 API；連線字串預設使用 `docker-compose.yml` 的本機設定，可用環境變數 `ConnectionStrings__ReviewLens` 覆寫。CI 會檢查 Migration 是否與目前的對應設定一致，忘記新增 Migration 時會失敗。

### 停止

```bash
docker compose stop      # 停止資料庫（保留資料）
docker compose down -v   # 刪除容器與資料
```

## API 一覽

| Method | Route | 說明 | 目前狀態 |
| --- | --- | --- | --- |
| `POST` | `/api/reviews` | 提交 C# 原始碼，以 Roslyn 分析並附官方文件引用，再由 LLM 補上改善建議；可用 `changedLines` 只審查異動行（回傳 201 與 Location） | ✅ |
| `GET` | `/api/reviews/{id}` | 取得 Code Review，找不到回 404 | ✅ |
| `POST` | `/api/knowledge/import` | 匯入 Markdown 文件到知識庫（切塊並產生向量） | ✅ |
| `GET` | `/api/knowledge/search` | 查詢知識庫 Top-K 片段與來源（`mode`：`Vector`／`Keyword`／`Hybrid`；`sourcePath`：限定文件） | ✅ |
| `GET` | `/health` | 回報 PostgreSQL（含 pgvector）與 Ollama（含模型）狀態 | ✅ |

> 資料存在哪裡依設定而定，見[啟動 API](#4-啟動-api)。

### 建立 Code Review

```bash
curl -X POST http://localhost:5080/api/reviews \
  -H "Content-Type: application/json" \
  -d '{
    "fileName": "UserService.cs",
    "code": "public class userService\n{\n    public async void SaveUser()\n    {\n        await Task.Delay(100);\n    }\n}",
    "targetFramework": "net10.0"
  }'
```

回應（節錄，實際由 qwen3.6:35b-a3b 產生，約 1～2 秒，見[效能量測](docs/performance.md)）：

```json
{
  "reviewId": "358c8479-3e0a-4ffd-b1cb-901d5e6f6938",
  "fileName": "UserService.cs",
  "targetFramework": "net10.0",
  "status": "Completed",
  "summary": "Roslyn 分析完成，共 3 項（Error 0、Warning 2、Info 1）。AI（qwen3.6:35b-a3b）已為 3 項已確認診斷提供改善建議。",
  "modelName": "qwen3.6:35b-a3b",
  "createdAt": "2026-11-23T12:56:20.028347+00:00",
  "completedAt": "2026-11-23T12:56:23.00811+00:00",
  "findings": [
    {
      "startLine": 3,
      "endLine": 3,
      "severity": "Warning",
      "category": "Async",
      "message": "Method 'SaveUser' is async void; return Task instead unless it is an event handler",
      "suggestion": "將方法回傳類型從 'async void' 改為 'async Task'，例如：'public async Task SaveUser()'",
      "diagnosticId": "RL0001",
      "source": "RoslynConfirmed",
      "references": [
        {
          "title": "Asynchronous programming scenarios › Return 'async void' only from event handlers",
          "url": "https://learn.microsoft.com/dotnet/csharp/asynchronous-programming/async-scenarios",
          "chunkId": "440bf795-37df-411d-92b4-14c6c7a44287"
        }
      ]
    },
    {
      "...": "其餘 2 項：RL1002（類別名稱 userService）、CA2007（ConfigureAwait），同樣附有 suggestion 與官方引用"
    }
  ]
}
```

- 一次只分析一個 `.cs` 檔案，不會讀取專案的其他檔案、NuGet 套件或 `.editorconfig`，詳見[限制](#限制)。
- `fileName` 必須是 `.cs` 檔且不可包含路徑；`code` 上限 100,000 字元。
- 原始程式碼只用來建立 Roslyn Compilation 做分析，**不會 Emit 或執行，也不會保存**（只保存雜湊）。第一次分析需要載入分析器，約 1～2 秒；之後每次約 0.2～0.3 秒。
- 每個 Finding 都是 Roslyn 可以確認的診斷（`source: RoslynConfirmed`），並依規則編號找出對應的官方文件段落作為引用：

  | 來源 | 規則 | 說明 |
  | --- | --- | --- |
  | C# 編譯器 | `CSxxxx` | 語法錯誤與編譯器警告。單檔分析時因缺少其他檔案而必然出現的錯誤（例如 CS0246 找不到型別），以及 Source Generator 產生實作的 partial 成員（例如 `[GeneratedRegex]`、`[LibraryImport]`、`[LoggerMessage]` 的 CS8795）會略過，並在 `summary` 註明略過幾項 |
  | 官方分析器 | `CAxxxx` | Microsoft.CodeAnalysis.NetAnalyzers 的 Warning 以上規則；另外啟用知識庫有文件的 CA1001、CA1031、CA1816、CA1849、CA2000（Warning）與 CA2007（Info，主要適用於類別庫） |
  | ReviewLens 規則 | `RL0001` | `async void`（事件處理常式除外） |
  | ReviewLens 規則 | `RL1001`～`RL1004` | 介面要加 `I` 前綴、型別與成員用 PascalCase、參數用 camelCase |
  | ReviewLens 規則 | `RL1005` | public／protected 欄位與常數用 PascalCase、不加前綴（設計指南） |
  | ReviewLens 規則 | `RL1006`（Info） | 私有／內部欄位用 `_camelCase`、static 用 `s_`、thread static 用 `t_`、常數用 PascalCase。依據是 C# 識別碼命名慣例（dotnet/docs 與 .NET Runtime 團隊的慣例，各團隊可採用不同慣例），因此列為 Info |
  | ReviewLens 規則 | `RL1007` | 同一型別中同時有屬性 `X` 與方法 `GetX`（設計指南 Names of Properties：通常代表屬性其實應該是方法）。索引子、覆寫與明確介面實作不回報；修正方式由規則直接產生 |
  | ReviewLens 規則 | `RL1008` | 匈牙利命名法（設計指南 Word Choice）：參數、區域變數與欄位的小寫前綴與宣告型別對得上時回報，例如 `int iWeight`、`bool bExpress`、`string strName`、`decimal dRate`。前綴與型別對不上的寫法（例如 `string iPhone`）交給 AI 判斷；覆寫、明確介面實作與 P/Invoke 的參數不回報；修正方式由規則直接產生 |
  | ReviewLens 規則 | `RL2001`～`RL2011` | C# 程式碼慣例中可以確定判斷的條目，見下表 |

  `RL2001`～`RL2011` 依據 [C# 程式碼慣例](https://learn.microsoft.com/dotnet/csharp/fundamentals/coding-style/coding-conventions)。這份文件是 dotnet/docs 團隊的慣例，各團隊可以採用不同慣例，因此風格類規則列為 Info；可能造成執行階段錯誤或效能問題的列為 Warning：

  | 規則 | 嚴重程度 | 檢查內容 | 不回報的情況 |
  | --- | --- | --- | --- |
  | `RL2001` | Info | 使用語言關鍵字（`int`、`string`），而不是 `Int32`、`System.String` | `using` 別名、`nameof`、XML 文件註解；`IntPtr`／`UIntPtr`（Interop 常用） |
  | `RL2002` | Info | 宣告使用 `uint`、`ulong`、`ushort` | 覆寫、介面實作、`extern`／`DllImport` 方法、`StructLayout` 結構 |
  | `RL2003` | Info | 型別無法從右側看出時使用 `var`（文件只認 `new`、明確轉型與常值） | 匿名型別、LINQ 查詢結果、`for` 迴圈變數、無法解析的型別 |
  | `RL2004` | Info | `foreach` 的迴圈變數使用 `var` | 匿名型別 |
  | `RL2005` | Warning | 比較時使用 `&`、`\|`（不會短路） | 兩邊都不是比較運算（例如刻意兩邊都要執行的 `StepOne() & StepTwo()`）、整數的位元運算 |
  | `RL2006` | Info | `try-finally` 的 `finally` 只呼叫區域變數的 `Dispose`，應改用 `using` | 有 `catch`、`finally` 還有其他程式碼、處置的是欄位 |
  | `RL2007` | Info | 以 `+` 串接字串常值與其他值，應改用字串插值 | 全部是常數的串接（例如把長字串拆成多行） |
  | `RL2008` | Warning | 在迴圈中以 `s += x` 或 `s = s + x` 累加字串，應改用 `StringBuilder` | 在迴圈內宣告的變數（每次都重新開始） |
  | `RL2009` | Info | 同一行宣告多個變數或欄位 | `for` 迴圈的初始化、分成多行的宣告 |
  | `RL2010` | Info | 註解放在程式碼同一行的後面 | XML 文件註解、前置處理指示詞後的註解 |
  | `RL2011` | Info | 自訂委派型別，應改用 `Func<>`／`Action<>` | 參數有 `ref`／`out`／`in`／`params`、指標、超過 16 個參數、`UnmanagedFunctionPointer` |

  直接 catch `Exception` 由官方的 CA1031 回報。需要語意判斷的慣例（例如不使用縮寫、不用變數名稱表示型別）不在規則範圍內。

- 引用的找法：由規則編號決定文件（白名單的 `ruleId`，或 RL 規則指定的設計指南），再在這幾份文件內檢索最相關的段落。沒有對應文件的診斷（例如 CS 編譯器警告）不附引用。
- 新版 C# 編譯器已不再回報 CS1998（async 方法沒有 await），因此這類情況不會出現在結果中。

#### 只審查異動

加上 `changedLines`（行號從 1 開始，含頭尾）時，只回報與這些行重疊的 Finding，例如只審查這次 Git Diff 修改的部分：

```json
{
  "fileName": "UserService.cs",
  "code": "...（整個檔案的內容）...",
  "changedLines": [{ "start": 3, "end": 6 }, { "start": 12, "end": 12 }]
}
```

- Roslyn 仍然分析整個檔案（型別與語意需要完整的程式碼），但只保留與異動行重疊的診斷；官方引用查詢與 LLM 建議也只處理這些診斷，異動越少越快。跨越多行的診斷（例如整個方法）只要有一行異動就會保留。
- `summary` 會註明審查範圍，例如「只審查異動的 4 行（1 段），未異動行上的 1 項診斷已略過。」
- 不指定時審查整個檔案。`start` 必須大於或等於 1、`end` 不可小於 `start` 或超過程式碼的行數、最多 1,000 段；空陣列回傳 400。

用 [`scripts/review-changes.sh`](scripts/review-changes.sh) 可以直接審查 Git 的異動（以 `git diff -U0` 找出新增或修改的行）：

```bash
scripts/review-changes.sh src/Orders/OrderService.cs                  # 與 HEAD 比較（含尚未 commit 的修改）
scripts/review-changes.sh src/Orders/OrderService.cs origin/develop   # 與其他分支比較，例如 PR 的目標分支
```

只有刪除、沒有新增或修改的行時不會送出；尚未加入 Git 的新檔案會審查整個檔案。

#### 除錯資訊（`debug=true`）

`POST /api/reviews?debug=true` 會在回應中多一個 `debug` 欄位，列出實際送給 LLM 的官方片段（代號、來源、文件、章節與片段內容），用來檢查規範檢查的檢索品質。這些資訊不保存，`GET /api/reviews/{id}` 不會回傳。格式示意：

```json
"debug": {
  "adviceRequested": true,
  "evidence": [
    { "label": "E1", "source": "Diagnostic", "chunkId": "…", "title": "Asynchronous programming scenarios", "heading": "Return 'async void' only from event handlers", "url": "https://learn.microsoft.com/dotnet/csharp/asynchronous-programming/async-scenarios", "content": "…" },
    { "label": "E2", "source": "Related", "chunkId": "…", "title": "C# coding conventions", "heading": "String data", "url": "…", "content": "…" }
  ]
}
```

- `source`：`Diagnostic` 是依 Roslyn 診斷的規則編號找到的引用；`Related` 是依程式碼結構檢索到的相關規範片段（見下方 LLM 改善建議）。
- `content`：片段全文，可確認送出的是章節中的哪一條規範（評估腳本以此計算「條目」層級的檢索）。
- 需要設定 `Reviews:AllowDebug=true`（Development 環境已開啟）；未開啟時帶 `debug=true` 會回傳 400。

#### LLM 改善建議

設定 Ollama 時，Roslyn 分析完成後會把「加上行號的程式碼、診斷（D1、D2…）、官方文件片段（E1、E2…）」交給 `qwen3.6:35b-a3b`，取得每個診斷的改善建議（`suggestion`），`modelName` 記錄使用的模型。整體摘要只使用 Roslyn 已確認診斷的數量與嚴重程度產生，不採用模型文字。

官方文件片段的找法：先放診斷引用的片段，再補上相關規範（最多共 6 個）。相關規範不直接拿程式碼檢索（程式碼與規範文字的寫法差異很大，正確章節很少排進前幾名），而是由 Roslyn 語法樹找出程式碼中的結構，轉成規範用語的查詢，例如方法 → 「give methods names that are verbs」、Boolean 屬性 → 「name Boolean properties with an affirmative phrase」、`throw` → 「Use specific exception types」。知識庫以規範條目切塊，所以每個查詢都對應一條規範（例如列舉分成「單數名稱」「不加 Enum 後綴」「列舉值不加前綴」「`[Flags]` 用複數」各一個查詢）。基底型別後綴依繼承鏈判斷（例如繼承 `MemoryStream` 也算 `Stream`），實作 `IDictionary` 或 `IEnumerable`／`ICollection`／`IList` 的型別另外查詢 `Dictionary`／`Collection` 後綴；列舉只在名稱有對應特徵時才查詢後綴與列舉值前綴（例如名稱以 `Flags` 或 `Enum` 結尾）。每個查詢只取第 1 名（取前 2 名時，第 2 名常是同一章節中相鄰但無關的條目，造成誤報），以 RRF 合併（最多 10 個查詢），同一章節最多保留 2 個片段，並且只在一般規範文件內檢索：CA／IDE 規則頁由分析器檢查、引用已隨診斷提供，不放進相關規範。找不到可辨識的結構時，才以程式碼內容檢索。

程式碼慣例規則（`RL2001`～`RL2011`）的修正方式是機械式的（例如 `var` 改為明確型別、`"Hello, " + name` 改為 `$"Hello, {name}"`），由規則直接產生 `suggestion`，**不交給模型**：結果固定，也不會因為診斷變多而拖慢 Review；`summary` 會註明有幾項由規則提供。所有診斷都有規則提供的修正方式、且沒有開啟額外問題時，不呼叫模型。

模型的輸出不直接採用：

| 檢查 | 做法 |
| --- | --- |
| 格式 | Ollama 結構化輸出，JSON Schema 依診斷數量產生：建議數量必須等於診斷數、代號只能是 D1～DN |
| 長度 | 輸出上限 1,500 token（避免結構化輸出偶爾不停輸出空白而逾時）；程式碼超過 8,000 字元不送給模型 |
| 用語 | 模型常混用中國大陸用語，輸出後統一換成台灣用語 |
| 失敗 | 逾時、連不上或格式錯誤時，仍回傳 Roslyn 的結果，並在 `summary` 註明 |

另外可以讓模型提出 Roslyn 以外的額外問題（`Ollama:AllowAdditionalFindings`，**預設關閉**）。開啟後預設使用**獨立的規範檢查**（`Ollama:SeparateGuidelineCheck=true`）：主要呼叫只寫診斷的改善建議，再對每個官方片段（最多 `MaxGuidelineChecks` 個）各呼叫一次，只問「程式碼是否違反這段規範」，並要求模型附上規範原文。判斷名稱時，模型要先把名稱拆成單字並標註詞性（例如 `SendInvoice` → 動詞＋名詞＝動詞片語），再依拆字結果判斷；規範允許多種形式時（例如「名詞、名詞片語或形容詞」）符合任一種就算符合。每次檢查也會附上 Roslyn 解析出的宣告清單（行號、種類、名稱與型別），要求模型逐一判斷規範適用的每個名稱，避免只看第一個名稱就停下。單一片段的檢查失敗時只略過那一段。設為 `false` 時，改回在同一次呼叫中一併找問題。

每項額外問題還要通過以下驗證：

- 行號必須在程式碼範圍內，且不能與 Roslyn 診斷的行重疊（避免把診斷換句話說再提一次）。
- 不採用命名大小寫（PascalCase、camelCase 等）的問題：大小寫已由 `RL1001`～`RL1006` 確定性檢查，沒有對應的 Roslyn 診斷就代表識別碼沒有問題（模型常把已經正確的名稱說成錯的）。縮寫、動詞、複數、前綴等需要語意判斷的命名問題仍會採用。
- 引用的 E 代號必須真的存在，且建議內容與片段的 bge-m3 相似度至少 0.47（以 11 組配對校正）；通過的歸為 `GuidelineSupported`，沒有有效引用的歸為 `NeedsHumanReview`。
- 附有規範原文的問題（獨立規範檢查），原文必須出現在引用的官方片段中（以單字比對，容許 Markdown 連結與標點的差異；至少 4 個單字、80% 以上出現在片段中），否則不採用。
- 對名稱的說法若與 Roslyn 的宣告資訊矛盾就不採用（見 [Review 評估](#review-評估)），例如以 `Is`／`Can`／`Has`／`Should`／`Supports`／`Allows` 開頭的布林屬性被說成動詞片語；介面名稱被說成「應使用形容詞片語」（規範同樣允許名詞，說名稱是動詞的仍會採用）；把名稱的種類講錯，例如說「類別名稱應使用名詞」，但點名的 `CountWords` 其實是方法。說名稱使用縮寫、但點名的單字都是廣為接受的縮寫（`Html`、`Xml`、`Id`、`Sms` 等 .NET API 本身就在使用的縮寫）時也不採用。
- 嚴重程度最高只到 Warning（官方建議不等於編譯錯誤）。

> 為什麼預設關閉：qwen3.6:35b-a3b 加上獨立規範檢查，在 [Review 評估](#review-評估)最新的 66 段語意案例中找到率為 93.4%（匈牙利命名改由 Roslyn 判斷後，以同一批回應計算 61 段為 93.7%），已達計畫目標（≥ 60%）；乾淨程式碼整體的誤報率兩輪為 4.4～6.9%（平均 5.6%），在目標（≤ 5%）上下，加入「種類不符」的驗證後以同一批回應重新計分為 4.4%，但這條規則還沒經過完整評估。單輪結果之間仍有約 2 個百分點的差異。開啟後 Review 平均約 8 秒（不開啟約 1.5 秒）。開啟後找到的問題大多正確，但不能當成「沒有問題」的依據。改善建議本身仍可能有錯，請把它當成參考。
- 驗證失敗時回傳 400，格式為 ProblemDetails：

```json
{
  "status": 400,
  "title": "Bad Request",
  "errors": [
    { "name": "fileName", "reason": "檔案名稱不可包含路徑。" }
  ]
}
```

### 匯入文件與查詢知識庫

一般使用 `scripts/import-docs.sh` 匯入（見[快速開始](#5-匯入官方文件)）。直接呼叫 API 的格式：

```bash
curl -X POST http://localhost:5080/api/knowledge/import \
  -H "Content-Type: application/json" \
  -d '{
    "title": "Naming Guidelines",
    "sourceUrl": "https://learn.microsoft.com/dotnet/standard/design-guidelines/naming-guidelines",
    "sourcePath": "docs/standard/design-guidelines/naming-guidelines.md",
    "sourceRevision": "8d8e9f14169b9095e87ef443889c4b66b158e94e",
    "category": "Naming",
    "content": "# Naming Guidelines\n\n## Capitalization conventions\n\nUse PascalCase for type names, including class names."
  }'

curl "http://localhost:5080/api/knowledge/search?query=class%20name%20PascalCase&topK=5"

# 只在指定的文件內檢索（sourcePath 可重複指定，最多 20 個）
curl -G http://localhost:5080/api/knowledge/search --data-urlencode "query=ConfigureAwait" \
  --data-urlencode "sourcePath=docs/fundamentals/code-analysis/quality-rules/ca2007.md"
```

- `sourcePath` 與 `sourceRevision` 必填；`sourcePath` 必須在白名單內，`sourceUrl` 必須與白名單記錄的 Learn 網址相同，否則回傳 400。
- 匯入時先清除 DocFX 語法（`:::code`、`[!INCLUDE]`、`> [!NOTE]`、`<xref:>`、連結網址等），再依 H2/H3 標題切塊，並用 bge-m3 為每個片段產生向量。
- 章節內有兩條以上規範條目時，再**以條目切塊**：設計指南以 ✔️／❌ 開頭的規範（含表格列）、程式碼慣例的頂層清單項目各自成為一個片段，片段的章節仍是原本的標題；只列出名稱的項目（例如 `` `CoolStuff.Azure` ``）併回前一個片段。一個片段只有一條規範，引用與規範檢查都能對準單一規範。
- 以 `sourcePath` 判斷是否為同一份文件，`sourceRevision` 只是版本資訊：
  - 內容與切塊結果都沒變：回傳 `"outcome": "Unchanged"`，不會重複累積；切塊方式改變時，內容沒變也會重新切塊並產生向量（`Updated`）。
  - 內容有變（例如新的 commit）：取代舊版並回傳 `"outcome": "Updated"`，舊版的片段會一起刪除。
- 查詢結果包含片段內容、章節、來源網址與分數。可用 `mode` 參數指定檢索策略（PostgreSQL + Ollama 時才支援 `Vector` 與 `Hybrid`）：

  | `mode` | 做法 | `score` 的意義 |
  | --- | --- | --- |
  | `Vector`（預設） | bge-m3 向量 + pgvector cosine 距離 | cosine 相似度，越接近 1 越相似 |
  | `Keyword` | PostgreSQL 全文檢索（英文斷詞，章節標題權重較高），只比對查詢中的英文詞 | `ts_rank_cd` |
  | `Hybrid` | 兩者各取前幾名，以 Reciprocal Rank Fusion（k = 60）合併 | RRF 分數 |

- 同一份文件最多回傳 2 個片段（只指定一份文件時不限），避免同一份文件的多條相似規範佔滿結果。

### 檢索評估

用 26 題（以中文為主，混合識別字）評估三種檢索策略，詳細結果見 [`docs/retrieval-evaluation.md`](docs/retrieval-evaluation.md)：

| 檢索模式 | Hit@1 | Hit@5 | MRR@5 | 平均耗時 |
| --- | --- | --- | --- | --- |
| **Vector（預設）** | **92.3%** | **100%** | **0.962** | 18 ms |
| Hybrid | 84.6% | 100% | 0.923 | 18 ms |
| Keyword | 42.3% | 69.2% | 0.551 | 3 ms |

改以規範條目切塊（454 個片段）並限制同一份文件最多 2 個片段後重新評估：Vector 與 Hybrid 的結果不變，Keyword 的 Hit@5 由 65.4% 提升為 69.2%。若不限制每份文件的片段數，Vector 的 Hit@5 會降為 96.2%（「類別名稱應該用名詞還是動詞？」被「Names of Type Members」的多條命名規範擠出前 5 名）。

目前文件只有 23 份，bge-m3 本身就能處理 `CA2007` 這類識別字，混合檢索沒有帶來改善，因此預設使用 Vector；文件增加後再用 `scripts/evaluate-retrieval.sh` 重新比較。

### Review 評估

用 [`datasets/review-eval/cases.json`](datasets/review-eval/cases.json) 衡量 LLM 在 Review 中的表現：28 段違規程式碼（12 段由 Roslyn 規則確定性回報，16 段需要語意判斷，其中 5 段是查詢產生器固定後才撰寫的驗證案例）、16 段乾淨程式碼與 9 個改善建議案例。開啟 AI 額外問題，每個案例 3 次，以 `scripts/evaluate-review.sh` 量測（2026-11-24，Apple M5 Pro 64 GB；三個模型使用同一套評估集與檢索流程）。

**模型比較**（「單一呼叫」：同一次呼叫寫建議並找問題；「獨立檢查」：`SeparateGuidelineCheck=true`，每個官方片段各問一次）：

| 指標 | qwen2.5:3b 單一呼叫 | qwen2.5:3b 獨立檢查 | qwen3.5:9b 單一呼叫 | qwen3.5:9b 獨立檢查 | qwen3.6:35b-a3b 單一呼叫 | **qwen3.6:35b-a3b 獨立檢查（預設）** |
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

- **預設改用 qwen3.6:35b-a3b，並預設使用獨立檢查**：只有這個組合同時達到計畫的目標（找到率 ≥ 60%、誤報率 ≤ 5%）；它是 MoE 模型（每個 token 只啟用約 3B 參數），所以反而比 9B 快。
- **單一呼叫容易誤報**：35B 在單一呼叫時幾乎對每段乾淨程式碼都提出問題，而且常是「符合規範但仍建議確認」這類自相矛盾的內容；改成一次只問一段規範、並要求附上規範原文後，誤報降為 0%。
- **小模型不適合找問題**：qwen2.5:3b 不論哪種方式，乾淨程式碼都有 87.5% 被指出問題，而且大多改用英文；qwen3.5:9b 的獨立檢查雖然提高找到率，但會把「方法名稱應為動詞」套到 `GetLength`、`Contains` 等已合規的名稱上。
- **檢索與模型無關**：三個模型的正確規範章節送出率都是 81.3%（調整用案例 100%、驗證案例 40%）；12 段交給 Roslyn 的案例都在預期行號回報（12 / 12）。
- **每次執行仍有差異**：Temperature 為 0.1，同一設定重跑時數字會變動（例如 qwen3.5:9b 單一呼叫兩次分別為找到率 29.2%／33.3%、誤報率 12.5%／20.8%）；案例數也少，數字只適合比較相對高低。

**擴充驗證案例後**（2026-11-24，qwen3.6:35b-a3b＋獨立檢查）：再加入 12 段違規與 12 段乾淨的驗證案例（查詢產生器與規範檢查固定之後才撰寫，涵蓋屬性與事件命名、`Attribute`／`EventArgs` 後綴、列舉、縮寫、`Async` 後綴等），共 28 段語意案例（17 段驗證案例）與 28 段乾淨程式碼，重跑兩輪：

| 指標 | 第一輪 | 第二輪 | 計畫目標 |
| --- | --- | --- | --- |
| 規範檢查：找到率（28 段） | 44% | 38.1% | ≥ 60% |
| 驗證案例找到率（17 段） | 33.3% | 23.5% | — |
| 乾淨程式碼誤報率（28 段） | 1.2% | 2.4% | ≤ 5% |
| 正確章節送給模型的比例（全部／驗證案例） | 75%／58.8% | 75%／58.8% | — |
| 改善建議正確率 | 92.6% | 100% | — |

- **誤報率穩定，找到率沒有達標**：擴充後找到率降到 4 成左右，而且兩輪之間、與先前的評估之間差異很大（例如「方法名稱不是動詞」先前 3 / 3 找到，這兩輪都是 0 / 3），因此「額外問題」維持預設關閉。
- **檢索沒命中**：`Attribute`／`EventArgs`／`Exception` 子類別的後綴、`async` 方法缺少 `Async` 後綴、`Ex` 後綴、`.Result` 封鎖等待，都沒有對應的規範查詢。
- **送出但沒指出**：類別名稱是動詞、列舉值加前綴、`[Flags]` 列舉用單數、事件名稱是名詞、少見的縮寫；這些規範與其他條目在同一個章節片段中，模型容易漏看。

**以規範條目切塊並逐條產生查詢後**（2026-11-24，qwen3.6:35b-a3b＋獨立檢查）：知識庫改以規範條目切塊，查詢產生器改為一條查詢對一條規範，並加入基底型別後綴、`Async` 後綴、`.Result`／`.Wait()`、`[Flags]` 列舉、列舉值前綴、`Ex` 後綴、匈牙利命名法等結構。上述 17 段驗證案例因為參與了這次調整，改為一般案例；**調整完成、查詢固定後**再撰寫 10 段違規與 10 段乾淨的新驗證案例，共 38 段語意案例與 38 段乾淨程式碼，重跑兩輪：

| 指標 | 第一輪 | 第二輪 | 計畫目標 |
| --- | --- | --- | --- |
| 規範檢查：找到率（38 段） | 61.4% | 59.6% | ≥ 60% |
| 新驗證案例找到率（10 段） | 50% | 50% | — |
| 送出正確章節後的找到率 | 63.8% | 61.9% | — |
| 乾淨程式碼誤報率（38 段） | 7% | 5.3% | ≤ 5% |
| 正確章節送給模型的比例（全部／新驗證案例） | 92.1%／90% | 92.1%／90% | — |
| 改善建議正確率 | 88.9% | 88.9% | — |

- **檢索已大致解決**：新驗證案例的正確章節有 90% 送給模型（先前的驗證案例只有 58.8%），找到率由約 4 成提升為約 6 成，沒參與調整的案例也由 2～3 成提升為 5 成。
- **仍未穩定達標**：找到率在 60% 上下，誤報率 5.3～7% 略高於目標。誤報幾乎都是同一種錯誤：名稱已經是複數的 `[Flags]` 列舉（`Permissions`、`Options`），模型仍回報「應使用複數名稱」。因此「額外問題」維持預設關閉。
- **模型仍會漏看**：送出正確規範後的找到率約 62～64%，例如 `Length()` 方法名稱不是動詞、`NameCollection` 屬性、`Qty` 縮寫都送出了正確條目卻沒有指出。

**以 Roslyn 宣告資訊排除誤報後**（2026-11-26，qwen3.6:35b-a3b＋獨立檢查）：規範檢查改為對每條送出的條目回傳 `checks[]`（只採用 `violates=true`）；Roslyn 另外提供程式碼中的宣告（名稱、種類、`[Flags]`、參數型別），AI 對名稱的說法若與宣告矛盾就不採用，例如已經是複數的 `[Flags]` 列舉被說「應使用複數」、已經以 `Async`／`Attribute`／`EventArgs`／`Exception` 結尾卻說缺少後綴、事件名稱已用 -ed／-ing 卻說不是動詞、`value`／`item`／`key` 等慣用參數被說太籠統、`string message` 被說「依型別命名」。評估集再加入 10 段違規與 10 段乾淨的新驗證案例，共 48 段語意案例（20 段驗證案例）與 48 段乾淨程式碼，重跑兩輪：

| 指標 | 第一輪 | 第二輪 | 平均 | 計畫目標 |
| --- | --- | --- | --- | --- |
| 規範檢查：找到率（48 段） | 81.9% | 81.3% | **81.6%** | ≥ 60% |
| 驗證案例找到率（20 段） | 76.7% | 73.3% | **75%** | — |
| 送出正確章節後的找到率 | 84.5% | 83.7% | 84.1% | — |
| 乾淨程式碼誤報率（48 段） | 6.3% | 7.6% | **6.9%** | ≤ 5% |
| 違規程式碼的多餘問題（144 次 Review） | 2 項 | 0 項 | 1 項 | — |
| 正確章節送給模型的比例（全部／驗證案例） | 89.6%／85% | 89.6%／85% | 89.6%／85% | — |
| 改善建議正確率 | 88.9% | 88.9% | 88.9% | — |

- **找到率達標**：兩輪都在 81% 以上，送出正確條目後模型約 84% 會指出；沒參與調整的驗證案例也有 73～77%。
- **誤報率仍略高於目標**：兩輪合計 288 次乾淨程式碼 Review 有 20 次誤報，其中 12 次來自兩個名稱：`ParseOrZero`（被說成名詞片語）與布林屬性 `Expires`（被說成動詞）。因此「額外問題」維持預設關閉。「依型別命名」是最後加入的排除規則，加入前同一套案例的誤報率為 11.1%、多餘問題 9 項。
- **驗證案例對誤報率不完全獨立**：事件時態與「依型別命名」兩條排除規則，是看過部分驗證案例的誤報後才加入的，乾淨程式碼的誤報率可能偏樂觀。`clean-orders` 的方法名稱由 `Total` 改為 `CalculateTotal`，是為了修正它與驗證案例 `method-noun-total`（`Total()` 不是動詞）的標註矛盾。
- **耗時約 8 秒**：開啟額外問題時，Review 平均約 8.3 秒（Demo 7 個案例 × 10 次，P95 約 10.5 秒），目標的 5 秒沒有達到。耗時幾乎都花在模型產生輸出的 token，因此嘗試過：
  - 規範檢查由 6 條減為 3 條（`MaxGuidelineChecks=3`）：平均降為 6 秒，但找到率由 85.1% 降為 72.8%（當時的 88 段案例），不採用。
  - 把所有條目合併成一次呼叫：平均 8.8 秒、P95 15.5 秒，而且常回傳無效的 JSON，不採用。
  - 調高 `OLLAMA_NUM_PARALLEL`：qwen3.6:35b-a3b 在 Ollama 的 MLX runner 上一次只處理一個請求，設定沒有效果。

**提高召回率後**（2026-11-27，qwen3.6:35b-a3b＋獨立檢查）：分析上一版漏抓的原因，約一半是正確的章節有送出、但該章節中預期的那一條規範沒有送出（例如「非 `[Flags]` 列舉用單數」的位置被「列舉值不加前綴」佔走、繼承 `MemoryStream` 沒有對應到 `Stream` 後綴、實作 `IEnumerable<T>` 沒有對應到 `Collection` 後綴）。因此修改：

- 查詢產生器：見 [LLM 改善建議](#llm-改善建議)中「官方文件片段的找法」的基底型別、集合介面與列舉查詢；每個查詢只取第 1 名。
- 驗證層：名稱已經以基底型別（或集合介面）預期的後綴結尾時，不採用「缺少後綴」的說法；非 `[Flags]` 列舉被說成「位元欄位應使用複數」時不採用。
- 評估方式：檢索改以「條目」計算（預期的規範條目有送出，而不只是同一章節）。少數乾淨程式碼的名稱在規範之間有灰色地帶（例如布林屬性 `Expires` 符合 .NET 自己的 `Cookie.Expires`，但「屬性用名詞」的規範會判為動詞；`min`／`max` 是否算縮寫；`Uri uri` 是否算依型別命名），在案例中標註為有爭議（`disputed`，附理由），AI 的問題若都落在標註的範圍內就記為「有爭議」，不計入誤報。
- 評估集：移除 `swallowed-exception`（規範只說避免攔截一般例外，案例攔截的 `IOException` 已是特定例外，標註有誤）；先前的驗證案例因為參與了調整，改為一般案例；**修改完成後**再撰寫 10 段違規與 10 段乾淨的新驗證案例。共 57 段語意案例（10 段驗證案例）與 58 段乾淨程式碼，重跑兩輪：

| 指標 | 第一輪 | 第二輪 | 平均 | 計畫目標 |
| --- | --- | --- | --- | --- |
| 規範檢查：找到率（57 段） | 87.7% | 91.2% | **89.5%** | ≥ 60% |
| 驗證案例找到率（10 段） | 76.7% | 80% | **78.4%** | — |
| 送出預期條目後的找到率 | 86.5% | 90.4% | 88.5% | — |
| 預期條目送給模型的比例（全部／驗證案例） | 91.2%／90% | 91.2%／90% | 91.2%／90% | — |
| 乾淨程式碼誤報率（58 段） | 4% | 4.6% | **4.3%** | ≤ 5% |
| 其中：乾淨驗證案例誤報率（10 段） | 13.3% | 16.7% | **15%** | — |
| 乾淨程式碼有爭議（不計入誤報） | 3.4% | 4.6% | 4% | — |
| 違規程式碼的多餘問題（171 次 Review） | 0 項 | 0 項 | 0 項 | — |
| 改善建議正確率 | 88.9% | 88.9% | 88.9% | — |

- **找到率由 81.6% 提升為 89.5%**：預期條目的送出率為 91.2%，沒送出預期條目的 5 段（4 段泛型參數與 1 段 `EventArgs` 後綴）只送出同一份文件的其他章節，模型仍都指出。
- **剩下的漏抓是模型判斷錯誤**：條目已送出仍沒指出的，集中在 `ProcessOrders` 類別被說成名詞片語（0 / 6）、陣列屬性的 `Array` 後綴（0 / 6）、繼承 `Dictionary` 的類別缺少後綴（1 / 6）。
- **誤報率整體達標，但新案例沒有達標**：兩輪合計，調整用的 48 段乾淨程式碼只有 `ParseOrZero`（被說成名詞片語）6 次誤報；沒參與調整的 10 段新案例有 9 次，來自 `IConverter`（被說成介面應使用形容詞）、`CanResize`（被說成動詞片語）與參數 `client`（被說成太籠統）。整體的 4.3% 偏樂觀，因此「額外問題」維持預設關閉。
- **評估的限制**：`clean-profile-client` 的 `Uri uri` 是第一輪評估後才標註為有爭議（與既有的 `clean-downloader` 同一種情況）；「有爭議」的判定依關鍵字比對，標註範圍由開發者決定。

**要求模型先拆字再判斷後**（2026-11-26，qwen3.6:35b-a3b＋獨立檢查）：上一版剩下的漏抓與誤報，多半是模型把名稱的詞性看錯（`ProcessOrders` 被說成名詞片語、`ParseOrZero` 被說成名詞片語、`CanResize` 被說成動詞片語）。因此修改：

- Prompt：規範檢查的每個名稱先填 `words`（拆成單字並標註詞性，再說出整個名稱是哪一種片語），判斷依拆字結果；規範允許多種形式時，符合任一種就算符合。範例使用評估集以外的名稱（`SendInvoice`、`InvoiceSender`、`IsVisible`）。輸出上限由 1,200 調為 1,400 token。
- 驗證層：Roslyn 的宣告資訊加入屬性與其型別；以肯定前綴開頭的布林屬性被說成動詞時不採用。拆字後模型開始把 `Html`、`Sms` 說成縮寫，因此再加入廣為接受的縮寫清單（只看說法點名的單字，建議中的替代名稱不影響判斷）。
- 評估集：上一版的 20 段驗證案例因為參與了這次調整，改為一般案例；Prompt 與布林屬性規則**修改完成後**再撰寫 10 段違規與 10 段乾淨的新驗證案例並凍結，之後加入縮寫清單時沒有使用。共 67 段語意案例（10 段驗證案例）與 68 段乾淨程式碼，重跑兩輪：

| 指標 | 第一輪 | 第二輪 | 平均 | 計畫目標 |
| --- | --- | --- | --- | --- |
| 規範檢查：找到率（67 段） | 88.6% | 91% | **89.8%** | ≥ 60% |
| 驗證案例找到率（10 段） | 80% | 80% | **80%** | — |
| 送出預期條目後的找到率 | 88.3% | 90.6% | 89.5% | — |
| 預期條目送給模型的比例（全部／驗證案例） | 89.6%／80% | 89.6%／80% | 89.6%／80% | — |
| 乾淨程式碼誤報率（68 段） | 3.9% | 5.9% | **4.9%** | ≤ 5% |
| 其中：乾淨驗證案例誤報率（10 段） | 13.3% | 13.3% | **13.3%** | — |
| 乾淨程式碼有爭議（不計入誤報） | 3.9% | 2.9% | 3.4% | — |
| 違規程式碼的多餘問題（201 次 Review） | 3 項 | 2 項 | 2.5 項 | — |
| 改善建議正確率 | 88.9% | 88.9% | 88.9% | — |

- **詞性錯誤大多修正**：`ProcessOrders` 類別、陣列屬性的 `Array` 後綴由 0 / 6 變為 6 / 6，`ParseOrZero` 的誤報消失；`CanResize` 仍有 2 / 6 被說成動詞片語，`IConverter` 有 5 / 6 被說成「介面應使用形容詞」。
- **驗證案例的誤報集中在一個名稱**：沒參與調整的 10 段乾淨案例中，`OrderShippedEventArgs` 兩輪都被說成「`Args` 是縮寫」（3 / 3），其餘只有 `clean-feature-switch` 各 1 次。`EventArgs` 是 .NET 的標準後綴，但這批案例已凍結，不針對它調整，因此「額外問題」維持預設關閉。
- **仍會漏抓**：`abbreviated-property`、`property-matches-get-method` 與驗證案例 `hungarian-bool-parameter` 兩輪都沒找到；`hungarian-notation-parameters` 行號都對，但理由沒提到匈牙利命名法。
- **評估的限制**：縮寫清單是看到調整用案例 `clean-html-encoder` 的誤報後加入的，這個案例的結果偏樂觀；兩輪的誤報率差 2 個百分點，單輪數字不穩定。

**附上宣告清單、加入 RL1007 後**（2026-11-27，qwen3.6:35b-a3b＋獨立檢查）：上一版還有 `IConverter` 的誤報，以及模型送出正確條目後仍漏看名稱的情況（例如縮寫條目只檢查了類別名稱 `OrderLine`，沒有檢查屬性 `Qty`）。因此修改：

- Prompt：規範檢查附上 Roslyn 解析出的宣告清單，要求逐一判斷每個名稱。
- Roslyn：新增 `RL1007`（屬性 `X` 與方法 `GetX` 同時存在），`property-matches-get-method` 改為 Roslyn 確定性案例，語意案例由 67 段變為 66 段。
- 驗證層：宣告資訊區分介面；介面名稱被說成「應使用形容詞片語」時不採用。參數 `input` 加入慣用名稱清單（`Regex.IsMatch(string input)` 等 .NET API 的寫法）。
- 驗證案例維持凍結，這次沒有用來調整。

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
| 誤報率：加入「種類不符」驗證後重新計分² | 3.4% | 5.4% | **4.4%** | — | ≤ 5% |
| 改善建議正確率 | 92.6% | 88.9% | 90.7% | 88.9% | — |

¹ 上一版去掉 `property-matches-get-method` 後重新計算，與這次是同一批 56 段案例。
² 兩輪評估之後才加入的驗證規則：說法把名稱的種類講錯（例如說「類別名稱」，但點名的 `CountWords` 是方法）就不採用。以兩輪保存的回應重播，只排除 `clean-text-tools` 的 5 次誤報，沒有讓違規案例漏抓；小量重跑（9 個案例各 2 次）也沒有發現副作用，但還沒有經過完整評估。

- **找到率提高來自模型端**：預期條目送出的比例沒有變，送出後的找到率由 89.5% 提高到 95.5%。`abbreviated-property`（`Qty`）由 0 / 6 變為 6 / 6；匈牙利命名的 3 個案例（含驗證案例 `hungarian-bool-parameter`）也明顯增加，這部分沒有另外調整，是宣告清單帶來的效果。
- **誤報的組成改變**：`IConverter`、`clean-file-store`、`clean-mailer`、`clean-limiter` 與驗證案例 `clean-feature-switch` 的誤報消失，`OrderShippedEventArgs` 由 6 / 6 降為 3 / 6；新的誤報來自 `clean-text-tools`（方法 `CountWords` 被當成類別，已由「種類不符」驗證排除）、`clean-download`（類別 `Download` 被說成動詞，5 / 6）與 `clean-coupon`（`ExpiresAt` 被說成動詞加介系詞，使原本有爭議的 `bool Expires` 變成誤報，4 / 6）。後兩者屬於規範的灰色地帶，這次不處理。
- **驗證案例的退步**：`exception-quota-suffix`（5 / 6 → 0 / 6）與 `collection-voucher-suffix`（5 / 6 → 2 / 6）的行號都對，但訊息只說「衍生類別名稱應以基底類別名稱結尾」，沒有指出應加上 `Exception`／`Collection` 後綴；`generic-parameters-without-t`、`generic-key-value` 有幾次沒有回報。這批案例已凍結，不針對它們調整。
- **評估的限制**：`input` 是看到 `clean-generic-converter` 的誤報後才加入；`abbreviated-property` 在完整評估中是 6 / 6，但小量重跑時有時只有 0～2 / 6，單一案例的結果仍不穩定。

**匈牙利命名改由 Roslyn 判斷後**（2026-11-27）：新增 `RL1008`，前綴與宣告型別對得上的匈牙利命名改為確定性檢查。評估集中 `hungarian-*` 4 段與 `type-in-variable-name`（`string strName`）改為 Roslyn 確定性案例，5 段在 Roslyn 檢查中都在預期行號回報。LLM 語意案例由 66 段變為 61 段，驗證案例由 10 段變為 9 段（`hungarian-bool-parameter` 原為驗證案例）。沒有重跑評估，以上一輪保存的回應重新計算：

| 指標 | 第一輪 | 第二輪 | 平均 |
| --- | --- | --- | --- |
| 規範檢查：找到率（61 段） | 93.4% | 94% | **93.7%** |
| 驗證案例找到率（9 段） | 77.8% | 77.8% | **77.8%** |

- 驗證案例找到率下降，是因為移出的 `hungarian-bool-parameter` 原本 6 / 6 都找到；剩下的 9 段結果沒有變化。乾淨程式碼沒有 `RL1008` 的診斷，誤報率不受影響。
- 前綴與型別對不上的匈牙利命名（例如宣告成 `object` 的 `strName`）仍由模型判斷，評估集目前沒有這類案例。

詳細結果與先前版本的評估見 [`docs/review-evaluation.md`](docs/review-evaluation.md)。換用其他模型或調整 Prompt 後，用 `scripts/evaluate-review.sh` 重新比較。

### 公開 Demo 範例

[`datasets/review-demo/`](datasets/review-demo/) 內的程式碼均為本專案自行撰寫的合成範例，不包含公司、客戶或產品程式碼。每個案例的預期診斷記錄在 [`expected-results.json`](datasets/review-demo/expected-results.json)，可在 API 啟動後執行：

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
| `CodingConventionExample.cs` | 程式碼慣例：`RL2011` 自訂委派、`RL2005` 比較時用 `&`、`RL2008` 迴圈內串接字串、`RL2006` try-finally 只有 Dispose、`CA1031` catch `Exception` |
| `UserService.cs`（只審查第 4～7 行） | 只回報異動行上的 `RL0001`，不回報第 2 行的 `RL1002` |

> 整體摘要由 Roslyn 已確認的診斷產生；LLM 只提供個別改善建議。Demo script 驗證的是 Roslyn 可確認的診斷、例外情境與引用規則。

### 效能量測

在 Apple M5 Pro（64 GB）本機量測，詳細結果與量測方式見 [`docs/performance.md`](docs/performance.md)：

| 項目 | 平均 | P95 |
| --- | --- | --- |
| 文件索引（21 份、179 個片段） | 約 4.8 秒 | — |
| 檢索 Vector（預設） | 17 ms | 21 ms |
| Code Review（qwen3.6:35b-a3b，含 LLM 建議，Demo 7 個案例） | 1.37 秒 | 2.35 秒 |

- Review 的耗時約 96% 花在 LLM 產生建議，Roslyn 分析與資料庫合計只有數十毫秒；診斷越多，耗時越長（1 個診斷約 1 秒、6 個約 3 秒）。
- 改用 qwen3.6:35b-a3b 後，Review 平均由 2.01 秒（qwen3.5:9b）降為 1.37 秒：它是 MoE 模型，每個 token 只啟用約 3B 參數。開啟額外問題與獨立規範檢查時，2026-11-24 量測平均約 3.2 秒；2026-11-25 以逐條規範檢查重新量測約 8.3 秒（見 [Review 評估](#review-評估)）。
- 模型閒置 5 分鐘後 Ollama 會卸載模型，之後的第一次 Review 約 5 秒（載入模型）。

```bash
ROUNDS=10 scripts/measure-performance.sh http://localhost:5080   # 需要 curl、jq；API 與 Ollama 需已啟動
```

## 專案結構

每一層都依相同的功能領域分類（同一個顏色就是同一個功能領域），路徑規則為 `src/ReviewLens.{層}/{功能領域}/{使用案例}/`。

```mermaid
flowchart TB
    subgraph API["ReviewLens.Api"]
        direction LR
        A1["Reviews<br/>CreateReview · GetReview"]
        A2["Knowledge<br/>ImportDocument · SearchKnowledge"]
        A3["Health"]
        A1 ~~~ A2 ~~~ A3
    end

    subgraph INF["ReviewLens.Infrastructure"]
        direction LR
        D1["Reviews<br/>RoslynCodeAnalyzer · ReviewLensRules<br/>OllamaReviewAdvisor<br/>PostgresReviewRepository<br/>InMemoryReviewRepository"]
        D2["Knowledge<br/>PostgresKnowledgeRepository<br/>PostgresKnowledgeRetriever<br/>MarkdownHeadingChunker<br/>OllamaTextEmbedder"]
        D3["Database<br/>ReviewLensDbContext · Migrations<br/>PostgresHealthCheck"]
        D4["Ollama<br/>OllamaHealthCheck"]
        D1 ~~~ D2 ~~~ D3 ~~~ D4
    end

    subgraph APP["ReviewLens.Application"]
        direction LR
        B1["Reviews<br/>CreateReviewHandler<br/>GetReviewHandler"]
        B2["Knowledge<br/>ImportDocumentHandler<br/>SearchKnowledgeHandler"]
        B1 ~~~ B2
    end

    subgraph DOM["ReviewLens.Domain"]
        direction LR
        C1["Reviews<br/>CodeReview · ReviewFinding"]
        C2["Knowledge<br/>KnowledgeDocument · KnowledgeChunk"]
        C3["Common<br/>Entity · ContentHash"]
        C1 ~~~ C2 ~~~ C3
    end

    API --> APP
    INF --> APP
    APP --> DOM

    classDef reviews fill:#dbeafe,stroke:#2563eb,color:#1e3a8a
    classDef knowledge fill:#dcfce7,stroke:#16a34a,color:#14532d
    classDef shared fill:#f3f4f6,stroke:#6b7280,color:#1f2937
    class A1,B1,C1,D1 reviews
    class A2,B2,C2,D2 knowledge
    class A3,C3,D3,D4 shared
    style API fill:transparent,stroke:#94a3b8
    style INF fill:transparent,stroke:#94a3b8
    style APP fill:transparent,stroke:#94a3b8
    style DOM fill:transparent,stroke:#94a3b8
```

- **測試**：`tests/ReviewLens.UnitTests`（Domain 規則、Mapper、Embedding 轉接）、`tests/ReviewLens.IntegrationTests`（API、健康檢查、Swagger、架構規則），同樣依功能領域分資料夾。

### 根目錄設定檔

| 檔案 | 用途 |
| --- | --- |
| [`docker-compose.yml`](docker-compose.yml) | 啟動 PostgreSQL 17 + pgvector |
| [`docker/postgres/init/`](docker/postgres/init) | 資料庫初始化 SQL（啟用 `vector` 擴充） |
| [`.github/workflows/ci.yml`](.github/workflows/ci.yml) | CI：PR 合併前自動建置與測試 |
| [`.githooks/pre-push`](.githooks/pre-push) | 阻擋直接 push 到 `main` / `develop` |
| [`Directory.Packages.props`](Directory.Packages.props) | 集中管理 NuGet 套件版本 |
| [`global.json`](global.json) | 鎖定 .NET SDK 版本 |
| [`nuget.config`](nuget.config) | 只使用 nuget.org |
| [`dotnet-tools.json`](dotnet-tools.json) | 專案使用的 .NET 工具（dotnet-ef），執行 `dotnet tool restore` 安裝 |
| [`.env.example`](.env.example) | 環境變數範本（複製為 `.env` 使用） |
| [`datasets/microsoft-docs/sources.json`](datasets/microsoft-docs/sources.json) | 知識庫文件白名單（路徑、Learn 網址、分類、規則編號、固定的 commit） |
| [`scripts/`](scripts) | `fetch-docs.sh` 下載白名單文件、`import-docs.sh` 匯入知識庫、`evaluate-retrieval.sh` 檢索評估、`smoke-test.sh` Smoke Test |
| [`datasets/retrieval-eval/questions.json`](datasets/retrieval-eval/questions.json) | 檢索評估題目與預期文件 |
| [`datasets/review-demo/`](datasets/review-demo/) | 自行撰寫的公開 Code Review Demo 與預期結果 |

## 測試

```bash
dotnet test
```

目前共 434 個測試：

| 專案 | 數量 | 內容 |
| --- | --- | --- |
| `ReviewLens.UnitTests` | 364 | Domain 不變條件與狀態轉換、Value Object、強型別 Id、Mapper、Embedding 維度檢查、文件去重與白名單、DocFX 語法清除與切塊（含規範條目切塊）、`sources.json` 內容檢查、關鍵字查詢與 RRF 合併、Roslyn 分析（官方 CA 規則、自訂規則含欄位命名、程式碼慣例規則的正反例、規則產生的修正方式與 Review 評估案例、Nullable 註記、語法錯誤、缺少參考、Source Generator 的 partial 成員）、台灣用語轉換、建立 Review 與引用、規則提供修正方式時不呼叫 LLM、只審查異動行、依程式碼結構產生規範查詢與 RRF 合併、送給 LLM 的片段紀錄、LLM 回應驗證（行號、引用、重複、命名大小寫、規範原文、嚴重程度、逾時與格式錯誤）、JSON Schema、Prompt 與思考模式設定、獨立規範檢查、以 Roslyn 宣告資訊排除與名稱矛盾的說法（含基底型別與集合介面的後綴、非 `[Flags]` 列舉的複數、肯定前綴的布林屬性、廣為接受的縮寫、介面名稱的形容詞說法、名稱種類講錯的說法）、規範檢查附上宣告清單、`RL1007` 屬性與 Get 方法同名、`RL1008` 匈牙利命名（前綴與型別對得上才回報） |
| `ReviewLens.IntegrationTests` | 70 | 所有 API、驗證錯誤（含白名單、檢索模式、`sourcePath` 數量與 `changedLines` 範圍）、只審查異動行、除錯資訊（`debug=true` 與 `Reviews:AllowDebug`）、依文件路徑篩選、每份文件的片段數上限、健康檢查（含資料庫與 Ollama 連不上的情況）、Swagger、架構規則、資料庫儲存（含 Finding）與三種檢索模式、Review 附官方引用、連不上 Ollama 時的 Review、bge-m3 與 qwen3.5 |

有些測試需要外部服務，偵測不到時會自動略過：

| 標記 | 數量 | 需要 | 說明 |
| --- | --- | --- | --- |
| `[PostgresFact]` | 9 | `docker compose up -d` | 使用獨立的 `reviewlens_test` 資料庫，每次執行都會重建；以假的向量產生器取代 Ollama。CI 會啟動 PostgreSQL 並設定 `REVIEWLENS_TEST_POSTGRES`，此時連不上會直接失敗，不會略過 |
| `[OllamaFact]` | 5 | 本機 Ollama | 實際呼叫 bge-m3 與 qwen3.6:35b-a3b；CI 上沒有 Ollama，會顯示為「略過」。可用 `REVIEWLENS_TEST_OLLAMA_URL` 指定其他位址 |

### Smoke Test

確認實際部署的組合（真正的 PostgreSQL + Release 版本的 API）能正常運作，包含匯入 23 份官方文件並查詢。需要 `curl`、`jq` 與 `git`：

```bash
docker compose up -d --wait
scripts/fetch-docs.sh
dotnet run --project src/ReviewLens.Api --launch-profile http   # 另開一個終端機
scripts/smoke-test.sh http://localhost:5080
```

## 開發流程

```mermaid
flowchart LR
    F[功能分支<br/>feature/* · refactor/* · docs/*] -->|Pull Request + CI| D[develop<br/>預設分支]
    D -->|Release PR| M[main<br/>正式版本]
```

- 預設分支為 `develop`，`main` 保留給正式版本。
- `develop` 與 `main` 一律透過 Pull Request 合併；本機的 [`.githooks/pre-push`](.githooks/pre-push) 會擋下直接 push（需先執行 `git config core.hooksPath .githooks`）。
- [CI](.github/workflows/ci.yml) 的執行規則：

  | 情況 | Build & 單元 / 整合測試 | Smoke Test |
  | --- | --- | --- |
  | PR 合併到 `develop`、push 到 `develop` | ✅ | — |
  | PR 合併到 `main`、push 到 `main` | ✅ | ✅（測試通過後執行） |
  | 只修改 `*.md` 或 `docs/` | 不執行 | 不執行 |
  | 在 Actions 頁面手動執行 | ✅ | ✅ |

  Build & Test 會用 `docker-compose.yml` 啟動 PostgreSQL + pgvector，執行包含資料庫的整合測試。Smoke Test 同樣啟動 PostgreSQL，以 Release 設定打包並啟動 API（啟動時套用 Migration），下載白名單文件後執行 [`scripts/smoke-test.sh`](scripts/smoke-test.sh)，檢查健康狀態、Swagger、主要 API，以及匯入官方文件並查詢。
- 新增 NuGet 套件時，版本寫在 [`Directory.Packages.props`](Directory.Packages.props)，`.csproj` 只寫 `PackageReference`。
- 新增功能領域時，記得把名稱加到 `ArchitectureTests` 的 `AllowedTopLevelNamespaces`。

## 限制

目前的版本是**單檔 C# Review**：每次請求只分析一個 `.cs` 檔案的原始碼，沒有專案或 Solution 的資訊。因此：

| 項目 | 目前的做法 | 影響 |
| --- | --- | --- |
| 其他檔案的型別 | 看不到同一個專案的其他檔案（包含 `partial` 類別的其他部分） | 找不到型別的編譯錯誤（CS0246、CS1061 等）會略過，並在 `summary` 註明略過幾項；用到這些型別的程式碼，分析器可能因為缺少型別資訊而漏報 |
| NuGet 套件 | 只參考 API 執行環境的 .NET 10 與 ASP.NET Core 共用架構（以及 API 本身附帶的 `Microsoft.*` 組件） | 其他套件的型別（例如 Newtonsoft.Json、Dapper）無法解析，影響同上 |
| `targetFramework` | 只記錄在結果中 | 不論填哪個版本，都用 .NET 10 的參考組件與最新的 C# 語言版本分析 |
| `.editorconfig` 與專案設定 | 不讀取；規則嚴重程度固定（見[建立 Code Review](#建立-code-review)）；Nullable 只開啟註記（可以使用 `string?`，不會出現 CS8632）；隱含 `using` 固定為一般主控台專案的那一組 | 團隊自訂的命名或樣式規則不會套用；不知道專案是否開啟 Nullable，因此不回報可能為 null 的警告（例如 CS8602） |
| 規則範圍 | 編譯器、NetAnalyzers（CA 規則）與 ReviewLens 自訂規則（RL0001、RL1001～RL1008、RL2001～RL2011） | 不含 IDE 程式碼樣式規則（IDExxxx）；命名規範由 RL 規則代替 IDE1006，只涵蓋介面、型別、方法／屬性／事件、參數與欄位，不檢查區域變數（AI 提出的大小寫問題也一律不採用，因此區域變數的大小寫不會被指出）；程式碼慣例由 RL2001～RL2011 代替 IDE0007／IDE0008、IDE0049 等規則，無法讀取專案的 `.editorconfig` 調整 |
| 程式碼長度 | 上限 100,000 字元；超過 8,000 字元時只做 Roslyn 分析與官方引用 | 長檔案不會有 AI 改善建議 |
| 審查範圍 | 可用 `changedLines` 只審查異動行，但仍需提交整個檔案 | 一次只能送一個檔案；要審查整個 Pull Request 時，需要逐一對每個異動的檔案呼叫（`scripts/review-changes.sh`） |

這些限制是第一版（MVP）的範圍設定，改善方式見[未來改善方向](#未來改善方向)。

## Roadmap

| 階段 | 內容 | 狀態 |
| --- | --- | --- |
| Phase 1 | 專案骨架、FastEndpoints、Swagger、PostgreSQL + pgvector、CI、Ollama 安裝 | ✅ 完成 |
| Phase 2 | 官方文件索引：白名單、Markdown 切塊、Embedding、EF Core Migration、去重 | ✅ 完成（22 份文件） |
| Phase 3 | RAG 檢索：Query Embedding、pgvector Top-K、Metadata 篩選、檢索評估 | ✅ 完成（Vector Top-5 100%；依文件路徑篩選，API 以 `sourcePath` 參數開放） |
| Phase 4 | Roslyn 分析 + Ollama 產生 Review、JSON 驗證、引用檢查 | ✅ 完成（額外問題預設關閉，待較大模型評估） |
| Phase 5 | 測試補強、效能量測、文件與示範資料 | 🟡 進行中（測試、Demo、效能量測、全新環境重建驗證已完成） |

## 未來改善方向

依目前的[限制](#限制)、[效能量測](docs/performance.md)與[檢索評估](docs/retrieval-evaluation.md)整理，大致依優先順序排列。

### 分析範圍

| 項目 | 做法 | 解決的問題 |
| --- | --- | --- |
| 完整專案分析 | 以 Roslyn Workspace（`MSBuildWorkspace`）載入 `.csproj`／`.sln` | 看不到其他檔案與 NuGet 套件的型別、`targetFramework` 與 Nullable 設定沒有作用；大部分[限制](#限制)都能一併解決 |
| 套用 `.editorconfig` | 讀取專案的 `.editorconfig`，團隊設定優先於預設規則 | 團隊自訂的命名與嚴重程度不會套用 |
| 擴充規則 | 加入 IDE 程式碼樣式分析器（例如 IDE1006），可依 `.editorconfig` 調整 | 目前命名規則固定，不檢查區域變數，也無法依團隊慣例調整 |

### Review 品質

- **降低規範誤用**：複數、後綴、事件時態、慣用參數名稱、「依型別命名」、介面的形容詞說法與名稱種類講錯的誤報已由 Roslyn 宣告資訊排除；剩下的誤報大多是可以當名詞也可以當動詞的單字（類別 `Download`、屬性 `ExpiresAt`）。要處理前，需要先定好判斷原則（例如以 .NET API 的實際命名為依據），避免看到結果才調整。
- **提高送出規範後的找到率**：預期條目送出後模型約 95% 會指出；仍漏報或不穩定的有陣列屬性的 `Array` 後綴、泛型參數缺少 `T` 前綴，以及「以基底類別名稱結尾」的訊息沒有說出應加的後綴。每次調整後都需要另一批未參與調整的驗證案例。
- **預設開啟規範檢查**：找到率穩定達到 60% 以上、誤報率 ≤ 5% 後，預設開啟「額外問題」（`Ollama:AllowAdditionalFindings`），並讓它參與「有沒有問題」的判定。
- **語言檢查**：qwen3.6:35b-a3b 與 qwen3.5:9b 在評估中 100% 使用中文（qwen2.5:3b 只有 8～41%），但程式沒有檢查語言；換用其他模型時應以評估的中文比例確認。

### 知識庫與檢索

- **擴充官方文件**：加入更多 CA 規則頁與設計指南，讓更多診斷有官方引用。
- **擴充檢索評估**：題目目前只有 26 題且由開發者撰寫；加入由 Roslyn 診斷實際產生的查詢。文件增加、相似頁面變多後，重新比較 Hybrid，並評估 Reranking。

### 效能與整合

- **縮短 LLM 耗時**：Review 約 93% 的時間花在 LLM，且隨診斷數增加。開啟額外問題時平均約 8 秒，主要花在產生輸出的 token；減少規範檢查條數會降低找到率，Ollama 的平行處理設定對目前的模型沒有效果。可縮短每條檢查的輸出、只為重要的診斷產生建議，或改為非同步 Review。
- **非同步 Review**：大檔案或多個請求時，先回傳 `Pending`（Domain 已有這個狀態），在背景完成分析，再以 `GET /api/reviews/{id}` 取得結果。
- **PR 整合**：在 GitHub Actions 或 Azure DevOps 中，對 Pull Request 的每個異動 `.cs` 檔呼叫 API（帶 `changedLines`），把 Finding 留言到對應行。
- **容器化部署**：把 API 也放進 Docker Compose，一個指令啟動全部服務（Ollama 在 macOS 上仍建議原生執行，才能使用 GPU）。

## 知識來源與授權

- 知識庫內容只取自 [`dotnet/docs`](https://github.com/dotnet/docs) 的 Markdown 原始檔，並固定在特定 commit；不爬取 learn.microsoft.com 網頁，Learn 網址只作為引用連結。
- 目前白名單共 23 份（[`sources.json`](datasets/microsoft-docs/sources.json)）：C# 程式碼慣例、C# 識別碼命名慣例、.NET 命名設計指南、程式碼分析與程式碼樣式規則、非同步程式設計，以及 CA2007、CA1849、CA2000、CA1001、CA1031、CA1816、IDE1006 等規則頁。
- `:::code` 引用的範例程式碼檔案不在白名單內，匯入時會略過；文件中直接寫在 Markdown 的程式碼區塊會保留。
- `dotnet/docs` 的文件以 [CC-BY-4.0](https://github.com/dotnet/docs/blob/main/LICENSE) 授權、程式碼範例以 [MIT](https://github.com/dotnet/docs/blob/main/LICENSE-CODE) 授權。Review 結果會附上來源連結；本專案不重新散布下載的原始文件。
- [`datasets/review-demo/`](datasets/review-demo/) 的 C# 範例與預期結果由本專案自行撰寫，不含公司、客戶或產品程式碼。
- 本專案的授權尚未決定。
