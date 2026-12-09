# 知識來源與授權

[← 回到 README](../README.md)

- 知識庫內容只取自 Microsoft 官方 GitHub repo 的 Markdown 原始檔，每個 repo 固定在特定 commit；不爬取 learn.microsoft.com 網頁，Learn 網址只作為引用連結。
- 目前白名單共 48 份（[`sources.json`](../datasets/microsoft-docs/sources.json)）：
  - [`dotnet/docs`](https://github.com/dotnet/docs)（37 份）：C# 程式碼慣例、C# 識別碼命名慣例、.NET 命名設計指南、程式碼分析與程式碼樣式規則、非同步程式設計、管理執行緒的最佳做法、`lock` 陳述式、平行程式設計的潛在問題、執行緒安全的集合、.NET 的快取、ADO.NET 安全資料存取、相依性注入的服務生命週期與指引、在 BackgroundService 使用 scoped 服務，以及 CA2007、CA1849、CA2000、CA1001、CA1031、CA1816、CA2002、CA2100、CA3001、CA3003、CA3006、IDE1006 等規則頁。
  - [`dotnet/EntityFramework.Docs`](https://github.com/dotnet/EntityFramework.Docs)（4 份）：Efficient Querying、Lazy Loading、Eager Loading、DbContext Lifetime, Configuration, and Initialization。
  - [`dotnet/AspNetCore.Docs`](https://github.com/dotnet/AspNetCore.Docs)（7 份）：MVC 的簡單授權、授權簡介、撰寫自訂 middleware，以及快取概觀、記憶體快取、分散式快取、HybridCache。
- `:::code` 引用的範例程式碼檔案不在白名單內，匯入時會略過；直接寫在 Markdown 的程式碼區塊會保留。
- 三個 repo 的文件都以 CC-BY-4.0 授權、程式碼範例以 MIT 授權（例如 `dotnet/docs` 的 [LICENSE](https://github.com/dotnet/docs/blob/main/LICENSE) 與 [LICENSE-CODE](https://github.com/dotnet/docs/blob/main/LICENSE-CODE)）。Review 結果會附上來源連結；本專案不重新散布下載的原始文件。
- [`datasets/review-demo/`](../datasets/review-demo/) 的 C# 範例與預期結果由本專案自行撰寫，不含公司、客戶或產品程式碼。
- 本專案以 [MIT License](../LICENSE) 授權；下載的官方文件不包含在內，仍依各自的 CC-BY-4.0 授權。
