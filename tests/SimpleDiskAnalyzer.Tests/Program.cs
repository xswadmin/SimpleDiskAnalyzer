using System.Buffers.Binary;
using System.Text;
using SimpleDiskAnalyzer.Core.Analysis;
using SimpleDiskAnalyzer.Core.Layout;
using SimpleDiskAnalyzer.Core.Models;
using SimpleDiskAnalyzer.Core.Scanning;
using SimpleDiskAnalyzer.Core.Snapshots;
using SimpleDiskAnalyzer.Tests;

RegisterSizeFormatterTests();
RegisterFileCategoryClassifierTests();
RegisterCommandLineAndPathTests();
RegisterNtfsMftParserTests();
RegisterSquarifiedTreemapLayoutTests();
RegisterSnapshotSerializerTests();
RegisterSnapshotDifferTests();
RegisterNodeQueryServiceTests();

return await TestRunner.RunAllAsync();

static void RegisterSizeFormatterTests()
{
    TestRunner.Test("SizeFormatterTests.FormatBytes", () =>
    {
        Assert.Equal("0 B", SizeFormatter.FormatBytes(0));
        Assert.Equal("512 B", SizeFormatter.FormatBytes(512));
        Assert.Equal("1 KB", SizeFormatter.FormatBytes(1024));
        Assert.Equal("1.5 MB", SizeFormatter.FormatBytes(1024L * 1024 + 512L * 1024));
        Assert.Equal("2 GB", SizeFormatter.FormatBytes(2L * 1024 * 1024 * 1024));
    });

    TestRunner.Test("SizeFormatterTests.FormatSignedBytes", () =>
    {
        Assert.Equal("0 B", SizeFormatter.FormatSignedBytes(0));
        Assert.Equal("+1 KB", SizeFormatter.FormatSignedBytes(1024));
        Assert.Equal("-2 KB", SizeFormatter.FormatSignedBytes(-2048));
    });

    TestRunner.Test("SizeFormatterTests.FormatPercentAndValue", () =>
    {
        Assert.Equal("0.0%", SizeFormatter.FormatPercent(0, 100));
        Assert.Equal("74.1%", SizeFormatter.FormatPercent(741, 1000));
        Assert.Equal("9.8%", SizeFormatter.FormatPercent(98, 1000));
        Assert.Equal("6.7%", SizeFormatter.FormatPercent(67, 1000));
        Assert.Equal("0.3%", SizeFormatter.FormatPercent(3, 1000));
        Assert.Equal("<0.1%", SizeFormatter.FormatPercent(1, 100_000));

        Assert.Equal("0.0%", SizeFormatter.FormatPercentValue(0.0));
        Assert.Equal("<0.1%", SizeFormatter.FormatPercentValue(0.02));
        Assert.Equal("74.1%", SizeFormatter.FormatPercentValue(74.1));
        Assert.Equal("10.0%", SizeFormatter.FormatPercentValue(10.0));
    });

    TestRunner.Test("SizeFormatterTests.ParseSizeFilter", () =>
    {
        Assert.True(SizeFormatter.TryParseSizeFilter(">100MB", out var p1), "parse >100MB");
        Assert.Equal(SizeFilterOperator.GreaterThan, p1.Operator);
        Assert.Equal(100L * 1024 * 1024, p1.ThresholdBytes);
        Assert.True(p1.Matches(101L * 1024 * 1024), "101MB > 100MB");
        Assert.False(p1.Matches(100L * 1024 * 1024), "100MB not > 100MB");

        Assert.True(SizeFormatter.TryParseSizeFilter("<= 500 KB", out var p2), "parse <= 500 KB");
        Assert.Equal(SizeFilterOperator.LessOrEqual, p2.Operator);
        Assert.True(p2.Matches(500L * 1024), "500KB <= 500KB");

        Assert.False(SizeFormatter.TryParseSizeFilter("*.mp4", out _), "wildcard should not parse as size filter");
    });
}

static void RegisterFileCategoryClassifierTests()
{
    TestRunner.Test("FileCategoryClassifierTests.Classifications", () =>
    {
        Assert.Equal(FileCategory.Folder, FileCategoryClassifier.Classify("", isDirectory: true));
        Assert.Equal(FileCategory.Video, FileCategoryClassifier.Classify(".MP4"));
        Assert.Equal(FileCategory.Audio, FileCategoryClassifier.Classify(".flac"));
        Assert.Equal(FileCategory.Image, FileCategoryClassifier.Classify(".png"));
        Assert.Equal(FileCategory.Archive, FileCategoryClassifier.Classify(".7z"));
        Assert.Equal(FileCategory.Code, FileCategoryClassifier.Classify(".cs"));
        Assert.Equal(FileCategory.Executable, FileCategoryClassifier.Classify(".dll"));
        Assert.Equal(FileCategory.Document, FileCategoryClassifier.Classify(".pdf"));
        Assert.Equal(FileCategory.DiskImage, FileCategoryClassifier.Classify(".iso"));
        Assert.Equal(FileCategory.SystemAndData, FileCategoryClassifier.Classify(".sqlite"));
        Assert.Equal(FileCategory.Other, FileCategoryClassifier.Classify(".unknownext"));
        Assert.Equal(FileCategory.Other, FileCategoryClassifier.Classify(""));
    });
}

static void RegisterCommandLineAndPathTests()
{
    TestRunner.Test("CommandLineAndPathTests.QuoteAndNormalizeDriveRoot", () =>
    {
        Assert.Equal("\"C:\\\\\"", Win32Native.QuoteWindowsCommandLineArg(@"C:\"));
        Assert.Equal("\"D:\\My Folder\\\\\"", Win32Native.QuoteWindowsCommandLineArg(@"D:\My Folder\"));
        Assert.Equal("\"C:\\Windows\"", Win32Native.QuoteWindowsCommandLineArg(@"C:\Windows"));

        Assert.Equal(@"C:\", NtfsMftScanner.NormalizeRootPath(@"C:\"));
        Assert.Equal(@"C:\", NtfsMftScanner.NormalizeRootPath("C:"));
        Assert.Equal(@"C:\", NtfsMftScanner.NormalizeRootPath("C:\""));
        Assert.Equal(@"D:\Projects", NtfsMftScanner.NormalizeRootPath(@"D:\Projects\"));
    });
}

static void RegisterNtfsMftParserTests()
{
    TestRunner.Test("NtfsMftParserTests.ParseDataRunsMultiExtentAndSparse", () =>
    {
        // Run 1: lenBytes=1, offBytes=2 -> count=16, delta=+0x0100 (256) => LCN 256
        // Run 2: sparse (offBytes=0, lenBytes=1) -> count=4 (skipped)
        // Run 3: lenBytes=1, offBytes=1 -> count=8, delta=-16 (0xF0 signed) => LCN 240
        byte[] runlist =
        [
            0x21, 0x10, 0x00, 0x01,
            0x01, 0x04,
            0x11, 0x08, 0xF0,
            0x00
        ];

        List<MftExtent> extents = NtfsMftParser.ParseDataRuns(runlist);
        Assert.Equal(2, extents.Count, "Sparse run skipped, 2 real extents emitted");
        Assert.Equal(256L, extents[0].StartLcn);
        Assert.Equal(16L, extents[0].ClusterCount);
        Assert.Equal(240L, extents[1].StartLcn);
        Assert.Equal(8L, extents[1].ClusterCount);
    });

    TestRunner.Test("NtfsMftParserTests.UsaFixupWin32NameAndExtensionMerge", () =>
    {
        var entries = new MftEntry[32];

        // Record 0 ($MFT) with non-resident $DATA runlist: 10 clusters at LCN 500
        byte[] rec0 = BuildRecord(isDir: true, parentIdx: 5, names: [("$Mft", 3)], residentDataLen: 0, mftRunlist: [0x21, 0x0A, 0xF4, 0x01, 0x00]);
        List<MftExtent> mftExtents = NtfsMftParser.ExtractMftDataRunsFromRecord0(rec0);
        Assert.Equal(1, mftExtents.Count);
        Assert.Equal(500L, mftExtents[0].StartLcn);
        Assert.Equal(10L, mftExtents[0].ClusterCount);

        // Record 3 ($Volume metafile - must be excluded from user tree!)
        byte[] recVol = BuildRecord(isDir: false, parentIdx: 5, names: [("$Volume", 3)], residentDataLen: 9999);
        NtfsMftParser.ProcessRecord(recVol, 3, entries);

        // Record 5 (Root ".")
        byte[] recRoot = BuildRecord(isDir: true, parentIdx: 5, names: [(".", 3)]);
        NtfsMftParser.ProcessRecord(recRoot, 5, entries);

        // Record 16: Directory "Program Files" with DOS 8.3 ("PROGRA~1") listed BEFORE Win32 name ("Program Files")
        byte[] recProg = BuildRecord(isDir: true, parentIdx: 5, names: [("PROGRA~1", 2), ("Program Files", 1)]);
        NtfsMftParser.ProcessRecord(recProg, 16, entries);

        // Record 17: Subdirectory "Media\Clips"
        byte[] recMedia = BuildRecord(isDir: true, parentIdx: 5, names: [("Media", 1)]);
        byte[] recClips = BuildRecord(isDir: true, parentIdx: 17, names: [("Clips", 1)]);
        NtfsMftParser.ProcessRecord(recMedia, 17, entries);
        NtfsMftParser.ProcessRecord(recClips, 18, entries);

        // Record 19: Compressed non-resident file in Clips (logical 10,000, compressed alloc 4,096)
        byte[] recMovie = BuildRecord(isDir: false, parentIdx: 18, names: [("movie.mp4", 1)], nonResidentLowestVcn: 0, nonResidentDataSize: 10_000, nonResidentAllocSize: 12_288, compressedSize: 4096);
        NtfsMftParser.ProcessRecord(recMovie, 19, entries);

        // Record 20: Extension record for Record 19 with LowestVcn > 0 (must NOT double-count or overwrite size!)
        byte[] recMovieExt = BuildRecord(isDir: false, parentIdx: 18, names: [], baseFileRef: 19, nonResidentLowestVcn: 8, nonResidentDataSize: 10_000, nonResidentAllocSize: 12_288);
        NtfsMftParser.ProcessRecord(recMovieExt, 20, entries);

        // Record 21: Resident small file in Program Files (250 bytes)
        byte[] recSmall = BuildRecord(isDir: false, parentIdx: 16, names: [("config.ini", 1)], residentDataLen: 250);
        NtfsMftParser.ProcessRecord(recSmall, 21, entries);

        // Record 22: Deleted file (Flags = 0) -> must be ignored
        byte[] recDeleted = BuildRecord(isDir: false, parentIdx: 5, names: [("gone.iso", 1)], residentDataLen: 50_000, inUse: false);
        NtfsMftParser.ProcessRecord(recDeleted, 22, entries);

        ScanResult tree = NtfsMftParser.BuildTree(entries, @"D:\", string.Empty, 4096, 1_000_000, 500_000, TimeSpan.FromMilliseconds(15));
        Assert.Equal(10_250L, tree.Root.Size, "Total size excludes $Volume and deleted records, avoids VCN>0 double-count");
        Assert.Equal(2, tree.Root.FileCount, "2 user files");
        Assert.Equal(3, tree.Root.DirCount, "3 subdirectories (Media, Clips, Program Files)");
        Assert.Equal("Media", tree.Root.Children[0].Name, "Sorted descending: Media (10000) first");
        Assert.Equal("Program Files", tree.Root.Children[1].Name, "Win32 name must beat DOS 8.3 PROGRA~1");

        FileSystemNode movieNode = tree.Root.Children[0].Children[0].Children[0];
        Assert.Equal("movie.mp4", movieNode.Name);
        Assert.Equal(4096L, movieNode.AllocatedSize, "CompressedSize used for compressed file allocation");

        // Subdirectory extraction directly from MFT entries
        ScanResult subTree = NtfsMftParser.BuildTree(entries, @"D:\Media\Clips", @"Media\Clips", 4096, 1_000_000, 0, TimeSpan.FromMilliseconds(5));
        Assert.Equal("Clips", subTree.Root.Name);
        Assert.Equal(10_000L, subTree.Root.Size);
        Assert.Equal(1, subTree.Root.FileCount);
    });

    TestRunner.Test("NtfsMftParserTests.CorruptUsaRejected", () =>
    {
        byte[] rec = BuildRecord(isDir: false, parentIdx: 5, names: [("ok.txt", 1)], residentDataLen: 100);
        // Corrupt the sector-end USN stamp on sector 2 (offset 1022)
        rec[1022] ^= 0xFF;

        var entries = new MftEntry[16];
        bool ok = NtfsMftParser.ProcessRecord(rec, 10, entries);
        Assert.False(ok, "Corrupt USA fixup must be rejected");
        Assert.False(entries[10].IsInUse, "Rejected record must not be marked InUse");
    });
}

static void RegisterSquarifiedTreemapLayoutTests()
{
    TestRunner.Test("SquarifiedTreemapLayoutTests.BoundsNestedAndFreeSpace", () =>
    {
        var root = new FileSystemNode("Root", isDirectory: true, null, DateTime.UtcNow, size: 1000);
        var dirA = new FileSystemNode("DirA", isDirectory: true, root, DateTime.UtcNow, size: 600);
        var fileA1 = new FileSystemNode("a1.mp4", isDirectory: false, dirA, DateTime.UtcNow, size: 400);
        var fileA2 = new FileSystemNode("a2.txt", isDirectory: false, dirA, DateTime.UtcNow, size: 200);
        var fileZero = new FileSystemNode("empty.txt", isDirectory: false, dirA, DateTime.UtcNow, size: 0);
        dirA.SetChildren([fileA1, fileA2, fileZero]);

        var fileB = new FileSystemNode("b.iso", isDirectory: false, root, DateTime.UtcNow, size: 400);
        root.SetChildren([dirA, fileB]);
        root.RecomputeCountsRecursive();

        var rects = SquarifiedTreemapLayout.ComputeLayout(root, 1000, 600, maxDepth: 3, freeSpaceBytes: 250);
        Assert.True(rects.Count >= 4, "Should emit parent container, nested children, sibling file, and free space");

        bool hasFree = false;
        bool hasExpandedDirA = false;
        bool hasNestedChildA1 = false;

        foreach (var r in rects)
        {
            Assert.True(double.IsFinite(r.X) && double.IsFinite(r.Y) && double.IsFinite(r.Width) && double.IsFinite(r.Height), "Coordinates finite");
            Assert.True(r.X >= -0.01 && r.Y >= -0.01 && r.X + r.Width <= 1000.01 && r.Y + r.Height <= 600.01, $"Rect {r.Label} within root bounds");
            Assert.True(r.Width > 0 && r.Height > 0, $"Rect {r.Label} positive dimensions");
            Assert.False(r.Label == "empty.txt", "Zero-byte files should not get rects");

            if (r.IsFreeSpace) hasFree = true;
            if (ReferenceEquals(r.Node, dirA)) hasExpandedDirA = r.IsExpandedContainer;
            if (ReferenceEquals(r.Node, fileA1)) hasNestedChildA1 = true;
        }

        Assert.True(hasFree, "Free Space rect should be present");
        Assert.True(hasExpandedDirA, "DirA should be rendered as expanded SpaceSniffer container");
        Assert.True(hasNestedChildA1, "Nested child a1.mp4 should be laid out inside DirA");
    });

    TestRunner.Test("SquarifiedTreemapLayoutTests.PacksManySmallItemsIntoFixedSizeOthersBlock", () =>
    {
        var root = new FileSystemNode("WinSxS", isDirectory: true, null, DateTime.UtcNow);
        var children = new List<FileSystemNode>(5020);

        // 20 large folders (50MB..100MB) totaling ~1.47GB
        for (int i = 0; i < 20; i++)
        {
            long folderSize = (50L + i * 2) * 1024 * 1024;
            var dir = new FileSystemNode($"amd64_pkg_{i}", isDirectory: true, root, DateTime.UtcNow);
            var payload = new FileSystemNode("payload.dll", isDirectory: false, dir, DateTime.UtcNow, size: folderSize);
            dir.SetChildren([payload]);
            children.Add(dir);
        }

        // 5,000 tiny folders (1MB each = 5GB total, >75% of total bytes!)
        const long tinySize = 1024L * 1024;
        for (int i = 0; i < 5000; i++)
        {
            var dir = new FileSystemNode($"tiny_pkg_{i}", isDirectory: true, root, DateTime.UtcNow);
            var payload = new FileSystemNode("tiny.manifest", isDirectory: false, dir, DateTime.UtcNow, size: tinySize);
            dir.SetChildren([payload]);
            children.Add(dir);
        }

        root.SetChildren(children.ToArray());
        root.RecomputeCountsRecursive();
        root.SortChildrenDescendingRecursive();

        var packedRects = SquarifiedTreemapLayout.ComputeLayout(root, 1200, 700, maxDepth: 2, packSmallItems: true);
        Assert.True(packedRects.Count <= 60, $"Expected compact packed layout (<= 60 rects), got {packedRects.Count}");

        var topOthers = packedRects.Where(r => r.Depth == 0 && r.IsOthersGroup).ToList();
        Assert.Equal(1, topOthers.Count, "Exactly 1 top-level Others block expected");

        var others = topOthers[0];
        double totalArea = 1200.0 * 700.0;
        double othersAreaRatio = (others.Width * others.Height) / totalArea;
        Assert.True(othersAreaRatio <= 0.16 && othersAreaRatio >= 0.04, $"Others visual area ratio should be capped near 12%, got {othersAreaRatio:P1}");
        Assert.Equal(5000, others.GroupedItemCount, "All 5000 tiny folders packed into Others");
        Assert.Equal(5000L * tinySize, others.GroupedTotalBytes, "GroupedTotalBytes matches real bytes of packed items");
        Assert.True(ReferenceEquals(others.ParentDirectory, root), "ParentDirectory references root");
        Assert.True(others.GroupedNodes is not null && others.GroupedNodes.Count == 5000, "GroupedNodes contains all 5000 packed items");
        Assert.True(others.GroupedNodes!.All(n => n.Name.StartsWith("tiny_pkg_", StringComparison.Ordinal)), "GroupedNodes contains only packed small items");

        foreach (var r in packedRects)
        {
            Assert.True(r.X >= -0.01 && r.Y >= -0.01 && r.X + r.Width <= 1200.01 && r.Y + r.Height <= 700.01, $"Rect {r.Label} within bounds");
        }

        // With packing disabled, no Others rect is emitted
        var unpackedRects = SquarifiedTreemapLayout.ComputeLayout(root, 1200, 700, maxDepth: 2, packSmallItems: false);
        Assert.False(unpackedRects.Any(r => r.IsOthersGroup), "No Others block when packSmallItems is false");
    });
}

static void RegisterSnapshotSerializerTests()
{
    TestRunner.TestAsync("SnapshotSerializerTests.RoundTripAndCsvAndInvalidMagic", async () =>
    {
        string temp = CreateTempDir();
        try
        {
            var root = new FileSystemNode("DemoRoot", true, null, DateTime.UtcNow);
            var sub = new FileSystemNode("Sub", true, root, DateTime.UtcNow);
            var f1 = new FileSystemNode("video.mp4", false, sub, DateTime.UtcNow, size: 4096, allocatedSize: 4096);
            var f2 = new FileSystemNode("a,b\"c.txt", false, root, DateTime.UtcNow, size: 1024, allocatedSize: 4096);
            sub.SetChildren([f1]);
            root.SetChildren([sub, f2]);
            root.RecomputeCountsRecursive();
            root.SortChildrenDescendingRecursive();

            var original = new ScanResult(root, @"D:\DemoRoot", DateTime.UtcNow, TimeSpan.FromSeconds(1.2), 1, 100_000, 50_000, 4096);
            string snapFile = Path.Combine(temp, "test.sdasnap");
            await SnapshotSerializer.SaveAsync(original, snapFile);

            ScanResult loaded = await SnapshotSerializer.LoadAsync(snapFile);
            Assert.True(loaded.IsSnapshot, "Loaded result marked as snapshot");
            Assert.Equal(original.RootPath, loaded.RootPath);
            Assert.Equal(original.Root.Size, loaded.Root.Size);
            Assert.Equal(original.Root.FileCount, loaded.Root.FileCount);
            Assert.Equal(original.Root.DirCount, loaded.Root.DirCount);
            Assert.Equal(original.AccessDeniedCount, loaded.AccessDeniedCount);
            Assert.Equal("Sub", loaded.Root.Children[0].Name);
            Assert.Equal("video.mp4", loaded.Root.Children[0].Children[0].Name);
            Assert.True(ReferenceEquals(loaded.Root.Children[0].Parent, loaded.Root), "Parent references reconstructed");

            string badFile = Path.Combine(temp, "bad.sdasnap");
            using (var fs = File.Create(badFile))
            using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionLevel.Fastest))
            {
                gz.Write("NOPE"u8);
            }
            await Assert.ThrowsAsync<InvalidDataException>(() => SnapshotSerializer.LoadAsync(badFile));

            string csvFile = Path.Combine(temp, "export.csv");
            await SnapshotSerializer.ExportCsvAsync(root, csvFile, recursiveFilesOnly: true);
            string csvText = await File.ReadAllTextAsync(csvFile);
            Assert.True(csvText.Contains("\"a,b\"\"c.txt\"", StringComparison.Ordinal), "CSV properly quotes commas and escapes double quotes");
        }
        finally
        {
            SafeDeleteDir(temp);
        }
    });
}

static void RegisterSnapshotDifferTests()
{
    TestRunner.Test("SnapshotDifferTests.AddedRemovedGrewShrank", () =>
    {
        var baseRoot = new FileSystemNode("Root", true, null, DateTime.UtcNow);
        var baseSub = new FileSystemNode("Logs", true, baseRoot, DateTime.UtcNow);
        var grewBase = new FileSystemNode("app.log", false, baseSub, DateTime.UtcNow, size: 1000);
        var shrankBase = new FileSystemNode("cache.dat", false, baseRoot, DateTime.UtcNow, size: 5000);
        var removedBase = new FileSystemNode("old.zip", false, baseRoot, DateTime.UtcNow, size: 3000);
        baseSub.SetChildren([grewBase]);
        baseRoot.SetChildren([baseSub, shrankBase, removedBase]);
        baseRoot.RecomputeCountsRecursive();

        var targetRoot = new FileSystemNode("Root", true, null, DateTime.UtcNow);
        var targetSub = new FileSystemNode("logs", true, targetRoot, DateTime.UtcNow);
        var grewTarget = new FileSystemNode("APP.LOG", false, targetSub, DateTime.UtcNow, size: 3500);
        var shrankTarget = new FileSystemNode("cache.dat", false, targetRoot, DateTime.UtcNow, size: 2000);
        var addedTarget = new FileSystemNode("new.iso", false, targetRoot, DateTime.UtcNow, size: 4000);
        targetSub.SetChildren([grewTarget]);
        targetRoot.SetChildren([targetSub, shrankTarget, addedTarget]);
        targetRoot.RecomputeCountsRecursive();

        var snapA = new ScanResult(baseRoot, @"D:\Root", DateTime.UtcNow.AddDays(-1), TimeSpan.Zero, 0, 0, 0, 4096, true, "A.sdasnap");
        var snapB = new ScanResult(targetRoot, @"D:\Root", DateTime.UtcNow, TimeSpan.Zero, 0, 0, 0, 4096, true, "B.sdasnap");

        SnapshotDiffResult diff = SnapshotDiffer.Compare(snapA, snapB);
        Assert.Equal(9000L, diff.BaselineTotalBytes);
        Assert.Equal(9500L, diff.TargetTotalBytes);
        Assert.Equal(500L, diff.NetDeltaBytes);
        Assert.Equal(4000L, diff.TotalAddedBytes);
        Assert.Equal(3000L, diff.TotalRemovedBytes);
        Assert.Equal(2500L, diff.TotalGrewBytes);
        Assert.Equal(3000L, diff.TotalShrankBytes);

        Assert.True(diff.Items.Any(i => i.Kind == DiffKind.Added && i.Name == "new.iso"), "Added detected");
        Assert.True(diff.Items.Any(i => i.Kind == DiffKind.Removed && i.Name == "old.zip"), "Removed detected");
        Assert.True(diff.Items.Any(i => i.Kind == DiffKind.Grew && i.Name == "APP.LOG"), "Grew detected");
        Assert.True(diff.Items.Any(i => i.Kind == DiffKind.Shrank && i.Name == "cache.dat"), "Shrank detected");
    });
}

static void RegisterNodeQueryServiceTests()
{
    TestRunner.Test("NodeQueryServiceTests.TopFilesExtensionsFilterAndRemoval", () =>
    {
        var root = new FileSystemNode("Root", true, null, DateTime.UtcNow);
        var sub = new FileSystemNode("Media", true, root, DateTime.UtcNow);
        var v1 = new FileSystemNode("movie.mp4", false, sub, DateTime.UtcNow, size: 5000, allocatedSize: 8192);
        var v2 = new FileSystemNode("clip.mp4", false, sub, DateTime.UtcNow, size: 2000, allocatedSize: 4096);
        var doc = new FileSystemNode("notes.txt", false, root, DateTime.UtcNow, size: 500, allocatedSize: 4096);
        sub.SetChildren([v1, v2]);
        root.SetChildren([sub, doc]);
        root.RecomputeCountsRecursive();

        var top = NodeQueryService.GetTopLargestFiles(root, 2);
        Assert.Equal(2, top.Count);
        Assert.Equal("movie.mp4", top[0].Name);
        Assert.Equal("clip.mp4", top[1].Name);

        var topFiltered = NodeQueryService.GetTopLargestFiles(root, 10, "*.txt");
        Assert.Equal(1, topFiltered.Count);
        Assert.Equal("notes.txt", topFiltered[0].Name);

        var stats = NodeQueryService.GetFileTypeStats(root);
        Assert.Equal(".mp4", stats.ExtensionStats[0].Extension);
        Assert.Equal(7000L, stats.ExtensionStats[0].TotalSize);
        Assert.Equal(2, stats.ExtensionStats[0].FileCount);

        bool removed = NodeQueryService.RemoveNodeAndUpdateAncestors(v2);
        Assert.True(removed, "Node removal returns true");
        Assert.Equal(5500L, root.Size, "Root size decremented after node removal");
        Assert.Equal(2, root.FileCount, "Root file count decremented");
        Assert.Equal(5000L, sub.Size, "Parent dir size decremented");
    });
}

static byte[] BuildRecord(
    bool isDir,
    uint parentIdx,
    (string Name, byte Namespace)[] names,
    int residentDataLen = 0,
    long nonResidentLowestVcn = -1,
    long nonResidentDataSize = 0,
    long nonResidentAllocSize = 0,
    long compressedSize = -1,
    ulong baseFileRef = 0,
    bool inUse = true,
    byte[]? mftRunlist = null)
{
    byte[] rec = new byte[1024];
    Encoding.ASCII.GetBytes("FILE").CopyTo(rec, 0);
    const ushort usaOffset = 48;
    const ushort usaCount = 3;
    const ushort firstAttrOffset = 56;
    const ushort usn = 0x5678;

    BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(4), usaOffset);
    BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(6), usaCount);
    BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(20), firstAttrOffset);
    ushort flags = (ushort)((inUse ? 0x0001 : 0x0000) | (isDir ? 0x0002 : 0x0000));
    BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(22), flags);
    BinaryPrimitives.WriteUInt64LittleEndian(rec.AsSpan(32), baseFileRef);
    BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(usaOffset), usn);

    int pos = firstAttrOffset;

    foreach (var (name, ns) in names)
    {
        byte[] nameBytes = Encoding.Unicode.GetBytes(name);
        uint fnValLen = (uint)(66 + nameBytes.Length);
        uint fnAttrLen = ((24 + fnValLen) + 7) & ~7u;
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos), 0x30);
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos + 4), fnAttrLen);
        rec[pos + 8] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos + 16), fnValLen);
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(pos + 20), 24);
        BinaryPrimitives.WriteUInt64LittleEndian(rec.AsSpan(pos + 24), parentIdx);
        rec[pos + 24 + 64] = (byte)name.Length;
        rec[pos + 24 + 65] = ns;
        nameBytes.CopyTo(rec, pos + 24 + 66);
        pos += (int)fnAttrLen;
    }

    if (mftRunlist is not null)
    {
        uint attrLen = (uint)(((64 + mftRunlist.Length) + 7) & ~7);
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos), 0x80);
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos + 4), attrLen);
        rec[pos + 8] = 1; // non-resident
        BinaryPrimitives.WriteInt64LittleEndian(rec.AsSpan(pos + 16), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(pos + 32), 64);
        mftRunlist.CopyTo(rec, pos + 64);
        pos += (int)attrLen;
    }
    else if (residentDataLen > 0)
    {
        uint attrLen = 24;
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos), 0x80);
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos + 4), attrLen);
        rec[pos + 8] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos + 16), (uint)residentDataLen);
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(pos + 20), 24);
        pos += (int)attrLen;
    }
    else if (nonResidentLowestVcn >= 0)
    {
        bool isCompressed = compressedSize >= 0;
        ushort runsOffset = isCompressed ? (ushort)72 : (ushort)64;
        uint attrLen = runsOffset;
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos), 0x80);
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos + 4), attrLen);
        rec[pos + 8] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(pos + 12), isCompressed ? (ushort)0x0001 : (ushort)0);
        BinaryPrimitives.WriteInt64LittleEndian(rec.AsSpan(pos + 16), nonResidentLowestVcn);
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(pos + 32), runsOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(pos + 34), isCompressed ? (ushort)4 : (ushort)0);
        BinaryPrimitives.WriteInt64LittleEndian(rec.AsSpan(pos + 40), nonResidentAllocSize);
        BinaryPrimitives.WriteInt64LittleEndian(rec.AsSpan(pos + 48), nonResidentDataSize);
        if (isCompressed)
        {
            BinaryPrimitives.WriteInt64LittleEndian(rec.AsSpan(pos + 64), compressedSize);
        }
        pos += (int)attrLen;
    }

    BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos), 0xFFFFFFFF);

    for (int s = 1; s <= 2; s++)
    {
        int sectorEnd = s * 512 - 2;
        rec[usaOffset + s * 2] = rec[sectorEnd];
        rec[usaOffset + s * 2 + 1] = rec[sectorEnd + 1];
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(sectorEnd), usn);
    }

    return rec;
}

static string CreateTempDir()
{
    string path = Path.Combine(Path.GetTempPath(), $"sda_test_{Guid.NewGuid():N}");
    Directory.CreateDirectory(path);
    return path;
}

static void SafeDeleteDir(string path)
{
    try
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
    catch
    {
        // Ignore cleanup locks
    }
}
