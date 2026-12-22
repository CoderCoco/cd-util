using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CdUtil.App.Platform;

/// <summary>The Windows calls the adapters share.</summary>
internal static class NativeMethods
{
    public const uint GenericRead = 0x80000000;
    public const uint GenericWrite = 0x40000000;
    public const uint FileReadAttributes = 0x80;
    public const uint ShareRead = 1;
    public const uint ShareWrite = 2;
    public const uint ShareDelete = 4;
    public const uint OpenExisting = 3;
    public const uint FlagOverlapped = 0x40000000;
    public const uint SemFailCriticalErrors = 1;

    public const int ErrorInvalidFunction = 1;
    public const int ErrorFileNotFound = 2;
    public const int ErrorInvalidHandle = 6;
    public const int ErrorNoMoreFiles = 18;
    public const int ErrorNotSupported = 50;
    public const int ErrorInvalidParameter = 87;
    public const int ErrorOperationAborted = 995;
    public const int ErrorIoPending = 997;
    public const int ErrorUnrecognizedVolume = 1005;
    public const int ErrorDeviceNotConnected = 1167;

    public const uint DriveNoRootDir = 1;
    public const uint DriveCdRom = 5;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFileW(string fileName, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool DeviceIoControl(SafeFileHandle device, uint code, nint input, int inputSize, nint output, int outputSize, out int returned, nint overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetOverlappedResult(SafeFileHandle file, nint overlapped, out int transferred, bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CancelIoEx(SafeFileHandle file, nint overlapped);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern SafeWaitHandle OpenThread(uint access, bool inherit, uint threadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CancelSynchronousIo(SafeWaitHandle thread);

    [DllImport("kernel32.dll")]
    public static extern bool SetThreadErrorMode(uint mode, out uint previous);

    [DllImport("kernel32.dll")]
    public static extern uint SetThreadExecutionState(uint flags);

    [DllImport("kernel32.dll")]
    public static extern uint GetLogicalDrives();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    public static extern uint GetDriveTypeW(string root);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool GetVolumeInformationW(string root, [Out] char[] label, int labelSize, out uint serialNumber, out uint maxComponentLength, out uint flags, [Out] char[] fileSystem, int fileSystemSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool GetDiskFreeSpaceExW(string directory, out ulong freeToCaller, out ulong total, out ulong totalFree);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool MoveFileExW(string existing, string replacement, uint flags);

    /// <summary>A NUL-terminated string out of a character buffer.</summary>
    public static string Text(char[] buffer)
    {
        var end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end < 0 ? buffer.Length : end);
    }

    /// <summary>Keeps Windows from showing a "no disk in the drive" box for this thread.</summary>
    public static void SuppressErrorDialogs() => SetThreadErrorMode(SemFailCriticalErrors, out _);
}
