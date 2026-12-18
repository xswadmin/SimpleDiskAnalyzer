using SimpleDiskAnalyzer.Core.Analysis;

namespace SimpleDiskAnalyzer.Core.Models;

public sealed class FileTypeStat
{
    public required string Extension { get; init; }
    public required FileCategory Category { get; init; }
    public required long TotalSize { get; init; }
    public required long AllocatedSize { get; init; }
    public required int FileCount { get; init; }
    public required double PercentOfTotal { get; init; }
}
