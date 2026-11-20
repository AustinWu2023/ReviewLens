using System.Text.RegularExpressions;
using ReviewLens.Domain.Common;

namespace ReviewLens.Domain.Knowledge;

/// <summary>.NET Analyzer 規則編號：CAxxxx 或 IDExxxx。</summary>
public sealed partial record RuleId
{
    private RuleId(string value) => Value = value;

    public string Value { get; }

    public static RuleId Create(string value)
    {
        if (string.IsNullOrEmpty(value) || !Pattern().IsMatch(value))
        {
            throw new DomainException("規則編號格式應為 CAxxxx 或 IDExxxx。");
        }

        return new RuleId(value);
    }

    public override string ToString() => Value;

    [GeneratedRegex(@"^(CA|IDE)\d{4}$")]
    private static partial Regex Pattern();
}
