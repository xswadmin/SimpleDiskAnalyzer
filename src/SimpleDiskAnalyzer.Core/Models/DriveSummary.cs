namespace SimpleDiskAnalyzer.Core.Models;

public sealed class DriveSummary
{
    public required string RootPath { get; init; }
    public required string VolumeLabel { get; init; }
    public required string DisplayName { get; init; }
    public required string DriveFormat { get; init; }
    public required DriveType DriveType { get; init; }
    public required long TotalBytes { get; init; }
    public required long FreeBytes { get; init; }
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedPercent => TotalBytes > 0 ? Math.Clamp((double)UsedBytes / TotalBytes * 100.0, 0.0, 100.0) : 0.0;
}
