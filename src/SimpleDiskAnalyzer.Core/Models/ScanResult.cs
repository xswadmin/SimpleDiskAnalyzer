namespace SimpleDiskAnalyzer.Core.Models;

public sealed class ScanResult
{
    public ScanResult(
        FileSystemNode root,
        string rootPath,
        DateTime scannedAtUtc,
        TimeSpan duration,
        int accessDeniedCount,
        long driveTotalBytes,
        long driveFreeBytes,
        long clusterSize,
        bool isSnapshot = false,
        string? snapshotSourcePath = null)
    {
        Root = root;
        RootPath = rootPath;
        ScannedAtUtc = scannedAtUtc;
        Duration = duration;
        AccessDeniedCount = accessDeniedCount;
        DriveTotalBytes = driveTotalBytes;
        DriveFreeBytes = driveFreeBytes;
        ClusterSize = clusterSize;
        IsSnapshot = isSnapshot;
        SnapshotSourcePath = snapshotSourcePath;
    }

    public FileSystemNode Root { get; }
    public string RootPath { get; }
    public DateTime ScannedAtUtc { get; }
    public TimeSpan Duration { get; }
    public int AccessDeniedCount { get; }
    public long DriveTotalBytes { get; }
    public long DriveFreeBytes { get; }
    public long ClusterSize { get; }
    public bool IsSnapshot { get; }
    public string? SnapshotSourcePath { get; }
}
