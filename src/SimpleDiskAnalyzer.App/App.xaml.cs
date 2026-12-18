using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SimpleDiskAnalyzer.App.Controls;
using SimpleDiskAnalyzer.App.Themes;
using SimpleDiskAnalyzer.App.ViewModels;
using SimpleDiskAnalyzer.Core.Layout;
using SimpleDiskAnalyzer.Core.Models;
using SimpleDiskAnalyzer.Core.Scanning;
using SimpleDiskAnalyzer.Core.Snapshots;

namespace SimpleDiskAnalyzer.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ThemeManager.ApplyTheme(isDarkMode: false, AccentSeed.Violet);

        if (e.Args.Contains("--smoke-test", StringComparer.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int code = await RunSmokeTestAsync();
            Shutdown(code);
            return;
        }

        var vm = new MainViewModel();
        var window = new MainWindow(vm);
        MainWindow = window;
        window.Show();

        for (int i = 0; i < e.Args.Length - 1; i++)
        {
            if (string.Equals(e.Args[i], "--scan", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(e.Args[i + 1]))
            {
                await vm.StartScanAsync(e.Args[i + 1]);
                break;
            }
            if (string.Equals(e.Args[i], "--diff-current", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(e.Args[i + 1]))
            {
                await vm.LoadBaselineAndCompareWithCurrentAsync(e.Args[i + 1]);
                break;
            }
        }
    }

    private static async Task<int> RunSmokeTestAsync()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sda_smoke_{Guid.NewGuid():N}");
        string snapPath = Path.Combine(tempRoot, "smoke.sdasnap");
        try
        {
            Directory.CreateDirectory(tempRoot);

            // 1. Test Light + Dark + Accent M3 theme switching
            ThemeManager.ApplyTheme(isDarkMode: false, AccentSeed.Ocean);
            ThemeManager.ApplyTheme(isDarkMode: true, AccentSeed.Teal);
            var surfaceBrush = (SolidColorBrush)Current.Resources["M3Surface"];
            var primaryBrush = (SolidColorBrush)Current.Resources["M3Primary"];
            if (surfaceBrush.Color != Color.FromRgb(0x14, 0x12, 0x18) ||
                primaryBrush.Color != Color.FromRgb(0x82, 0xD5, 0xC8))
            {
                Console.Error.WriteLine($"SMOKE_TEST_FAIL: Dark+Teal theme colors not applied (M3Surface={surfaceBrush.Color}, M3Primary={primaryBrush.Color})");
                return 1;
            }
            ThemeManager.ApplyTheme(isDarkMode: false, AccentSeed.Violet);

            // 2. Instantiate MainViewModel & MainWindow
            var vm = new MainViewModel();
            var window = new MainWindow(vm);

            // 3. Build & parse synthetic NTFS MFT image
            var entries = new MftEntry[32];
            byte[] recRoot = BuildSyntheticMftRecord(isDir: true, parentIdx: 5, name: ".", ns: 3, residentDataLen: 0, nonResidentSize: 0);
            byte[] recMedia = BuildSyntheticMftRecord(isDir: true, parentIdx: 5, name: "Media", ns: 1, residentDataLen: 0, nonResidentSize: 0);
            byte[] recCode = BuildSyntheticMftRecord(isDir: true, parentIdx: 5, name: "Code", ns: 1, residentDataLen: 0, nonResidentSize: 0);
            byte[] recClip = BuildSyntheticMftRecord(isDir: false, parentIdx: 16, name: "clip.mp4", ns: 1, residentDataLen: 0, nonResidentSize: 741_000);
            byte[] recMain = BuildSyntheticMftRecord(isDir: false, parentIdx: 17, name: "main.cs", ns: 1, residentDataLen: 0, nonResidentSize: 204_000);
            byte[] recNote = BuildSyntheticMftRecord(isDir: false, parentIdx: 5, name: "readme.txt", ns: 1, residentDataLen: 55_000, nonResidentSize: 0);

            NtfsMftParser.ProcessRecord(recRoot, 5, entries);
            NtfsMftParser.ProcessRecord(recMedia, 16, entries);
            NtfsMftParser.ProcessRecord(recCode, 17, entries);
            NtfsMftParser.ProcessRecord(recClip, 18, entries);
            NtfsMftParser.ProcessRecord(recMain, 19, entries);
            NtfsMftParser.ProcessRecord(recNote, 20, entries);

            ScanResult scan1 = NtfsMftParser.BuildTree(entries, @"D:\", string.Empty, 4096, 10_000_000, 5_000_000, TimeSpan.FromMilliseconds(42));
            vm.ApplyLoadedScan(scan1);
            vm.ActiveSection = AppSection.Analyzer;

            // Verify File Types percentages are properly formatted (never 741% / 101% / 01%)
            if (vm.CategorySummaries.Count == 0)
            {
                Console.Error.WriteLine("SMOKE_TEST_FAIL: CategorySummaries empty");
                return 1;
            }

            foreach (var cat in vm.CategorySummaries)
            {
                if (!cat.PercentFormatted.Contains('.') || cat.PercentFormatted.Length > 6)
                {
                    Console.Error.WriteLine($"SMOKE_TEST_FAIL: malformed category percentage '{cat.PercentFormatted}' for {cat.Name}");
                    return 1;
                }
            }

            // 4. Render SpaceSniffer treemap in both tonal & category modes
            SpaceSnifferTreemapControl treemap = window.TreemapControl;
            treemap.RootNode = scan1.Root;
            treemap.MaxDepth = 3;
            treemap.ColorMode = TreemapColorMode.SpaceSnifferTonal;
            BitmapSource bmp1 = treemap.RenderToBitmap(900, 560);
            if (bmp1.PixelWidth != 900 || bmp1.PixelHeight != 560)
            {
                Console.Error.WriteLine("SMOKE_TEST_FAIL: invalid treemap bitmap size");
                return 1;
            }

            treemap.ColorMode = TreemapColorMode.FileCategory;
            treemap.IsDarkTheme = true;
            BitmapSource bmp2 = treemap.RenderToBitmap(900, 560);
            if (bmp2.PixelWidth != 900)
            {
                Console.Error.WriteLine("SMOKE_TEST_FAIL: category bitmap render failed");
                return 1;
            }

            // 5. Inspect Others Only vs Show All Files separation
            var manyEntries = new MftEntry[90];
            NtfsMftParser.ProcessRecord(BuildSyntheticMftRecord(isDir: true, parentIdx: 5, name: ".", ns: 3, residentDataLen: 0, nonResidentSize: 0), 5, manyEntries);
            for (int i = 0; i < 60; i++)
            {
                long sz = i < 5 ? 500_000 : 1_000;
                NtfsMftParser.ProcessRecord(BuildSyntheticMftRecord(isDir: false, parentIdx: 5, name: $"item_{i}.bin", ns: 1, residentDataLen: 0, nonResidentSize: sz), (uint)(16 + i), manyEntries);
            }
            ScanResult manyScan = NtfsMftParser.BuildTree(manyEntries, @"D:\", string.Empty, 4096, 10_000_000, 0, TimeSpan.FromMilliseconds(10));
            vm.ApplyLoadedScan(manyScan);
            var manyRects = SquarifiedTreemapLayout.ComputeLayout(manyScan.Root, 900, 560, maxDepth: 2, packSmallItems: true);
            TreemapRect? othersRect = manyRects.FirstOrDefault(r => r.Depth == 0 && r.IsOthersGroup);
            if (othersRect is null)
            {
                Console.Error.WriteLine("SMOKE_TEST_FAIL: expected Others rect in 60-item layout");
                return 1;
            }
            vm.InspectOthersGroup(othersRect);
            if (!vm.IsShowingOthersOnly || vm.AnalyzerRows.Count != othersRect.GroupedItemCount)
            {
                Console.Error.WriteLine($"SMOKE_TEST_FAIL: InspectOthersGroup expected {othersRect.GroupedItemCount} rows, got {vm.AnalyzerRows.Count}");
                return 1;
            }
            vm.ShowAllDirectoryItems();
            if (vm.IsShowingOthersOnly || vm.AnalyzerRows.Count != manyScan.Root.Children.Count)
            {
                Console.Error.WriteLine($"SMOKE_TEST_FAIL: ShowAllDirectoryItems expected {manyScan.Root.Children.Count} rows, got {vm.AnalyzerRows.Count}");
                return 1;
            }

            // 6. Snapshot save/load + diff + Use Current live-scan cache behavior
            await SnapshotSerializer.SaveAsync(scan1, snapPath);
            ScanResult loadedSnap = await SnapshotSerializer.LoadAsync(snapPath);

            byte[] recExtra = BuildSyntheticMftRecord(isDir: false, parentIdx: 16, name: "extra.mkv", ns: 1, residentDataLen: 0, nonResidentSize: 409_600);
            NtfsMftParser.ProcessRecord(recExtra, 21, entries);
            ScanResult scan2 = NtfsMftParser.BuildTree(entries, @"D:\", string.Empty, 4096, 10_000_000, 4_590_400, TimeSpan.FromMilliseconds(45));

            var diffVm = new MainViewModel();
            // Scenario A: Loaded snapshot must NOT be cached as a live scan
            diffVm.ApplyLoadedScan(loadedSnap);
            if (diffVm.HasCachedLiveScanFor(loadedSnap.RootPath))
            {
                Console.Error.WriteLine("SMOKE_TEST_FAIL: loaded snapshot was erroneously cached as a live scan");
                return 1;
            }

            // Scenario B: Completed live scan in Analyzer is cached and reused by Use Current
            diffVm.ApplyLoadedScan(scan2);
            if (!diffVm.HasCachedLiveScanFor(scan2.RootPath))
            {
                Console.Error.WriteLine("SMOKE_TEST_FAIL: live scan was not cached");
                return 1;
            }

            await diffVm.LoadBaselineAndCompareWithCurrentAsync(snapPath);
            if (!diffVm.HasDiffResult ||
                diffVm.FilteredDiffItems.Count == 0 ||
                !diffVm.TargetSnapshotLabel.StartsWith("Live:", StringComparison.Ordinal) ||
                diffVm.IsDiffListEmpty)
            {
                Console.Error.WriteLine($"SMOKE_TEST_FAIL: UseCurrent diff check failed (HasDiff={diffVm.HasDiffResult}, Items={diffVm.FilteredDiffItems.Count}, Label={diffVm.TargetSnapshotLabel})");
                return 1;
            }

            window.Close();
            Console.WriteLine("SMOKE_TEST_OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SMOKE_TEST_FAIL: {ex}");
            return 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
            catch
            {
                // Best-effort temp cleanup
            }
        }
    }

    private static byte[] BuildSyntheticMftRecord(
        bool isDir,
        uint parentIdx,
        string name,
        byte ns,
        int residentDataLen,
        long nonResidentSize)
    {
        byte[] rec = new byte[1024];
        Encoding.ASCII.GetBytes("FILE").CopyTo(rec, 0);
        const ushort usaOffset = 48;
        const ushort usaCount = 3; // USN + 2 sectors (512 * 2 = 1024)
        const ushort firstAttrOffset = 56;

        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(4), usaOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(6), usaCount);
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(20), firstAttrOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(22), (ushort)(isDir ? 0x0003 : 0x0001));

        // Write USN at usaOffset and sector ends before fixup
        const ushort usn = 0x1234;
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(usaOffset), usn);

        int pos = firstAttrOffset;

        // $FILE_NAME (0x30)
        byte[] nameBytes = Encoding.Unicode.GetBytes(name);
        uint fnValLen = (uint)(66 + nameBytes.Length);
        uint fnAttrLen = ((24 + fnValLen) + 7) & ~7u;
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos), 0x30);
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos + 4), fnAttrLen);
        rec[pos + 8] = 0; // resident
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos + 16), fnValLen);
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(pos + 20), 24);
        BinaryPrimitives.WriteUInt64LittleEndian(rec.AsSpan(pos + 24), parentIdx);
        rec[pos + 24 + 64] = (byte)name.Length;
        rec[pos + 24 + 65] = ns;
        nameBytes.CopyTo(rec, pos + 24 + 66);
        pos += (int)fnAttrLen;

        if (!isDir && residentDataLen > 0)
        {
            uint dataAttrLen = 24;
            BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos), 0x80);
            BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos + 4), dataAttrLen);
            rec[pos + 8] = 0; // resident
            BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos + 16), (uint)residentDataLen);
            BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(pos + 20), 24);
            pos += (int)dataAttrLen;
        }
        else if (!isDir && nonResidentSize > 0)
        {
            uint dataAttrLen = 64;
            BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos), 0x80);
            BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos + 4), dataAttrLen);
            rec[pos + 8] = 1; // non-resident
            BinaryPrimitives.WriteInt64LittleEndian(rec.AsSpan(pos + 16), 0); // lowestVcn
            BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(pos + 32), 64); // runs offset
            long alloc = ((nonResidentSize + 4095) / 4096) * 4096;
            BinaryPrimitives.WriteInt64LittleEndian(rec.AsSpan(pos + 40), alloc);
            BinaryPrimitives.WriteInt64LittleEndian(rec.AsSpan(pos + 48), nonResidentSize);
            pos += (int)dataAttrLen;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(pos), 0xFFFFFFFF);

        // Save original sector-end bytes into USA slots and stamp USN
        for (int s = 1; s <= 2; s++)
        {
            int sectorEnd = s * 512 - 2;
            rec[usaOffset + s * 2] = rec[sectorEnd];
            rec[usaOffset + s * 2 + 1] = rec[sectorEnd + 1];
            BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(sectorEnd), usn);
        }

        return rec;
    }
}
