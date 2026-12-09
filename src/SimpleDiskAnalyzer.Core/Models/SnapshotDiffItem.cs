namespace SimpleDiskAnalyzer.Core.Models;

public enum DiffKind
{
    Added,
    Removed,
    Grew,
    Shrank
}

public sealed class SnapshotDiffItem
{
    public required string RelativePath { get; init; }
    public required string Name { get; init; }
    public required bool IsDirectory { get; init; }
    public required DiffKind Kind { get; init; }
    public required long BaselineSize { get; init; }
    public required long TargetSize { get; init; }
    public long DeltaSize => TargetSize - BaselineSize;
    public required int ItemCount { get; init; }
}

public sealed class SnapshotDiffResult
{
    public required string BaselineLabel { get; init; }
    public required string TargetLabel { get; init; }
    public required long BaselineTotalBytes { get; init; }
    public required long TargetTotalBytes { get; init; }
    public long NetDeltaBytes => TargetTotalBytes - BaselineTotalBytes;
    public required long TotalAddedBytes { get; init; }
    public required long TotalRemovedBytes { get; init; }
    public required long TotalGrewBytes { get; init; }
    public required long TotalShrankBytes { get; init; }
    public required int AddedCount { get; init; }
    public required int RemovedCount { get; init; }
    public required int GrewCount { get; init; }
    public required int ShrankCount { get; init; }
    public required IReadOnlyList<SnapshotDiffItem> Items { get; init; }
}
