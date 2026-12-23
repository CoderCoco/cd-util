using System.Runtime.InteropServices;

namespace CdUtil.App.Platform;

/// <summary>
/// How busy one process keeps the graphics card, from Windows' own "GPU Engine" counters, which
/// Task Manager also reads. A card has several engines; as there, the busiest kind is the figure.
/// </summary>
// @spec UI-562
public sealed class GraphicsUse : IDisposable
{
    private const uint FormatDouble = 0x00000200;
    private const uint MoreData = 0x800007D2;
    private const uint NoData = 0x800007D5;

    private readonly IntPtr _query;
    private readonly IntPtr _counter;

    private GraphicsUse(IntPtr query, IntPtr counter) => (_query, _counter) = (query, counter);

    /// <summary>Null where Windows has no such counters.</summary>
    public static GraphicsUse? Open(int processId)
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out var query) != 0)
        {
            return null;
        }

        if (PdhAddEnglishCounter(query, $@"\GPU Engine(pid_{processId}_*)\Utilization Percentage", IntPtr.Zero, out var counter) != 0)
        {
            _ = PdhCloseQuery(query);
            return null;
        }

        // A rate needs a reading to be measured from.
        _ = PdhCollectQueryData(query);
        return new GraphicsUse(query, counter);
    }

    /// <summary>The use since the reading before, or null when the counters could not be read.</summary>
    public double? Percent()
    {
        var collected = PdhCollectQueryData(_query);
        if (collected == NoData)
        {
            return 0;
        }

        if (collected != 0)
        {
            return null;
        }

        uint size = 0;
        var status = PdhGetFormattedCounterArray(_counter, FormatDouble, ref size, out _, IntPtr.Zero);
        if (status != MoreData)
        {
            // No engine has been used by the process, so it has no counter yet.
            return 0;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(_counter, FormatDouble, ref size, out var count, buffer) != 0)
            {
                return 0;
            }

            var itemSize = Marshal.SizeOf<Item>();
            var engines = new List<(string Name, double Percent)>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<Item>(buffer + i * itemSize);
                if (item.Status <= 1)
                {
                    engines.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value));
                }
            }

            return Busiest(engines);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>The engines of one kind added up, and the largest of those sums.</summary>
    public static double Busiest(IReadOnlyList<(string Name, double Percent)> engines) => Math.Min(100, engines
        .GroupBy(e => e.Name.IndexOf("engtype_", StringComparison.Ordinal) is var at and >= 0 ? e.Name[at..] : "")
        .Select(g => g.Sum(e => e.Percent))
        .DefaultIfEmpty(0)
        .Max());

    public void Dispose() => _ = PdhCloseQuery(_query);

    [StructLayout(LayoutKind.Sequential)]
    private struct Item
    {
        public IntPtr Name;
        public uint Status;
        public double Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
    private static extern uint PdhOpenQuery(string? source, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr items);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
