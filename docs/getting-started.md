# 安裝與啟動

[← 回到 README](../README.md)

從取得原始碼到匯入官方文件、送出第一筆 Code Review 的完整步驟。

## 需要的環境

- [.NET 10 SDK](https://dotnet.microsoft.com/download)（版本由 [`global.json`](../global.json) 鎖定為 10.0.x）
- Docker（Docker Desktop 或 OrbStack 皆可），用來啟動 PostgreSQL
- [Ollama](https://ollama.com/)（選用），用來產生 Embedding 與 Review
- `git`、`curl`、`jq`：下載官方文件與執行 `scripts/` 內的腳本（macOS 可用 `brew install jq` 安裝 jq）

## 1. 取得原始碼

```bash
git clone https://github.com/AustinWu2023/ReviewLens.git
cd ReviewLens
git config core.hooksPath .githooks   # 啟用 pre-push hook（見「開發流程」）
```

## 2. 啟動 PostgreSQL + pgvector

```bash
docker compose up -d --wait   # 等到資料庫狀態為 healthy 才結束
docker compose ps             # STATUS 應顯示 (healthy)
```

- 只允許本機（`127.0.0.1:5432`）連線，不對外開放。
- 資料庫第一次初始化時會自動執行 `CREATE EXTENSION vector`。
- 資料表由 EF Core Migration 建立；Development 環境設定了 `Database:MigrateOnStartup=true`，啟動 API 時會自動套用。
- 預設密碼僅供本機開發；要修改時，把 [`.env.example`](../.env.example) 複製為 `.env` 再編輯（`.env` 不會進版控），並同步修改 `src/ReviewLens.Api/appsettings.Development.json` 的連線字串。

## 3. 啟動 Ollama（選用）

```bash
ollama pull bge-m3            # Embedding 模型（1024 維）
ollama pull qwen3.6:35b-a3b   # 產生 Review 的模型（約 23 GB，執行時約需 25 GB 記憶體）
ollama list                   # 確認兩個模型都已下載
```

記憶體不足時，可以改用較小的 `qwen3.5:9b`（約 6.6 GB）：把 `Ollama:ChatModel` 設為 `qwen3.5:9b`，兩者的差異見 [Review 評估](review-evaluation.md#模型比較2026-11-24)。

Development 環境的設定在 `src/ReviewLens.Api/appsettings.Development.json` 的 `Ollama` 區段：

| 設定 | 預設 | 說明 |
| --- | --- | --- |
| `BaseUrl` | 無（Development 為 `http://localhost:11434`） | 沒有設定時不會接上 Ollama，`/health` 顯示 `NotConfigured` |
| `EmbeddingModel`／`EmbeddingDimensions` | `bge-m3`／1024 | Embedding 模型 |
| `ChatModel` | `qwen3.6:35b-a3b` | 產生 Review 的模型 |
| `AllowAdditionalFindings` | `false` | 是否讓模型提出 Roslyn 以外的額外問題（請求沒有指定 `additionalFindings` 時的預設），見 [LLM 規範檢查](llm-review.md#額外問題規範檢查) |
| `SeparateGuidelineCheck` | `true` | 額外問題改為每段規範各檢查一次 |
| `MaxGuidelineChecks` | 8 | 每次 Review 最多檢查幾段規範 |
| `SelectGuidelines` | `true` | 開啟額外問題時，另外由 LLM 挑選最多 2 段可能違反的規範（每次 Review 多 3 次 LLM 呼叫），見 [LLM 挑選的規範](llm-review.md#llm-挑選的規範) |
| `ChatContextLength`／`MaxOutputTokens` | 16384／1500 | 模型的 context 長度與輸出上限 |
| `MaxCodeLength` | 24000 | 送給模型的程式碼長度上限（字元）；調整 context 長度時一併調整 |
| `ChatThink` | `false` | 關閉推論模型的思考模式；不支援思考模式的模型請設為 `null` |
| `TimeoutSeconds` | 120 | 呼叫模型的逾時 |

## 4. 啟動 API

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

## 5. 匯入官方文件

知識庫只接受白名單（[`datasets/microsoft-docs/sources.json`](../datasets/microsoft-docs/sources.json)）內的官方 GitHub 文件：`dotnet/docs`、`dotnet/EntityFramework.Docs`、`dotnet/AspNetCore.Docs`，每個 repo 各自固定在一個 commit。用 git sparse-checkout 只下載這些檔案，再透過 API 匯入：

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

## 6. 開啟網頁介面（選用）

```bash
dotnet run --project src/ReviewLens.Web --launch-profile http   # 另開一個終端機
```

開啟 **http://localhost:5081** ，拖曳 `.cs`（以及選用的 `.csproj`、`.editorconfig`）到頁面上，按「開始分析」。網頁只呼叫 API（預設 `http://localhost:5080`，可用 `Api__BaseUrl` 修改），說明見 [ReviewLens.Web](../src/ReviewLens.Web/README.md)。

## 停止

```bash
docker compose stop      # 停止資料庫（保留資料）
docker compose down -v   # 刪除容器與資料
```
