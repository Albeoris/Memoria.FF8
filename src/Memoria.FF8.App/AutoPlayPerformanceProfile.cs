using System.Diagnostics;
using System.Text.Json;

namespace Memoria.FF8;

internal sealed class AutoPlayPerformanceProfile(string? destination)
{
    private readonly Dictionary<string, Measurement> measurements = new(StringComparer.Ordinal);
    private readonly long started = string.IsNullOrWhiteSpace(destination) ? 0 : Stopwatch.GetTimestamp();
    private bool terminalPublicationAttempted;

    internal AutoPlayPerformanceProfile() : this(Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTOPLAY_PROFILE"))
    {
    }

    internal Scope Measure(string name)
    {
        return string.IsNullOrWhiteSpace(destination) ? default : new(this, name);
    }

    internal void Count(string name)
    {
        if (string.IsNullOrWhiteSpace(destination))
        {
            return;
        }
        if (!measurements.TryGetValue(name, out Measurement? measurement))
        {
            measurement = new();
            measurements.Add(name, measurement);
        }
        measurement.Calls++;
    }

    internal void Write()
    {
        if (string.IsNullOrWhiteSpace(destination))
        {
            return;
        }
        string path = Path.GetFullPath(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using FileStream stream = File.Create(path);
        JsonSerializer.Serialize(stream, CreateReport(), new JsonSerializerOptions { WriteIndented = true });
    }

    internal void WriteTerminalReport(Func<string, CaptureWriteBudget> readBudget)
    {
        if (string.IsNullOrWhiteSpace(destination) || terminalPublicationAttempted)
        {
            return;
        }
        terminalPublicationAttempted = true;
        string path = Path.GetFullPath(destination);
        string directory = Path.GetDirectoryName(path)!;
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(CreateReport(), new JsonSerializerOptions { WriteIndented = true });
        readBudget(directory).Reserve(content.LongLength);
        Directory.CreateDirectory(directory);
        string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool staged = false;
        try
        {
            using (FileStream file = new(staging, FileMode.CreateNew, FileAccess.Write))
            {
                staged = true;
                file.Write(content);
                file.Flush(flushToDisk: true);
            }
            File.Move(staging, path);
            staged = false;
        }
        finally
        {
            if (staged)
            {
                File.Delete(staging);
            }
        }
    }

    private object CreateReport()
    {
        return new
        {
            ElapsedMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            MetricsAreInclusiveAndMayOverlap = true,
            AllocationsCoverTheCallingThreadOnly = true,
            Metrics = measurements.OrderByDescending(pair => pair.Value.Ticks).ToDictionary(pair => pair.Key, pair => new
            {
                pair.Value.Calls,
                Milliseconds = pair.Value.Ticks * 1000d / Stopwatch.Frequency,
                pair.Value.AllocatedBytes
            })
        };
    }

    private sealed class Measurement
    {
        internal long Calls;
        internal long Ticks;
        internal long AllocatedBytes;
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly AutoPlayPerformanceProfile? owner;
        private readonly string? name;
        private readonly long timestamp;
        private readonly long allocated;

        internal Scope(AutoPlayPerformanceProfile owner, string name)
        {
            this.owner = owner;
            this.name = name;
            allocated = GC.GetAllocatedBytesForCurrentThread();
            timestamp = Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            if (owner is null)
            {
                return;
            }
            long elapsed = Stopwatch.GetTimestamp() - timestamp;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (!owner.measurements.TryGetValue(name!, out Measurement? measurement))
            {
                measurement = new();
                owner.measurements.Add(name!, measurement);
            }
            measurement.Calls++;
            measurement.Ticks += elapsed;
            measurement.AllocatedBytes += bytes;
        }
    }
}
