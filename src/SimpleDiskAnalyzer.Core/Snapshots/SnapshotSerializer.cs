using System.IO.Compression;
using System.Text;
using SimpleDiskAnalyzer.Core.Analysis;
using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.Core.Snapshots;

public static class SnapshotSerializer
{
    private static readonly byte[] MagicBytes = "SDAS"u8.ToArray();
    private const byte FormatVersion = 1;

    public static async Task SaveAsync(ScanResult scan, string filePath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scan);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be empty.", nameof(filePath));
        }

        string? dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await Task.Run(() =>
        {
            using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None, 65536);
            using var gzip = new GZipStream(fs, CompressionLevel.Optimal);
            using var writer = new BinaryWriter(gzip, Encoding.UTF8, leaveOpen: false);

            writer.Write(MagicBytes);
            writer.Write(FormatVersion);
            writer.Write(scan.RootPath);
            writer.Write(scan.ScannedAtUtc.Ticks);
            writer.Write(scan.Duration.Ticks);
            writer.Write(scan.DriveTotalBytes);
            writer.Write(scan.DriveFreeBytes);
            writer.Write(scan.AccessDeniedCount);
            writer.Write(scan.ClusterSize);

            // Iterative pre-order write
            var stack = new Stack<FileSystemNode>();
            stack.Push(scan.Root);

            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var node = stack.Pop();

                byte flags = 0;
                if (node.IsDirectory) flags |= 1;
                if (node.AccessDenied) flags |= 2;

                writer.Write(flags);
                writer.Write(node.Name);
                writer.Write(node.Size);
                writer.Write(node.AllocatedSize);
                writer.Write(node.LastWriteUtc.Ticks);

                if (node.IsDirectory)
                {
                    var children = node.Children;
                    writer.Write(children.Count);
                    for (int i = children.Count - 1; i >= 0; i--)
                    {
                        stack.Push(children[i]);
                    }
                }
            }
        }, ct).ConfigureAwait(false);
    }

    public static async Task<ScanResult> LoadAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("Snapshot file not found.", filePath);
        }

        return await Task.Run(() =>
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            using var gzip = new GZipStream(fs, CompressionMode.Decompress);
            using var reader = new BinaryReader(gzip, Encoding.UTF8, leaveOpen: false);

            byte[] magic = reader.ReadBytes(4);
            if (magic.Length != 4 || !magic.AsSpan().SequenceEqual(MagicBytes))
            {
                throw new InvalidDataException("Invalid snapshot file header (expected SDAS).");
            }

            byte version = reader.ReadByte();
            if (version != FormatVersion)
            {
                throw new InvalidDataException($"Unsupported snapshot format version: {version}.");
            }

            string rootPath = reader.ReadString();
            var scannedAt = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
            var duration = new TimeSpan(reader.ReadInt64());
            long driveTotal = reader.ReadInt64();
            long driveFree = reader.ReadInt64();
            int accessDenied = reader.ReadInt32();
            long clusterSize = reader.ReadInt64();

            FileSystemNode root = ReadNodeTree(reader, ct);
            root.RecomputeCountsRecursive();
            root.SortChildrenDescendingRecursive();

            return new ScanResult(
                root,
                rootPath,
                scannedAt,
                duration,
                accessDenied,
                driveTotal,
                driveFree,
                clusterSize,
                isSnapshot: true,
                snapshotSourcePath: Path.GetFullPath(filePath));
        }, ct).ConfigureAwait(false);
    }

    private static FileSystemNode ReadNodeTree(BinaryReader reader, CancellationToken ct)
    {
        FileSystemNode ReadSingleNode(FileSystemNode? parent, out int childCount)
        {
            byte flags = reader.ReadByte();
            bool isDir = (flags & 1) != 0;
            bool accessDenied = (flags & 2) != 0;
            string name = reader.ReadString();
            long size = reader.ReadInt64();
            long alloc = reader.ReadInt64();
            var lastWrite = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);

            childCount = isDir ? reader.ReadInt32() : 0;
            return new FileSystemNode(name, isDir, parent, lastWrite, size, alloc, accessDenied);
        }

        FileSystemNode root = ReadSingleNode(null, out int rootChildCount);
        if (rootChildCount <= 0)
        {
            return root;
        }

        var stack = new Stack<(FileSystemNode Parent, FileSystemNode[] Buffer, int NextIndex)>();
        stack.Push((root, new FileSystemNode[rootChildCount], 0));

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var frame = stack.Pop();

            if (frame.NextIndex >= frame.Buffer.Length)
            {
                frame.Parent.SetChildren(frame.Buffer);
                continue;
            }

            FileSystemNode child = ReadSingleNode(frame.Parent, out int grandChildCount);
            frame.Buffer[frame.NextIndex] = child;
            stack.Push((frame.Parent, frame.Buffer, frame.NextIndex + 1));

            if (child.IsDirectory && grandChildCount > 0)
            {
                stack.Push((child, new FileSystemNode[grandChildCount], 0));
            }
        }

        return root;
    }

    public static async Task ExportCsvAsync(
        FileSystemNode root,
        string filePath,
        bool recursiveFilesOnly = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be empty.", nameof(filePath));
        }

        await Task.Run(() =>
        {
            using var writer = new StreamWriter(filePath, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            writer.WriteLine("Name,RelativePath,Type,SizeBytes,SizeFormatted,AllocatedBytes,Items,LastModifiedUtc");

            if (!recursiveFilesOnly)
            {
                foreach (var child in root.Children)
                {
                    ct.ThrowIfCancellationRequested();
                    WriteCsvRow(writer, child);
                }
            }
            else
            {
                var stack = new Stack<FileSystemNode>();
                stack.Push(root);
                while (stack.Count > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    var current = stack.Pop();
                    if (current.IsDirectory)
                    {
                        var children = current.Children;
                        for (int i = children.Count - 1; i >= 0; i--)
                        {
                            stack.Push(children[i]);
                        }
                    }
                    else
                    {
                        WriteCsvRow(writer, current);
                    }
                }
            }
        }, ct).ConfigureAwait(false);
    }

    private static void WriteCsvRow(StreamWriter writer, FileSystemNode node)
    {
        string type = node.IsDirectory ? "Folder" : (string.IsNullOrEmpty(node.Extension) ? "File" : node.Extension);
        string modified = node.LastWriteUtc == DateTime.MinValue ? "" : node.LastWriteUtc.ToString("O");
        int items = node.IsDirectory ? node.TotalItemCount : 1;

        writer.Write(EscapeCsv(node.Name));
        writer.Write(',');
        writer.Write(EscapeCsv(node.GetRelativePath()));
        writer.Write(',');
        writer.Write(EscapeCsv(type));
        writer.Write(',');
        writer.Write(node.Size);
        writer.Write(',');
        writer.Write(EscapeCsv(SizeFormatter.FormatBytes(node.Size)));
        writer.Write(',');
        writer.Write(node.AllocatedSize);
        writer.Write(',');
        writer.Write(items);
        writer.Write(',');
        writer.WriteLine(EscapeCsv(modified));
    }

    private static string EscapeCsv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
        return value;
    }
}
