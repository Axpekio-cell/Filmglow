using OpenRevelare.Core;
using OpenRevelare.Gui.Services;
using Xunit;

namespace OpenRevelare.Tests;

public sealed class DetailRawCacheTests
{
    [Fact]
    public void Warm_windows_reuse_one_unpack_and_keep_the_same_full_quality_pixels()
    {
        string path = Source();
        try
        {
            using var cache = new DetailRawCache(() => 4L << 30);
            var first = cache.Use(path, RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Off,
                r => r.Read(100, 100, 200, 160));
            var second = cache.Use(path, RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Off,
                r => r.Read(100, 100, 200, 160));
            Assert.Equal(first.Data, second.Data);
            Assert.Equal(1, cache.Opens);
            Assert.Equal(1, cache.Hits);
            Assert.InRange(cache.RetainedBytes, 1, 256L << 20);
            cache.Clear();
            Assert.Equal(0, cache.RetainedBytes);
            var fresh = cache.Use(path, RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Off,
                r => r.Read(100, 100, 200, 160));
            Assert.Equal(first.Data, fresh.Data);
            Assert.Equal(2, cache.Opens);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Memory_pressure_and_a_failed_read_release_the_sensor()
    {
        string path = Source();
        try
        {
            long free = 4L << 30;
            using var cache = new DetailRawCache(() => free);
            cache.Warm(path, RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Off);
            free = 512L << 20;
            cache.Use(path, RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Off, _ => true);
            Assert.Equal(0, cache.RetainedBytes);
            free = 4L << 30;
            Assert.Throws<InvalidOperationException>(() => cache.Use<bool>(path,
                RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Off, _ => throw new InvalidOperationException()));
            Assert.Equal(0, cache.RetainedBytes);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Clear_never_blocks_the_UI_and_defers_disposal_of_an_active_reader()
    {
        string path = Source();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        try
        {
            using var cache = new DetailRawCache(() => 4L << 30);
            var active = Task.Run(() => cache.Use(path, RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Off, reader =>
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                return reader.Read(100, 100, 200, 160);
            }));
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
            try
            {
                var cleared = Task.Run(cache.Clear);
                Assert.Same(cleared, await Task.WhenAny(cleared, Task.Delay(1000)));
            }
            finally { release.Set(); }
            await active;
            Assert.Equal(0, cache.RetainedBytes);
        }
        finally { release.Set(); File.Delete(path); }
    }

    [Fact]
    public void A_source_replacement_or_decoder_setting_change_reopens_the_sensor()
    {
        string path = Source();
        try
        {
            using var cache = new DetailRawCache(() => 4L << 30);
            cache.Warm(path, RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Off);
            cache.Warm(path, RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Light);
            Assert.Equal(2, cache.Opens);
            LibRawRuntimeTests.WriteBayerDng(path, 1032, 778, textured: true, blackLevel: 37);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
            cache.Warm(path, RawDecode.RawBackend.LibRaw, RawDecode.FbddMode.Light);
            Assert.Equal(3, cache.Opens);
        }
        finally { File.Delete(path); }
    }

    private static string Source()
    {
        string path = Path.Combine(TestDataIsolation.Root, $"detail-cache-{Guid.NewGuid():N}.dng");
        LibRawRuntimeTests.WriteBayerDng(path, 1032, 778, textured: true, blackLevel: 17);
        return path;
    }
}
