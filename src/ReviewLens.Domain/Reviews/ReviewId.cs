namespace ReviewLens.Domain.Reviews;

/// <summary>CodeReview 的強型別識別碼。</summary>
public readonly record struct ReviewId(Guid Value)
{
    public static ReviewId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}
