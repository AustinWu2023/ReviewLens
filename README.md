# ReviewLens

**C# AI Code Review：每個問題都附上 Microsoft 官方文件的依據，程式碼不必離開本機。**

> A local-first C# code reviewer. Roslyn static analysis finds the issues, a RAG pipeline over the official .NET docs cites the rule behind each one, and a local LLM (Ollama) writes the fix — with no code sent to external services.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/overview-dark.svg">
    <img src="docs/images/overview-light.svg" width="900" alt="ReviewLens 運作概念：C# 原始碼經 Roslyn 靜態分析，並從 dotnet/docs 官方文件檢索相關規範，再由本機 LLM 產生附官方引用的 Code Review 報告；證據不足時標示需要人工確認。">
  </picture>
</p>

## 解決什麼問題

一般的 AI Code Review 常常說不出**依據**：建議聽起來合理，卻查不到出自哪一條規範，有時甚至是模型自己編的規則或網址。另一方面，公司的程式碼也不一定能送到外部的 AI 服務。

ReviewLens 先用 Roslyn 找出**可以確定**的問題，再從 Microsoft 官方 .NET 文件中找出對應的規範段落附在每個問題上，最後由本機 LLM 寫出改善建議。模型的輸出必須通過行號、引用與規範原文的驗證才會採用；找不到足夠依據時，標示「需要人工確認」，而不是捏造答案。

## 主要功能

- **Roslyn 靜態分析**：編譯器診斷、官方 CA 分析器，加上 ReviewLens 自訂規則（命名、async、DbContext 生命週期、授權、快取等）
- **官方文件引用**：知識庫只取自 `dotnet/docs`、`EntityFramework.Docs`、`AspNetCore.Docs`，以 pgvector 語意檢索，中文也能找到英文規範
- **🤖 本機 LLM 改善建議**：Ollama 為每個診斷寫修正方式，並統一使用台灣用語；無法編譯的建議程式碼不採用
- **多檔與專案設定**：一次審查最多 20 個檔案，可附上 `.csproj` 與 `.editorconfig`
- **網頁介面**：拖曳上傳檔案，可選擇是否開啟 AI 規範檢查（LLM + RAG）；問題直接標在程式碼對應的行，可下載 HTML 報告
- **只審查異動**：用 `scripts/review-changes.sh` 審查 Git 異動，輸出 HTML 報告，或直接留言到 GitHub Pull Request

## 畫面

上傳檔案、開啟 AI 規範檢查後分析：Roslyn 確認的問題與 AI 依官方文件找到的問題（例如 EF Core N+1）都標在程式碼對應的行，並附上改善建議與官方文件連結。

![ReviewLens 網頁介面：上傳檔案、開啟 AI 規範檢查、檢視標在程式碼行上的問題](docs/images/web-review.gif)

## 目前成效

| 指標 | 結果 | 說明 |
| --- | --- | --- |
| 官方文件檢索 | Top-5 命中率 **100%** | 26 題，見[檢索評估](docs/retrieval-evaluation.md) |
| Roslyn 確定性分析 | **23 / 23** | 都在預期行號回報；不依賴 LLM |
| Review 建議正確率 | **100%** | Roslyn 診斷的改善建議包含預期內容 |
| Review 效能 | **0.84 秒平均／1.45 秒 P95** | 預設設定；開啟 AI 額外問題約 15 秒 |
| AI 規範檢查（選用） | 找到率 **79.6%**、誤報率 **7.3%** | 誤報率未達目標（≤ 5%），因此預設關閉，可在網頁或請求中個別開啟；Holdout 找到率 38.9%，見 [Review 評估](docs/review-evaluation.md) |

檢索指標只回答「官方文件找得對不對」，Review 指標才回答「有沒有指出程式碼問題」，兩者不能相乘；沒有 finding 也不代表程式碼一定沒有問題。

## 快速開始

需要 .NET 10 SDK、Docker，以及（選用）[Ollama](https://ollama.com/)：

```bash
docker compose up -d --wait                                # PostgreSQL + pgvector
ollama pull bge-m3 && ollama pull qwen3.6:35b-a3b          # 選用：Embedding 與 Review 模型
dotnet run --project src/ReviewLens.Api --launch-profile http
scripts/fetch-docs.sh && scripts/import-docs.sh http://localhost:5080   # 匯入官方文件（另開終端機）
dotnet run --project src/ReviewLens.Web --launch-profile http           # 選用：網頁介面（另開終端機）
```

開啟 http://localhost:5081 ，拖曳 `.cs` 檔案到頁面上，選擇是否開啟「AI 規範檢查」，按「開始分析」即可。也可以直接呼叫 API：

```bash
curl -X POST http://localhost:5080/api/reviews \
  -H "Content-Type: application/json" \
  -d '{"fileName": "UserService.cs", "code": "public class userService\n{\n    public async void SaveUser() { await Task.Delay(100); }\n}"}'
```

Swagger UI 在 http://localhost:5080/swagger 。各步驟的說明、Ollama 設定與不啟動資料庫時的行為，見[安裝與啟動](docs/getting-started.md)。

> 目前是**檔案層級**的 Review：一次審查一個檔案或最多 20 個一起提交的檔案，不是完整的 Solution 分析，見[適用範圍與限制](docs/scope.md)。

## 技術堆疊

.NET 10 · ASP.NET Core（FastEndpoints）· Blazor Server · Roslyn · PostgreSQL + pgvector · EF Core · Ollama（bge-m3、qwen3.6）· Microsoft.Extensions.AI · Docker Compose · GitHub Actions

架構採 **Clean Architecture + Screaming Architecture + DDD**，並用架構測試在 CI 上守住相依方向。

## 文件

| 想了解 | 文件 |
| --- | --- |
| 安裝、設定與啟動 | [docs/getting-started.md](docs/getting-started.md) |
| 網頁介面 | [ReviewLens.Web](src/ReviewLens.Web/README.md) |
| REST API、多檔 Review、專案設定、HTML 報告、只審查異動與 PR 留言 | [docs/api.md](docs/api.md) |
| 能審查哪些情境、限制與 Roadmap | [docs/scope.md](docs/scope.md) |
| 審查流程、技術堆疊、分層架構與專案結構 | [docs/architecture.md](docs/architecture.md) |
| Roslyn 規則清單 | [docs/rules.md](docs/rules.md) |
| LLM 改善建議與規範檢查 | [docs/llm-review.md](docs/llm-review.md) |
| 評估、效能與公開 Demo | [docs/evaluation.md](docs/evaluation.md) |
| 檢索評估、Review 評估、效能量測的細節 | [檢索](docs/retrieval-evaluation.md)、[Review](docs/review-evaluation.md)、[效能](docs/performance.md) |
| 本機開發、測試與 CI | [docs/development.md](docs/development.md) |
| 知識來源與授權 | [docs/knowledge-sources.md](docs/knowledge-sources.md) |

## 授權

本專案的授權尚未決定。知識庫引用的 Microsoft 官方文件以 CC-BY-4.0 授權，見[知識來源與授權](docs/knowledge-sources.md)。
