using ReviewLens.Domain.Common;
using ReviewLens.Domain.Knowledge;

namespace ReviewLens.UnitTests.Domain;

/// <summary>知識庫 metadata：規範強度辨識、規則類型與規則編號一致、目標框架格式。</summary>
public sealed class GuidelineMetadataTests
{
    [Theory]
    [InlineData("✔️ DO name classes and structs with nouns or noun phrases.", GuidelineStrength.Do)]
    [InlineData("✔️ CONSIDER ending the name of derived classes with the name of the base class.", GuidelineStrength.Consider)]
    [InlineData("❌ AVOID using abbreviations.", GuidelineStrength.Avoid)]
    [InlineData("❌ DO NOT give class names a prefix (e.g., \"C\").", GuidelineStrength.DoNot)]
    [InlineData("|`System.EventArgs`|✔️ DO add the suffix \"EventArgs.\"|", GuidelineStrength.Do)]
    [InlineData("✔️ DO add the suffix \"EventHandler\".<br /><br /> ❌ DO NOT add the suffix \"Delegate\".", GuidelineStrength.Do)]
    [InlineData("❌ DO NOT use Hungarian notation.\n\n✔️ DO use semantically interesting names.", GuidelineStrength.DoNot)]
    public void Detect_ReturnsTheFirstMarker(string content, GuidelineStrength expected) =>
        Assert.Equal(expected, GuidelineStrengths.Detect(content));

    [Theory]
    [InlineData("Use async and await for I/O-bound work.")]
    [InlineData("✔️ DOCUMENT is not a marker.")]
    [InlineData("DO name classes with nouns (no emoji).")]
    public void Detect_WithoutMarker_ReturnsNull(string content) =>
        Assert.Null(GuidelineStrengths.Detect(content));

    [Fact]
    public void AddChunk_DetectsStrength()
    {
        var document = Create();

        var marked = document.AddChunk("Names of Classes", "❌ AVOID abbreviations.");
        var plain = document.AddChunk(null, "Overview text.");

        Assert.Equal(GuidelineStrength.Avoid, marked.Strength);
        Assert.Null(plain.Strength);
    }

    [Fact]
    public void Kind_IsInferredFromRuleId_WhenNotSpecified()
    {
        Assert.Equal(GuidelineKind.AnalyzerRule, Create(ruleId: RuleId.Create("CA2007")).Kind);
        Assert.Equal(GuidelineKind.DesignGuideline, Create().Kind);
        Assert.Equal(GuidelineKind.CodingStyle, Create(kind: GuidelineKind.CodingStyle).Kind);
    }

    [Fact]
    public void AnalyzerRule_RequiresRuleId_AndOtherKindsMustNotHaveOne()
    {
        Assert.Throws<DomainException>(() => Create(kind: GuidelineKind.AnalyzerRule));
        Assert.Throws<DomainException>(() => Create(ruleId: RuleId.Create("CA2007"), kind: GuidelineKind.DesignGuideline));
        Assert.Throws<DomainException>(() => Create(kind: (GuidelineKind)99));
    }

    [Theory]
    [InlineData("net9.0", "net9.0")]
    [InlineData(" net10.0 ", "net10.0")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TargetFramework_IsNormalized(string? value, string? expected) =>
        Assert.Equal(expected, Create(targetFramework: value).TargetFramework);

    [Theory]
    [InlineData("net48")]
    [InlineData("netstandard2.0")]
    [InlineData(".NET 9")]
    public void TargetFramework_MustBeNetXY(string value) =>
        Assert.Throws<DomainException>(() => Create(targetFramework: value));

    private static KnowledgeDocument Create(RuleId? ruleId = null, GuidelineKind? kind = null, string? targetFramework = null) =>
        KnowledgeDocument.Create(
            "Doc", "https://learn.microsoft.com/dotnet/x", ContentHash.Compute("x"), DateTimeOffset.UnixEpoch,
            "docs/x.md", "rev", "Naming", ruleId, targetFramework, kind);
}
