# 系統架構

[← 回到 README](../README.md)

說明 ReviewLens 的審查流程、技術堆疊、分層架構與專案結構。

## 運作方式

1. **Roslyn 靜態分析**：以 C# 編譯器、官方 CA 分析器與 ReviewLens 自訂規則（`RLxxxx`）找出可以確定的問題。規則清單見 [Roslyn 規則](rules.md)。
2. **官方文件引用**：依規則編號，從 Microsoft 官方 GitHub 文件（[`dotnet/docs`](https://github.com/dotnet/docs)、[`dotnet/EntityFramework.Docs`](https://github.com/dotnet/EntityFramework.Docs)、[`dotnet/AspNetCore.Docs`](https://github.com/dotnet/AspNetCore.Docs)）建立的知識庫找出對應的規範段落，附在每個 Finding 上。
3. **LLM 改善建議**：本機 LLM（`qwen3.6:35b-a3b`）為每個診斷寫修正方式；機械式的修正（例如 `var` 改為明確型別）由規則直接產生，不交給模型。
4. **AI 規範檢查（選用，預設關閉）**：讓模型依官方規範找出 Roslyn 找不到的問題，例如名稱的詞性或縮寫。
5. **驗證**：模型的輸出要通過行號、引用、規範原文與 Roslyn 宣告資訊的驗證才會採用，建議中一定無法編譯的程式碼（例如 `new DbParameter()`）不採用，簡體字與中國大陸用語統一換成台灣用語；找不到足夠依據時標示「需要人工確認」，不捏造規則或網址。

摘要只由 Roslyn 已確認的診斷產生。LLM 的部分見 [LLM 改善建議與規範檢查](llm-review.md)。

**第一版（MVP）範圍外**：自動修改或執行使用者的程式碼、跨專案的完整 Solution 分析、由伺服器自動在 Pull Request 留言（目前可用 `scripts/review-changes.sh --post-pr` 在本機執行後留言）、多租戶與權限系統。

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

資料在各層之間透過各自的 DTO 傳遞，API 不直接使用 Domain（`Domain entity → Application DTO → API Response`）。這些規則由 [`ArchitectureTests`](../tests/ReviewLens.IntegrationTests/Architecture/ArchitectureTests.cs) 在 CI 上自動檢查，例如 Application 只能相依於 Domain、Api 不得引用 Domain、Request/Response 必須是 record、第一層命名空間不得使用 `Services`、`Abstractions` 等技術性名稱。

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

網頁介面 [`ReviewLens.Web`](../src/ReviewLens.Web/README.md)（Blazor Server）是獨立的程式，只透過 HTTP 呼叫 API，不引用上面任何一層；第一層資料夾同樣是功能領域（`Reviews`、`Health`）與共用（`Common`），由 `WebArchitectureTests` 檢查。

測試專案（`tests/ReviewLens.UnitTests`、`tests/ReviewLens.IntegrationTests`）同樣依功能領域分資料夾。

根目錄與其他重要檔案：

| 檔案 | 用途 |
| --- | --- |
| [`docker-compose.yml`](../docker-compose.yml)、[`docker/postgres/init/`](../docker/postgres/init) | 啟動 PostgreSQL 17 + pgvector，初始化時啟用 `vector` 擴充 |
| [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) | CI：PR 合併前自動建置與測試 |
| [`.githooks/pre-push`](../.githooks/pre-push) | 阻擋直接 push 到 `main` / `develop` |
| [`Directory.Packages.props`](../Directory.Packages.props) | 集中管理 NuGet 套件版本 |
| [`global.json`](../global.json)、[`nuget.config`](../nuget.config)、[`dotnet-tools.json`](../dotnet-tools.json) | 鎖定 .NET SDK 版本、只使用 nuget.org、專案使用的 .NET 工具（dotnet-ef） |
| [`.env.example`](../.env.example) | 環境變數範本（複製為 `.env` 使用） |
| [`datasets/microsoft-docs/sources.json`](../datasets/microsoft-docs/sources.json) | 知識庫文件白名單（路徑、Learn 網址、分類、規則類型、規則編號、最低適用版本、固定的 commit） |
| [`datasets/retrieval-eval/`](../datasets/retrieval-eval/)、[`datasets/review-eval/`](../datasets/review-eval/) | 檢索評估題目、Review 評估案例 |
| [`datasets/review-demo/`](../datasets/review-demo/) | 公開 Code Review Demo 與預期結果 |
| [`tools/ReviewLens.Evaluation/`](../tools/ReviewLens.Evaluation/) | 離線檢索排序評估 CLI；計算 NDCG、Fidelity 與 Holes，不會隨 API 部署 |
| [`docs/`](../docs) | [Roslyn 規則](rules.md)、[LLM 改善建議與規範檢查](llm-review.md)、[檢索評估](retrieval-evaluation.md)、[Review 評估](review-evaluation.md)、[效能量測](performance.md) |

`scripts/` 內的腳本：

| 腳本 | 用途 |
| --- | --- |
| `fetch-docs.sh`、`import-docs.sh` | 下載白名單文件、匯入知識庫 |
| `review-changes.sh` | 只審查 Git 異動的行，所有異動檔連同專案設定一次送出，可開啟 AI 規範檢查、輸出 HTML 報告或留言到 GitHub PR |
| `run-review-demo.sh` | 執行公開 Demo 並比對預期結果 |
| `evaluate-retrieval.sh`、`evaluate-retrieval-ranking.sh`、`evaluate-review.sh` | 文件命中、排序品質、Review 評估 |
| `build-advice-regression.py` | 從完整評估的結果產生驗證器回歸資料 |
| `measure-performance.sh` | 效能量測 |
| `smoke-test.sh` | Smoke Test |
