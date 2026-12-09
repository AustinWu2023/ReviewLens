# 適用範圍、限制與 Roadmap

[← 回到 README](../README.md)

評估是否能給團隊使用前，請先看這裡：目前能審查哪些情境、有哪些限制，以及未來的改善方向。

## 適用範圍

目前能審查與不能審查的情境：

| 審查情境 | 狀態 | 依據 |
| --- | --- | --- |
| C# 語法與命名、程式碼慣例 | ✅ 已驗證（部分規範） | 編譯器診斷與 `RL1001`～`RL1008`、`RL2001`～`RL2011`；評估 23 個 Roslyn 案例都在預期行號回報（[規則](rules.md)） |
| Microsoft Analyzer 規則 | ✅ 已驗證（部分規則） | NetAnalyzers 的 Warning 以上規則，另啟用 11 條有官方文件的 CA 規則；Demo 驗證 CA2007、CA1031 |
| Async/Await 不當使用 | ✅ 已驗證 | `RL0001`（async void）、`CA2007`（ConfigureAwait）、`CA1849`（同步等待）；AI 規範檢查另外找到阻塞等待與缺少 `Async` 尾碼（評估 5 個案例兩輪都找到；`Task.WaitAll` 已補上查詢） |
| 命名的語意問題（縮寫、詞性等） | 🟡 選用，預設關閉 | 開啟 AI 規範檢查（`Ollama:AllowAdditionalFindings`）後，評估找到率 79.6%、誤報率 7.3%（[評估](review-evaluation.md)） |
| EF Core N+1 查詢 | 🟡 選用，預設關閉 | 開啟 AI 規範檢查後，迴圈內查詢與存取導覽屬性評估兩輪 6 / 6 指出，`Include` 沒有誤報；單檔看不到延遲載入設定，只能指出「可能」的 N+1（[做法](llm-review.md#官方文件片段的找法)） |
| DbContext 生命週期、DI Scope 使用錯誤 | ✅ 已驗證（部分寫法） | `RL3001`～`RL3005`，以單元測試驗證；只認得 `DbContext`，其他服務的註冊在別的檔案看不到（[規則](rules.md#dbcontext-生命週期與相依性注入rl3001rl3005)） |
| 多執行緒競爭問題 | 🟡 部分情境 | `CA2002` 回報鎖定 `this`、`Type`、字串；平行迴圈寫入共用變數或集合、在 `lock` 外修改 static 欄位由 AI 規範檢查找出（實例方法修改 static 集合已補上查詢）。單檔看不到程式實際怎麼被多執行緒呼叫（[規則](rules.md#執行緒)） |
| SQL Injection、檔案路徑與命令注入 | ✅ 已驗證（部分寫法） | `CA2100`、`CA3001`／`CA3003`／`CA3006`，以單元與整合測試驗證；`FromSqlRaw`、Dapper 由 AI 規範檢查找出（評估兩輪 6 / 6）（[規則](rules.md#注入類漏洞)） |
| 權限漏洞 | 🟡 部分情境 | `RL4001`：`[AllowAnonymous]` 讓 `[Authorize]` 失效；Controller 完全沒有 `[Authorize]` 不會指出，因為單檔看不到全域授權政策（[規則](rules.md#授權rl4001)） |
| 跨檔案業務邏輯、Clean Architecture 相依方向 | ❌ 目前不支援 | [多檔 Review](api.md#一次審查多個檔案) 只讓彼此的型別能解析，規則與 AI 仍是逐檔檢查，看不到專案結構，見[限制](#限制) |
| 快取失效與使用方式（Redis 與資料庫一致性） | 🟡 部分情境 | `RL5001`：只設滑動期限的記憶體快取；更新資料後沒有移除或更新快取由 AI 規範檢查找出（驗證案例中刪除後沒有移除快取 0 / 6）。整體的一致性策略（交易、寫入順序、多個實例）需要執行期與架構資訊，官方 .NET 文件也沒有涵蓋（[規則](rules.md#快取rl5001)） |

「目前不支援」的項目，改善方向見 [Roadmap 與未來改善方向](#roadmap-與未來改善方向)。

## 限制

目前的版本是**檔案層級的 C# Review**：每次請求分析一個 `.cs` 檔案，或[一起提交的多個檔案](api.md#一次審查多個檔案)（最多 20 個），沒有 Solution 的資訊；專案的 `.csproj` 與 `.editorconfig` 可以選擇一起提交。

| 項目 | 目前的做法 | 影響 |
| --- | --- | --- |
| 其他檔案的型別 | 只看得到一起提交的檔案（單檔時只有自己；多檔時彼此的型別與 `partial` 類別的其他部分都能解析） | 沒有提交的檔案中的型別無法解析：相關的編譯錯誤（CS0246、CS1061 等）會略過，並在 `summary` 註明；用到這些型別的程式碼，分析器可能漏報。CS1061 這類錯誤即使型別能解析也一律略過（成員可能是沒有提交的檔案中的擴充方法） |
| AI 建議與規範檢查 | 多檔時仍逐檔送給模型，每次只附上該檔案的程式碼 | 模型看不到其他檔案的內容，跨檔案的問題（例如介面與實作不一致）不會被指出 |
| NuGet 套件 | 只參考 .NET 10 與 ASP.NET Core 共用架構（以及 API 本身附帶的 `Microsoft.*` 元件） | 其他套件的型別（例如 Newtonsoft.Json、Dapper）無法解析，影響同上 |
| `targetFramework` | 只記錄在結果中 | 一律用 .NET 10 的參考元件分析；C# 語言版本預設為最新，可由 `projectFile` 的 `LangVersion` 指定 |
| `.editorconfig` 與專案設定 | 選用的 [`projectFile`、`editorConfig`](api.md#專案設定projectfileeditorconfig) 只當文字解析：不執行 MSBuild，不讀取 `Directory.Build.props`、`Condition` 與 `$(...)`；沒有提交時，Nullable 只開啟註記、隱含 `using` 為一般專案的那一組、規則嚴重程度固定 | 定義在 `Directory.Build.props` 或有條件的設定不會套用；`.editorconfig` 中指定子資料夾的區段不會套用；沒有提交 `.csproj` 時不回報可能為 null 的警告（例如 CS8602） |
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
| 分析範圍 | 擴充規則、更完整的專案設定 | 加入 IDE 程式碼樣式分析器（例如 IDE1006）；讀取 `Directory.Build.props`，`.editorconfig` 依檔案路徑套用（目前已可提交 `.csproj` 與 `.editorconfig`，見[專案設定](api.md#專案設定projectfileeditorconfig)） |
| Review 品質 | 降低規範誤用 | 剩下的誤報大多是可以當名詞也可以當動詞的單字（`Download`、`ExpiresAt`）；處理前需要先定好判斷原則（例如以 .NET API 的實際命名為依據），避免看到結果才調整 |
| Review 品質 | 預設開啟規範檢查 | 誤報率穩定 ≤ 5% 後預設開啟 AI 額外問題，並讓它參與「有沒有問題」的判定；每次調整都需要另一批未參與調整的驗證案例 |
| 知識庫與檢索 | 擴充官方文件與檢索評估 | 加入更多 CA 規則頁與設計指南；加入由 Roslyn 診斷實際產生的查詢，文件變多後重新比較 Hybrid 並評估 Reranking |
| 效能與整合 | 縮短 LLM 耗時、非同步 Review | 縮短每條檢查的輸出、只為重要的診斷產生建議；大檔案先回傳 `Pending`，在背景完成分析 |
| 資安 | 權限漏洞 | 以完整專案分析讀取 `Program.cs` 的全域授權政策，才能判斷 Controller 沒有 `[Authorize]` 是否真的開放存取；防偽 token（CSRF）的官方文件依 ASP.NET Core 版本重複多份，需要先處理版本區塊再收錄 |
| 效能與整合 | PR 自動化、容器化部署 | 目前可在本機以 `scripts/review-changes.sh --post-pr` 留言到 GitHub PR；下一步是在 CI（GitHub Actions）自動執行，並支援 GitLab、Azure DevOps；把 API 也放進 Docker Compose |
