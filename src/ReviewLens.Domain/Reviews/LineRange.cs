using ReviewLens.Domain.Common;

namespace ReviewLens.Domain.Reviews;

/// <summary>原始碼中的行號範圍（從 1 開始，含頭尾）。</summary>
public sealed record LineRange
{
    public LineRange(int start, int end)
    {
        if (start < 1)
        {
            throw new DomainException("起始行號必須大於或等於 1。");
        }

        if (end < start)
        {
            throw new DomainException("結束行號不可小於起始行號。");
        }

        Start = start;
        End = end;
    }

    public int Start { get; }

    public int End { get; }

    public static LineRange SingleLine(int line) => new(line, line);
}
