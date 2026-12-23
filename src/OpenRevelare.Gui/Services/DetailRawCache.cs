using OpenRevelare.Core;

namespace OpenRevelare.Gui.Services;

/// <summary>One current-frame unpacked sensor, never a full RGB frame. Clear is non-blocking
/// on the UI thread; an in-flight reader is disposed by its worker after the last use.</summary>
internal sealed class DetailRawCache(Func<long?> availableBytes) : IDisposable
{
    private readonly object _gate = new();
    private RawDecode.WindowReader? _reader;
    private (SourceStamp Source, RawDecode.RawBackend Backend, RawDecode.FbddMode Fbdd)? _key;
    private long _generation, _entryGeneration, _retainedBytes, _opens, _hits;
    private bool _disposed;
    internal long Opens => Interlocked.Read(ref _opens);
    internal long Hits => Interlocked.Read(ref _hits);
    internal long RetainedBytes => Interlocked.Read(ref _retainedBytes);

    internal bool MayRetain(string path)
    {
        long pixels = RawDecode.EstimateDecodePixels(path);
        return pixels > 0 && pixels <= (256L << 20) / 2
            && availableBytes() is >= (1L << 30);
    }

    internal bool MayWarm(string path) => availableBytes() is >= (1536L << 20) && MayRetain(path);

    internal T Use<T>(string path, RawDecode.RawBackend backend, RawDecode.FbddMode fbdd,
        Func<RawDecode.WindowReader, T> read)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var key = (SourceStamp.Capture(path), backend, fbdd);
            long generation = Interlocked.Read(ref _generation);
            if (_key != key || _entryGeneration != generation) Release();
            try
            {
                if (_reader is null)
                {
                    using var trace = RenderTrace.Scope("zoom.raw.open-unpack");
                    _reader = RawDecode.OpenWindowReader(path, backend, fbdd);
                    _key = key;
                    _entryGeneration = generation;
                    _retainedBytes = _reader.UnpackedSensorBytes;
                    Interlocked.Increment(ref _opens);
                    RenderTrace.Count("zoom.raw.miss");
                }
                else { Interlocked.Increment(ref _hits); RenderTrace.Count("zoom.raw.hit"); }
                T value;
                using (RenderTrace.Scope("zoom.raw.windows")) value = read(_reader);
                key.Item1.RequireCurrent();
                return value;
            }
            catch { Release(); throw; }
            finally
            {
                if (_disposed || generation != Interlocked.Read(ref _generation)
                    || _retainedBytes > (256L << 20) || !MayRetain(path)) Release();
            }
        }
    }

    internal void Warm(string path, RawDecode.RawBackend backend, RawDecode.FbddMode fbdd)
    {
        if (MayRetain(path)) Use(path, backend, fbdd, _ => true);
    }

    internal void Clear()
    {
        Interlocked.Increment(ref _generation);
        if (!Monitor.TryEnter(_gate)) return;
        try { Release(); }
        finally { Monitor.Exit(_gate); }
    }

    private void Release()
    {
        _reader?.Dispose();
        _reader = null;
        _key = null;
        Interlocked.Exchange(ref _retainedBytes, 0);
    }

    public void Dispose() { _disposed = true; Clear(); }
}
