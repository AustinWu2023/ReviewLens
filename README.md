# ReviewLens

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/overview-dark.svg">
    <img src="docs/images/overview-light.svg" width="900" alt="ReviewLens 運作概念：C# 原始碼經 Roslyn 靜態分析，並從 dotnet/docs 官方文件檢索相關規範，再由本機 LLM 產生附官方引用的 Code Review 報告；證據不足時標示需要人工確認。">
  </picture>
</p>

以 Microsoft 官方 .NET 文件為知識來源，結合 Roslyn 靜態分析與本機 LLM（Ollama）的 **C# AI Code Review 系統**。所有元件都可以在本機執行，程式碼不需要送到外部服務。

> **開發狀態：Phase 1（環境與骨架）大部分完成。**
> API、Swagger、PostgreSQL + pgvector、Ollama（健康檢查與 Embedding）、CI 都已就緒；應用程式資料目前暫存在記憶體，Roslyn 與 LLM 產生 Review 尚未接上，所以 Code Review 目前**不會產生任何審查結果**（依設計，不預填假資料）。詳見 [Roadmap](#roadmap)。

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
- [Roadmap](#roadmap)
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
| 資料庫 | PostgreSQL 17 + [pgvector](https://github.com/pgvector/pgvector) | ✅ 已啟動，尚未建立資料表 |
| 資料存取 | EF Core 10 + Npgsql | ⏳ Phase 2 |
| Embedding | Ollama `bge-m3`（1024 維）+ Microsoft.Extensions.AI / OllamaSharp | ✅ 已接上，尚未用於檢索 |
| 生成模型 | Ollama `qwen2.5:3b` | ⏳ Phase 4 |
| 靜態分析 | Roslyn（Microsoft.CodeAnalysis.CSharp） | ⏳ Phase 4 |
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
    INF[ReviewLens.Infrastructure<br/>儲存、Markdown 切塊、PostgreSQL、Ollama]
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

### 1. 取得原始碼

```bash
git clone https://github.com/AustinWu2023/ReviewLens.git
cd ReviewLens
git config core.hooksPath .githooks   # 啟用 pre-push hook（見「開發流程」）
```

### 2. 啟動 PostgreSQL + pgvector

```bash
docker compose up -d
docker compose ps        # 狀態應為 healthy
```

- 只允許本機（`127.0.0.1:5432`）連線，不對外開放。
- 資料庫第一次初始化時會自動執行 `CREATE EXTENSION vector`。
- 預設密碼僅供本機開發；要修改時，把 [`.env.example`](.env.example) 複製為 `.env` 再編輯（`.env` 不會進版控），並同步修改 `src/ReviewLens.Api/appsettings.Development.json` 的連線字串。

### 3. 啟動 Ollama（選用）

```bash
ollama pull bge-m3       # Embedding 模型（1024 維）
ollama pull qwen2.5:3b   # 產生 Review 的模型
ollama list              # 確認兩個模型都已下載
```

- Ollama 預設在 `http://localhost:11434` 提供服務；Development 環境的設定在 `src/ReviewLens.Api/appsettings.Development.json` 的 `Ollama` 區段（`BaseUrl`、`EmbeddingModel`、`EmbeddingDimensions`、`ChatModel`）。
- 沒有設定 `Ollama:BaseUrl` 時不會接上 Ollama，`/health` 會顯示 `NotConfigured`。

### 4. 啟動 API

```bash
dotnet run --project src/ReviewLens.Api --launch-profile http
```

開啟 Swagger UI：**http://localhost:5080/swagger**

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

### 停止

```bash
docker compose stop      # 停止資料庫（保留資料）
docker compose down -v   # 刪除容器與資料
```

## API 一覽

| Method | Route | 說明 | 目前狀態 |
| --- | --- | --- | --- |
| `POST` | `/api/reviews` | 提交 C# 原始碼，建立 Code Review（回傳 201 與 Location） | 尚不產生審查結果 |
| `GET` | `/api/reviews/{id}` | 取得 Code Review，找不到回 404 | 資料存在記憶體 |
| `POST` | `/api/knowledge/import` | 匯入 Markdown 文件到知識庫 | 資料存在記憶體 |
| `GET` | `/api/knowledge/search` | 查詢知識庫 Top-K 片段與來源 | 暫用關鍵字比對 |
| `GET` | `/health` | 回報 PostgreSQL（含 pgvector）與 Ollama（含模型）狀態 | ✅ |

> 目前資料存在記憶體，**API 重啟後會清空**。

### 建立 Code Review

```bash
curl -X POST http://localhost:5080/api/reviews \
  -H "Content-Type: application/json" \
  -d '{
    "fileName": "UserService.cs",
    "code": "public class userService { public async void SaveUser() {} }",
    "targetFramework": "net10.0"
  }'
```

```json
{
  "reviewId": "35c28c17-d4f0-4f03-9d8b-921ebd63733c",
  "fileName": "UserService.cs",
  "targetFramework": "net10.0",
  "status": "Pending",
  "summary": "已收到程式碼。分析引擎（Roslyn、知識庫檢索、Ollama）尚未接上，目前不產生任何 Finding。",
  "modelName": null,
  "createdAt": "2026-11-20T02:52:25.911233+00:00",
  "completedAt": null,
  "findings": []
}
```

- `fileName` 必須是 `.cs` 檔且不可包含路徑；`code` 上限 100,000 字元。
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

```bash
curl -X POST http://localhost:5080/api/knowledge/import \
  -H "Content-Type: application/json" \
  -d '{
    "title": "Naming Guidelines",
    "sourceUrl": "https://learn.microsoft.com/dotnet/standard/design-guidelines/naming-guidelines",
    "sourceRevision": "main",
    "category": "Naming",
    "content": "# Naming Guidelines\n\n## Capitalization conventions\n\nUse PascalCase for type names, including class names."
  }'

curl "http://localhost:5080/api/knowledge/search?query=class%20name%20PascalCase&topK=5"
```

- 匯入時依 H2/H3 標題切塊；同一份文件內容沒變時回傳 `"outcome": "Unchanged"`，不會重複累積。
- 查詢結果包含片段內容、章節、來源網址與分數；`retrievalMode` 目前為 `InMemoryKeyword`，接上 pgvector 後改為向量檢索。

更多範例可以直接在 Rider / VS Code 執行 [`src/ReviewLens.Api/ReviewLens.Api.http`](src/ReviewLens.Api/ReviewLens.Api.http)。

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
        D1["Reviews<br/>InMemoryReviewRepository"]
        D2["Knowledge<br/>InMemoryKnowledgeStore<br/>MarkdownHeadingChunker<br/>OllamaTextEmbedder"]
        D3["Database<br/>PostgresHealthCheck"]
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
| [`.env.example`](.env.example) | 環境變數範本（複製為 `.env` 使用） |

## 測試

```bash
dotnet test
```

目前共 86 個測試，不需要啟動資料庫：

| 專案 | 數量 | 內容 |
| --- | --- | --- |
| `ReviewLens.UnitTests` | 48 | Domain 不變條件與狀態轉換、Value Object、強型別 Id、Mapper、Embedding 維度檢查 |
| `ReviewLens.IntegrationTests` | 38 | 所有 API、驗證錯誤、健康檢查（含資料庫與 Ollama 連不上的情況）、Swagger、架構規則、bge-m3 Embedding |

其中 4 個測試會呼叫本機 Ollama（標記為 `[OllamaFact]`），偵測不到 Ollama 時會自動略過，所以 CI 上會顯示為「略過」。要指定其他位址時，設定環境變數 `REVIEWLENS_TEST_OLLAMA_URL`。

### Smoke Test

確認實際部署的組合（真正的 PostgreSQL + Release 版本的 API）能正常運作。需要 `curl` 與 `jq`：

```bash
docker compose up -d --wait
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

  Smoke Test 會用 `docker-compose.yml` 啟動 PostgreSQL + pgvector，以 Release 設定打包並啟動 API，再執行 [`scripts/smoke-test.sh`](scripts/smoke-test.sh) 檢查健康狀態、Swagger 與主要 API。
- 新增 NuGet 套件時，版本寫在 [`Directory.Packages.props`](Directory.Packages.props)，`.csproj` 只寫 `PackageReference`。
- 新增功能領域時，記得把名稱加到 `ArchitectureTests` 的 `AllowedTopLevelNamespaces`。

## Roadmap

| 階段 | 內容 | 狀態 |
| --- | --- | --- |
| Phase 1 | 專案骨架、FastEndpoints、Swagger、PostgreSQL + pgvector、CI、Ollama 安裝 | ✅ 完成 |
| Phase 2 | 官方文件索引：白名單、Markdown 切塊、Embedding、EF Core Migration、去重 | 🟡 切塊、去重（記憶體）與 Embedding 已完成 |
| Phase 3 | RAG 檢索：Query Embedding、pgvector Top-K、Metadata 篩選、檢索評估 | 🟡 搜尋 API 雛形 |
| Phase 4 | Roslyn 分析 + Ollama 產生 Review、JSON 驗證、引用檢查 | ⬜ 未開始 |
| Phase 5 | 測試補強、效能量測、文件與示範資料 | 🟡 進行中 |

## 知識來源與授權

- 知識庫內容只取自 [`dotnet/docs`](https://github.com/dotnet/docs) 的 Markdown 原始檔，並固定在特定 commit；不爬取 learn.microsoft.com 網頁，Learn 網址只作為引用連結。
- `dotnet/docs` 的文件以 [CC-BY-4.0](https://github.com/dotnet/docs/blob/main/LICENSE) 授權、程式碼範例以 [MIT](https://github.com/dotnet/docs/blob/main/LICENSE-CODE) 授權。Review 結果會附上來源連結；本專案不重新散布下載的原始文件。
- 本專案的授權尚未決定。
