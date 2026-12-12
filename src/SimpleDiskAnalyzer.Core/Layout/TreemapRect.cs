using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.Core.Layout;

public sealed class TreemapRect
{
    public required double X { get; init; }
    public required double Y { get; init; }
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required double HeaderHeight { get; init; }
    public required int Depth { get; init; }
    public required FileSystemNode? Node { get; init; }
    public FileSystemNode? ParentDirectory { get; init; }
    public IReadOnlyList<FileSystemNode>? GroupedNodes { get; init; }
    public required bool IsFreeSpace { get; init; }
    public bool IsOthersGroup { get; init; }
    public int GroupedItemCount { get; init; }
    public long GroupedTotalBytes { get; init; }
    public long GroupedLargestItemBytes { get; init; }
    public long GroupedSmallestItemBytes { get; init; }
    public double RealPercentOfParent { get; init; }
    public required bool IsExpandedContainer { get; init; }
    public required bool MatchesFilter { get; init; }
    public required string Label { get; init; }
    public required string SizeText { get; init; }

    public bool ContainsPoint(double px, double py)
        => px >= X && px <= X + Width && py >= Y && py <= Y + Height;
}
