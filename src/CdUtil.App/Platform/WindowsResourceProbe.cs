using System.Diagnostics;
using System.Runtime.InteropServices;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>Reads what this app is using of the computer, and the memory the computer has free.</summary>
public sealed class WindowsResourceProbe : IResourceProbe, IDisposable
{
    private readonly object _sync = new();
    private readonly Process _process = Process.GetCurrentProcess();
    private GraphicsUse? _graphics;
    private bool _opened;

    public ResourceUse Read()
    {
        lock (_sync)
        {
            if (!_opened)
            {
                _opened = true;
                _graphics = GraphicsUse.Open(_process.Id);
            }

            _process.Refresh();
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            // Where Windows will not say, memory is taken to be there.
            var free = GlobalMemoryStatusEx(ref memory) ? (long)memory.AvailablePhysical : long.MaxValue;
            return new ResourceUse(_process.TotalProcessorTime, _graphics?.Percent(), _process.PrivateMemorySize64, free);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _graphics?.Dispose();
            _process.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
