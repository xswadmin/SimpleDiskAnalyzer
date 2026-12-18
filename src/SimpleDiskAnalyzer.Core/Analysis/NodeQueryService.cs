using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.Core.Analysis;

public sealed class FileTypeAnalysisSummary
{
    public required IReadOnlyList<FileTypeStat> ExtensionStats { get; init; }
    public required IReadOnlyDictionary<FileCategory, long> CategorySizes { get; init; }
    public required long TotalFileBytes { get; init; }
    public required int TotalFiles { get; init; }
}

public static class NodeQueryService
{
    public static bool FilterMatches(FileSystemNode node, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        string trimmed = query.Trim();
        if (SizeFormatter.TryParseSizeFilter(trimmed, out var sizePredicate))
        {
            return sizePredicate.Matches(node.Size);
        }

        if (trimmed.StartsWith("*.", StringComparison.Ordinal) && trimmed.Length > 2)
        {
            string ext = trimmed[1..]; // ".mp4"
            return string.Equals(node.Extension, ext, StringComparison.OrdinalIgnoreCase);
        }

        if (trimmed.Contains('*') || trimmed.Contains('?'))
        {
            return WildcardMatch(node.Name, trimmed);
        }

        return node.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase);
    }

    public static bool SubtreeMatches(FileSystemNode node, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        if (FilterMatches(node, query))
        {
            return true;
        }

        if (!node.IsDirectory)
        {
            return false;
        }

        var stack = new Stack<FileSystemNode>();
        var children = node.Children;
        for (int i = 0; i < children.Count; i++)
        {
            stack.Push(children[i]);
        }

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (FilterMatches(current, query))
            {
                return true;
            }
            if (current.IsDirectory)
            {
                var sub = current.Children;
                for (int i = 0; i < sub.Count; i++)
                {
                    stack.Push(sub[i]);
                }
            }
        }

        return false;
    }

    public static IReadOnlyList<FileSystemNode> GetTopLargestFiles(
        FileSystemNode root,
        int maxCount = 500,
        string? filterQuery = null)
    {
        var minHeap = new PriorityQueue<FileSystemNode, long>();
        var stack = new Stack<FileSystemNode>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (current.IsDirectory)
            {
                var children = current.Children;
                for (int i = 0; i < children.Count; i++)
                {
                    stack.Push(children[i]);
                }
            }
            else
            {
                if (!FilterMatches(current, filterQuery))
                {
                    continue;
                }

                long size = current.Size;
                if (minHeap.Count < maxCount)
                {
                    minHeap.Enqueue(current, size);
                }
                else if (minHeap.TryPeek(out _, out long smallest) && size > smallest)
                {
                    minHeap.DequeueEnqueue(current, size);
                }
            }
        }

        var result = new List<FileSystemNode>(minHeap.Count);
        while (minHeap.Count > 0)
        {
            result.Add(minHeap.Dequeue());
        }
        result.Reverse();
        return result;
    }

    public static FileTypeAnalysisSummary GetFileTypeStats(FileSystemNode root)
    {
        var extMap = new Dictionary<string, (long Size, long Alloc, int Count)>(StringComparer.OrdinalIgnoreCase);
        var categoryMap = new Dictionary<FileCategory, long>();
        long totalBytes = 0;
        int totalFiles = 0;

        var stack = new Stack<FileSystemNode>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (current.IsDirectory)
            {
                var children = current.Children;
                for (int i = 0; i < children.Count; i++)
                {
                    stack.Push(children[i]);
                }
            }
            else
            {
                string key = string.IsNullOrEmpty(current.Extension) ? "(no extension)" : current.Extension;
                long size = current.Size;
                long alloc = current.AllocatedSize;

                totalBytes += size;
                totalFiles++;

                if (extMap.TryGetValue(key, out var existing))
                {
                    extMap[key] = (existing.Size + size, existing.Alloc + alloc, existing.Count + 1);
                }
                else
                {
                    extMap[key] = (size, alloc, 1);
                }

                FileCategory cat = FileCategoryClassifier.Classify(current.Extension, isDirectory: false);
                categoryMap[cat] = categoryMap.GetValueOrDefault(cat) + size;
            }
        }

        var stats = new List<FileTypeStat>(extMap.Count);
        foreach (var kvp in extMap)
        {
            double pct = totalBytes > 0 ? (double)kvp.Value.Size / totalBytes * 100.0 : 0.0;
            stats.Add(new FileTypeStat
            {
                Extension = kvp.Key,
                Category = FileCategoryClassifier.Classify(kvp.Key == "(no extension)" ? "" : kvp.Key),
                TotalSize = kvp.Value.Size,
                AllocatedSize = kvp.Value.Alloc,
                FileCount = kvp.Value.Count,
                PercentOfTotal = pct
            });
        }

        stats.Sort(static (a, b) =>
        {
            int cmp = b.TotalSize.CompareTo(a.TotalSize);
            return cmp != 0 ? cmp : b.FileCount.CompareTo(a.FileCount);
        });

        return new FileTypeAnalysisSummary
        {
            ExtensionStats = stats,
            CategorySizes = categoryMap,
            TotalFileBytes = totalBytes,
            TotalFiles = totalFiles
        };
    }

    public static IReadOnlyList<FileSystemNode> GetFilesByExtension(
        FileSystemNode root,
        string extension,
        int maxCount = 500)
    {
        bool matchNoExt = string.Equals(extension, "(no extension)", StringComparison.OrdinalIgnoreCase) ||
                          string.IsNullOrEmpty(extension);

        var minHeap = new PriorityQueue<FileSystemNode, long>();
        var stack = new Stack<FileSystemNode>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (current.IsDirectory)
            {
                var children = current.Children;
                for (int i = 0; i < children.Count; i++)
                {
                    stack.Push(children[i]);
                }
            }
            else
            {
                bool matches = matchNoExt
                    ? string.IsNullOrEmpty(current.Extension)
                    : string.Equals(current.Extension, extension, StringComparison.OrdinalIgnoreCase);

                if (!matches)
                {
                    continue;
                }

                long size = current.Size;
                if (minHeap.Count < maxCount)
                {
                    minHeap.Enqueue(current, size);
                }
                else if (minHeap.TryPeek(out _, out long smallest) && size > smallest)
                {
                    minHeap.DequeueEnqueue(current, size);
                }
            }
        }

        var result = new List<FileSystemNode>(minHeap.Count);
        while (minHeap.Count > 0)
        {
            result.Add(minHeap.Dequeue());
        }
        result.Reverse();
        return result;
    }

    public static bool RemoveNodeAndUpdateAncestors(FileSystemNode node)
    {
        var parent = node.Parent;
        if (parent is null)
        {
            return false;
        }

        var currentChildren = parent.Children;
        int idx = -1;
        for (int i = 0; i < currentChildren.Count; i++)
        {
            if (ReferenceEquals(currentChildren[i], node))
            {
                idx = i;
                break;
            }
        }

        if (idx < 0)
        {
            return false;
        }

        var nextChildren = new FileSystemNode[currentChildren.Count - 1];
        for (int i = 0, j = 0; i < currentChildren.Count; i++)
        {
            if (i != idx)
            {
                nextChildren[j++] = currentChildren[i];
            }
        }
        parent.SetChildren(nextChildren);

        long sizeDelta = -node.Size;
        long allocDelta = -node.AllocatedSize;
        int fileDelta = node.IsDirectory ? -node.FileCount : -1;
        int dirDelta = node.IsDirectory ? -(1 + node.DirCount) : 0;

        var ancestor = parent;
        while (ancestor is not null)
        {
            ancestor.AddMetricsAtomic(sizeDelta, allocDelta, fileDelta, dirDelta);
            ancestor = ancestor.Parent;
        }

        parent.SortChildrenDescendingRecursive();
        node.Parent = null;
        return true;
    }

    private static bool WildcardMatch(string text, string pattern)
    {
        int t = 0, p = 0, starIdx = -1, matchIdx = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(text[t])))
            {
                t++;
                p++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                starIdx = p++;
                matchIdx = t;
            }
            else if (starIdx != -1)
            {
                p = starIdx + 1;
                t = ++matchIdx;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }
}
