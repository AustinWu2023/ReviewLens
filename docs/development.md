# 開發、測試與 CI

[← 回到 README](../README.md)

## 資料庫 Migration

修改 EF Core 對應設定後，用專案內建的 dotnet-ef 工具（版本記錄在 [`dotnet-tools.json`](../dotnet-tools.json)）新增 Migration：

```bash
dotnet tool restore
dotnet ef migrations add <名稱> \
  --project src/ReviewLens.Infrastructure \
  --output-dir Database/Migrations
```

不需要啟動 API；連線字串預設使用 `docker-compose.yml` 的本機設定，可用環境變數 `ConnectionStrings__ReviewLens` 覆寫。CI 會檢查 Migration 是否與目前的對應設定一致。

## 測試

```bash
dotnet test
```

目前共 1,147 個測試：

| 專案 | 數量 | 內容 |
| --- | --- | --- |
| `ReviewLens.UnitTests` | 987 | Domain 不變條件、Value Object、Mapper；文件白名單、DocFX 語法清除與切塊；檢索查詢與 RRF 合併；Roslyn 分析與 RL 規則的正反例（含 Review 評估案例）；SQL 字串的判斷與注入類規則；N+1、授權、執行緒、快取、分頁、DI 處置、middleware 與型別名稱的規範查詢；DbContext 生命週期與 DI 規則；快取期限規則；多個 repo 的白名單；LLM 的 Prompt、JSON Schema、回應驗證與 rejection telemetry；重放過去評估的 AI 問題（驗證器回歸測試）；評估案例本身的檢查（乾淨案例沒有診斷、改善建議案例的診斷位置）；台灣用語與簡體字轉換；AI 建議中程式碼的編譯確認；.csproj 解析與專案設定套用到 Roslyn（Nullable、LangVersion、using、NoWarn、.editorconfig 的嚴重程度）；網頁介面的上傳規則、行號對應、連結過濾、API 錯誤處理與架構規則；每次請求開關 AI 規範檢查；合併重複的 AI 建議 |
| `ReviewLens.IntegrationTests` | 160 | 所有 API 與驗證錯誤、只審查異動行、多檔 Review（跨檔案型別、逐檔異動行、上限）、專案設定（Web SDK 的 using、Nullable、.editorconfig、無效的 .csproj 與 DTD）、除錯資訊、HTML 報告（內容與 XSS 防護、安全標頭）、健康檢查、Swagger、架構規則、資料庫儲存與三種檢索模式、連不上 Ollama 時的 Review、Controller 參數流入 SQL 與檔案路徑、匯入其他官方 repo 的文件 |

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
- `develop` 與 `main` 一律透過 Pull Request 合併：GitHub 的分支保護禁止直接 push 與 force push（管理員也一樣），CI 必須通過才能合併；外部人員的 PR 要經過核准才會執行 CI。本機的 [`.githooks/pre-push`](../.githooks/pre-push) 也會擋下直接 push（需先執行 `git config core.hooksPath .githooks`）。
- [CI](../.github/workflows/ci.yml) 的執行規則：

  | 情況 | Build & 單元 / 整合測試 | Smoke Test |
  | --- | --- | --- |
  | PR 合併到 `develop`、push 到 `develop` | ✅ | — |
  | PR 合併到 `main`、push 到 `main` | ✅ | ✅（測試通過後執行） |
  | 只修改 `*.md` 或 `docs/` | 略過 | 略過 |
  | 在 Actions 頁面手動執行 | ✅ | ✅ |

  每次都會先由 Detect changes 比對異動的檔案；只修改文件時，Build & Test 與 Smoke Test 標示為「略過」，不建置也不測試。略過也算通過，因此兩者可以設為必要檢查：`develop` 必須通過 Build & Test，`main` 必須通過 Build & Test 與 Smoke Test。

  Build & Test 會啟動 PostgreSQL + pgvector，執行包含資料庫的整合測試。Smoke Test 以 Release 設定打包並啟動 API，下載白名單文件後執行 [`scripts/smoke-test.sh`](../scripts/smoke-test.sh)。
- 新增 NuGet 套件時，版本寫在 [`Directory.Packages.props`](../Directory.Packages.props)，`.csproj` 只寫 `PackageReference`。
- 新增功能領域時，記得把名稱加到 `ArchitectureTests` 的 `AllowedTopLevelNamespaces`。
