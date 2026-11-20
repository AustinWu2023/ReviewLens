using System.Security.Cryptography;
using System.Text;

namespace ReviewLens.Domain.Common;

/// <summary>內容的 SHA-256 雜湊（64 個小寫十六進位字元），用於去重與變更判斷。</summary>
public sealed record ContentHash
{
    private ContentHash(string value) => Value = value;

    public string Value { get; }

    public static ContentHash Compute(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new ContentHash(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content))));
    }

    public static ContentHash FromHex(string value)
    {
        if (value is not { Length: 64 } || !value.All(char.IsAsciiHexDigitLower))
        {
            throw new DomainException("ContentHash 必須是 64 個小寫十六進位字元。");
        }

        return new ContentHash(value);
    }

    public override string ToString() => Value;
}
