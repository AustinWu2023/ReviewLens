# 效能量測

> 量測日期：2026-11-29｜機器：Apple M5 Pro、記憶體 64 GB（macOS，Ollama 0.40.16 原生執行、PostgreSQL 在 OrbStack）｜API：Release 設定｜知識庫：3 個官方 repo、33 份文件、569 個片段｜模型：Embedding `bge-m3`、生成 `qwen3.6:35b-a3b`（MoE，每個 token 約啟用 3B 參數，關閉思考模式）

## 結論

| 項目 | 平均 | P95 |
| --- | --- | --- |
| Code Review（預設設定） | **1.39 秒** | 2.37 秒 |
| Code Review（開啟 AI 額外問題） | **11.3 秒** | 16.9 秒 |
| 檢索 Vector（預設）／Hybrid／Keyword | 17／18／2 ms | 21／22／4 ms |
| 文件索引（33 份、569 個片段，全新資料庫） | 約 **11 秒**（每個片段約 19 ms） | — |
| 重新匯入（內容沒變） | 81 ms | — |

- **Review 的耗時幾乎都花在 LLM**：預設設定每次 Review 平均 1,390 ms，其中 `/api/chat` 佔 1,209 ms（約 87%）；Embedding、Roslyn 分析與資料庫合計約 0.2 秒。
- **開啟額外問題後慢約 8 倍**：除了寫改善建議的那次呼叫，還會對送出的每個官方片段（最多 6 個）各呼叫一次規範檢查，每次 Review 平均 7 次 `/api/chat`。
- **檢索的耗時主要是產生查詢向量**：Vector 檢索平均 17 ms，其中呼叫 Ollama 產生向量約 11 ms，pgvector 查詢只佔幾毫秒。
- **冷啟動**：模型閒置被卸載後，第一次檢索約 1 秒（載入 bge-m3），第一次 Review 約 5.4 秒、開啟額外問題約 16 秒（載入 qwen3.6:35b-a3b）。
- 以單人本機使用來說，預設設定的數字在可接受範圍內；開啟額外問題時每個檔案要等 10 秒以上，要再加快應從模型端著手（例如縮短每條檢查的輸出、減少送出的片段數），而不是 Roslyn 或資料庫。

## Code Review（`POST /api/reviews`，熱啟動，各 10 次）

[公開 Demo 範例](../datasets/review-demo/)的 7 個案例。單位：毫秒。

### 預設設定（AI 額外問題關閉）

LLM 只替 Roslyn 診斷撰寫改善建議，每次 Review 呼叫一次 `/api/chat`。

| 檔案 | 診斷數 | 有 AI 建議（最後一次） | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- | --- |
| `UserService.cs` | 3 | 3 | 1,743 | 1,701 | 1,980 | 1,980 |
| `NamingExamples.cs` | 6 | 6 | 2,406 | 2,334 | 3,048 | 3,048 |
| `EventHandlerExample.cs` | 1 | 1 | 952 | 913 | 1,265 | 1,265 |
| `CompilerWarningExample.cs` | 1 | 1 | 689 | 663 | 903 | 903 |
| `FieldNamingExample.cs` | 3 | 3 | 1,553 | 1,512 | 1,815 | 1,815 |
| `UserService.cs`（只審查第 4～7 行） | 2 | 2 | 1,374 | 1,335 | 1,651 | 1,651 |
| `CodingConventionExample.cs` | 5 | 5 | 1,012 | 967 | 1,375 | 1,375 |
| **全部（70 次）** | | | **1,390** | **1,343** | **2,367** | **3,048** |

| 呼叫 | 用途 | 次數 | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- | --- |
| `/api/chat` | 產生改善建議 | 70 | 1,209 | 1,170 | 2,140 | 2,780 |
| `/api/embed` | 引用檢索的查詢向量、引用相關性檢查 | 680 | 12 | 13 | 14 | 25 |

`CodingConventionExample.cs` 的 5 個診斷中，有 4 個 RL 規則的修正方式由規則直接產生，模型只需要替 CA1031 寫建議，因此比診斷數相近的檔案快。

### 開啟 AI 額外問題（`Ollama:AllowAdditionalFindings=true`）

| 檔案 | 問題數（最後一次） | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- |
| `UserService.cs` | 3 | 11,600 | 11,508 | 12,080 | 12,080 |
| `NamingExamples.cs` | 6 | 10,443 | 10,249 | 11,948 | 11,948 |
| `EventHandlerExample.cs` | 1 | 12,752 | 12,448 | 14,217 | 14,217 |
| `CompilerWarningExample.cs` | 1 | 4,227 | 4,291 | 4,503 | 4,503 |
| `FieldNamingExample.cs` | 4 | 16,726 | 14,728 | 23,601 | 23,601 |
| `UserService.cs`（只審查第 4～7 行） | 2 | 10,879 | 10,661 | 12,015 | 12,015 |
| `CodingConventionExample.cs` | 5 | 12,451 | 12,271 | 13,869 | 13,869 |
| **全部（70 次）** | | **11,297** | **11,829** | **16,932** | **23,601** |

| 呼叫 | 用途 | 次數 | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- | --- |
| `/api/chat` | 改善建議與規範檢查 | 490 | 5,352 | 4,260 | 12,040 | 22,010 |
| `/api/embed` | 規範片段與引用的檢索、引用相關性檢查 | 740 | 20 | 13 | 91 | 154 |

- 耗時與診斷數沒有明顯關係：6 個診斷的 `NamingExamples.cs` 約 10 秒，1 個診斷的 `EventHandlerExample.cs` 約 13 秒。大部分時間花在規範檢查上。
- API 會同時送出所有規範檢查，但 Ollama 一次只處理一個請求（`OLLAMA_NUM_PARALLEL=1`），其餘的請求在 Ollama 端排隊。因此 `/api/chat` 的耗時包含排隊時間，同一次 Review 的 7 次呼叫加起來會超過 Review 本身的耗時。
- `FieldNamingExample.cs` 最後一次多了一則 AI 提出的問題（4 則），也是耗時變化最大的檔案（P50 14.7 秒、最大 23.6 秒）。

## 檢索（`GET /api/knowledge/search`，Top-5，熱啟動）

26 題檢索評估題目（[`questions.json`](../datasets/retrieval-eval/questions.json)）各執行 10 次。單位：毫秒。

| 模式 | 次數 | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- |
| Vector（預設） | 260 | 17 | 16 | 21 | 28 |
| Keyword | 260 | 2 | 2 | 4 | 27 |
| Hybrid | 260 | 18 | 17 | 22 | 32 |
| 其中：Ollama `/api/embed` | 520 | 11 | 10 | 14 | 22 |

Keyword 不需要產生向量，只做 PostgreSQL 全文檢索，所以最快；但命中率較低（見[檢索評估](retrieval-evaluation.md)）。兩組量測（預設設定、開啟額外問題）的檢索結果幾乎相同，上表取預設設定那一組。

## 文件索引（`POST /api/knowledge/import`）

在全新的資料庫（`reviewlens_perf`）匯入 33 份白名單文件，每份文件呼叫一次 `/api/embed`（同一份文件的片段一起送出）。

| 情況 | 片段數 | 33 份耗時合計 |
| --- | --- | --- |
| API 剛啟動、模型未載入 | 569 | 11,638 ms |
| 模型已載入（第 1 次） | 569 | 10,985 ms |
| 模型已載入（第 2 次） | 569 | 11,102 ms |
| 重新匯入（全部 `Unchanged`） | 569 | 81 ms |

最大的文件 `coding-conventions.md`（76 個片段）約 1.3 秒；只有 3 個片段的文件約 70 ms。內容沒變的文件只比對內容雜湊，不會產生向量，每份約 2 ms。

## 冷啟動

| 請求 | 熱啟動 | 冷啟動 | 差距 | 原因 |
| --- | --- | --- | --- | --- |
| 第一次檢索 | 17 ms | 976～1,075 ms | 約 +1 秒 | Ollama 載入 `bge-m3` |
| 第一次 Review（`UserService.cs`，預設設定） | 1,743 ms | 5,431 ms | +3.7 秒 | Ollama 載入 `qwen3.6:35b-a3b`（約 23 GB） |
| 第一次 Review（`UserService.cs`，開啟額外問題） | 11,600 ms | 16,181 ms | +4.6 秒 | 同上 |

Ollama 預設在模型閒置 5 分鐘後卸載，所以隔一段時間沒有使用時，第一次請求會比較慢。冷啟動的數字受磁碟快取影響。

## 先前的模型

同一台機器、同樣的量測方式（2026-11-23）。當時的知識庫與 Demo 範例較少，數字只能看趨勢：

| 項目 | qwen2.5:3b | qwen3.5:9b | qwen3.6:35b-a3b（目前） |
| --- | --- | --- | --- |
| Code Review 平均（預設設定） | 1.08 秒 | 2.01 秒 | **1.39 秒** |
| Code Review P95（預設設定） | 1.74 秒 | 3.14 秒 | 2.37 秒 |
| 第一次 Review（載入模型） | 2.2 秒 | 5.1 秒 | 5.4 秒 |
| Demo 案例 | 4 個 | 6 個 | 7 個 |
| 知識庫 | 21 份、179 個片段 | 22 份、187 個片段 | 33 份、569 個片段 |

`qwen3.6:35b-a3b` 是 MoE 模型，每個 token 只啟用約 3B 參數，因此雖然總參數比 9B 大，產生速度反而較快；換用的理由與評估結果見 [Review 評估](review-evaluation.md)。

## 量測方式

```bash
# 檢索與 Review（API 與 Ollama 需已啟動、知識庫需已匯入）
ROUNDS=10 scripts/measure-performance.sh http://localhost:5080

# 開啟 AI 額外問題的那一組：以 Ollama__AllowAdditionalFindings=true 重新啟動 API 後再執行一次

# 文件索引：用全新的資料庫啟動第二個 API，再匯入
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5081 \
  ConnectionStrings__ReviewLens='Host=localhost;Port=5432;Database=reviewlens_perf;Username=reviewlens;Password=local_dev_password' \
  dotnet run --project src/ReviewLens.Api -c Release --no-launch-profile
scripts/import-docs.sh http://localhost:5081
```

- 耗時都是 API 的端對端回應時間（`curl` 的 `time_total`），在同一台機器上量測，不含網路延遲。
- [`scripts/measure-performance.sh`](../scripts/measure-performance.sh) 先請 Ollama 卸載模型，量測冷啟動；暖機後再量測熱啟動的檢索與 Review，輸出平均、P50、P95（nearest-rank）與最大值。
- Ollama 的呼叫耗時取自 Ollama server log（`~/.ollama/logs/server.log`，可用 `OLLAMA_LOG` 指定），只統計量測期間新增的 `/api/embed` 與 `/api/chat` 記錄。
- [`scripts/import-docs.sh`](../scripts/import-docs.sh) 會顯示每份文件的耗時與合計。
- Ollama 的設定為 API 預設值：context 8,192 token；改善建議的輸出上限 1,500 token、每條規範檢查 1,400 token；規範檢查最多 6 個片段；關閉思考模式。

## 限制

- 只在一台 Apple Silicon 機器上量測；Ollama 使用 Metal GPU。沒有 GPU 的機器（例如一般的 CI runner）LLM 會慢很多，`qwen3.6:35b-a3b` 也需要約 23 GB 的記憶體。
- 都是一次一個 Review，沒有測試同時多個請求的情況；Ollama 一次只處理一個請求，同時送出多個 Review 時會排隊。
- Demo 範例都很短（10 行左右），最多 6 個診斷。程式碼較長或診斷較多時，LLM 的輸入與輸出都會變長，耗時也會增加。
- LLM 的輸出長度每次不同，Review 的耗時會有波動（例如開啟額外問題時 `FieldNamingExample.cs` 的 P50 14.7 秒、最大 23.6 秒）。
