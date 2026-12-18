using System.Globalization;
using SimpleDiskAnalyzer.App.Services;
using SimpleDiskAnalyzer.Core.Analysis;
using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.App.ViewModels;

public sealed class DriveCardViewModel
{
    public DriveCardViewModel(DriveSummary summary)
    {
        Summary = summary;
        UsedFormatted = SizeFormatter.FormatBytes(summary.UsedBytes);
        FreeFormatted = SizeFormatter.FormatBytes(summary.FreeBytes);
        TotalFormatted = SizeFormatter.FormatBytes(summary.TotalBytes);
        UsedPercentText = $"{summary.UsedPercent.ToString("0.0", CultureInfo.InvariantCulture)}% used";
        DriveFormatBadge = string.Equals(summary.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase)
            ? "NTFS · MFT"
            : summary.DriveFormat;
    }

    public DriveSummary Summary { get; }
    public string RootPath => Summary.RootPath;
    public string DisplayName => Summary.DisplayName;
    public string DriveFormat => Summary.DriveFormat;
    public string DriveFormatBadge { get; }
    public string DriveTypeText => Summary.DriveType.ToString();
    public string UsedFormatted { get; }
    public string FreeFormatted { get; }
    public string TotalFormatted { get; }
    public double UsedPercent => Summary.UsedPercent;
    public string UsedPercentText { get; }
}

public sealed class NodeRowViewModel
{
    public NodeRowViewModel(FileSystemNode node, long parentSize, string rootPath, bool showRelativePath = false)
    {
        Node = node;
        SizeBytes = node.Size;
        AllocatedBytes = node.AllocatedSize;
        SizeFormatted = SizeFormatter.FormatBytes(SizeBytes);
        AllocatedFormatted = SizeFormatter.FormatBytes(AllocatedBytes);
        PercentValue = parentSize > 0 ? Math.Clamp((double)SizeBytes / parentSize * 100.0, 0.0, 100.0) : 0.0;
        PercentFormatted = SizeFormatter.FormatPercent(SizeBytes, parentSize);
        ItemCount = node.IsDirectory ? node.TotalItemCount : 1;
        ItemsFormatted = node.IsDirectory ? $"{ItemCount:N0}" : "1";
        ModifiedFormatted = node.LastWriteUtc == DateTime.MinValue
            ? "—"
            : node.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        ExtensionText = node.IsDirectory ? "Folder" : (string.IsNullOrEmpty(node.Extension) ? "File" : node.Extension);
        DisplaySubPath = showRelativePath ? node.GetRelativePath() : (node.AccessDenied ? "Access Denied" : string.Empty);
        FullPath = node.GetFullPath(rootPath);
    }

    public FileSystemNode Node { get; }
    public string Name => Node.Name;
    public bool IsDirectory => Node.IsDirectory;
    public bool AccessDenied => Node.AccessDenied;
    public long SizeBytes { get; }
    public long AllocatedBytes { get; }
    public string SizeFormatted { get; }
    public string AllocatedFormatted { get; }
    public double PercentValue { get; }
    public string PercentFormatted { get; }
    public int ItemCount { get; }
    public string ItemsFormatted { get; }
    public string ModifiedFormatted { get; }
    public DateTime ModifiedUtc => Node.LastWriteUtc;
    public string ExtensionText { get; }
    public string DisplaySubPath { get; }
    public string FullPath { get; }
}

public sealed class BreadcrumbItem
{
    public required string Label { get; init; }
    public required FileSystemNode Node { get; init; }
    public bool IsLast { get; init; }
}

public sealed class CategorySummaryViewModel
{
    public required FileCategory Category { get; init; }
    public required string Name { get; init; }
    public required string SizeFormatted { get; init; }
    public required string PercentFormatted { get; init; }
    public required double PercentValue { get; init; }
}

public sealed class ExtensionStatViewModel
{
    public required FileTypeStat Stat { get; init; }
    public string Extension => Stat.Extension;
    public string CategoryName => FileCategoryClassifier.GetDisplayName(Stat.Category);
    public long TotalSizeBytes => Stat.TotalSize;
    public int FileCount => Stat.FileCount;
    public string SizeFormatted => SizeFormatter.FormatBytes(Stat.TotalSize);
    public string AllocatedFormatted => SizeFormatter.FormatBytes(Stat.AllocatedSize);
    public string FileCountFormatted => $"{Stat.FileCount:N0}";
    public string PercentFormatted => SizeFormatter.FormatPercentValue(Stat.PercentOfTotal);
    public double PercentValue => Stat.PercentOfTotal;
}

public sealed class DiffItemViewModel
{
    public required SnapshotDiffItem Item { get; init; }
    public string Name => Item.Name;
    public string RelativePath => Item.RelativePath;
    public bool IsDirectory => Item.IsDirectory;
    public DiffKind Kind => Item.Kind;
    public string KindLabel => Item.Kind.ToString().ToUpperInvariant();
    public long BaselineBytes => Item.BaselineSize;
    public long TargetBytes => Item.TargetSize;
    public long DeltaBytes => Item.DeltaSize;
    public int ItemCount => Item.ItemCount;
    public string BaselineFormatted => Item.Kind == DiffKind.Added ? "—" : SizeFormatter.FormatBytes(Item.BaselineSize);
    public string TargetFormatted => Item.Kind == DiffKind.Removed ? "—" : SizeFormatter.FormatBytes(Item.TargetSize);
    public string DeltaFormatted => SizeFormatter.FormatSignedBytes(Item.DeltaSize);
    public string ItemsFormatted => $"{Item.ItemCount:N0}";
    public bool IsPositiveDelta => Item.DeltaSize > 0;
    public bool IsNegativeDelta => Item.DeltaSize < 0;
}

public sealed class RecentSnapshotViewModel
{
    public required RecentSnapshotEntry Entry { get; init; }
    public string FileName => System.IO.Path.GetFileName(Entry.FilePath);
    public string FilePath => Entry.FilePath;
    public string RootPath => Entry.RootPath;
    public string SizeFormatted => SizeFormatter.FormatBytes(Entry.TotalBytes);
    public string DateFormatted => Entry.ScannedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
}
