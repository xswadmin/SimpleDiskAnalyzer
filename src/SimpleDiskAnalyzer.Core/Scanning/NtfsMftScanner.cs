using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.Core.Scanning;

public sealed record ScanProgress(
    string Phase,
    long RecordsScanned,
    long TotalRecords,
    long FilesScanned,
    long TotalBytes,
    double ProgressPercent,
    TimeSpan Elapsed,
    bool IsCompleted);

public sealed class NtfsMftScanner
{
    private const int ErrorAccessDenied = 5;

    public async Task<ScanResult> ScanAsync(
        string rootPath,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            throw new ArgumentException("Root path cannot be empty.", nameof(rootPath));
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Direct NTFS MFT indexing is supported on Windows only.");
        }

        string normalizedRoot = NormalizeRootPath(rootPath);
        string volumeRoot = Path.GetPathRoot(normalizedRoot)
            ?? throw new ArgumentException($"Could not determine volume root for '{normalizedRoot}'.", nameof(rootPath));

        string driveLetterRoot = volumeRoot.TrimEnd('\\');
        string relativeSubPath = normalizedRoot.Length > volumeRoot.Length
            ? normalizedRoot[volumeRoot.Length..].Trim(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : string.Empty;

        var driveInfo = new DriveInfo(volumeRoot);
        if (!driveInfo.IsReady)
        {
            throw new IOException($"Volume {volumeRoot} is not ready.");
        }

        if (!string.Equals(driveInfo.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"Volume {volumeRoot} is formatted as {driveInfo.DriveFormat}. Direct MFT indexing requires an NTFS volume.");
        }

        long driveTotal = driveInfo.TotalSize;
        long driveFree = string.IsNullOrEmpty(relativeSubPath) ? driveInfo.TotalFreeSpace : 0;

        return await Task.Run(() => ScanVolumeMft(
            normalizedRoot,
            driveLetterRoot,
            relativeSubPath,
            driveTotal,
            driveFree,
            progress,
            ct), ct).ConfigureAwait(false);
    }

    private static ScanResult ScanVolumeMft(
        string normalizedRoot,
        string driveLetterRoot,
        string relativeSubPath,
        long driveTotal,
        long driveFree,
        IProgress<ScanProgress>? progress,
        CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        string devicePath = $@"\\.\{driveLetterRoot}";

        using SafeFileHandle handle = Win32Native.OpenVolumeReadHandle(devicePath, out int openErr);
        if (handle.IsInvalid)
        {
            if (openErr == ErrorAccessDenied)
            {
                throw new UnauthorizedAccessException("Administrator privileges are required to read the NTFS Master File Table (MFT).");
            }
            throw new IOException($"Unable to open volume '{devicePath}' for MFT reading (Win32 error {openErr}).");
        }

        if (!Win32Native.TryGetNtfsVolumeData(handle, out NtfsVolumeDataBuffer volData, out int ioctlErr))
        {
            throw new IOException($"FSCTL_GET_NTFS_VOLUME_DATA failed for '{devicePath}' (Win32 error {ioctlErr}).");
        }

        int sectorSize = volData.BytesPerSector > 0 ? (int)volData.BytesPerSector : 512;
        long clusterSize = volData.BytesPerCluster > 0 ? volData.BytesPerCluster : 4096;
        int recordSize = volData.BytesPerFileRecordSegment > 0 ? (int)volData.BytesPerFileRecordSegment : 1024;
        long mftValidBytes = volData.MftValidDataLength;

        if (mftValidBytes <= 0)
        {
            throw new InvalidDataException("NTFS MFT valid data length is zero.");
        }

        int totalRecords = (int)Math.Min(int.MaxValue - 1, mftValidBytes / recordSize);
        if (totalRecords <= NtfsMftParser.MftRootIndex)
        {
            throw new InvalidDataException($"Unexpectedly small MFT record count: {totalRecords}.");
        }

        progress?.Report(new ScanProgress("Reading $MFT header...", 0, totalRecords, 0, 0, 2.0, stopwatch.Elapsed, false));

        // Read Record 0 (sector/cluster-aligned)
        int record0ReadBytes = Math.Max(sectorSize, ((recordSize + sectorSize - 1) / sectorSize) * sectorSize);
        byte[] record0SectorBuf = new byte[record0ReadBytes];
        long record0Offset = volData.MftStartLcn * clusterSize;
        int read0 = Win32Native.ReadVolumeAtOffset(handle, record0Offset, record0SectorBuf, record0ReadBytes);
        if (read0 < recordSize)
        {
            throw new IOException("Failed to read NTFS MFT Record 0.");
        }

        byte[] record0 = new byte[recordSize];
        Buffer.BlockCopy(record0SectorBuf, 0, record0, 0, recordSize);

        // Extract MFT data runs (supports fragmented MFT & $ATTRIBUTE_LIST extension records)
        List<MftExtent> extents = NtfsMftParser.ExtractMftDataRunsFromRecord0(
            record0,
            extIdx => ReadSingleRecordByVcn(handle, record0, extIdx, recordSize, clusterSize, sectorSize));

        if (extents.Count == 0)
        {
            // Fallback single extent from FSCTL data
            long totalClusters = (mftValidBytes + clusterSize - 1) / clusterSize;
            extents = [new MftExtent(volData.MftStartLcn, totalClusters)];
        }

        var entries = new MftEntry[totalRecords];
        const int targetChunkBytes = 4 * 1024 * 1024;
        int chunkCapacity = Math.Max((int)clusterSize, (targetChunkBytes / (int)clusterSize) * (int)clusterSize);
        chunkCapacity = (chunkCapacity / recordSize) * recordSize;
        if (chunkCapacity < clusterSize)
        {
            chunkCapacity = (int)clusterSize;
        }
        byte[] buffer = new byte[chunkCapacity];

        long bytesProcessed = 0;
        uint recordIndex = 0;
        long filesSeen = 0;
        long bytesSeen = 0;
        long lastReportMs = 0;

        foreach (MftExtent extent in extents)
        {
            if (bytesProcessed >= mftValidBytes || recordIndex >= (uint)totalRecords)
            {
                break;
            }

            long extentOffset = extent.StartLcn * clusterSize;
            long extentBytes = extent.ClusterCount * clusterSize;
            long remainingInExtent = Math.Min(extentBytes, mftValidBytes - bytesProcessed);
            long posInExtent = 0;

            while (posInExtent < remainingInExtent && recordIndex < (uint)totalRecords)
            {
                ct.ThrowIfCancellationRequested();

                long toReadLong = Math.Min(buffer.Length, remainingInExtent - posInExtent);
                // Align read size up to sectorSize if needed, then only parse complete records
                int toReadAligned = (int)(((toReadLong + sectorSize - 1) / sectorSize) * sectorSize);
                if (toReadAligned > buffer.Length)
                {
                    toReadAligned = buffer.Length;
                }

                int bytesRead = Win32Native.ReadVolumeAtOffset(handle, extentOffset + posInExtent, buffer, toReadAligned);
                if (bytesRead < recordSize)
                {
                    break;
                }

                int usableBytes = (int)Math.Min(bytesRead, remainingInExtent - posInExtent);
                int recordsInChunk = usableBytes / recordSize;
                for (int r = 0; r < recordsInChunk && recordIndex < (uint)totalRecords; r++)
                {
                    Span<byte> recSpan = buffer.AsSpan(r * recordSize, recordSize);
                    if (NtfsMftParser.ProcessRecord(recSpan, recordIndex, entries))
                    {
                        ref readonly var e = ref entries[recordIndex];
                        if (e.IsInUse && !e.IsDirectory && recordIndex >= 16)
                        {
                            filesSeen++;
                            bytesSeen += e.Size;
                        }
                    }
                    recordIndex++;
                }

                long consumed = (long)recordsInChunk * recordSize;
                posInExtent += consumed;
                bytesProcessed += consumed;

                long nowMs = stopwatch.ElapsedMilliseconds;
                if (nowMs - lastReportMs >= 100)
                {
                    lastReportMs = nowMs;
                    double pct = Math.Clamp((double)recordIndex / totalRecords * 90.0, 2.0, 90.0);
                    progress?.Report(new ScanProgress(
                        $"Reading NTFS $MFT ({recordIndex:N0} / {totalRecords:N0} records)...",
                        recordIndex,
                        totalRecords,
                        filesSeen,
                        bytesSeen,
                        pct,
                        stopwatch.Elapsed,
                        false));
                }
            }
        }

        ct.ThrowIfCancellationRequested();

        progress?.Report(new ScanProgress(
            "Building directory tree from MFT...",
            recordIndex,
            totalRecords,
            filesSeen,
            bytesSeen,
            95.0,
            stopwatch.Elapsed,
            false));

        ScanResult result = NtfsMftParser.BuildTree(
            entries,
            normalizedRoot,
            relativeSubPath,
            clusterSize,
            driveTotal,
            driveFree,
            stopwatch.Elapsed);

        stopwatch.Stop();
        progress?.Report(new ScanProgress(
            "Completed",
            recordIndex,
            totalRecords,
            result.Root.FileCount,
            result.Root.Size,
            100.0,
            stopwatch.Elapsed,
            true));

        return result;
    }

    private static byte[]? ReadSingleRecordByVcn(
        SafeFileHandle handle,
        byte[] fixedRecord0,
        ulong recordIndex,
        int recordSize,
        long clusterSize,
        int sectorSize)
    {
        List<MftExtent> baseExtents = NtfsMftParser.ExtractDirectDataRunsFromFixedRecord(fixedRecord0);
        long targetByteOffsetInMft = (long)recordIndex * recordSize;
        long vcn = targetByteOffsetInMft / clusterSize;
        long offsetInCluster = targetByteOffsetInMft % clusterSize;

        long currentVcn = 0;
        foreach (MftExtent ext in baseExtents)
        {
            if (vcn >= currentVcn && vcn < currentVcn + ext.ClusterCount)
            {
                long lcn = ext.StartLcn + (vcn - currentVcn);
                long volumeByteOffset = lcn * clusterSize + offsetInCluster;
                long alignedOffset = (volumeByteOffset / sectorSize) * sectorSize;
                int delta = (int)(volumeByteOffset - alignedOffset);
                int readBytes = ((delta + recordSize + sectorSize - 1) / sectorSize) * sectorSize;

                byte[] buf = new byte[readBytes];
                int read = Win32Native.ReadVolumeAtOffset(handle, alignedOffset, buf, readBytes);
                if (read >= delta + recordSize)
                {
                    byte[] result = new byte[recordSize];
                    Buffer.BlockCopy(buf, delta, result, 0, recordSize);
                    return result;
                }
                return null;
            }
            currentVcn += ext.ClusterCount;
        }

        return null;
    }

    public static string NormalizeRootPath(string path)
    {
        string cleaned = path.Trim().Trim('"');
        if (cleaned.Length == 2 && char.IsLetter(cleaned[0]) && cleaned[1] == ':')
        {
            cleaned += Path.DirectorySeparatorChar;
        }

        string full = Path.GetFullPath(cleaned);
        string? root = Path.GetPathRoot(full);
        if (root is not null &&
            string.Equals(full.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            return root;
        }
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
