# 安全性政策

> To report a security vulnerability, please use GitHub's private vulnerability reporting instead of opening a public issue.

## 支援的版本

只有最新的版本會收到安全性修正。請先確認問題在 `main` 分支上仍然存在。

| 版本 | 支援 |
| --- | --- |
| 最新版本（`main`） | ✅ |
| 更早的版本 | ❌ |

## 回報漏洞

**請不要在公開的 Issue、Pull Request 或討論中回報安全性問題。**

請到 [Security → Report a vulnerability](https://github.com/AustinWu2023/ReviewLens/security/advisories/new) 私下回報，並盡量附上：

- 問題的類型與影響（例如 XSS、XXE、程式碼被執行、資料外洩）
- 重現的步驟、受影響的 API 或檔案，以及使用的版本或 commit
- 可以重現問題的最小範例（請不要附上真實的公司或客戶程式碼）

這是個人維護的專案，會盡快回覆並評估。確認是漏洞後，會先修正並發布，再公開說明；回報者可以選擇是否在說明中具名。

## 不在範圍內的情況

ReviewLens 設計成在**本機或內部網路**使用，以下情況屬於已知的使用限制，不視為漏洞：

- API 與網頁介面**沒有身分驗證與權限控管**。把服務直接開放到網路上所造成的存取問題，請改用反向代理、VPN 等方式自行保護。
- 本機開發用的預設密碼（例如 `docker-compose.yml` 的 `local_dev_password`）。請勿在共用或正式環境使用預設值。
- LLM 產生的改善建議內容不正確。這屬於品質問題，請用一般的 Issue 回報。

本專案已有的防護（程式碼不會被執行、`.csproj` 只當文字解析、HTML 報告的 XSS 防護等）請見 [README 的資安考量](README.md#資安考量)。如果發現這些防護可以被繞過，就屬於漏洞，請私下回報。
