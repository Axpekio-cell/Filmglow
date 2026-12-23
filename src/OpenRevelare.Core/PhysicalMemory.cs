using System.Runtime.InteropServices;

namespace OpenRevelare.Core;

/// <summary>
/// How much physical memory the machine actually has FREE right now.
///
/// Distinct from <c>GC.GetGCMemoryInfo().TotalAvailableMemoryBytes</c>, which reports the
/// ceiling this process is allowed to reach (total RAM, or the container limit) and never
/// moves. Sizing decode concurrency off that number assumes the whole machine is ours: it
/// picks the same three slots whether the user has 40 GB free or is running a browser, a
/// game and Lightroom and has 3 GB left. What matters for "can I afford another 1.2 GB
/// decode right now" is the free figure, and only the OS knows it.
///
/// All three desktop platforms now answer. Callers must still treat
/// <see cref="TryGetAvailableBytes"/> returning false as "assume the old total-based rule",
/// since every probe is allowed to fail.
/// </summary>
public static class PhysicalMemory
{
    /// <summary>Free physical memory in bytes, or false when this platform cannot say.</summary>
    public static bool TryGetAvailableBytes(out long bytes)
    {
        bytes = 0;
        try
        {
            bool found = OperatingSystem.IsWindows() ? TryWindows(out bytes)
                : OperatingSystem.IsLinux() ? TryLinux(out bytes)
                : OperatingSystem.IsMacOS() && TryMacOS(out bytes);
            if (!found) return false;
            // The host's MemAvailable can exceed a container/process memory allowance.
            long limit = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (limit > 0) bytes = Math.Min(bytes, Math.Max(0, limit - Environment.WorkingSet));
            return true;
        }
        catch
        {
            // A memory probe must never be the thing that breaks an import.
        }
        return false;
    }

    /// <summary>Total physical memory (or the container's cap) — always available.</summary>
    public static long TotalBytes()
    {
        long total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return total > 0 ? total : 8L << 30;   // unknown → assume a small machine
    }

    // ── Windows ──────────────────────────────────────────────────────────────────
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    private static bool TryWindows(out long bytes)
    {
        var s = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref s)) { bytes = 0; return false; }
        bytes = (long)s.ullAvailPhys;
        return bytes > 0;
    }

    // ── Linux ────────────────────────────────────────────────────────────────────
    /// <summary>
    /// /proc/meminfo's MemAvailable — the kernel's own estimate of what a new allocation can
    /// get without swapping. Deliberately NOT MemFree, which excludes reclaimable page cache
    /// and would read as "almost nothing free" on any machine that has been up a while.
    /// </summary>
    private static bool TryLinux(out long bytes)
    {
        bytes = 0;
        foreach (string line in File.ReadLines("/proc/meminfo"))
        {
            if (!line.StartsWith("MemAvailable:", StringComparison.Ordinal)) continue;
            string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && long.TryParse(parts[1], out long kb))
            {
                bytes = kb * 1024;
                return bytes > 0;
            }
            break;
        }
        return false;
    }

    // ── macOS ────────────────────────────────────────────────────────────────────
    // HOST_VM_INFO64 revision 1 in the Darwin SDK. Using one snapshot also works on Macs
    // where sysctl exposes the free count but not the file-backed page count.
    [StructLayout(LayoutKind.Explicit, Size = 152)]
    private struct VmStatistics
    {
        [FieldOffset(0)] public uint Free;
        [FieldOffset(88)] public uint Purgeable;
        [FieldOffset(136)] public uint External;
    }

    [DllImport("libSystem.B.dylib")]
    private static extern uint mach_host_self();
    [DllImport("libSystem.B.dylib")]
    private static extern int host_statistics64(uint host, int flavor, out VmStatistics stats, ref uint count);
    // Keep a single send right for the process lifetime.
    private static readonly Lazy<uint> HostPort = new(mach_host_self);

    private static bool TryMacOS(out long bytes)
    {
        bytes = 0;
        uint count = (uint)Marshal.SizeOf<VmStatistics>() / sizeof(uint);
        if (host_statistics64(HostPort.Value, 4, out var stats, ref count) != 0 || count <= 34) return false;
        // Free already includes speculative pages. Discount and avoid summing overlapping
        // reclaimable pools: this is a scheduling budget, not a swap allowance.
        long pages = stats.Free + (long)Math.Max(stats.Purgeable, stats.External) / 2;
        bytes = checked(pages * Environment.SystemPageSize);
        return true;
    }
}
