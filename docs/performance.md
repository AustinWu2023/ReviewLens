# 效能量測

> 量測日期：2026-11-23｜機器：Apple M5 Pro、記憶體 64 GB（macOS，Ollama 原生執行、PostgreSQL 在 OrbStack）｜API：Release 設定｜知識庫：`dotnet/docs` 22 份、187 個片段（qwen3.5:9b 量測時）；21 份、179 個片段（qwen2.5:3b 量測時）｜模型：Embedding `bge-m3`、生成 `qwen3.5:9b`（目前）與 `qwen2.5:3b`（先前）

## 更換模型：qwen3.5:9b（2026-11-23）

生成模型由 `qwen2.5:3b` 改為 `qwen3.5:9b`（關閉思考模式）後，以 `ROUNDS=10 scripts/measure-performance.sh` 重新量測。文件索引與檢索只用到 bge-m3，結果與下方相同。

| 項目 | qwen2.5:3b | qwen3.5:9b |
| --- | --- | --- |
| Code Review 平均 | 1.08 秒 | **2.01 秒** |
| Code Review P95 | 1.74 秒 | 3.14 秒 |
| LLM（`/api/chat`）佔 Review 耗時 | 約 93% | 約 96% |
| 第一次 Review（載入模型） | 2.2 秒 | 5.1 秒 |

Review 慢約一倍，換來改善建議正確率 81.5% → 100%、中文比例 49.1% → 100%（見 [Review 評估](review-evaluation.md)）。

### Code Review（`POST /api/reviews`，熱啟動，各 10 次）

| 檔案 | 診斷數 | 有 AI 建議（最後一次） | 次數 | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `UserService.cs` | 3 | 3 | 10 | 2396 | 2371 | 2481 | 2481 |
| `NamingExamples.cs` | 6 | 6 | 10 | 3224 | 3076 | 4266 | 4266 |
| `EventHandlerExample.cs` | 1 | 1 | 10 | 1177 | 1095 | 1738 | 1738 |
| `CompilerWarningExample.cs` | 1 | 1 | 10 | 1047 | 963 | 1709 | 1709 |
| `FieldNamingExample.cs` | 3 | 3 | 10 | 2286 | 2235 | 3217 | 3217 |
| `UserService.cs`（只審查第 4～7 行） | 2 | 2 | 10 | 1931 | 1805 | 2792 | 2792 |
| **全部** | | | 60 | 2010 | 1957 | 3136 | 4266 |

其中 API 呼叫 Ollama 的耗時（`/api/embed`：引用檢索的查詢向量與引用相關性檢查；`/api/chat`：產生改善建議）：

| 呼叫 | 次數 | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- |
| Ollama `/api/embed` | 180 | 14 | 14 | 16 | 23 |
| Ollama `/api/chat` | 60 | 1936 | 1890 | 3010 | 4140 |

以下為 qwen2.5:3b 時期（2026-11-23 稍早，21 份文件）的完整量測。

## 結論（qwen2.5:3b）

| 項目 | 結果 |
| --- | --- |
| 文件索引（21 份、179 個片段，全新資料庫） | 約 **4.8 秒**（每個片段約 27 ms）；模型未載入時約 5.3 秒 |
| 重新匯入（內容沒變） | 21 份合計 **42 ms** |
| 檢索 Vector（預設）／Hybrid／Keyword | 平均 **17**／20／2 ms，P95 21／24／3 ms |
| Code Review（含 LLM 建議） | 平均 **1.08 秒**，P50 1.12 秒，P95 1.74 秒 |
| 冷啟動 | 第一次檢索 +0.5 秒（載入 bge-m3）；第一次 Review +1.1 秒（載入 qwen2.5:3b）；API 剛啟動的第一次 Review 再 +0.9 秒（Roslyn 載入參考組件） |

- **Review 的耗時幾乎都花在 LLM**：每次 Review 平均 1,083 ms，其中 `/api/chat` 佔 1,012 ms（約 93%）、3 次 Embedding 約 42 ms，Roslyn 分析、資料庫與其他處理合計約 30 ms。
- **LLM 耗時隨診斷數增加**：模型要為每個診斷各寫一則建議，1 個診斷約 0.5 秒、6 個約 1.8 秒；計畫書 9.5 的實測中，10 個診斷約 5 秒。
- **檢索的耗時主要是產生查詢向量**：Vector 檢索平均 17 ms，其中呼叫 Ollama 產生向量約 14 ms，pgvector 查詢只佔幾毫秒。
- 以單人本機使用來說，這些數字都在可接受範圍內；要再加快 Review，應從模型端著手（例如減少輸出長度、只為部分診斷產生建議），而不是 Roslyn 或資料庫。

## 結果

### 文件索引（`POST /api/knowledge/import`）

在全新的資料庫（`reviewlens_perf`）匯入 21 份白名單文件，每份文件呼叫一次 `/api/embed`（同一份文件的片段一起送出）。

| 情況 | 片段數 | 21 份耗時合計 |
| --- | --- | --- |
| API 剛啟動、模型未載入 | 179 | 5,653 ms |
| 模型未載入 | 179 | 5,331 ms |
| 模型已載入（第 1 次） | 179 | 4,822 ms |
| 模型已載入（第 2 次） | 179 | 4,784 ms |
| 重新匯入（全部 `Unchanged`） | 179 | 42 ms |

最大的文件 `coding-conventions.md`（24 個片段）約 490 ms；只有 1 個片段的文件約 40 ms。內容沒變的文件只比對內容雜湊，不會產生向量，每份約 2 ms。

### 檢索（`GET /api/knowledge/search`，Top-5，熱啟動）

26 題檢索評估題目（[`questions.json`](../datasets/retrieval-eval/questions.json)）各執行 10 次。單位：毫秒。

| 模式 | 次數 | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- |
| Vector（預設） | 260 | 17 | 16 | 21 | 24 |
| Keyword | 260 | 2 | 2 | 3 | 3 |
| Hybrid | 260 | 20 | 18 | 24 | 159 |
| 其中：Ollama `/api/embed` | 520 | 14 | 13 | 18 | 60 |

Keyword 不需要產生向量，只做 PostgreSQL 全文檢索，所以最快；但命中率較低（見[檢索評估](retrieval-evaluation.md)）。Hybrid 的最大值 159 ms 只出現一次，其餘都在 30 ms 以內。

### Code Review（`POST /api/reviews`，熱啟動）

[公開 Demo 範例](../datasets/review-demo/) 的 4 個檔案各執行 10 次。單位：毫秒。

| 檔案 | 診斷數 | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- |
| `CompilerWarningExample.cs` | 1 | 484 | 415 | 908 | 908 |
| `EventHandlerExample.cs` | 2 | 927 | 872 | 1,280 | 1,280 |
| `UserService.cs` | 3 | 1,145 | 1,142 | 1,192 | 1,192 |
| `NamingExamples.cs` | 6 | 1,777 | 1,737 | 2,139 | 2,139 |
| **全部** | | **1,083** | **1,122** | **1,738** | **2,139** |

API 呼叫 Ollama 的耗時（40 次 Review）：

| 呼叫 | 用途 | 次數 | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- | --- |
| `/api/chat` | 產生改善建議 | 40 | 1,012 | 1,030 | 1,630 | 2,030 |
| `/api/embed` | 引用檢索的查詢向量、引用相關性檢查 | 120 | 14 | 14 | 16 | 20 |

每個檔案的所有診斷都取得了 AI 改善建議。

### 冷啟動

| 請求 | 熱啟動 | 冷啟動 | 差距 | 原因 |
| --- | --- | --- | --- | --- |
| 第一次檢索 | 17 ms | 549 ms | +0.5 秒 | Ollama 載入 `bge-m3` |
| 第一次 Review（`UserService.cs`） | 1,145 ms | 2,222 ms | +1.1 秒 | Ollama 載入 `qwen2.5:3b` |
| API 剛啟動的第一次 Review（模型已載入） | 約 1,200 ms | 2,065 ms | +0.9 秒 | Roslyn 第一次分析時載入參考組件與分析器、JIT 編譯 |

Ollama 預設在模型閒置 5 分鐘後卸載，所以隔一段時間沒有使用時，第一次請求會比較慢。冷啟動的數字受磁碟快取影響，同一台機器上也看過第一次檢索 1.1 秒的結果。

## 量測方式

```bash
# 檢索與 Review（API 與 Ollama 需已啟動、知識庫需已匯入）
ROUNDS=10 scripts/measure-performance.sh http://localhost:5080

# 文件索引：用全新的資料庫啟動第二個 API，再匯入
ConnectionStrings__ReviewLens='Host=localhost;Port=5432;Database=reviewlens_perf;Username=reviewlens;Password=local_dev_password' \
  ASPNETCORE_URLS=http://localhost:5081 dotnet run --project src/ReviewLens.Api -c Release --launch-profile http
scripts/import-docs.sh http://localhost:5081
```

- 耗時都是 API 的端到端回應時間（`curl` 的 `time_total`），在同一台機器上量測，不含網路延遲。
- [`scripts/measure-performance.sh`](../scripts/measure-performance.sh) 先請 Ollama 卸載模型，量測冷啟動；暖機後再量測熱啟動的檢索與 Review，輸出平均、P50、P95（nearest-rank）與最大值。
- Ollama 的呼叫耗時取自 Ollama server log（`~/.ollama/logs/server.log`，可用 `OLLAMA_LOG` 指定），只統計量測期間新增的 `/api/embed` 與 `/api/chat` 記錄。
- [`scripts/import-docs.sh`](../scripts/import-docs.sh) 會顯示每份文件的耗時與合計。
- 量測時 Ollama 的設定為 API 預設值：context 8,192、輸出上限 1,500 token、額外問題關閉。

## 限制

- 只在一台 Apple Silicon 機器上量測；Ollama 使用 Metal GPU。沒有 GPU 的機器（例如一般的 CI runner）LLM 會慢很多。
- 都是一次一個請求，沒有測試同時多個請求的情況；量測時 Ollama 一次只處理一個請求（server log 顯示 `OLLAMA_NUM_PARALLEL=1`），同時送出多個 Review 時會排隊。
- Demo 範例都很短（10 行以內），最多 6 個診斷。程式碼較長或診斷較多時，LLM 的輸入與輸出都會變長，耗時也會增加。
- LLM 的輸出長度每次不同，Review 的耗時會有波動（例如 `CompilerWarningExample.cs` 的 P50 415 ms、最大 908 ms）。
