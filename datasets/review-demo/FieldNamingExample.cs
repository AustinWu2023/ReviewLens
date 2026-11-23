// Synthetic demonstration code written for ReviewLens. It contains no product code.
public sealed class RetryPolicy
{
    public const int maxAttempts = 3;
    private static int instanceCount;
    private readonly int Delay;

    public RetryPolicy(int delay)
    {
        Delay = delay;
        instanceCount++;
    }

    public string? Description { get; set; }

    public int NextDelay() => Delay * maxAttempts + instanceCount;
}
