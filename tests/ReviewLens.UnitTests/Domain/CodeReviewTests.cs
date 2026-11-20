using ReviewLens.Domain.Common;
using ReviewLens.Domain.Reviews;

namespace ReviewLens.UnitTests.Domain;

public sealed class CodeReviewTests
{
    private static readonly DateTimeOffset CreatedAt = new(2026, 11, 20, 0, 0, 0, TimeSpan.Zero);

    private static CodeReview NewReview() =>
        CodeReview.Create(SourceFileName.Create("A.cs"), "net10.0", ContentHash.Compute("x"), CreatedAt, "pending");

    [Fact]
    public void Create_StartsPending_WithNewId()
    {
        var a = NewReview();
        var b = NewReview();

        Assert.Equal(ReviewStatus.Pending, a.Status);
        Assert.Empty(a.Findings);
        Assert.Null(a.CompletedAt);
        Assert.NotEqual(a.Id, b.Id);
    }

    [Fact]
    public void Complete_FromPending_SetsCompleted()
    {
        var review = NewReview();

        review.Complete("done", "qwen2.5:3b", [], CreatedAt.AddSeconds(1));

        Assert.Equal(ReviewStatus.Completed, review.Status);
        Assert.Equal(CreatedAt.AddSeconds(1), review.CompletedAt);
    }

    [Fact]
    public void Fail_FromPending_SetsFailed()
    {
        var review = NewReview();

        review.Fail("Ollama timeout", CreatedAt.AddSeconds(1));

        Assert.Equal(ReviewStatus.Failed, review.Status);
        Assert.Equal("Ollama timeout", review.Summary);
    }

    [Fact]
    public void Complete_Twice_Throws()
    {
        var review = NewReview();
        review.Complete("done", null, [], CreatedAt.AddSeconds(1));

        Assert.Throws<DomainException>(() => review.Complete("again", null, [], CreatedAt.AddSeconds(2)));
    }

    [Fact]
    public void Complete_AfterFailed_Throws()
    {
        var review = NewReview();
        review.Fail("error", CreatedAt.AddSeconds(1));

        Assert.Throws<DomainException>(() => review.Complete("done", null, [], CreatedAt.AddSeconds(2)));
    }

    [Fact]
    public void Fail_AfterCompleted_Throws()
    {
        var review = NewReview();
        review.Complete("done", null, [], CreatedAt.AddSeconds(1));

        Assert.Throws<DomainException>(() => review.Fail("error", CreatedAt.AddSeconds(2)));
    }

    [Fact]
    public void Complete_BeforeCreation_Throws()
    {
        Assert.Throws<DomainException>(() => NewReview().Complete("done", null, [], CreatedAt.AddSeconds(-1)));
    }

    [Fact]
    public void Reviews_AreEqualById()
    {
        var review = NewReview();

        Assert.Equal(review, review);
        Assert.NotEqual(review, NewReview());
    }
}
