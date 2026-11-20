using System.Security.Cryptography;
using System.Text;

namespace ReviewLens.Application.Common;

public static class ContentHash
{
    /// <summary>回傳 UTF-8 內容的 SHA-256 小寫十六進位字串。</summary>
    public static string Sha256(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
}
