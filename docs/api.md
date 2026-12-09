# API

[← 回到 README](../README.md)

REST API 的請求與回應格式。

| Method | Route | 說明 |
| --- | --- | --- |
| `POST` | `/api/reviews` | 提交 C# 原始碼，回傳附官方引用與改善建議的 Code Review（201 與 Location）；可附上 [`.csproj` 與 `.editorconfig`](#專案設定projectfileeditorconfig)；`format=html` 時回傳 [HTML 報告](#html-報告formathtml) |
| `POST` | `/api/reviews/batch` | 一次提交多個 C# 檔案（同一個專案），一起分析，每個檔案各一筆 Review；可附上 `.csproj` 與 `.editorconfig`；`format=html` 時回傳一份 HTML 報告 |
| `GET` | `/api/reviews/{id}` | 取得 Code Review，找不到回 404 |
| `POST` | `/api/knowledge/import` | 匯入 Markdown 文件到知識庫（切塊並產生向量） |
| `GET` | `/api/knowledge/search` | 查詢知識庫 Top-K 片段與來源 |
| `GET` | `/health` | 回報 PostgreSQL（含 pgvector）與 Ollama（含模型）狀態 |

## 建立 Code Review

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

- 一次只分析一個 `.cs` 檔案，不會讀取專案的其他檔案或 NuGet 套件，詳見[限制](scope.md#限制)；用到同專案其他檔案的型別時，改用[一次審查多個檔案](#一次審查多個檔案)。`.csproj` 與 `.editorconfig` 可以一起提交，見[專案設定](#專案設定projectfileeditorconfig)。
- `fileName` 必須是 `.cs` 檔且不可包含路徑；`code` 上限 100,000 字元。
- 原始程式碼只用來建立 Roslyn Compilation 做分析，**不會 Emit 或執行，也不會保存**（只保存雜湊）。
- 每個 Finding 都是 Roslyn 可以確認的診斷（`source: RoslynConfirmed`），規則與引用方式見 [Roslyn 規則](rules.md)。開啟 AI 額外問題時，另外會有 `GuidelineSupported`（有有效引用）或 `NeedsHumanReview`（沒有）的 Finding。
- 選用的 `additionalFindings`（`true`／`false`）決定這次是否開啟 AI 規範檢查（讓 LLM 依官方規範找出 Roslyn 以外的問題，每個檔案約多 15 秒）；省略時沿用伺服器設定 `Ollama:AllowAdditionalFindings`（預設關閉）。多檔 Review 也支援，所有檔案共用。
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

### 一次審查多個檔案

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

### 專案設定（`projectFile`、`editorConfig`）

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

### 只審查異動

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

用 [`scripts/review-changes.sh`](../scripts/review-changes.sh) 可以直接審查 Git 的異動：以 `git diff -U0` 找出新增或修改的行，所有異動的檔案一次送到[多檔 Review](#一次審查多個檔案)，彼此的型別都能解析。

```bash
scripts/review-changes.sh                                                  # 這次修改的所有 .cs 檔案（與 HEAD 比較，含尚未 commit 的修改）
scripts/review-changes.sh --base origin/develop                            # 整個 PR 相對於目標分支的異動
scripts/review-changes.sh --base origin/develop --html review.html && open review.html   # 輸出 HTML 報告
scripts/review-changes.sh src/Orders/OrderService.cs                       # 只審查指定的檔案
scripts/review-changes.sh --base origin/develop --ai                       # 一併開啟 AI 規範檢查
```

- 不指定檔案時，審查所有新增或修改的 `.cs` 檔案，以及尚未加入 Git 的新 `.cs` 檔案（審查整個檔案）；已刪除、或只有刪除行的檔案不送出。可在儲存庫的任何子資料夾執行。
- 超過 API 上限（20 個檔案、總長 300,000 字元）或有同名檔案（例如不同資料夾的 `Program.cs`）時自動分批，盡量少分批；不同批之間看不到彼此的型別。超過 100,000 字元的檔案略過。
- 自動一起送出[專案設定](#專案設定projectfileeditorconfig)：每個檔案從所在的資料夾往上（到儲存庫根目錄為止）找最近的 `.csproj`，以及沿路的 `.editorconfig`（遇到 `root = true` 為止，由外而內合併，內層優先）。不同專案（或 `.editorconfig` 不同）的檔案分在不同批；同一個資料夾有多個 `.csproj` 時不送出 `.csproj`。加上 `--no-settings` 則不送出。
- `--ai` 一併開啟 AI 規範檢查（送出 `additionalFindings: true`，每個檔案約多 15 秒），可與 `--html`、`--post-pr` 一起使用；AI 找到的問題標示「AI・有官方依據」或「AI・需要人工確認」。不加時沿用 API 的設定（預設關閉）。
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

### HTML 報告（`format=html`）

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

### 除錯資訊（`debug=true`）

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

- `source`：`Diagnostic` 是依診斷的規則編號找到的引用；`Related` 是依程式碼結構檢索到的相關規範（見 [官方文件片段的找法](llm-review.md#官方文件片段的找法)）。
- 需要設定 `Reviews:AllowDebug=true`（Development 環境已開啟）；未開啟時帶 `debug=true` 會回傳 400。

## 匯入文件與查詢知識庫

一般使用 `scripts/import-docs.sh` 匯入（見[快速開始](getting-started.md#5-匯入官方文件)）。直接呼叫 API 的格式：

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
