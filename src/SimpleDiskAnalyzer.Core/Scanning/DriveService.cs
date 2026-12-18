using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.Core.Scanning;

public static class DriveService
{
    public static IReadOnlyList<DriveSummary> GetAvailableDrives()
    {
        var list = new List<DriveSummary>();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady)
                {
                    continue;
                }

                string letter = drive.Name.TrimEnd('\\');
                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel.Trim();
                string display = $"{label} ({letter})";

                list.Add(new DriveSummary
                {
                    RootPath = drive.Name,
                    VolumeLabel = label,
                    DisplayName = display,
                    DriveFormat = string.IsNullOrWhiteSpace(drive.DriveFormat) ? "Unknown" : drive.DriveFormat,
                    DriveType = drive.DriveType,
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.TotalFreeSpace
                });
            }
            catch
            {
                // Ignore drives that become unavailable during enumeration
            }
        }

        list.Sort(static (a, b) =>
        {
            int rankA = GetDriveTypeRank(a.DriveType);
            int rankB = GetDriveTypeRank(b.DriveType);
            int cmp = rankA.CompareTo(rankB);
            return cmp != 0 ? cmp : string.Compare(a.RootPath, b.RootPath, StringComparison.OrdinalIgnoreCase);
        });

        return list;
    }

    public static bool TryGetDriveSpace(string path, out long totalBytes, out long freeBytes, out bool isDriveRoot)
    {
        totalBytes = 0;
        freeBytes = 0;
        isDriveRoot = false;

        try
        {
            string full = Path.GetFullPath(path);
            string? root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root))
            {
                return false;
            }

            isDriveRoot = string.Equals(
                full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);

            var info = new DriveInfo(root);
            if (!info.IsReady)
            {
                return false;
            }

            totalBytes = info.TotalSize;
            freeBytes = info.TotalFreeSpace;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static int GetDriveTypeRank(DriveType type) => type switch
    {
        DriveType.Fixed => 0,
        DriveType.Removable => 1,
        DriveType.Network => 2,
        DriveType.Ram => 3,
        DriveType.CDRom => 4,
        _ => 5
    };
}
