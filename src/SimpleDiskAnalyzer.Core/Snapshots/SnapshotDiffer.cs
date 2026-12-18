using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.Core.Snapshots;

public static class SnapshotDiffer
{
    public static SnapshotDiffResult Compare(ScanResult baseline, ScanResult target)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(target);

        var items = new List<SnapshotDiffItem>();
        long totalAdded = 0, totalRemoved = 0, totalGrew = 0, totalShrank = 0;
        int addedCount = 0, removedCount = 0, grewCount = 0, shrankCount = 0;

        var stack = new Stack<(FileSystemNode BaseNode, FileSystemNode TargetNode, string RelPrefix)>();
        stack.Push((baseline.Root, target.Root, string.Empty));

        while (stack.Count > 0)
        {
            var (baseDir, targetDir, prefix) = stack.Pop();

            var baseMap = new Dictionary<string, FileSystemNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var child in baseDir.Children)
            {
                baseMap.TryAdd(child.Name, child);
            }

            foreach (var targetChild in targetDir.Children)
            {
                string rel = string.IsNullOrEmpty(prefix)
                    ? targetChild.Name
                    : $"{prefix}{Path.DirectorySeparatorChar}{targetChild.Name}";

                if (baseMap.Remove(targetChild.Name, out var baseChild))
                {
                    if (baseChild.IsDirectory != targetChild.IsDirectory)
                    {
                        // Replaced file with folder or vice versa -> treat as Removed + Added
                        items.Add(new SnapshotDiffItem
                        {
                            RelativePath = rel,
                            Name = baseChild.Name,
                            IsDirectory = baseChild.IsDirectory,
                            Kind = DiffKind.Removed,
                            BaselineSize = baseChild.Size,
                            TargetSize = 0,
                            ItemCount = baseChild.IsDirectory ? baseChild.TotalItemCount : 1
                        });
                        totalRemoved += baseChild.Size;
                        removedCount++;

                        items.Add(new SnapshotDiffItem
                        {
                            RelativePath = rel,
                            Name = targetChild.Name,
                            IsDirectory = targetChild.IsDirectory,
                            Kind = DiffKind.Added,
                            BaselineSize = 0,
                            TargetSize = targetChild.Size,
                            ItemCount = targetChild.IsDirectory ? targetChild.TotalItemCount : 1
                        });
                        totalAdded += targetChild.Size;
                        addedCount++;
                        continue;
                    }

                    long delta = targetChild.Size - baseChild.Size;
                    if (delta > 0)
                    {
                        items.Add(new SnapshotDiffItem
                        {
                            RelativePath = rel,
                            Name = targetChild.Name,
                            IsDirectory = targetChild.IsDirectory,
                            Kind = DiffKind.Grew,
                            BaselineSize = baseChild.Size,
                            TargetSize = targetChild.Size,
                            ItemCount = targetChild.IsDirectory ? targetChild.TotalItemCount : 1
                        });
                        if (!targetChild.IsDirectory)
                        {
                            totalGrew += delta;
                        }
                        grewCount++;
                    }
                    else if (delta < 0)
                    {
                        items.Add(new SnapshotDiffItem
                        {
                            RelativePath = rel,
                            Name = targetChild.Name,
                            IsDirectory = targetChild.IsDirectory,
                            Kind = DiffKind.Shrank,
                            BaselineSize = baseChild.Size,
                            TargetSize = targetChild.Size,
                            ItemCount = targetChild.IsDirectory ? targetChild.TotalItemCount : 1
                        });
                        if (!targetChild.IsDirectory)
                        {
                            totalShrank += -delta;
                        }
                        shrankCount++;
                    }

                    if (baseChild.IsDirectory && targetChild.IsDirectory)
                    {
                        stack.Push((baseChild, targetChild, rel));
                    }
                }
                else
                {
                    items.Add(new SnapshotDiffItem
                    {
                        RelativePath = rel,
                        Name = targetChild.Name,
                        IsDirectory = targetChild.IsDirectory,
                        Kind = DiffKind.Added,
                        BaselineSize = 0,
                        TargetSize = targetChild.Size,
                        ItemCount = targetChild.IsDirectory ? targetChild.TotalItemCount : 1
                    });
                    totalAdded += targetChild.Size;
                    addedCount++;
                }
            }

            foreach (var remainingBase in baseMap.Values)
            {
                string rel = string.IsNullOrEmpty(prefix)
                    ? remainingBase.Name
                    : $"{prefix}{Path.DirectorySeparatorChar}{remainingBase.Name}";

                items.Add(new SnapshotDiffItem
                {
                    RelativePath = rel,
                    Name = remainingBase.Name,
                    IsDirectory = remainingBase.IsDirectory,
                    Kind = DiffKind.Removed,
                    BaselineSize = remainingBase.Size,
                    TargetSize = 0,
                    ItemCount = remainingBase.IsDirectory ? remainingBase.TotalItemCount : 1
                });
                totalRemoved += remainingBase.Size;
                removedCount++;
            }
        }

        items.Sort(static (a, b) =>
        {
            int cmp = Math.Abs(b.DeltaSize).CompareTo(Math.Abs(a.DeltaSize));
            return cmp != 0 ? cmp : string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase);
        });

        string baseLabel = baseline.SnapshotSourcePath is not null
            ? Path.GetFileName(baseline.SnapshotSourcePath)
            : $"{baseline.RootPath} ({baseline.ScannedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm})";
        string targetLabel = target.SnapshotSourcePath is not null
            ? Path.GetFileName(target.SnapshotSourcePath)
            : $"{target.RootPath} ({target.ScannedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm})";

        return new SnapshotDiffResult
        {
            BaselineLabel = baseLabel,
            TargetLabel = targetLabel,
            BaselineTotalBytes = baseline.Root.Size,
            TargetTotalBytes = target.Root.Size,
            TotalAddedBytes = totalAdded,
            TotalRemovedBytes = totalRemoved,
            TotalGrewBytes = totalGrew,
            TotalShrankBytes = totalShrank,
            AddedCount = addedCount,
            RemovedCount = removedCount,
            GrewCount = grewCount,
            ShrankCount = shrankCount,
            Items = items
        };
    }
}
