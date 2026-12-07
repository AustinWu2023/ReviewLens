# ReviewLens

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/overview-dark.svg">
    <img src="docs/images/overview-light.svg" width="900" alt="ReviewLens 運作概念：C# 原始碼經 Roslyn 靜態分析，並從 dotnet/docs 官方文件檢索相關規範，再由本機 LLM 產生附官方引用的 Code Review 報告；證據不足時標示需要人工確認。">
  </picture>
</p>

以 Microsoft 官方 .NET 文件為知識來源，結合 Roslyn 靜態分析與本機 LLM（Ollama）的 **C# AI Code Review 系統**。所有元件都可以在本機執行，程式碼不需要送到外部服務。

> **開發狀態**：Phase 1～4 完成，Phase 5（測試與交付）進行中。一次可審查一個 C# 檔案，或一起提交最多 20 個檔案（可附上 `.csproj` 與 `.editorconfig`）；不是完整的 Solution 分析，見[限制](#限制)。

| 指標 | 結果 | 說明 |
| --- | --- | --- |
| 官方文件檢索 | Top-5 命中率 **100%** | 26 題，見[檢索評估](docs/retrieval-evaluation.md) |
| AI 規範檢查：找到率 | **79.6%** | 121 段需要語意判斷的違規程式碼（非驗證的 100 段為 88.2%）；Holdout 找到率 **38.9%**，見 [Review 評估](docs/review-evaluation.md) |
| AI 規範檢查：誤報率 | **7.3%**（目標 ≤ 5%） | 141 段乾淨程式碼（非驗證的 101 段為 2.8%）；AI 額外問題仍預設關閉 |
| Roslyn 確定性分析 | **23 / 23** | 都在預期行號回報；不依賴 LLM |
| Review 建議正確率 | **100%** | Roslyn 診斷的改善建議包含預期內容 |
| Review 效能 | **0.84 秒平均／1.45 秒 P95** | 預設設定；開啟 AI 額外問題約 15 秒 |

## 先看這裡

依目的閱讀：

| 目的 | 建議閱讀順序 |
| --- | --- |
| 第一次啟動 | [適用範圍](#適用範圍) → [快速開始](#快速開始) → [建立 Code Review](#建立-code-review) |
| 串接 API | [API](#api) → [建立 Code Review](#建立-code-review) → [一次審查多個檔案](#一次審查多個檔案) → [專案設定](#專案設定projectfileeditorconfig) |
| 審查 Git 異動或 Pull Request | [只審查異動](#只審查異動)（`scripts/review-changes.sh`：HTML 報告、`--post-pr` 留言到 GitHub PR） |
| 了解 RAG 品質 | [運作方式](#運作方式) → [檢索評估](#檢索評估) → [Review 評估](#review-評估) |
| 參與開發 | [技術堆疊與架構](#技術堆疊與架構) → [專案結構](#專案結構) → [測試](#測試) → [開發流程](#開發流程) |
| 評估是否能給團隊使用 | 先看上方指標，再看[限制](#限制)與[Roadmap](#roadmap-與未來改善方向)；一次最多分析 20 個一起提交的檔案，不是完整 Solution 分析 |

上方指標要分開解讀：檢索指標只回答「官方文件找得對不對」，Review 指標才回答「模型有沒有指出程式碼問題」。兩者不能相乘，也不能把沒有 finding 解讀成程式碼一定沒有問題。

---

## 目錄

- [先看這裡](#先看這裡)
- [運作方式](#運作方式)
- [適用範圍](#適用範圍)
- [技術堆疊與架構](#技術堆疊與架構)
- [快速開始](#快速開始)
- [API](#api)
- [評估與效能](#評估與效能)
  - [檢索評估](#檢索評估)
  - [Review 評估](#review-評估)
  - [效能](#效能)
- [公開 Demo 範例](#公開-demo-範例)
- [專案結構](#專案結構)
- [測試](#測試)
- [開發流程](#開發流程)
- [限制](#限制)
- [Roadmap 與未來改善方向](#roadmap-與未來改善方向)
- [知識來源與授權](#知識來源與授權)

---

## 運作方式

1. **Roslyn 靜態分析**：以 C# 編譯器、官方 CA 分析器與 ReviewLens 自訂規則（`RLxxxx`）找出可以確定的問題。規則清單見 [Roslyn 規則](docs/rules.md)。
2. **官方文件引用**：依規則編號，從 Microsoft 官方 GitHub 文件（[`dotnet/docs`](https://github.com/dotnet/docs)、[`dotnet/EntityFramework.Docs`](https://github.com/dotnet/EntityFramework.Docs)、[`dotnet/AspNetCore.Docs`](https://github.com/dotnet/AspNetCore.Docs)）建立的知識庫找出對應的規範段落，附在每個 Finding 上。
3. **LLM 改善建議**：本機 LLM（`qwen3.6:35b-a3b`）為每個診斷寫修正方式；機械式的修正（例如 `var` 改為明確型別）由規則直接產生，不交給模型。
4. **AI 規範檢查（選用，預設關閉）**：讓模型依官方規範找出 Roslyn 找不到的問題，例如名稱的詞性或縮寫。
5. **驗證**：模型的輸出要通過行號、引用、規範原文與 Roslyn 宣告資訊的驗證才會採用，建議中一定無法編譯的程式碼（例如 `new DbParameter()`）不採用，簡體字與中國大陸用語統一換成台灣用語；找不到足夠依據時標示「需要人工確認」，不捏造規則或網址。

摘要只由 Roslyn 已確認的診斷產生。LLM 的部分見 [LLM 改善建議與規範檢查](docs/llm-review.md)。

**第一版（MVP）範圍外**：自動修改或執行使用者的程式碼、跨專案的完整 Solution 分析、由伺服器自動在 Pull Request 留言（目前可用 `scripts/review-changes.sh --post-pr` 在本機執行後留言）、多租戶與權限系統。

## 適用範圍

目前能審查與不能審查的情境：

| 審查情境 | 狀態 | 依據 |
| --- | --- | --- |
| C# 語法與命名、程式碼慣例 | ✅ 已驗證（部分規範） | 編譯器診斷與 `RL1001`～`RL1008`、`RL2001`～`RL2011`；評估 23 個 Roslyn 案例都在預期行號回報（[規則](docs/rules.md)） |
| Microsoft Analyzer 規則 | ✅ 已驗證（部分規則） | NetAnalyzers 的 Warning 以上規則，另啟用 11 條有官方文件的 CA 規則；Demo 驗證 CA2007、CA1031 |
| Async/Await 不當使用 | ✅ 已驗證 | `RL0001`（async void）、`CA2007`（ConfigureAwait）、`CA1849`（同步等待）；AI 規範檢查另外找到阻塞等待與缺少 `Async` 尾碼（評估 5 個案例兩輪都找到；`Task.WaitAll` 已補上查詢） |
| 命名的語意問題（縮寫、詞性等） | 🟡 選用，預設關閉 | 開啟 AI 規範檢查（`Ollama:AllowAdditionalFindings`）後，評估找到率 79.6%、誤報率 7.3%（[評估](docs/review-evaluation.md)） |
| EF Core N+1 查詢 | 🟡 選用，預設關閉 | 開啟 AI 規範檢查後，迴圈內查詢與存取導覽屬性評估兩輪 6 / 6 指出，`Include` 沒有誤報；單檔看不到延遲載入設定，只能指出「可能」的 N+1（[做法](docs/llm-review.md#官方文件片段的找法)） |
| DbContext 生命週期、DI Scope 使用錯誤 | ✅ 已驗證（部分寫法） | `RL3001`～`RL3005`，以單元測試驗證；只認得 `DbContext`，其他服務的註冊在別的檔案看不到（[規則](docs/rules.md#dbcontext-生命週期與相依性注入rl3001rl3005)） |
| 多執行緒競爭問題 | 🟡 部分情境 | `CA2002` 回報鎖定 `this`、`Type`、字串；平行迴圈寫入共用變數或集合、在 `lock` 外修改 static 欄位由 AI 規範檢查找出（實例方法修改 static 集合已補上查詢）。單檔看不到程式實際怎麼被多執行緒呼叫（[規則](docs/rules.md#執行緒)） |
| SQL Injection、檔案路徑與命令注入 | ✅ 已驗證（部分寫法） | `CA2100`、`CA3001`／`CA3003`／`CA3006`，以單元與整合測試驗證；`FromSqlRaw`、Dapper 由 AI 規範檢查找出（評估兩輪 6 / 6）（[規則](docs/rules.md#注入類漏洞)） |
| 權限漏洞 | 🟡 部分情境 | `RL4001`：`[AllowAnonymous]` 讓 `[Authorize]` 失效；Controller 完全沒有 `[Authorize]` 不會指出，因為單檔看不到全域授權政策（[規則](docs/rules.md#授權rl4001)） |
| 跨檔案業務邏輯、Clean Architecture 相依方向 | ❌ 目前不支援 | [多檔 Review](#一次審查多個檔案) 只讓彼此的型別能解析，規則與 AI 仍是逐檔檢查，看不到專案結構，見[限制](#限制) |
| 快取失效與使用方式（Redis 與資料庫一致性） | 🟡 部分情境 | `RL5001`：只設滑動期限的記憶體快取；更新資料後沒有移除或更新快取由 AI 規範檢查找出（驗證案例中刪除後沒有移除快取 0 / 6）。整體的一致性策略（交易、寫入順序、多個實例）需要執行期與架構資訊，官方 .NET 文件也沒有涵蓋（[規則](docs/rules.md#快取rl5001)） |

「目前不支援」的項目，改善方向見 [Roadmap 與未來改善方向](#roadmap-與未來改善方向)。

## 技術堆疊與架構

| 類別 | 技術 |
| --- | --- |
| Framework | .NET 10 / C# 14 |
| API | ASP.NET Core + [FastEndpoints](https://fast-endpoints.com/) 9、Swagger（NSwag） |
| 資料庫 | PostgreSQL 17 + [pgvector](https://github.com/pgvector/pgvector)（HNSW 索引、cosine 距離）、EF Core 10（Migration） |
| Embedding | Ollama `bge-m3`（1024 維）+ Microsoft.Extensions.AI / OllamaSharp |
| 生成模型 | Ollama `qwen3.6:35b-a3b`（MoE，每個 token 只啟用約 3B 參數；JSON Schema 結構化輸出，關閉思考模式） |
| 靜態分析 | Roslyn（Microsoft.CodeAnalysis.CSharp）+ 官方 CA 規則（Microsoft.CodeAnalysis.NetAnalyzers） |
| 測試與 CI | xUnit、WebApplicationFactory、GitHub Actions |

採用 **Clean Architecture + Screaming Architecture + DDD 戰術模式**：

- **Clean Architecture**：相依方向只能由外往內。
- **Screaming Architecture**：每一層的第一層資料夾都是功能領域（`Reviews`、`Knowledge`），看資料夾就知道系統在做什麼；Application 每個 use case 一個 Handler。
- **DDD**：Aggregate 自己保護不變條件（例如 Review 的狀態只能 `Pending → Completed / Failed`），並使用 Value Object 與強型別 Id。

```mermaid
flowchart TB
    API[ReviewLens.Api<br/>FastEndpoints、Request/Response、驗證]
    APP[ReviewLens.Application<br/>Use Case Handler、結果 DTO、介面]
    DOM[ReviewLens.Domain<br/>Aggregate、Entity、Value Object]
    INF[ReviewLens.Infrastructure<br/>EF Core + pgvector、Markdown 切塊、Roslyn、Ollama]
    API --> APP
    APP --> DOM
    INF --> APP
    INF --> DOM
    API -.->|DI 註冊| INF
```

資料在各層之間透過各自的 DTO 傳遞，API 不直接使用 Domain（`Domain entity → Application DTO → API Response`）。這些規則由 [`ArchitectureTests`](tests/ReviewLens.IntegrationTests/Architecture/ArchitectureTests.cs) 在 CI 上自動檢查，例如 Application 只能相依於 Domain、Api 不得引用 Domain、Request/Response 必須是 record、第一層命名空間不得使用 `Services`、`Abstractions` 等技術性名稱。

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
- 資料表由 EF Core Migration 建立；Development 環境設定了 `Database:MigrateOnStartup=true`，啟動 API 時會自動套用。
- 預設密碼僅供本機開發；要修改時，把 [`.env.example`](.env.example) 複製為 `.env` 再編輯（`.env` 不會進版控），並同步修改 `src/ReviewLens.Api/appsettings.Development.json` 的連線字串。

### 3. 啟動 Ollama（選用）

```bash
ollama pull bge-m3            # Embedding 模型（1024 維）
ollama pull qwen3.6:35b-a3b   # 產生 Review 的模型（約 23 GB，執行時約需 25 GB 記憶體）
ollama list                   # 確認兩個模型都已下載
```

記憶體不足時，可以改用較小的 `qwen3.5:9b`（約 6.6 GB）：把 `Ollama:ChatModel` 設為 `qwen3.5:9b`，兩者的差異見 [Review 評估](docs/review-evaluation.md#模型比較2026-11-24)。

Development 環境的設定在 `src/ReviewLens.Api/appsettings.Development.json` 的 `Ollama` 區段：

| 設定 | 預設 | 說明 |
| --- | --- | --- |
| `BaseUrl` | 無（Development 為 `http://localhost:11434`） | 沒有設定時不會接上 Ollama，`/health` 顯示 `NotConfigured` |
| `EmbeddingModel`／`EmbeddingDimensions` | `bge-m3`／1024 | Embedding 模型 |
| `ChatModel` | `qwen3.6:35b-a3b` | 產生 Review 的模型 |
| `AllowAdditionalFindings` | `false` | 是否讓模型提出 Roslyn 以外的額外問題，見 [LLM 規範檢查](docs/llm-review.md#額外問題規範檢查) |
| `SeparateGuidelineCheck` | `true` | 額外問題改為每段規範各檢查一次 |
| `MaxGuidelineChecks` | 8 | 每次 Review 最多檢查幾段規範 |
| `SelectGuidelines` | `true` | 開啟額外問題時，另外由 LLM 挑選最多 2 段可能違反的規範（每次 Review 多 3 次 LLM 呼叫），見 [LLM 挑選的規範](docs/llm-review.md#llm-挑選的規範) |
| `ChatContextLength`／`MaxOutputTokens` | 16384／1500 | 模型的 context 長度與輸出上限 |
| `MaxCodeLength` | 24000 | 送給模型的程式碼長度上限（字元）；調整 context 長度時一併調整 |
| `ChatThink` | `false` | 關閉推論模型的思考模式；不支援思考模式的模型請設為 `null` |
| `TimeoutSeconds` | 120 | 呼叫模型的逾時 |

### 4. 啟動 API

```bash
dotnet run --project src/ReviewLens.Api --launch-profile http
curl http://localhost:5080/health
```

Swagger UI：**http://localhost:5080/swagger**

> 第一次啟動（資料庫還是空的）時，log 會出現一筆查詢 `__ef_migrations_history` 失敗的 `fail:` 訊息。這是 EF Core 在 Migration 紀錄表建立之前的正常檢查，不需要處理。

`/health` 回報 PostgreSQL 與 Ollama 的狀態，都正常時回傳 `"status": "Healthy"`：

| 情況 | 該相依服務的狀態 | HTTP |
| --- | --- | --- |
| 連線正常（Ollama 還要兩個模型都已下載） | `Healthy` | 200 |
| Ollama 已連線，但缺少模型 | `Degraded`（`data.missingModels` 列出缺少的模型） | 200 |
| 連不上 | `Unhealthy` | 503 |
| 沒有設定 | `NotConfigured` | 不影響整體狀態 |

不啟動 PostgreSQL 或 Ollama 也可以使用其他 API，資料存放位置依設定而定：

| 設定 | Code Review | 知識庫 | `retrievalMode` |
| --- | --- | --- | --- |
| PostgreSQL + Ollama（Development 預設） | PostgreSQL | PostgreSQL + pgvector，預設以 bge-m3 做語意檢索 | `Vector`（可用 `mode` 改為 `Keyword`、`Hybrid`） |
| 只有 PostgreSQL | PostgreSQL | 記憶體，關鍵字比對 | `InMemoryKeyword` |
| 都沒有（例如測試環境） | 記憶體 | 記憶體，關鍵字比對 | `InMemoryKeyword` |

記憶體中的資料在 API 重啟後會清空。

### 5. 匯入官方文件

知識庫只接受白名單（[`datasets/microsoft-docs/sources.json`](datasets/microsoft-docs/sources.json)）內的官方 GitHub 文件：`dotnet/docs`、`dotnet/EntityFramework.Docs`、`dotnet/AspNetCore.Docs`，每個 repo 各自固定在一個 commit。用 git sparse-checkout 只下載這些檔案，再透過 API 匯入：

```bash
scripts/fetch-docs.sh                          # 下載 3 個 repo 共 48 份文件，固定在 sources.json 記錄的 commit
scripts/import-docs.sh http://localhost:5080   # 匯入知識庫，可重複執行
```

- 本機下載與匯入各約十幾秒（PostgreSQL + Ollama，共 681 個片段）；內容沒變的文件回傳 `Unchanged`。
- 下載的文件放在 `datasets/microsoft-docs/` 下各 repo 的資料夾（例如 `dotnet-docs/`），不會進版控（避免重新散布原始文件）。
- 要更新文件時，修改 `sources.json` 中該 repo 的 `revision` 後重新執行這兩個腳本；要加入其他官方 repo 時，在 `repositories` 新增一筆，文件以 `repository` 指定來源。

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

不需要啟動 API；連線字串預設使用 `docker-compose.yml` 的本機設定，可用環境變數 `ConnectionStrings__ReviewLens` 覆寫。CI 會檢查 Migration 是否與目前的對應設定一致。

### 停止

```bash
docker compose stop      # 停止資料庫（保留資料）
docker compose down -v   # 刪除容器與資料
```

## API

| Method | Route | 說明 |
| --- | --- | --- |
| `POST` | `/api/reviews` | 提交 C# 原始碼，回傳附官方引用與改善建議的 Code Review（201 與 Location）；可附上 [`.csproj` 與 `.editorconfig`](#專案設定projectfileeditorconfig)；`format=html` 時回傳 [HTML 報告](#html-報告formathtml) |
| `POST` | `/api/reviews/batch` | 一次提交多個 C# 檔案（同一個專案），一起分析，每個檔案各一筆 Review；可附上 `.csproj` 與 `.editorconfig`；`format=html` 時回傳一份 HTML 報告 |
| `GET` | `/api/reviews/{id}` | 取得 Code Review，找不到回 404 |
| `POST` | `/api/knowledge/import` | 匯入 Markdown 文件到知識庫（切塊並產生向量） |
| `GET` | `/api/knowledge/search` | 查詢知識庫 Top-K 片段與來源 |
| `GET` | `/health` | 回報 PostgreSQL（含 pgvector）與 Ollama（含模型）狀態 |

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

回應（節錄）：

```json
{
  "reviewId": "358c8479-3e0a-4ffd-b1cb-901d5e6f6938",
  "fileName": "UserService.cs",
  "targetFramework": "net10.0",
  "status": "Completed",
  "summary": "Roslyn 分析完成，共 3 項（Error 0、Warning 2、Info 1）。1 項診斷由規則直接提供修正方式。AI（qwen3.6:35b-a3b）已為 2 項已確認診斷提供改善建議。",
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
      "suggestion": "將方法回傳型別從 'async void' 改為 'async Task'，例如：'public async Task SaveUser()'",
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
      "...": "其餘 2 項：RL1002（類別名稱 userService，規則直接建議改為 UserService）、CA2007（ConfigureAwait），同樣附有 suggestion 與官方引用"
    }
  ]
}
```

- 一次只分析一個 `.cs` 檔案，不會讀取專案的其他檔案或 NuGet 套件，詳見[限制](#限制)；用到同專案其他檔案的型別時，改用[一次審查多個檔案](#一次審查多個檔案)。`.csproj` 與 `.editorconfig` 可以一起提交，見[專案設定](#專案設定projectfileeditorconfig)。
- `fileName` 必須是 `.cs` 檔且不可包含路徑；`code` 上限 100,000 字元。
- 原始程式碼只用來建立 Roslyn Compilation 做分析，**不會 Emit 或執行，也不會保存**（只保存雜湊）。
- 每個 Finding 都是 Roslyn 可以確認的診斷（`source: RoslynConfirmed`），規則與引用方式見 [Roslyn 規則](docs/rules.md)。開啟 AI 額外問題時，另外會有 `GuidelineSupported`（有有效引用）或 `NeedsHumanReview`（沒有）的 Finding。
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

#### 一次審查多個檔案

`POST /api/reviews/batch` 一次提交同一個專案的多個檔案，Roslyn 以同一個 Compilation 分析：彼此的型別、`partial` 類別的其他部分都能解析，單檔分析時因缺少參考而略過的錯誤也能確認（例如另一個檔案的方法回傳 `string`，卻指定給 `int`）。

```bash
curl -X POST http://localhost:5080/api/reviews/batch \
  -H "Content-Type: application/json" \
  -d '{
    "files": [
      { "fileName": "OrderService.cs", "code": "...", "changedLines": [{ "start": 3, "end": 6 }] },
      { "fileName": "IOrderRepository.cs", "code": "..." }
    ],
    "targetFramework": "net10.0"
  }'
```

回應為 200，每個檔案各一筆 Review（格式與單檔相同），依請求的檔案順序：

```json
{
  "summary": "共 2 個檔案，1 項問題（Error 1、Warning 0、Info 0），1 個檔案有問題。",
  "reviews": [
    { "reviewId": "…", "fileName": "OrderService.cs", "findings": [ { "startLine": 7, "diagnosticId": "CS0029", "...": "…" } ], "...": "…" },
    { "reviewId": "…", "fileName": "IOrderRepository.cs", "findings": [], "...": "…" }
  ]
}
```

- 最多 20 個檔案、總長 300,000 字元（每個檔案另有 100,000 字元的上限）；同一批次的檔名不可重複（不分大小寫）。每個檔案的驗證規則與單檔相同，錯誤欄位以 `files[0].fileName` 這樣的路徑標示。
- `changedLines` 依檔案分別指定；`targetFramework` 所有檔案共用。
- 每個檔案各建立一筆 Review，可再以 `GET /api/reviews/{id}` 個別取得。
- 官方引用與 AI 建議仍逐檔處理（模型每次只看到一個檔案），開啟 AI 時每個檔案約 15 秒，依序完成。
- `format=html` 時回傳一份 HTML 報告：整批摘要與目錄，之後每個檔案一節；安全措施與單檔的 [HTML 報告](#html-報告formathtml) 相同。`debug=true` 時每筆 Review 各自附上除錯資訊。

#### 專案設定（`projectFile`、`editorConfig`）

單檔與多檔 Review 都可以加上兩個選用欄位，套用專案的設定（多檔時所有檔案共用）：

```bash
curl -X POST http://localhost:5080/api/reviews \
  -H "Content-Type: application/json" \
  -d '{
    "fileName": "Program.cs",
    "code": "...",
    "projectFile": "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>",
    "editorConfig": "root = true\n\n[*.cs]\ndotnet_diagnostic.CA2007.severity = none\n"
  }'
```

| 欄位 | 套用的設定 |
| --- | --- |
| `projectFile`（`.csproj` 的內容） | `Nullable`（`enable` 時回報 CS8602 這類 null 警告）、`ImplicitUsings` 與 SDK（`Microsoft.NET.Sdk.Web`、`Microsoft.NET.Sdk.Worker` 會加入 ASP.NET Core 與 Hosting 的 using）、`<Using Include/Remove>`（含 `Alias`、`Static`）、`NoWarn`、`LangVersion` |
| `editorConfig`（`.editorconfig` 的內容） | `dotnet_diagnostic.<規則>.severity`（`none`／`silent` 不回報；也能調高預設啟用的規則，例如把 CA2007 改為 `warning`）、`dotnet_analyzer_diagnostic.category-*.severity`，以及分析器讀取的其他選項（例如 `dotnet_code_quality.*`） |

- 只當文字解析，**不執行 MSBuild**，也不讀取任何其他檔案或套件：`.csproj` 以停用 DTD 與外部實體的 XML 解析器讀取，只看沒有 `Condition` 的屬性與項目，值含有 `$(...)` 的略過（無法求值）。
- 沒有設定的項目沿用預設（Nullable 只開啟註記、加入一般專案的隱含 `using`），因為可能定義在 `Directory.Build.props`。
- `.csproj` 的 `NoWarn` 優先於 `.editorconfig`（與 MSBuild 相同）。
- 提交的檔案名稱不含路徑，`.editorconfig` 視為與檔案位於同一個資料夾：`[*.cs]`、`[*Tests.cs]` 這類區段會套用，指定子資料夾的區段（例如 `[tests/**.cs]`）不會。
- `summary` 會註明套用的設定，例如「已套用專案設定（.csproj：Microsoft.NET.Sdk.Web、Nullable enable；.editorconfig）。」
- 兩個欄位各自上限 100,000 字元；`.csproj` 不是有效的 XML、根元素不是 `Project`，或 `Nullable`、`ImplicitUsings`、`LangVersion`、`<Using>` 的值無效時回傳 400，並說明原因。

#### 只審查異動

加上 `changedLines`（行號從 1 開始，含頭尾）時，只回報與這些行重疊的 Finding，例如只審查這次 Git Diff 修改的部分：

```json
{
  "fileName": "UserService.cs",
  "code": "...（整個檔案的內容）...",
  "changedLines": [{ "start": 3, "end": 6 }, { "start": 12, "end": 12 }]
}
```

- Roslyn 仍然分析整個檔案，但只保留與異動行重疊的診斷；官方引用與 LLM 建議也只處理這些診斷，異動越少越快。跨越多行的診斷只要有一行異動就會保留。
- `summary` 會註明審查範圍，例如「只審查異動的 4 行（1 段），未異動行上的 1 項診斷已略過。」
- `start` 必須大於或等於 1、`end` 不可小於 `start` 或超過程式碼的行數、最多 1,000 段；空陣列回傳 400。

用 [`scripts/review-changes.sh`](scripts/review-changes.sh) 可以直接審查 Git 的異動：以 `git diff -U0` 找出新增或修改的行，所有異動的檔案一次送到[多檔 Review](#一次審查多個檔案)，彼此的型別都能解析。

```bash
scripts/review-changes.sh                                                  # 這次修改的所有 .cs 檔案（與 HEAD 比較，含尚未 commit 的修改）
scripts/review-changes.sh --base origin/develop                            # 整個 PR 相對於目標分支的異動
scripts/review-changes.sh --base origin/develop --html review.html && open review.html   # 輸出 HTML 報告
scripts/review-changes.sh src/Orders/OrderService.cs                       # 只審查指定的檔案
```

- 不指定檔案時，審查所有新增或修改的 `.cs` 檔案，以及尚未加入 Git 的新 `.cs` 檔案（審查整個檔案）；已刪除、或只有刪除行的檔案不送出。可在儲存庫的任何子資料夾執行。
- 超過 API 上限（20 個檔案、總長 300,000 字元）或有同名檔案（例如不同資料夾的 `Program.cs`）時自動分批，盡量少分批；不同批之間看不到彼此的型別。超過 100,000 字元的檔案略過。
- 自動一起送出[專案設定](#專案設定projectfileeditorconfig)：每個檔案從所在的資料夾往上（到儲存庫根目錄為止）找最近的 `.csproj`，以及沿路的 `.editorconfig`（遇到 `root = true` 為止，由外而內合併，內層優先）。不同專案（或 `.editorconfig` 不同）的檔案分在不同批；同一個資料夾有多個 `.csproj` 時不送出 `.csproj`。加上 `--no-settings` 則不送出。
- `--url` 指定 API 位址（預設 `$REVIEWLENS_URL` 或 `http://localhost:5080`）；舊的用法 `review-changes.sh <檔案> [比較基準] [API 位址]` 仍可使用。
- 只使用 bash 3.2 的語法，macOS 內建的 `/bin/bash` 即可執行；需要 `git`、`curl`、`jq`。

加上 `--post-pr` 會把問題留言到 GitHub Pull Request 對應的行：在本機執行審查，再用 `gh` 送出一則 PR review（類型為 Comment，不會核准或要求修改），每個問題一則行內留言。

```bash
scripts/review-changes.sh --post-pr --dry-run   # 預覽要留言到目前分支 PR 的內容，不實際留言
scripts/review-changes.sh --post-pr             # 審查目前分支的 PR 並留言
scripts/review-changes.sh --post-pr 123         # 指定 PR 編號
```

- 比較基準固定為 PR 目標分支與 HEAD 的 merge-base（與 GitHub 上的 PR 差異相同），因此不能與 `--base`、`--html` 一起使用；尚未加入 Git 的檔案不審查。
- 本機 HEAD 必須與 PR 最新的 commit 相同，且沒有尚未 commit 的 `.cs` 修改，行號才會與 GitHub 上的一致；不符合時停止並說明原因。
- 重新執行時，已經留言過的問題（同一個檔案、規則與行號，以留言中的隱藏標記比對）不會重複留言。
- 問題跨越多行時，留言標在範圍內第一個有異動的行；找不到可留言的行的問題列在 review 的摘要中。
- 留言中的 `@` 與 `#數字` 會加上零寬字元，避免通知其他人或連到 Issue；程式碼片段（反引號內）保持原樣，複製後仍可使用。
- 需要已登入的 [`gh`](https://cli.github.com/)（`gh auth login`），以及對該儲存庫的留言權限。

#### HTML 報告（`format=html`）

`POST /api/reviews?format=html` 回傳給人閱讀的 HTML 報告，而不是 JSON：摘要、問題清單，以及加上行號的程式碼，問題標在對應的行並顯示在該行下方（類似 Pull Request 的行內留言），只審查異動時異動的行也會標出。

```bash
curl -s -X POST "http://localhost:5080/api/reviews?format=html" \
  -H "Content-Type: application/json" \
  -d '{"fileName": "UserService.cs", "code": "public class userService\n{\n    public async void SaveUser() { }\n}"}' \
  -o review.html && open review.html
```

- 回應同樣是 201 與 `Location`，之後可以用 `GET /api/reviews/{id}` 取得同一筆 Review 的 JSON。
- 程式碼不保存，因此只有建立 Review 時能取得 HTML 報告，`GET` 不提供。
- 防範 XSS：程式碼、檔名與 AI 產生的內容一律經過 HTML 編碼；官方文件連結只接受 `http`／`https` 網址；回應帶有 `Content-Security-Policy`（禁止所有 script，樣式只允許報告本身的那一段）與 `X-Content-Type-Options: nosniff`。
- `format` 只能是 `json`（預設）或 `html`；`debug=true` 只支援 JSON，與 `format=html` 一起使用時回傳 400。

#### 除錯資訊（`debug=true`）

`POST /api/reviews?debug=true` 會在回應中多一個 `debug` 欄位，列出實際送給 LLM 的官方片段，用來檢查檢索品質。這些資訊不保存，`GET /api/reviews/{id}` 不會回傳。

當 AI 有提出但被 `ReviewAdviceValidator` 捨棄的建議時，`debug` 也會包含 `adviceRejections`，逐筆記錄 `reason`、行號、類別、識別碼與引用代號。這可用來區分「模型提出了建議但驗證器拒絕」與「模型沒有提出建議」；它不會改變正式 finding，也不會出現在一般 response 中。

```json
"debug": {
  "adviceRequested": true,
  "adviceRejections": [],
  "evidence": [
    { "label": "E1", "source": "Diagnostic", "chunkId": "…", "title": "Asynchronous programming scenarios", "heading": "Return 'async void' only from event handlers", "url": "https://learn.microsoft.com/dotnet/csharp/asynchronous-programming/async-scenarios", "content": "…" },
    { "label": "E2", "source": "Related", "chunkId": "…", "title": "C# coding conventions", "heading": "String data", "url": "…", "content": "…" }
  ]
}
```

- `source`：`Diagnostic` 是依診斷的規則編號找到的引用；`Related` 是依程式碼結構檢索到的相關規範（見 [官方文件片段的找法](docs/llm-review.md#官方文件片段的找法)）。
- 需要設定 `Reviews:AllowDebug=true`（Development 環境已開啟）；未開啟時帶 `debug=true` 會回傳 400。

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

# 依 metadata 篩選：命名類的設計指南中，❌ DO NOT 的條目
curl "http://localhost:5080/api/knowledge/search?query=class%20name%20prefix&category=Naming&kind=DesignGuideline&strength=DoNot"
```

匯入：

- `sourcePath` 與 `sourceRevision` 必填；`sourcePath` 必須在白名單內，`sourceUrl` 必須與白名單記錄的 Learn 網址相同，否則回傳 400。
- 先清除 DocFX 語法（`:::code`、`[!INCLUDE]`、`> [!NOTE]`、`<xref:>`、連結網址等），再依 H2/H3 標題切塊，並用 bge-m3 為每個片段產生向量。
- 章節內有兩條以上規範條目時，再**以條目切塊**：設計指南以 ✔️／❌ 開頭的規範（含表格列）、程式碼慣例的頂層清單項目各自成為一個片段，讓引用與規範檢查都能對準單一規範。
- 以 `sourcePath` 判斷是否為同一份文件：內容、切塊結果與 metadata 都沒變時回傳 `Unchanged`；任一項改變時取代舊版並回傳 `Updated`。
- Metadata：`category`、`ruleId`、`targetFramework`、`kind` 沒有指定時使用白名單的設定。
  - `kind`（規則類型）：`AnalyzerRule`（CA／IDE 規則頁，一定有 `ruleId`）、`DesignGuideline`（官方設計與使用建議）、`CodingStyle`（C# 程式碼風格慣例）。`kind` 與 `ruleId` 不一致時回傳 400。
  - `targetFramework`：最低適用版本（netX.Y），例如 HybridCache 文件為 `net9.0`；沒有版本限制的文件不填。
  - 每個片段另外記錄規範強度 `strength`：由開頭的 ✔️ DO、✔️ CONSIDER、❌ AVOID、❌ DO NOT 辨識為 `Do`、`Consider`、`Avoid`、`DoNot`，沒有標記時為 null。

查詢：

- 結果包含片段內容、章節、來源網址、分數與 metadata（`category`、`ruleId`、`kind`、`strength`、`targetFramework`）；同一份文件最多回傳 2 個片段（篩選後只剩一份文件時不限）。
- 篩選參數：`sourcePath`、`category`（不分大小寫）、`ruleId`、`kind`、`strength` 可重複指定，同一參數的多個值之間為 OR，不同參數之間為 AND；`targetFramework` 會排除最低適用版本比它新的文件。
- Review 也使用這些 metadata：診斷引用以 `ruleId` 找規則頁（RL 規則用規則指定的文件）；給 AI 的額外參考只在 `DesignGuideline` 與 `CodingStyle` 文件內檢索，並依 Review 的 `targetFramework` 排除不適用的版本限定文件。
- `mode` 指定檢索策略（PostgreSQL + Ollama 時才支援 `Vector` 與 `Hybrid`）：

  | `mode` | 做法 | `score` 的意義 |
  | --- | --- | --- |
  | `Vector`（預設） | bge-m3 向量 + pgvector cosine 距離 | cosine 相似度，越接近 1 越相似 |
  | `Keyword` | PostgreSQL 全文檢索（英文斷詞，章節標題權重較高） | `ts_rank_cd` |
  | `Hybrid` | 兩者各取前幾名，以 Reciprocal Rank Fusion（k = 60）合併 | RRF 分數 |

## 評估與效能

所有量測都在 Apple M5 Pro（64 GB）本機進行，評估用的案例都是自行撰寫的合成程式碼。

### 檢索評估

用 26 題（以中文為主，混合識別字）比較三種檢索策略，詳見 [`docs/retrieval-evaluation.md`](docs/retrieval-evaluation.md)：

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

- [`questions.json`](datasets/retrieval-eval/questions.json) 是查詢；[`qrels.json`](datasets/retrieval-eval/qrels.json) 是人工相關性標註（`3` 為直接答案、`1` 為補充資料）。尚未標註的題目暫時沿用 `questions.json` 的 `expected` 文件作為相關資料，應逐步補成檔案／章節層級標註。
- 結果預設寫入被 Git 忽略的 `artifacts/evaluation/`；用 `--output <路徑>` 可指定檔案，便於比較不同 embedding、chunking 或檢索模式。
- 設定 `--judge-url` 與 `--judge-model`（或 `JUDGE_URL`／`JUDGE_MODEL`）後，工具會用本機 Ollama 跑 ReviewLens 的結構化 JSON judge。它強制關閉思考模式、上限 120 token，輸出 1～5 分與繁中理由；baseline（`qwen3.6:35b-a3b`、Vector、Top-5）為 **4.31 / 5.00**（26 / 26 題可解析）。
- 本機 judge 用於同一模型下的趨勢比較，不作為 CI 合併門檻。未來使用 GPT-4o 等遠端模型時，另以 `Microsoft.Extensions.AI.Evaluation.Quality` 的 `RetrievalEvaluator` 作為校準路徑，兩者結果不可直接混合。
- 所有評估案例都是自行撰寫的合成程式碼；Holdout 找到率 38.9% 顯示對新案例仍需人工確認，不能把「沒有 finding」解讀成程式碼沒有問題。

### Review 評估

用 [`datasets/review-eval/cases.json`](datasets/review-eval/cases.json) 衡量 AI 規範檢查（開啟額外問題）的表現，詳見 [`docs/review-evaluation.md`](docs/review-evaluation.md)：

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
- 誤報率超過目標，AI 額外問題維持預設關閉。各次調整的過程與結果見[調整歷程](docs/review-evaluation.md#調整歷程)。
- 完整評估需要本機 Ollama、兩輪約 6～7 小時，不在 CI 執行。CI 改以[驗證器回歸測試](docs/review-evaluation.md#驗證器回歸測試ci)重放過去評估中 AI 實際提出的問題（[`advice-regression.json`](datasets/review-eval/advice-regression.json)），確認擋誤報的規則沒有被改壞、命中的違規沒有被誤刪，不需要呼叫模型。

### 效能

| 項目 | 平均 | P95 |
| --- | --- | --- |
| 文件匯入（33 份、569 個片段，2026-11-29） | 約 11 秒 | — |
| 檢索 Vector（預設，940 個片段） | 19 ms | 24 ms |
| Code Review（預設設定，Demo 7 個案例） | 0.84 秒 | 1.45 秒 |
| Code Review（開啟額外問題） | 15.2 秒 | 23.7 秒 |

- Review 的耗時大多花在 LLM，Roslyn 分析、Embedding 與資料庫合計約 0.1 秒；改善建議全部由規則產生的檔案不呼叫 LLM（約 50～80 ms）。開啟額外問題時，每次 Review 要多呼叫最多 8 次規範檢查，以及挑選規範的呼叫（平均共約 10.5 次）。
- 模型端一次只處理一個請求，提高 `OLLAMA_NUM_PARALLEL` 沒有明顯幫助（4 時只快 2.5%）。
- 模型閒置 5 分鐘後 Ollama 會卸載模型，之後的第一次 Review 約 5 秒、開啟額外問題約 24 秒（載入模型）。
- 量測方式見 [`docs/performance.md`](docs/performance.md)：

  ```bash
  ROUNDS=5 scripts/measure-performance.sh http://localhost:5080
  ```

### 公開 Demo 範例

[`datasets/review-demo/`](datasets/review-demo/) 內的程式碼均為本專案自行撰寫的合成範例，預期診斷記錄在 [`expected-results.json`](datasets/review-demo/expected-results.json)：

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

## 專案結構

每一層都依相同的功能領域分類（同一個顏色就是同一個功能領域），路徑規則為 `src/ReviewLens.{層}/{功能領域}/{使用案例}/`。

```mermaid
flowchart TB
    subgraph API["ReviewLens.Api"]
        direction LR
        A1["Reviews<br/>CreateReview · CreateReviewBatch<br/>GetReview"]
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

測試專案（`tests/ReviewLens.UnitTests`、`tests/ReviewLens.IntegrationTests`）同樣依功能領域分資料夾。

根目錄與其他重要檔案：

| 檔案 | 用途 |
| --- | --- |
| [`docker-compose.yml`](docker-compose.yml)、[`docker/postgres/init/`](docker/postgres/init) | 啟動 PostgreSQL 17 + pgvector，初始化時啟用 `vector` 擴充 |
| [`.github/workflows/ci.yml`](.github/workflows/ci.yml) | CI：PR 合併前自動建置與測試 |
| [`.githooks/pre-push`](.githooks/pre-push) | 阻擋直接 push 到 `main` / `develop` |
| [`Directory.Packages.props`](Directory.Packages.props) | 集中管理 NuGet 套件版本 |
| [`global.json`](global.json)、[`nuget.config`](nuget.config)、[`dotnet-tools.json`](dotnet-tools.json) | 鎖定 .NET SDK 版本、只使用 nuget.org、專案使用的 .NET 工具（dotnet-ef） |
| [`.env.example`](.env.example) | 環境變數範本（複製為 `.env` 使用） |
| [`datasets/microsoft-docs/sources.json`](datasets/microsoft-docs/sources.json) | 知識庫文件白名單（路徑、Learn 網址、分類、規則類型、規則編號、最低適用版本、固定的 commit） |
| [`datasets/retrieval-eval/`](datasets/retrieval-eval/)、[`datasets/review-eval/`](datasets/review-eval/) | 檢索評估題目、Review 評估案例 |
| [`datasets/review-demo/`](datasets/review-demo/) | 公開 Code Review Demo 與預期結果 |
| [`tools/ReviewLens.Evaluation/`](tools/ReviewLens.Evaluation/) | 離線檢索排序評估 CLI；計算 NDCG、Fidelity 與 Holes，不會隨 API 部署 |
| [`docs/`](docs) | [Roslyn 規則](docs/rules.md)、[LLM 改善建議與規範檢查](docs/llm-review.md)、[檢索評估](docs/retrieval-evaluation.md)、[Review 評估](docs/review-evaluation.md)、[效能量測](docs/performance.md) |

`scripts/` 內的腳本：

| 腳本 | 用途 |
| --- | --- |
| `fetch-docs.sh`、`import-docs.sh` | 下載白名單文件、匯入知識庫 |
| `review-changes.sh` | 只審查 Git 異動的行，所有異動檔連同專案設定一次送出，可輸出 HTML 報告或留言到 GitHub PR |
| `run-review-demo.sh` | 執行公開 Demo 並比對預期結果 |
| `evaluate-retrieval.sh`、`evaluate-retrieval-ranking.sh`、`evaluate-review.sh` | 文件命中、排序品質、Review 評估 |
| `build-advice-regression.py` | 從完整評估的結果產生驗證器回歸資料 |
| `measure-performance.sh` | 效能量測 |
| `smoke-test.sh` | Smoke Test |

## 測試

```bash
dotnet test
```

目前共 1,032 個測試：

| 專案 | 數量 | 內容 |
| --- | --- | --- |
| `ReviewLens.UnitTests` | 919 | Domain 不變條件、Value Object、Mapper；文件白名單、DocFX 語法清除與切塊；檢索查詢與 RRF 合併；Roslyn 分析與 RL 規則的正反例（含 Review 評估案例）；SQL 字串的判斷與注入類規則；N+1、授權、執行緒、快取、分頁、DI 處置、middleware 與型別名稱的規範查詢；DbContext 生命週期與 DI 規則；快取期限規則；多個 repo 的白名單；LLM 的 Prompt、JSON Schema、回應驗證與 rejection telemetry；重放過去評估的 AI 問題（驗證器回歸測試）；評估案例本身的檢查（乾淨案例沒有診斷、改善建議案例的診斷位置）；台灣用語與簡體字轉換；AI 建議中程式碼的編譯確認；.csproj 解析與專案設定套用到 Roslyn（Nullable、LangVersion、using、NoWarn、.editorconfig 的嚴重程度） |
| `ReviewLens.IntegrationTests` | 158 | 所有 API 與驗證錯誤、只審查異動行、多檔 Review（跨檔案型別、逐檔異動行、上限）、專案設定（Web SDK 的 using、Nullable、.editorconfig、無效的 .csproj 與 DTD）、除錯資訊、HTML 報告（內容與 XSS 防護、安全標頭）、健康檢查、Swagger、架構規則、資料庫儲存與三種檢索模式、連不上 Ollama 時的 Review、Controller 參數流入 SQL 與檔案路徑、匯入其他官方 repo 的文件 |

有些測試需要外部服務，偵測不到時會自動略過：

| 標記 | 數量 | 需要 | 說明 |
| --- | --- | --- | --- |
| `[PostgresFact]` | 9 | `docker compose up -d` | 使用獨立的 `reviewlens_test` 資料庫，每次執行都會重建；以假的向量產生器取代 Ollama。CI 會啟動 PostgreSQL 並設定 `REVIEWLENS_TEST_POSTGRES`，此時連不上會直接失敗，不會略過 |
| `[OllamaFact]` | 5 | 本機 Ollama | 實際呼叫 bge-m3 與 qwen3.6:35b-a3b；CI 上沒有 Ollama，會顯示為「略過」。可用 `REVIEWLENS_TEST_OLLAMA_URL` 指定其他位址 |

### Smoke Test

確認實際部署的組合（真正的 PostgreSQL + Release 版本的 API）能正常運作，包含匯入 48 份官方文件並查詢：

```bash
docker compose up -d --wait
scripts/fetch-docs.sh
dotnet run --project src/ReviewLens.Api --launch-profile http   # 另開一個終端機
scripts/smoke-test.sh http://localhost:5080
```

## 開發流程

```mermaid
flowchart LR
    F[功能分支<br/>feature/* · fix/* · test/* · refactor/* · docs/*] -->|Pull Request + CI| D[develop<br/>預設分支]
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

  Build & Test 會啟動 PostgreSQL + pgvector，執行包含資料庫的整合測試。Smoke Test 以 Release 設定打包並啟動 API，下載白名單文件後執行 [`scripts/smoke-test.sh`](scripts/smoke-test.sh)。
- 新增 NuGet 套件時，版本寫在 [`Directory.Packages.props`](Directory.Packages.props)，`.csproj` 只寫 `PackageReference`。
- 新增功能領域時，記得把名稱加到 `ArchitectureTests` 的 `AllowedTopLevelNamespaces`。

## 限制

目前的版本是**檔案層級的 C# Review**：每次請求分析一個 `.cs` 檔案，或[一起提交的多個檔案](#一次審查多個檔案)（最多 20 個），沒有 Solution 的資訊；專案的 `.csproj` 與 `.editorconfig` 可以選擇一起提交。

| 項目 | 目前的做法 | 影響 |
| --- | --- | --- |
| 其他檔案的型別 | 只看得到一起提交的檔案（單檔時只有自己；多檔時彼此的型別與 `partial` 類別的其他部分都能解析） | 沒有提交的檔案中的型別無法解析：相關的編譯錯誤（CS0246、CS1061 等）會略過，並在 `summary` 註明；用到這些型別的程式碼，分析器可能漏報。CS1061 這類錯誤即使型別能解析也一律略過（成員可能是沒有提交的檔案中的擴充方法） |
| AI 建議與規範檢查 | 多檔時仍逐檔送給模型，每次只附上該檔案的程式碼 | 模型看不到其他檔案的內容，跨檔案的問題（例如介面與實作不一致）不會被指出 |
| NuGet 套件 | 只參考 .NET 10 與 ASP.NET Core 共用架構（以及 API 本身附帶的 `Microsoft.*` 元件） | 其他套件的型別（例如 Newtonsoft.Json、Dapper）無法解析，影響同上 |
| `targetFramework` | 只記錄在結果中 | 一律用 .NET 10 的參考元件分析；C# 語言版本預設為最新，可由 `projectFile` 的 `LangVersion` 指定 |
| `.editorconfig` 與專案設定 | 選用的 [`projectFile`、`editorConfig`](#專案設定projectfileeditorconfig) 只當文字解析：不執行 MSBuild，不讀取 `Directory.Build.props`、`Condition` 與 `$(...)`；沒有提交時，Nullable 只開啟註記、隱含 `using` 為一般專案的那一組、規則嚴重程度固定 | 定義在 `Directory.Build.props` 或有條件的設定不會套用；`.editorconfig` 中指定子資料夾的區段不會套用；沒有提交 `.csproj` 時不回報可能為 null 的警告（例如 CS8602） |
| 規則範圍 | 編譯器、NetAnalyzers（CA 規則）與 ReviewLens 自訂規則（RL0001、RL1001～RL1008、RL2001～RL2011、RL3001～RL3005、RL4001、RL5001） | 不含 IDE 程式碼樣式規則（IDExxxx）；命名大小寫只涵蓋介面、型別、方法／屬性／事件、參數與欄位，不檢查區域變數 |
| 程式碼長度 | 上限 100,000 字元；超過 24,000 字元時只做 Roslyn 分析與官方引用 | 很長的檔案不會有 AI 改善建議（實際專案約 3% 的檔案） |
| 審查範圍 | 可用 `changedLines` 只審查異動行，但仍需提交整個檔案 | 多檔 Review 可一次送出整個 Pull Request 的異動檔（最多 20 個、總長 300,000 字元）；`scripts/review-changes.sh` 超過上限時自動分批（不同專案的檔案也分在不同批），不同批之間看不到彼此的型別 |
| 處理時間 | 同步處理，檔案依序完成 | 開啟 AI 時每個檔案約 15 秒，20 個檔案的請求可能需要數分鐘；需要時應拉長呼叫端的逾時 |

## Roadmap 與未來改善方向

| 階段 | 內容 | 狀態 |
| --- | --- | --- |
| Phase 1 | 專案骨架、FastEndpoints、Swagger、PostgreSQL + pgvector、CI、Ollama 安裝 | ✅ 完成 |
| Phase 2 | 官方文件索引：白名單、Markdown 切塊、Embedding、EF Core Migration、去重 | ✅ 完成（3 個官方 repo、48 份文件） |
| Phase 3 | RAG 檢索：Query Embedding、pgvector Top-K、Metadata 篩選、檢索評估 | ✅ 完成（Vector Top-5 100%） |
| Phase 4 | Roslyn 分析 + Ollama 產生 Review、JSON 驗證、引用檢查 | ✅ 完成（AI 額外問題預設關閉） |
| Phase 5 | 測試補強、效能量測、文件與示範資料 | 🟡 進行中（測試、Demo、效能量測、全新環境重建驗證已完成） |

未來改善方向，大致依優先順序排列：

| 方向 | 項目 | 說明 |
| --- | --- | --- |
| 分析範圍 | 完整專案分析 | 以 Roslyn Workspace（`MSBuildWorkspace`）載入 `.csproj`／`.sln`，大部分[限制](#限制)都能一併解決 |
| 分析範圍 | 擴充規則、更完整的專案設定 | 加入 IDE 程式碼樣式分析器（例如 IDE1006）；讀取 `Directory.Build.props`，`.editorconfig` 依檔案路徑套用（目前已可提交 `.csproj` 與 `.editorconfig`，見[專案設定](#專案設定projectfileeditorconfig)） |
| Review 品質 | 降低規範誤用 | 剩下的誤報大多是可以當名詞也可以當動詞的單字（`Download`、`ExpiresAt`）；處理前需要先定好判斷原則（例如以 .NET API 的實際命名為依據），避免看到結果才調整 |
| Review 品質 | 預設開啟規範檢查 | 誤報率穩定 ≤ 5% 後預設開啟 AI 額外問題，並讓它參與「有沒有問題」的判定；每次調整都需要另一批未參與調整的驗證案例 |
| 知識庫與檢索 | 擴充官方文件與檢索評估 | 加入更多 CA 規則頁與設計指南；加入由 Roslyn 診斷實際產生的查詢，文件變多後重新比較 Hybrid 並評估 Reranking |
| 效能與整合 | 縮短 LLM 耗時、非同步 Review | 縮短每條檢查的輸出、只為重要的診斷產生建議；大檔案先回傳 `Pending`，在背景完成分析 |
| 資安 | 權限漏洞 | 以完整專案分析讀取 `Program.cs` 的全域授權政策，才能判斷 Controller 沒有 `[Authorize]` 是否真的開放存取；防偽 token（CSRF）的官方文件依 ASP.NET Core 版本重複多份，需要先處理版本區塊再收錄 |
| 效能與整合 | PR 自動化、容器化部署 | 目前可在本機以 `scripts/review-changes.sh --post-pr` 留言到 GitHub PR；下一步是在 CI（GitHub Actions）自動執行，並支援 GitLab、Azure DevOps；把 API 也放進 Docker Compose |

## 知識來源與授權

- 知識庫內容只取自 Microsoft 官方 GitHub repo 的 Markdown 原始檔，每個 repo 固定在特定 commit；不爬取 learn.microsoft.com 網頁，Learn 網址只作為引用連結。
- 目前白名單共 48 份（[`sources.json`](datasets/microsoft-docs/sources.json)）：
  - [`dotnet/docs`](https://github.com/dotnet/docs)（37 份）：C# 程式碼慣例、C# 識別碼命名慣例、.NET 命名設計指南、程式碼分析與程式碼樣式規則、非同步程式設計、管理執行緒的最佳做法、`lock` 陳述式、平行程式設計的潛在問題、執行緒安全的集合、.NET 的快取、ADO.NET 安全資料存取、相依性注入的服務生命週期與指引、在 BackgroundService 使用 scoped 服務，以及 CA2007、CA1849、CA2000、CA1001、CA1031、CA1816、CA2002、CA2100、CA3001、CA3003、CA3006、IDE1006 等規則頁。
  - [`dotnet/EntityFramework.Docs`](https://github.com/dotnet/EntityFramework.Docs)（4 份）：Efficient Querying、Lazy Loading、Eager Loading、DbContext Lifetime, Configuration, and Initialization。
  - [`dotnet/AspNetCore.Docs`](https://github.com/dotnet/AspNetCore.Docs)（7 份）：MVC 的簡單授權、授權簡介、撰寫自訂 middleware，以及快取概觀、記憶體快取、分散式快取、HybridCache。
- `:::code` 引用的範例程式碼檔案不在白名單內，匯入時會略過；直接寫在 Markdown 的程式碼區塊會保留。
- 三個 repo 的文件都以 CC-BY-4.0 授權、程式碼範例以 MIT 授權（例如 `dotnet/docs` 的 [LICENSE](https://github.com/dotnet/docs/blob/main/LICENSE) 與 [LICENSE-CODE](https://github.com/dotnet/docs/blob/main/LICENSE-CODE)）。Review 結果會附上來源連結；本專案不重新散布下載的原始文件。
- [`datasets/review-demo/`](datasets/review-demo/) 的 C# 範例與預期結果由本專案自行撰寫，不含公司、客戶或產品程式碼。
- 本專案的授權尚未決定。
