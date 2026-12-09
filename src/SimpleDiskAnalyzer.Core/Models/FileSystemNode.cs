namespace SimpleDiskAnalyzer.Core.Models;

/// <summary>
/// Represents a file or directory in the scanned filesystem tree.
/// Uses atomic backing fields so live scans can update ancestor metrics safely.
/// </summary>
public sealed class FileSystemNode
{
    private long _size;
    private long _allocatedSize;
    private int _fileCount;
    private int _dirCount;
    private FileSystemNode[] _children = Array.Empty<FileSystemNode>();

    public FileSystemNode(
        string name,
        bool isDirectory,
        FileSystemNode? parent,
        DateTime lastWriteUtc,
        long size = 0,
        long allocatedSize = 0,
        bool accessDenied = false)
    {
        Name = name;
        IsDirectory = isDirectory;
        Parent = parent;
        LastWriteUtc = lastWriteUtc;
        _size = size;
        _allocatedSize = allocatedSize;
        AccessDenied = accessDenied;
        Extension = isDirectory ? string.Empty : NormalizeExtension(Path.GetExtension(name));
    }

    public string Name { get; }
    public string Extension { get; }
    public bool IsDirectory { get; }
    public bool AccessDenied { get; internal set; }
    public DateTime LastWriteUtc { get; }
    public FileSystemNode? Parent { get; internal set; }

    public long Size => Interlocked.Read(ref _size);
    public long AllocatedSize => Interlocked.Read(ref _allocatedSize);
    public int FileCount => Volatile.Read(ref _fileCount);
    public int DirCount => Volatile.Read(ref _dirCount);
    public int TotalItemCount => FileCount + DirCount;

    public IReadOnlyList<FileSystemNode> Children => Volatile.Read(ref _children);

    internal void AddMetricsAtomic(long sizeDelta, long allocatedDelta, int fileDelta, int dirDelta)
    {
        if (sizeDelta != 0)
        {
            Interlocked.Add(ref _size, sizeDelta);
        }
        if (allocatedDelta != 0)
        {
            Interlocked.Add(ref _allocatedSize, allocatedDelta);
        }
        if (fileDelta != 0)
        {
            Interlocked.Add(ref _fileCount, fileDelta);
        }
        if (dirDelta != 0)
        {
            Interlocked.Add(ref _dirCount, dirDelta);
        }
    }

    internal void SetChildren(FileSystemNode[] children)
    {
        Volatile.Write(ref _children, children);
    }

    internal void SortChildrenDescendingRecursive()
    {
        var stack = new Stack<FileSystemNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            var children = current._children;
            if (children.Length > 1)
            {
                Array.Sort(children, static (a, b) =>
                {
                    int cmp = b.Size.CompareTo(a.Size);
                    if (cmp != 0) return cmp;
                    return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
            }
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i].IsDirectory)
                {
                    stack.Push(children[i]);
                }
            }
        }
    }

    internal void RecomputeCountsRecursive()
    {
        // Post-order traversal without recursion depth limits
        var stack = new Stack<(FileSystemNode Node, bool Visited)>();
        stack.Push((this, false));

        while (stack.Count > 0)
        {
            var (node, visited) = stack.Pop();
            if (!node.IsDirectory)
            {
                continue;
            }

            if (!visited)
            {
                stack.Push((node, true));
                var children = node._children;
                for (int i = 0; i < children.Length; i++)
                {
                    if (children[i].IsDirectory)
                    {
                        stack.Push((children[i], false));
                    }
                }
            }
            else
            {
                long sumSize = 0;
                long sumAlloc = 0;
                int files = 0;
                int dirs = 0;
                var children = node._children;
                for (int i = 0; i < children.Length; i++)
                {
                    var child = children[i];
                    sumSize += child._size;
                    sumAlloc += child._allocatedSize;
                    if (child.IsDirectory)
                    {
                        dirs += 1 + child._dirCount;
                        files += child._fileCount;
                    }
                    else
                    {
                        files += 1;
                    }
                }
                node._size = sumSize;
                node._allocatedSize = sumAlloc;
                node._fileCount = files;
                node._dirCount = dirs;
            }
        }
    }

    public string GetRelativePath()
    {
        if (Parent is null)
        {
            return string.Empty;
        }

        var parts = new Stack<string>();
        var current = this;
        while (current.Parent is not null)
        {
            parts.Push(current.Name);
            current = current.Parent;
        }
        return string.Join(Path.DirectorySeparatorChar, parts);
    }

    public string GetFullPath(string rootPath)
    {
        if (Parent is null)
        {
            return rootPath;
        }

        string rel = GetRelativePath();
        return string.IsNullOrEmpty(rel) ? rootPath : Path.Combine(rootPath, rel);
    }

    public List<FileSystemNode> GetBreadcrumbChain()
    {
        var chain = new List<FileSystemNode>();
        var current = this;
        while (current is not null)
        {
            chain.Add(current);
            current = current.Parent;
        }
        chain.Reverse();
        return chain;
    }

    private static string NormalizeExtension(string ext)
    {
        return string.IsNullOrEmpty(ext) ? string.Empty : ext.ToLowerInvariant();
    }
}
