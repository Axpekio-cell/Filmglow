namespace OpenRevelare.Gui.Services;

/// <summary>Waits for Panasonic RAW files to finish writing before offering them for ingest.</summary>
internal sealed class LumixCaptureFolder
{
    private readonly record struct Stamp(long Length, DateTime ModifiedUtc);
    private readonly record struct Candidate(Stamp Stamp, DateTime FirstSeenUtc);
    private readonly Dictionary<string, Stamp> _baseline;
    private readonly Dictionary<string, Candidate> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _imported = new(StringComparer.Ordinal);

    internal LumixCaptureFolder(string folder)
    {
        Folder = Path.GetFullPath(folder);
        _baseline = ReadFiles();
    }

    internal string Folder { get; }

    internal string[] Poll(DateTime nowUtc)
    {
        Dictionary<string, Stamp> files = ReadFiles();
        foreach (string removed in _pending.Keys.Where(path => !files.ContainsKey(path)).ToArray())
            _pending.Remove(removed);

        var ready = new List<string>();
        foreach ((string path, Stamp stamp) in files)
        {
            if (stamp.Length == 0 || _imported.Contains(path)
                || (_baseline.TryGetValue(path, out Stamp original) && original == stamp))
            {
                _pending.Remove(path);
                continue;
            }

            if (!_pending.TryGetValue(path, out Candidate candidate) || candidate.Stamp != stamp)
                _pending[path] = new Candidate(stamp, nowUtc);
            else if (nowUtc - candidate.FirstSeenUtc >= TimeSpan.FromSeconds(2))
                ready.Add(path);
        }

        return ready.OrderBy(path => files[path].ModifiedUtc).ThenBy(path => path, StringComparer.Ordinal).ToArray();
    }

    internal void MarkImported(string path)
    {
        _imported.Add(path);
        _pending.Remove(path);
    }

    private Dictionary<string, Stamp> ReadFiles()
    {
        var result = new Dictionary<string, Stamp>(StringComparer.Ordinal);
        foreach (string path in Directory.EnumerateFiles(Folder))
        {
            if (!Path.GetExtension(path).Equals(".rw2", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(path).StartsWith('.')) continue;
            try
            {
                var file = new FileInfo(path);
                if (file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    result[path] = new Stamp(file.Length, file.LastWriteTimeUtc);
            }
            catch (FileNotFoundException) { }
        }
        return result;
    }
}
