using System.Runtime.InteropServices;
using DevMonitor.Core.Processes;
using Serilog;

namespace DevMonitor.Windows;

// Dedicated video memory per process from the "GPU Process Memory" performance counters, the same source
// Task Manager uses. Instances are named like "pid_1234_luid_0x00000000_0x0000E7B2_phys_0", one per adapter.
public sealed class GpuProcessMemory : IProcessGpuMemory
{
    const string CounterPath = @"\GPU Process Memory(*)\Dedicated Usage";
    const uint FormatLarge = 0x400;
    const uint MoreData = 0x800007D2;
    const uint NoData = 0x800007D5;
    static readonly ILogger Log = Serilog.Log.ForContext<GpuProcessMemory>();

    readonly nint query;
    readonly nint counter;
    string? error;

    public GpuProcessMemory()
    {
        var status = PdhOpenQuery(null, 0, out query);
        if (status == 0)
            status = PdhAddEnglishCounter(query, CounterPath, 0, out counter);
        if (status != 0)
            Fail($"the GPU process memory counter could not be opened (PDH status 0x{status:X8})");
    }

    public IReadOnlyDictionary<int, long>? Read()
    {
        if (counter == 0)
            return null;
        var status = PdhCollectQueryData(query);
        if (status != 0)
            return Fail($"collecting GPU process memory failed (PDH status 0x{status:X8})");

        uint size = 0;
        status = PdhGetFormattedCounterArray(counter, FormatLarge, ref size, out _, 0);
        if (status == NoData)
            return new Dictionary<int, long>();
        if (status != MoreData)
            return Fail($"reading GPU process memory failed (PDH status 0x{status:X8})");

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            status = PdhGetFormattedCounterArray(counter, FormatLarge, ref size, out var count, buffer);
            if (status != 0)
                return Fail($"reading GPU process memory failed (PDH status 0x{status:X8})");
            var usage = new Dictionary<int, long>();
            for (var index = 0; index < count; index++)
            {
                var item = Marshal.PtrToStructure<CounterValueItem>(buffer + index * Marshal.SizeOf<CounterValueItem>());
                if (item.Status > 1 || Marshal.PtrToStringUni(item.Name) is not { } name || !name.StartsWith("pid_"))
                    continue;
                var end = name.IndexOf('_', 4);
                if (end > 4 && int.TryParse(name.AsSpan(4, end - 4), out var pid))
                    usage[pid] = usage.GetValueOrDefault(pid) + item.Value;
            }
            if (error is not null)
            {
                Log.Information("GPU process memory is available again");
                error = null;
            }
            return usage;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    IReadOnlyDictionary<int, long>? Fail(string message)
    {
        if (message != error)
            Log.Warning("GPU memory per process is unavailable: {Error}", message);
        error = message;
        return null;
    }

    public void Dispose()
    {
        if (query != 0)
            PdhCloseQuery(query);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CounterValueItem
    {
        public nint Name;
        public uint Status;
        public long Value;
    }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)]
    static extern uint PdhOpenQuery(string? dataSource, nint userData, out nint query);

    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
    static extern uint PdhAddEnglishCounter(nint query, string path, nint userData, out nint counter);

    [DllImport("pdh.dll")]
    static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW", CharSet = CharSet.Unicode)]
    static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint bufferSize, out uint itemCount, nint buffer);

    [DllImport("pdh.dll")]
    static extern uint PdhCloseQuery(nint query);
}
