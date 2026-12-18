using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace SimpleDiskAnalyzer.Core.Scanning;

[StructLayout(LayoutKind.Sequential)]
public struct NtfsVolumeDataBuffer
{
    public long VolumeSerialNumber;
    public long NumberSectors;
    public long TotalClusters;
    public long FreeClusters;
    public long TotalReserved;
    public uint BytesPerSector;
    public uint BytesPerCluster;
    public uint BytesPerFileRecordSegment;
    public uint ClustersPerFileRecordSegment;
    public long MftValidDataLength;
    public long MftStartLcn;
    public long Mft2StartLcn;
    public long MftZoneStart;
    public long MftZoneEnd;
}

public static class Win32Native
{
    private const uint GenericRead = 0x80000000;
    private const uint FileShareReadWriteDelete = 0x00000001 | 0x00000002 | 0x00000004;
    private const uint OpenExisting = 3;
    private const uint FileFlagSequentialScan = 0x08000000;
    private const uint FsctlGetNtfsVolumeData = 0x00090064;
    private const uint FileBegin = 0;

    private const ushort FoDelete = 0x0003;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofSilent = 0x0004;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool GetDiskFreeSpaceW(
        string? lpRootPathName,
        out uint lpSectorsPerCluster,
        out uint lpBytesPerSector,
        out uint lpNumberOfFreeClusters,
        out uint lpTotalNumberOfClusters);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        out NtfsVolumeDataBuffer lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFilePointerEx(
        SafeFileHandle hFile,
        long liDistanceToMove,
        out long lpNewFilePointer,
        uint dwMoveMethod);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(
        SafeFileHandle hFile,
        byte[] lpBuffer,
        uint nNumberOfBytesToRead,
        out uint lpNumberOfBytesRead,
        IntPtr lpOverlapped);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public ushort wFunc;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref ShFileOpStruct lpFileOp);

    public static bool IsRunningAsAdministrator()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static SafeFileHandle OpenVolumeReadHandle(string volumeDevicePath, out int lastWin32Error)
    {
        SafeFileHandle handle = CreateFileW(
            volumeDevicePath,
            GenericRead,
            FileShareReadWriteDelete,
            IntPtr.Zero,
            OpenExisting,
            FileFlagSequentialScan,
            IntPtr.Zero);

        lastWin32Error = handle.IsInvalid ? Marshal.GetLastWin32Error() : 0;
        return handle;
    }

    public static bool TryGetNtfsVolumeData(SafeFileHandle volumeHandle, out NtfsVolumeDataBuffer volumeData, out int lastWin32Error)
    {
        uint size = (uint)Marshal.SizeOf<NtfsVolumeDataBuffer>();
        bool ok = DeviceIoControl(
            volumeHandle,
            FsctlGetNtfsVolumeData,
            IntPtr.Zero,
            0,
            out volumeData,
            size,
            out _,
            IntPtr.Zero);

        lastWin32Error = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }

    public static int ReadVolumeAtOffset(SafeFileHandle volumeHandle, long byteOffset, byte[] buffer, int bytesToRead)
    {
        if (!SetFilePointerEx(volumeHandle, byteOffset, out _, FileBegin))
        {
            throw new IOException($"SetFilePointerEx failed at offset {byteOffset} (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        if (!ReadFile(volumeHandle, buffer, (uint)bytesToRead, out uint bytesRead, IntPtr.Zero))
        {
            throw new IOException($"ReadFile failed at offset {byteOffset} (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        return (int)bytesRead;
    }

    public static long GetClusterSize(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return 4096;
        }

        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(root) &&
                GetDiskFreeSpaceW(root, out uint sectorsPerCluster, out uint bytesPerSector, out _, out _))
            {
                long cluster = (long)sectorsPerCluster * bytesPerSector;
                if (cluster > 0)
                {
                    return cluster;
                }
            }
        }
        catch
        {
            // Fallback to standard NTFS 4KB cluster size
        }

        return 4096;
    }

    public static (bool Success, int ErrorCode) MoveToRecycleBin(string fullPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return (false, -1);
        }

        var op = new ShFileOpStruct
        {
            hwnd = IntPtr.Zero,
            wFunc = FoDelete,
            pFrom = fullPath + "\0\0",
            pTo = null,
            fFlags = FofAllowUndo | FofNoConfirmation | FofSilent,
            fAnyOperationsAborted = false,
            hNameMappings = IntPtr.Zero,
            lpszProgressTitle = null
        };

        int result = SHFileOperationW(ref op);
        return (result == 0 && !op.fAnyOperationsAborted, result);
    }

    /// <summary>
    /// Quotes a single argument according to Windows CommandLineToArgvW rules,
    /// ensuring trailing backslashes (such as "C:\") do not escape the closing quote.
    /// </summary>
    public static string QuoteWindowsCommandLineArg(string arg)
    {
        if (string.IsNullOrEmpty(arg))
        {
            return "\"\"";
        }

        var sb = new System.Text.StringBuilder(arg.Length + 4);
        sb.Append('"');
        int backslashes = 0;

        foreach (char c in arg)
        {
            if (c == '\\')
            {
                backslashes++;
            }
            else if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0)
                {
                    sb.Append('\\', backslashes);
                    backslashes = 0;
                }
                sb.Append(c);
            }
        }

        if (backslashes > 0)
        {
            sb.Append('\\', backslashes * 2);
        }

        sb.Append('"');
        return sb.ToString();
    }
}
