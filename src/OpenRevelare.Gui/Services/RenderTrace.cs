using System.Diagnostics;
using System.Text.Json;
using OpenRevelare.Core;

namespace OpenRevelare.Gui.Services;

/// <summary>
/// Opt-in timing trace for the interactive preview path. Off unless the process starts with
/// <c>OPENREVELARE_RENDER_TRACE=1</c>; then each stage appends one line to
/// <c>%TEMP%\openrevelare-render-trace.log</c>.
///
/// It exists because "the slider does not follow the pointer" cannot be diagnosed from a
/// benchmark: the cost that matters is the one paid on THIS roll, at THIS viewport, on THIS
/// display contract, and it is split between the UI thread (the drag render) and the
/// presentation worker (compose + pack + present). Reading both from one log is what tells which
/// half to work on.
/// </summary>
internal static class RenderTrace
{
    public static readonly bool Enabled =
        Environment.GetEnvironmentVariable("OPENREVELARE_RENDER_TRACE") == "1";

    private static readonly string LogPath =
        Path.Combine(Path.GetTempPath(), "openrevelare-render-trace.log");

    private static readonly object Gate = new();
    private static readonly PerformanceStatistics Statistics = new();
    private static readonly ActivityListener? RawListener;

    static RenderTrace()
    {
        if (!Enabled) return;
        RawListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "OpenRevelare.RawDecode",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => Statistics.Observe(activity.OperationName, activity.Duration.TotalMilliseconds),
        };
        ActivitySource.AddActivityListener(RawListener);
    }

    public static T Measure<T>(string phase, Func<T> work)
    {
        if (!Enabled) return work();
        long start = Stopwatch.GetTimestamp();
        try { return work(); }
        finally { Statistics.Observe(phase, Stopwatch.GetElapsedTime(start).TotalMilliseconds); }
    }

    public static void Count(string counter)
    {
        if (Enabled) Statistics.Increment(counter);
    }

    public static void Observe(string phase, double milliseconds)
    {
        if (Enabled) Statistics.Observe(phase, milliseconds);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> Latest = new();
    private static readonly Dictionary<string,string> Labels = new()
    {
        ["decode.preview"] = "原片预览解码", ["preview.total"] = "预览渲染",
        ["zoom.region-read"] = "局部读取", ["zoom.patch.total"] = "高清局部总计",
        ["export.decode"] = "导出解码", ["export.render-and-write"] = "渲染与写入",
        ["dust.detect"] = "自动除尘", ["export.strip"] = "分条导出", ["export.total"] = "单帧导出总计"
    };
    // Sample the process only during a large photo export. Keep the latest peak
    // in memory, independent of opt-in file tracing and without retaining image data.
    private static long _exportPeak;
    internal static long LastExportPeakMiB => Interlocked.Read(ref _exportPeak) >> 20;

    private sealed class ExportSampler : IDisposable
    {
        private long _peak;
        private readonly Timer _timer;
        internal ExportSampler()
        {
            Sample(null);
            _timer = new Timer(Sample, null, 250, 250);
        }

        private void Sample(object? state)
        {
            try
            {
                using var process = Process.GetCurrentProcess();
                long bytes = process.WorkingSet64;
                lock (this) _peak = Math.Max(_peak, bytes);
            }
            catch (Exception) { /* Diagnostics must not fail an export. */ }
        }

        public void Dispose()
        {
            _timer.Dispose();
            Sample(null);
            lock (this) Interlocked.Exchange(ref _exportPeak, _peak);
        }
    }

    public static string RecentTimings() => string.Join("\n", Labels
        .Where(pair => Latest.ContainsKey(pair.Key))
        .Select(pair => $"  {Loc.T(pair.Value)}   {Latest[pair.Key]:F0} ms"));
    public static IDisposable? Scope(string phase) => Enabled || Labels.ContainsKey(phase) ? new Span(phase) : null;

    private sealed class Span(string phase) : IDisposable
    {
        private readonly long _start = Stopwatch.GetTimestamp();
        private readonly ExportSampler? _export = phase == "export.total" ? new() : null;
        public void Dispose()
        {
            _export?.Dispose();
            double ms = Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
            if (Labels.ContainsKey(phase)) Latest[phase] = ms;
            if (Enabled) Statistics.Observe(phase, ms);
        }
    }

    public static void SaveSummary()
    {
        if (!Enabled) return;
        try
        {
            using var process = Process.GetCurrentProcess();
            string path = Path.Combine(Path.GetTempPath(), $"openrevelare-performance-{Environment.ProcessId}.json");
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(new
            {
                Schema = "openrevelare-performance-v1", ProcessId = Environment.ProcessId, AppVersion = AppInfo.Version,
                Platform = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                Runtime = Environment.Version.ToString(), ProcessorCount = Environment.ProcessorCount,
                PeakWorkingSetBytes = process.PeakWorkingSet64,
                Gpu = GpuAcceleration.Diagnostics,
                GpuMeasurements = GpuAcceleration.Measurements(),
                PercentileMethod = "nearest-rank, last 2048 samples per phase; durations include failed attempts",
                Phases = Statistics.Snapshot(), Counters = Statistics.Counters(),
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static Stopwatch? Start() => Enabled ? Stopwatch.StartNew() : null;

    public static void Write(string line)
    {
        if (!Enabled) return;
        lock (Gate)
        {
            try { File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}"); }
            catch (IOException) { }
        }
    }
}
