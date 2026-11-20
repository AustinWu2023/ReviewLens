namespace ReviewLens.Domain.Common;

/// <summary>違反領域規則（不變條件）時拋出。</summary>
public sealed class DomainException(string message) : Exception(message);
