namespace ReviewLens.Application.Reviews;

public sealed record CreateReviewCommand(string FileName, string Code, string? TargetFramework);
