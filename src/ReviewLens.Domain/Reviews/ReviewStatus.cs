namespace ReviewLens.Domain.Reviews;

public enum ReviewStatus
{
    /// <summary>已建立，尚未完成分析。</summary>
    Pending,

    /// <summary>分析完成。</summary>
    Completed,

    /// <summary>分析失敗。</summary>
    Failed,
}
