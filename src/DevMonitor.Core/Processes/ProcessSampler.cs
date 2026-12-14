using System.ComponentModel;
using System.Diagnostics;

namespace DevMonitor.Core.Processes;

public sealed record ProcessGroup(string Name, int Count, double Cpu, long Memory, long Committed, long? GpuMemory);

public interface IProcessGpuMemory : IDisposable
{
    IReadOnlyDictionary<int, long>? Read();
}

// Groups running processes by executable name. CPU is the share of all cores used since the previous sample,
// so the first sample after creation reports zero CPU.
public sealed class ProcessSampler(IProcessGpuMemory? gpu) : IDisposable
{
    Dictionary<int, TimeSpan> previousCpu = [];
    long previousTimestamp;

    public IReadOnlyList<ProcessGroup> Sample()
    {
        var timestamp = Stopwatch.GetTimestamp();
        var elapsed = previousTimestamp == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(previousTimestamp, timestamp);
        var capacity = elapsed.TotalSeconds * Environment.ProcessorCount;
        var gpuMemory = gpu?.Read();
        var cpuTimes = new Dictionary<int, TimeSpan>(previousCpu.Count);
        var groups = new Dictionary<string, (int Count, double Cpu, long Memory, long Committed, long Gpu)>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == 0)
                    continue;
                var cpu = 0.0;
                try
                {
                    var used = process.TotalProcessorTime;
                    cpuTimes[process.Id] = used;
                    if (capacity > 0)
                    {
                        var delta = previousCpu.TryGetValue(process.Id, out var before) && used >= before ? used - before : used;
                        cpu = delta.TotalSeconds / capacity * 100;
                    }
                }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                }
                var processGpu = gpuMemory is not null && gpuMemory.TryGetValue(process.Id, out var bytes) ? bytes : 0;
                groups.TryGetValue(process.ProcessName, out var group);
                groups[process.ProcessName] = (group.Count + 1, group.Cpu + cpu, group.Memory + process.WorkingSet64,
                    group.Committed + process.PrivateMemorySize64, group.Gpu + processGpu);
            }
        }

        previousCpu = cpuTimes;
        previousTimestamp = timestamp;
        return groups
            .Select(pair => new ProcessGroup(pair.Key, pair.Value.Count, Math.Min(100, pair.Value.Cpu), pair.Value.Memory,
                pair.Value.Committed, gpuMemory is null ? null : pair.Value.Gpu))
            .ToList();
    }

    public void Dispose() => gpu?.Dispose();
}
