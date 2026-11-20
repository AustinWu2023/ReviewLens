using ReviewLens.Domain.Common;
using ReviewLens.Domain.Knowledge;
using ReviewLens.Domain.Reviews;

namespace ReviewLens.UnitTests.Domain;

public sealed class ValueObjectTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 10)]
    public void LineRange_Valid(int start, int end)
    {
        var range = new LineRange(start, end);

        Assert.Equal((start, end), (range.Start, range.End));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 4)]
    public void LineRange_Invalid_Throws(int start, int end) =>
        Assert.Throws<DomainException>(() => new LineRange(start, end));

    [Fact]
    public void LineRange_HasValueEquality() =>
        Assert.Equal(new LineRange(2, 3), new LineRange(2, 3));

    [Theory]
    [InlineData("UserService.cs")]
    [InlineData("Program.CS")]
    public void SourceFileName_Valid(string value) =>
        Assert.Equal(value, SourceFileName.Create(value).Value);

    [Theory]
    [InlineData("")]
    [InlineData("readme.md")]
    [InlineData("../evil.cs")]
    [InlineData("dir\\A.cs")]
    public void SourceFileName_Invalid_Throws(string value) =>
        Assert.Throws<DomainException>(() => SourceFileName.Create(value));

    [Fact]
    public void ContentHash_IsDeterministicSha256()
    {
        var hash = ContentHash.Compute("abc");

        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", hash.Value);
        Assert.Equal(hash, ContentHash.Compute("abc"));
        Assert.Equal(hash, ContentHash.FromHex(hash.Value));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")]
    public void ContentHash_FromInvalidHex_Throws(string value) =>
        Assert.Throws<DomainException>(() => ContentHash.FromHex(value));

    [Theory]
    [InlineData("CA2007")]
    [InlineData("IDE1006")]
    public void RuleId_Valid(string value) =>
        Assert.Equal(value, RuleId.Create(value).Value);

    [Theory]
    [InlineData("")]
    [InlineData("CS1998")]
    [InlineData("ca2007")]
    [InlineData("IDE10")]
    public void RuleId_Invalid_Throws(string value) =>
        Assert.Throws<DomainException>(() => RuleId.Create(value));

    [Fact]
    public void TypedIds_AreDistinctTypes()
    {
        var guid = Guid.NewGuid();

        // 同一個 Guid 包成不同 Id 型別時不相等，避免把不同 Aggregate 的 Id 互相傳錯。
        Assert.False(new ReviewId(guid).Equals(new KnowledgeDocumentId(guid)));
        Assert.Equal(new ReviewId(guid), new ReviewId(guid));
    }
}
