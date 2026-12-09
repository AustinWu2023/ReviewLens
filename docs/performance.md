# 效能量測

> 量測日期：2026-12-03～04｜機器：Apple M5 Pro、記憶體 64 GB（macOS，Ollama 0.40.16 原生執行、PostgreSQL 在 OrbStack）｜API：Release 設定｜知識庫：3 個官方 repo、48 份文件、940 個片段｜模型：Embedding `bge-m3`、生成 `qwen3.6:35b-a3b`（MoE，每個 token 約啟用 3B 參數，關閉思考模式）

## 結論

| 項目 | 平均 | P95 |
| --- | --- | --- |
| Code Review（預設設定） | **0.84 秒** | 1.45 秒 |
| Code Review（開啟 AI 額外問題） | **15.2 秒** | 23.7 秒 |
| 檢索 Vector（預設）／Hybrid／Keyword | 19／20／2 ms | 24／25／4 ms |
| 文件索引（33 份、569 個片段，全新資料庫，2026-11-29） | 約 **11 秒**（每個片段約 19 ms） | — |
| 重新匯入（內容沒變，2026-11-29） | 81 ms | — |

- **預設設定比 11-29 快（1.39 → 0.84 秒）**：#79 之後，RL1001～RL1006 的改善建議由規則直接產生，`NamingExamples.cs`、`FieldNamingExample.cs` 的診斷都屬於這類，不再呼叫 LLM，只要 50～80 ms。仍需要 LLM 的檔案耗時與 11-29 相近（約 0.7～1.5 秒）。
- **開啟額外問題比 11-29 慢（11.3 → 15.2 秒）**：#80 加入 LLM 挑選規範（先列出可能的問題，再挑選章節與片段），規範檢查的片段上限也由 6 個提高到 8 個。每次 Review 平均呼叫 `/api/chat` 約 10.5 次（11-29 約 7 次）。
- **檢索的耗時主要是產生查詢向量**：Vector 檢索平均 19 ms，其中呼叫 Ollama 產生向量約 11 ms，pgvector 查詢只佔幾毫秒。知識庫由 569 個片段增加到 940 個，檢索只慢約 2 ms。
- **冷啟動**：模型閒置被卸載後，第一次檢索約 0.9 秒（載入 bge-m3），第一次 Review 約 5.3 秒、開啟額外問題約 24 秒（載入 qwen3.6:35b-a3b）。
- **提高 Ollama 的並行數沒有幫助**：開啟額外問題時以 `OLLAMA_NUM_PARALLEL=4` 重測，平均 14.8 秒（只快 2.5%）。`qwen3.6:35b-a3b` 在 Ollama 上以 MLX 引擎執行，API 同時送出的請求在模型端仍是依序處理。
- 以單人本機使用來說，預設設定的數字在可接受範圍內；開啟額外問題時每個檔案要等 15 秒左右，要再加快應從模型端著手（例如縮短每條檢查的輸出、減少送出的片段數），而不是 Roslyn 或資料庫。

## Code Review（`POST /api/reviews`，熱啟動，各 5 次）

[公開 Demo 範例](../datasets/review-demo/)的 7 個案例。單位：毫秒。

### 預設設定（AI 額外問題關閉，2026-12-04）

LLM 只替 Roslyn 診斷撰寫改善建議，每次 Review 最多呼叫一次 `/api/chat`；診斷都有規則產生的建議時不呼叫。

| 檔案 | 診斷數 | 有 AI 建議（最後一次） | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- | --- |
| `UserService.cs` | 3 | 3 | 1,414 | 1,441 | 1,442 | 1,442 |
| `NamingExamples.cs` | 6 | 6 | 82 | 79 | 91 | 91 |
| `EventHandlerExample.cs` | 1 | 1 | 1,029 | 1,002 | 1,246 | 1,246 |
| `CompilerWarningExample.cs` | 1 | 1 | 744 | 707 | 932 | 932 |
| `FieldNamingExample.cs` | 3 | 3 | 51 | 43 | 83 | 83 |
| `UserService.cs`（只審查第 4～7 行） | 2 | 2 | 1,455 | 1,408 | 1,684 | 1,684 |
| `CodingConventionExample.cs` | 5 | 5 | 1,097 | 1,011 | 1,445 | 1,445 |
| **全部（35 次）** | | | **839** | **998** | **1,445** | **1,684** |

| 呼叫 | 用途 | 次數 | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- | --- |
| `/api/chat` | 產生改善建議 | 25 | 951 | 825 | 1,250 | 1,500 |
| `/api/embed` | 引用檢索的查詢向量、引用相關性檢查 | 265 | 13 | 13 | 14 | 28 |

「有 AI 建議」也包含規則產生的建議。`/api/chat` 只有 25 次：`NamingExamples.cs` 與 `FieldNamingExample.cs` 的 10 次 Review 都沒有呼叫。

### 開啟 AI 額外問題（`Ollama:AllowAdditionalFindings=true`，2026-12-03）

| 檔案 | 問題數（最後一次） | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- |
| `UserService.cs` | 3 | 14,765 | 14,664 | 15,382 | 15,382 |
| `NamingExamples.cs` | 6 | 21,997 | 22,678 | 23,682 | 23,682 |
| `EventHandlerExample.cs` | 2 | 16,107 | 16,236 | 17,454 | 17,454 |
| `CompilerWarningExample.cs` | 1 | 5,335 | 4,988 | 6,775 | 6,775 |
| `FieldNamingExample.cs` | 5 | 18,050 | 16,818 | 24,107 | 24,107 |
| `UserService.cs`（只審查第 4～7 行） | 2 | 15,226 | 15,232 | 16,739 | 16,739 |
| `CodingConventionExample.cs` | 5 | 14,906 | 14,563 | 16,592 | 16,592 |
| **全部（35 次）** | | **15,198** | **15,425** | **23,682** | **24,107** |

| 呼叫 | 用途 | 次數 | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- | --- |
| `/api/chat` | 改善建議、挑選規範與規範檢查 | 367 | 4,948 | 3,540 | 13,810 | 21,140 |
| `/api/embed` | 規範片段與引用的檢索、引用相關性檢查 | 486 | 21 | 13 | 92 | 208 |

- 開啟額外問題時，規則產生建議的檔案也一樣慢：`NamingExamples.cs` 約 22 秒，大部分時間花在挑選規範與規範檢查上。
- API 會同時送出所有規範檢查，但模型端一次只處理一個請求，其餘的請求排隊。因此 `/api/chat` 的耗時包含排隊時間，同一次 Review 的各次呼叫加起來會超過 Review 本身的耗時。
- 以 `OLLAMA_NUM_PARALLEL=4` 重測（同樣各 5 次）：平均 14,821 ms、P95 21,717 ms，與預設的 1 幾乎相同，因此維持預設。

## 檢索（`GET /api/knowledge/search`，Top-5，熱啟動）

26 題檢索評估題目（[`questions.json`](../datasets/retrieval-eval/questions.json)）各執行 5 次（2026-12-04，預設設定那一組）。單位：毫秒。

| 模式 | 次數 | 平均 | P50 | P95 | 最大 |
| --- | --- | --- | --- | --- | --- |
| Vector（預設） | 130 | 19 | 19 | 24 | 29 |
| Keyword | 130 | 2 | 2 | 4 | 26 |
| Hybrid | 130 | 20 | 19 | 25 | 36 |
| 其中：Ollama `/api/embed` | 260 | 11 | 10 | 15 | 23 |

Keyword 不需要產生向量，只做 PostgreSQL 全文檢索，所以最快；但命中率較低（見[檢索評估](retrieval-evaluation.md)）。開啟額外問題那一組的檢索結果幾乎相同（Vector 平均 19 ms）。

## 文件索引（`POST /api/knowledge/import`）

2026-11-29 量測，之後白名單由 33 份增加到 48 份，沒有重新量測。在全新的資料庫（`reviewlens_perf`）匯入 33 份白名單文件，每份文件呼叫一次 `/api/embed`（同一份文件的片段一起送出）。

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
| 第一次檢索 | 19 ms | 880 ms | 約 +0.9 秒 | Ollama 載入 `bge-m3` |
| 第一次 Review（`UserService.cs`，預設設定） | 1,414 ms | 5,267 ms | +3.9 秒 | Ollama 載入 `qwen3.6:35b-a3b`（約 23 GB） |
| 第一次 Review（`UserService.cs`，開啟額外問題） | 14,765 ms | 24,214 ms | +9.4 秒 | 同上；挑選規範與規範檢查的請求也在模型載入期間排隊 |

Ollama 預設在模型閒置 5 分鐘後卸載，所以隔一段時間沒有使用時，第一次請求會比較慢。冷啟動的數字受磁碟快取影響。

## 先前的模型

同一台機器、同樣的量測方式（2026-11-23）。當時的知識庫與 Demo 範例較少，數字只能看趨勢；`qwen3.6:35b-a3b` 取 2026-11-29 的量測（RL1001～RL1006 的建議改由規則產生之前），才能與其他模型比較：

| 項目 | qwen2.5:3b | qwen3.5:9b | qwen3.6:35b-a3b（2026-11-29） |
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
ROUNDS=5 scripts/measure-performance.sh http://localhost:5080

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
- Ollama 的設定為 API 預設值：context 16,384 token；改善建議的輸出上限 1,500 token、每條規範檢查 1,400 token；規範檢查最多 8 個片段；開啟額外問題時由 LLM 挑選規範（`Ollama:SelectGuidelines`）；關閉思考模式。`OLLAMA_NUM_PARALLEL` 為預設的 1。

## 限制

- 只在一台 Apple Silicon 機器上量測；Ollama 使用 Metal GPU。沒有 GPU 的機器（例如一般的 CI runner）LLM 會慢很多，`qwen3.6:35b-a3b` 也需要約 23 GB 的記憶體。
- 都是一次一個 Review，沒有測試同時多個請求的情況；模型端一次只處理一個請求（提高 `OLLAMA_NUM_PARALLEL` 也一樣），同時送出多個 Review 時會排隊。
- Demo 範例都很短（10 行左右），最多 6 個診斷。程式碼較長或診斷較多時，LLM 的輸入與輸出都會變長，耗時也會增加。
- LLM 的輸出長度每次不同，Review 的耗時會有波動（例如開啟額外問題時 `FieldNamingExample.cs` 的 P50 16.8 秒、最大 24.1 秒）。
