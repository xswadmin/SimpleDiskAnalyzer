using System.Buffers.Binary;
using System.Collections;
using System.Text;
using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.Core.Scanning;

public readonly record struct MftExtent(long StartLcn, long ClusterCount);

public struct MftEntry
{
    public string? Name;
    public long Size;
    public long AllocatedSize;
    public long LastWriteFileTime;
    public uint ParentIndex;
    public byte Flags;        // bit 0 = InUse, bit 1 = IsDirectory
    public byte NamePriority; // 3 = Win32/Win32&DOS, 2 = POSIX, 1 = DOS 8.3

    public readonly bool IsInUse => (Flags & 1) != 0;
    public readonly bool IsDirectory => (Flags & 2) != 0;
}

public static class NtfsMftParser
{
    public const uint MftRootIndex = 5;
    private const uint EndOfAttributes = 0xFFFFFFFF;
    private const uint AttrStandardInfo = 0x10;
    private const uint AttrAttributeList = 0x20;
    private const uint AttrFileName = 0x30;
    private const uint AttrData = 0x80;
    private const uint FileRecordMagic = 0x454C4946; // "FILE"
    private const int SectorSize = 512;

    public static bool ApplyUsaFixup(Span<byte> record)
    {
        if (record.Length < 48)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(record) != FileRecordMagic)
        {
            return false;
        }

        ushort usaOffset = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]);
        ushort usaCount = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);

        if (usaCount < 2 || usaOffset < 42 || usaOffset + usaCount * 2 > record.Length)
        {
            return false;
        }

        ushort usn = BinaryPrimitives.ReadUInt16LittleEndian(record[usaOffset..]);
        int sectorCount = usaCount - 1;
        if (sectorCount * SectorSize > record.Length)
        {
            return false;
        }

        for (int i = 1; i <= sectorCount; i++)
        {
            int sectorEnd = i * SectorSize - 2;
            ushort actualEnd = BinaryPrimitives.ReadUInt16LittleEndian(record[sectorEnd..]);
            if (actualEnd != usn)
            {
                return false;
            }

            int fixupPos = usaOffset + i * 2;
            record[sectorEnd] = record[fixupPos];
            record[sectorEnd + 1] = record[fixupPos + 1];
        }

        return true;
    }

    public static List<MftExtent> ParseDataRuns(ReadOnlySpan<byte> runlist)
    {
        var extents = new List<MftExtent>();
        long currentLcn = 0;
        int pos = 0;

        while (pos < runlist.Length)
        {
            byte header = runlist[pos++];
            if (header == 0)
            {
                break;
            }

            int lenBytes = header & 0x0F;
            int offBytes = (header >> 4) & 0x0F;

            if (lenBytes == 0 || lenBytes > 8 || offBytes > 8 || pos + lenBytes + offBytes > runlist.Length)
            {
                break;
            }

            long clusterCount = ReadUnsignedVariableLong(runlist.Slice(pos, lenBytes));
            pos += lenBytes;

            if (offBytes == 0)
            {
                // Sparse run: no disk LCN assigned
                continue;
            }

            long lcnDelta = ReadSignedVariableLong(runlist.Slice(pos, offBytes));
            pos += offBytes;

            currentLcn += lcnDelta;
            if (clusterCount > 0 && currentLcn >= 0)
            {
                extents.Add(new MftExtent(currentLcn, clusterCount));
            }
        }

        return extents;
    }

    public static List<MftExtent> ExtractMftDataRunsFromRecord0(
        Span<byte> record0,
        Func<ulong, byte[]?>? readExtensionRecord = null)
    {
        if (!ApplyUsaFixup(record0))
        {
            throw new InvalidDataException("MFT Record 0 has an invalid FILE signature or USA fixup.");
        }

        var segments = new SortedDictionary<long, List<MftExtent>>();
        var extRecordIndices = new HashSet<ulong>();

        CollectMftDataRunsAndAttrList(record0, segments, extRecordIndices);

        if (extRecordIndices.Count > 0 && readExtensionRecord is not null)
        {
            foreach (ulong extIdx in extRecordIndices)
            {
                if (extIdx == 0) continue;
                byte[]? extBytes = readExtensionRecord(extIdx);
                if (extBytes is null) continue;
                Span<byte> extSpan = extBytes.AsSpan();
                if (ApplyUsaFixup(extSpan))
                {
                    CollectMftDataRunsAndAttrList(extSpan, segments, null);
                }
            }
        }

        var merged = new List<MftExtent>();
        foreach (var kvp in segments)
        {
            merged.AddRange(kvp.Value);
        }

        return merged;
    }

    public static List<MftExtent> ExtractDirectDataRunsFromFixedRecord(ReadOnlySpan<byte> fixedRecord)
    {
        var segments = new SortedDictionary<long, List<MftExtent>>();
        CollectMftDataRunsAndAttrList(fixedRecord, segments, null);
        var list = new List<MftExtent>();
        foreach (var kvp in segments)
        {
            list.AddRange(kvp.Value);
        }
        return list;
    }

    private static void CollectMftDataRunsAndAttrList(
        ReadOnlySpan<byte> record,
        SortedDictionary<long, List<MftExtent>> segments,
        HashSet<ulong>? extRecordIndices)
    {
        ushort offset = BinaryPrimitives.ReadUInt16LittleEndian(record[20..]);
        while (offset + 4 <= record.Length)
        {
            uint attrType = BinaryPrimitives.ReadUInt32LittleEndian(record[offset..]);
            if (attrType == EndOfAttributes)
            {
                break;
            }

            if (offset + 16 > record.Length)
            {
                break;
            }

            uint attrLen = BinaryPrimitives.ReadUInt32LittleEndian(record[(offset + 4)..]);
            if (attrLen < 16 || offset + attrLen > record.Length)
            {
                break;
            }

            byte nonRes = record[offset + 8];
            byte nameLen = record[offset + 9];

            if (attrType == AttrData && nonRes != 0 && nameLen == 0 && offset + 40 <= record.Length)
            {
                long lowestVcn = BinaryPrimitives.ReadInt64LittleEndian(record[(offset + 16)..]);
                ushort runsOffset = BinaryPrimitives.ReadUInt16LittleEndian(record[(offset + 32)..]);
                if (runsOffset < attrLen && offset + runsOffset < record.Length)
                {
                    int runLen = (int)attrLen - runsOffset;
                    var runs = ParseDataRuns(record.Slice(offset + runsOffset, runLen));
                    if (runs.Count > 0)
                    {
                        segments[lowestVcn] = runs;
                    }
                }
            }
            else if (attrType == AttrAttributeList && nonRes == 0 && extRecordIndices is not null && offset + 24 <= record.Length)
            {
                uint valLen = BinaryPrimitives.ReadUInt32LittleEndian(record[(offset + 16)..]);
                ushort valOff = BinaryPrimitives.ReadUInt16LittleEndian(record[(offset + 20)..]);
                if (valOff + valLen <= attrLen)
                {
                    ReadOnlySpan<byte> listSpan = record.Slice(offset + valOff, (int)valLen);
                    int p = 0;
                    while (p + 26 <= listSpan.Length)
                    {
                        uint entryType = BinaryPrimitives.ReadUInt32LittleEndian(listSpan[p..]);
                        ushort entryLen = BinaryPrimitives.ReadUInt16LittleEndian(listSpan[(p + 4)..]);
                        byte entryNameLen = listSpan[p + 6];
                        if (entryLen < 26 || p + entryLen > listSpan.Length)
                        {
                            break;
                        }

                        if (entryType == AttrData && entryNameLen == 0)
                        {
                            ulong mftRef = BinaryPrimitives.ReadUInt64LittleEndian(listSpan[(p + 16)..]) & 0x0000FFFFFFFFFFFFUL;
                            if (mftRef != 0)
                            {
                                extRecordIndices.Add(mftRef);
                            }
                        }

                        p += entryLen;
                    }
                }
            }

            offset = (ushort)(offset + attrLen);
        }
    }

    public static bool ProcessRecord(Span<byte> record, uint recordIndex, MftEntry[] entries)
    {
        if (!ApplyUsaFixup(record))
        {
            return false;
        }

        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(record[22..]);
        if ((flags & 0x0001) == 0)
        {
            return false; // Record not in use (deleted)
        }

        ulong baseRef = BinaryPrimitives.ReadUInt64LittleEndian(record[32..]) & 0x0000FFFFFFFFFFFFUL;
        uint targetIdx = baseRef == 0 ? recordIndex : (uint)baseRef;
        if (targetIdx >= (uint)entries.Length)
        {
            return false;
        }

        if (baseRef == 0)
        {
            byte entryFlags = 1; // InUse
            if ((flags & 0x0002) != 0)
            {
                entryFlags |= 2; // IsDirectory
            }
            entries[targetIdx].Flags |= entryFlags;
        }

        bool isDir = entries[targetIdx].IsDirectory;

        ushort offset = BinaryPrimitives.ReadUInt16LittleEndian(record[20..]);
        while (offset + 4 <= record.Length)
        {
            uint attrType = BinaryPrimitives.ReadUInt32LittleEndian(record[offset..]);
            if (attrType == EndOfAttributes)
            {
                break;
            }

            if (offset + 16 > record.Length)
            {
                break;
            }

            uint attrLen = BinaryPrimitives.ReadUInt32LittleEndian(record[(offset + 4)..]);
            if (attrLen < 16 || offset + attrLen > record.Length)
            {
                break;
            }

            byte nonRes = record[offset + 8];
            byte nameLen = record[offset + 9];

            if (attrType == AttrStandardInfo && nonRes == 0 && offset + 24 <= record.Length)
            {
                uint valLen = BinaryPrimitives.ReadUInt32LittleEndian(record[(offset + 16)..]);
                ushort valOff = BinaryPrimitives.ReadUInt16LittleEndian(record[(offset + 20)..]);
                if (valLen >= 16 && valOff + 16 <= attrLen)
                {
                    long modifiedFt = BinaryPrimitives.ReadInt64LittleEndian(record[(offset + valOff + 8)..]);
                    if (modifiedFt > entries[targetIdx].LastWriteFileTime)
                    {
                        entries[targetIdx].LastWriteFileTime = modifiedFt;
                    }
                }
            }
            else if (attrType == AttrFileName && nonRes == 0 && offset + 24 <= record.Length)
            {
                uint valLen = BinaryPrimitives.ReadUInt32LittleEndian(record[(offset + 16)..]);
                ushort valOff = BinaryPrimitives.ReadUInt16LittleEndian(record[(offset + 20)..]);
                if (valLen >= 66 && valOff + 66 <= attrLen)
                {
                    int fnBase = offset + valOff;
                    byte fnNameLen = record[fnBase + 64];
                    byte ns = record[fnBase + 65];
                    int fnByteLen = fnNameLen * 2;

                    if (fnNameLen > 0 && valOff + 66 + fnByteLen <= attrLen)
                    {
                        byte priority = ns switch
                        {
                            1 or 3 => 3, // Win32 / Win32+DOS
                            0 => 2,      // POSIX
                            2 => 1,      // DOS 8.3
                            _ => 0
                        };

                        if (entries[targetIdx].LastWriteFileTime == 0)
                        {
                            entries[targetIdx].LastWriteFileTime = BinaryPrimitives.ReadInt64LittleEndian(record[(fnBase + 16)..]);
                        }

                        if (priority > entries[targetIdx].NamePriority)
                        {
                            uint parentIdx = (uint)(BinaryPrimitives.ReadUInt64LittleEndian(record[fnBase..]) & 0x0000FFFFFFFFFFFFUL);
                            string name = Encoding.Unicode.GetString(record.Slice(fnBase + 66, fnByteLen));
                            entries[targetIdx].Name = name;
                            entries[targetIdx].ParentIndex = parentIdx;
                            entries[targetIdx].NamePriority = priority;
                        }
                    }
                }
            }
            else if (attrType == AttrData && nameLen == 0 && !isDir)
            {
                if (nonRes == 0 && offset + 24 <= record.Length)
                {
                    uint valLen = BinaryPrimitives.ReadUInt32LittleEndian(record[(offset + 16)..]);
                    entries[targetIdx].Size += valLen;
                }
                else if (nonRes != 0 && offset + 56 <= record.Length)
                {
                    long lowestVcn = BinaryPrimitives.ReadInt64LittleEndian(record[(offset + 16)..]);
                    if (lowestVcn == 0)
                    {
                        ushort attrFlags = BinaryPrimitives.ReadUInt16LittleEndian(record[(offset + 12)..]);
                        ushort runsOff = BinaryPrimitives.ReadUInt16LittleEndian(record[(offset + 32)..]);
                        ushort compUnit = BinaryPrimitives.ReadUInt16LittleEndian(record[(offset + 34)..]);
                        long allocSize = BinaryPrimitives.ReadInt64LittleEndian(record[(offset + 40)..]);
                        long dataSize = BinaryPrimitives.ReadInt64LittleEndian(record[(offset + 48)..]);

                        if (((attrFlags & 0x8001) != 0 || compUnit > 0) && runsOff >= 72 && attrLen >= 72)
                        {
                            allocSize = BinaryPrimitives.ReadInt64LittleEndian(record[(offset + 64)..]);
                        }

                        entries[targetIdx].Size += Math.Max(0, dataSize);
                        entries[targetIdx].AllocatedSize += Math.Max(0, allocSize);
                    }
                }
            }

            offset = (ushort)(offset + attrLen);
        }

        return true;
    }

    public static ScanResult BuildTree(
        MftEntry[] entries,
        string normalizedRootPath,
        string relativeSubPath,
        long clusterSize,
        long driveTotal,
        long driveFree,
        TimeSpan duration)
    {
        int count = entries.Length;
        if (count <= MftRootIndex || !entries[MftRootIndex].IsInUse)
        {
            throw new InvalidDataException("NTFS root directory record (MFT #5) was not found.");
        }

        int[] headChild = new int[count];
        int[] nextSibling = new int[count];
        Array.Fill(headChild, -1);
        Array.Fill(nextSibling, -1);

        for (int i = 0; i < count; i++)
        {
            // Skip NTFS metadata files ($MFT, $LogFile, $Bitmap, etc. 0..15 except root #5)
            if (i < 16 && i != MftRootIndex)
            {
                continue;
            }

            ref readonly MftEntry entry = ref entries[i];
            if (!entry.IsInUse || string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }

            if (i == MftRootIndex)
            {
                continue;
            }

            uint parentIdx = entry.ParentIndex;
            if (parentIdx >= (uint)count || parentIdx == (uint)i || !entries[parentIdx].IsInUse)
            {
                continue;
            }

            nextSibling[i] = headChild[parentIdx];
            headChild[parentIdx] = i;
        }

        int startIdx = (int)MftRootIndex;
        if (!string.IsNullOrWhiteSpace(relativeSubPath))
        {
            string[] segments = relativeSubPath.Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);

            foreach (string seg in segments)
            {
                int found = -1;
                int child = headChild[startIdx];
                while (child != -1)
                {
                    if (entries[child].IsDirectory &&
                        string.Equals(entries[child].Name, seg, StringComparison.OrdinalIgnoreCase))
                    {
                        found = child;
                        break;
                    }
                    child = nextSibling[child];
                }

                if (found < 0)
                {
                    throw new DirectoryNotFoundException($"Directory '{normalizedRootPath}' was not found in the NTFS MFT.");
                }

                startIdx = found;
            }
        }

        string rootDisplayName = string.IsNullOrWhiteSpace(relativeSubPath)
            ? normalizedRootPath
            : (entries[startIdx].Name ?? normalizedRootPath);

        var rootNode = new FileSystemNode(
            rootDisplayName,
            isDirectory: true,
            parent: null,
            lastWriteUtc: FileTimeToUtc(entries[startIdx].LastWriteFileTime));

        var visited = new BitArray(count);
        visited[startIdx] = true;

        var stack = new Stack<(int EntryIndex, FileSystemNode Node)>();
        stack.Push((startIdx, rootNode));

        while (stack.Count > 0)
        {
            var (dirIdx, dirNode) = stack.Pop();

            int childCount = 0;
            int c = headChild[dirIdx];
            while (c != -1)
            {
                childCount++;
                c = nextSibling[c];
            }

            if (childCount == 0)
            {
                continue;
            }

            var children = new List<FileSystemNode>(childCount);
            c = headChild[dirIdx];
            while (c != -1)
            {
                if (!visited[c])
                {
                    visited[c] = true;
                    ref readonly MftEntry ce = ref entries[c];
                    var childNode = new FileSystemNode(
                        ce.Name!,
                        ce.IsDirectory,
                        dirNode,
                        FileTimeToUtc(ce.LastWriteFileTime),
                        ce.IsDirectory ? 0 : ce.Size,
                        ce.IsDirectory ? 0 : ce.AllocatedSize);

                    children.Add(childNode);
                    if (ce.IsDirectory)
                    {
                        stack.Push((c, childNode));
                    }
                }

                c = nextSibling[c];
            }

            if (children.Count > 0)
            {
                dirNode.SetChildren(children.ToArray());
            }
        }

        rootNode.RecomputeCountsRecursive();
        rootNode.SortChildrenDescendingRecursive();

        return new ScanResult(
            rootNode,
            normalizedRootPath,
            DateTime.UtcNow,
            duration,
            accessDeniedCount: 0,
            driveTotal,
            driveFree,
            clusterSize);
    }

    private static DateTime FileTimeToUtc(long fileTime)
    {
        if (fileTime <= 0)
        {
            return DateTime.MinValue;
        }

        try
        {
            return DateTime.FromFileTimeUtc(fileTime);
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private static long ReadUnsignedVariableLong(ReadOnlySpan<byte> bytes)
    {
        long value = 0;
        for (int i = bytes.Length - 1; i >= 0; i--)
        {
            value = (value << 8) | bytes[i];
        }
        return value;
    }

    private static long ReadSignedVariableLong(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0) return 0;
        long value = (bytes[^1] & 0x80) != 0 ? -1L : 0L;
        for (int i = bytes.Length - 1; i >= 0; i--)
        {
            value = (value << 8) | bytes[i];
        }
        return value;
    }
}
