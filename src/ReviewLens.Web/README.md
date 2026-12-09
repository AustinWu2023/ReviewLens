# ReviewLens.Web：網頁介面

[← 回到 README](../../README.md)

Blazor Server 網頁：上傳 C# 檔案進行 Code Review，問題直接標在程式碼對應的行，類似 Pull Request 的行內留言。

![上傳檔案、開啟 AI 規範檢查、檢視標在程式碼行上的問題](../../docs/images/web-review.gif)

## 啟動

先啟動 API（見[安裝與啟動](../../docs/getting-started.md)），再另開一個終端機：

```bash
dotnet run --project src/ReviewLens.Web --launch-profile http
```

開啟 **http://localhost:5081** 。右上角顯示 API、PostgreSQL 與 Ollama 的狀態。

## 使用方式

1. 把 `.cs` 檔案拖曳到頁面上（或點一下選擇檔案），最多 20 個；同一個專案的檔案一起分析，彼此的型別都能解析。
2. 選用：一併選擇 `.csproj` 與 `.editorconfig`，套用 Nullable、隱含 `using` 與規則的嚴重程度（見[專案設定](../../docs/api.md#專案設定projectfileeditorconfig)）。
3. 選用：打開「AI 規範檢查（LLM + RAG）」開關，讓 LLM 依檢索到的官方文件找出 Roslyn 找不到的問題（例如 EF Core N+1、名稱的詞性與縮寫）。預設關閉；Ollama 沒有啟動或缺少模型時無法開啟。
4. 按「開始分析」。關閉 AI 規範檢查時每個檔案約 1 秒，開啟時約 15 秒，分析中可以取消。
5. 結果依檔案分頁，標題旁顯示這次是否開啟 AI 規範檢查，可依嚴重程度篩選；預設只顯示問題附近的程式碼，勾選「顯示完整程式碼」可看整個檔案。
6. 「下載 HTML 報告」取得可以分享的單一 HTML 檔。API 不保存程式碼，因此會以相同的檔案重新分析一次。

## 運作方式

```mermaid
flowchart LR
    browser["瀏覽器"] -- "SignalR（Blazor Server）" --> web["ReviewLens.Web :5081"]
    web -- "POST /api/reviews/batch<br/>GET /health" --> api["ReviewLens.Api :5080"]
    api -- "Embedding、規範檢查" --> ollama["Ollama :11434"]
```

- **只透過 HTTP 呼叫 API**：不引用 ReviewLens 的任何專案，API 的介面規格在 `Reviews/ReviewContracts.cs` 另外定義（由 `WebArchitectureTests` 檢查）。
- **不保存程式碼**：上傳的內容只存在目前的頁面中，重新整理後就清除。
- **送出前先檢查**：檔案數、單檔 100,000 字元、總長 300,000 字元等上限與 API 相同，超過時在頁面上就提示；API 調整上限時，`Reviews/ReviewUpload.cs` 要一起修改。
- **防範 XSS**：程式碼、檔名與 AI 產生的內容都由 Razor 做 HTML 編碼；官方文件連結只接受 `http`／`https` 網址。
- **本機工具**：沒有身分驗證，預設只在 `localhost` 提供服務；不要直接開放到網路上。

## 設定

| 設定 | 預設值 | 說明 |
| --- | --- | --- |
| `Api__BaseUrl` | `http://localhost:5080` | ReviewLens API 的位址 |
| `Api__TimeoutSeconds` | `900` | 等待 API 回應的上限（秒）；檔案多且開啟 AI 時需要較長的時間 |
