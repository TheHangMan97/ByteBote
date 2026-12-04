using System.Diagnostics;

namespace ByteBote.Core;

public enum ConflictMode
{
    /// <summary>Nur fehlende Dateien und Dateien, die in der Sicherung neuer sind.</summary>
    NewerOrMissing,
    /// <summary>Vorhandene Dateien immer überschreiben.</summary>
    Overwrite,
    /// <summary>Vorhandene Dateien nie anfassen.</summary>
    SkipExisting,
}

/// <summary>Ein Kopierauftrag: Ordner (rekursiv) oder einzelne Datei.</summary>
/// <param name="Source">Quellordner bzw. Quelldatei</param>
/// <param name="Destination">Zielordner bzw. vollständiger Zieldateipfad (bei <paramref name="IsSingleFile"/>)</param>
public sealed record CopyJob(string Source, string Destination, PathFilter? Filter = null, bool IsSingleFile = false);

public sealed class CopyStats
{
    public long FilesCopied { get; set; }
    public long BytesCopied { get; set; }
    /// <summary>Ziel war bereits identisch.</summary>
    public long FilesUnchanged { get; set; }
    public long BytesUnchanged { get; set; }
    /// <summary>Ziel existierte und wurde laut Konfliktregel behalten.</summary>
    public long FilesKeptExisting { get; set; }
    /// <summary>Nur in OneDrive (Cloud) vorhanden, nicht lokal.</summary>
    public long FilesCloudOnly { get; set; }
    public long FilesFailed { get; set; }
    public List<string> Errors { get; } = new();
    /// <summary>AppData-Ordner, aus denen nur .pst-Dateien übernommen wurden.</summary>
    public List<string> SkippedProgramData { get; } = new();

    public void AddError(string message)
    {
        FilesFailed++;
        if (Errors.Count < 2000) Errors.Add(message);
    }

    public void Add(CopyStats other)
    {
        FilesCopied += other.FilesCopied;
        BytesCopied += other.BytesCopied;
        FilesUnchanged += other.FilesUnchanged;
        BytesUnchanged += other.BytesUnchanged;
        FilesKeptExisting += other.FilesKeptExisting;
        FilesCloudOnly += other.FilesCloudOnly;
        FilesFailed += other.FilesFailed;
        foreach (var e in other.Errors)
            if (Errors.Count < 2000) Errors.Add(e);
        foreach (var d in other.SkippedProgramData)
            if (SkippedProgramData.Count < 100) SkippedProgramData.Add(d);
    }
}

public sealed class MeasureResult
{
    public long Bytes { get; set; }
    public long Files { get; set; }
    public long LargestFile { get; set; }
    public string? LargestFileName { get; set; }
    public long CloudOnlyFiles { get; set; }
    /// <summary>Gefundene AppData-Ordner, die (bis auf .pst-Dateien) übersprungen werden.</summary>
    public List<string> SkippedProgramData { get; } = new();
}

public readonly record struct CopyProgress(long BytesDone, long BytesTotal, long FilesDone, string? CurrentFile, string? WaitingFor = null);

/// <summary>Ein Laufwerk (meist die externe Festplatte) ist während des Kopierens verschwunden und nicht zurückgekommen.</summary>
public sealed class DriveLostException(string drive, bool isTarget)
    : IOException($"Das Laufwerk {drive} ist nicht mehr erreichbar ({(isTarget ? "Ziel" : "Quelle")}). " +
                  "Wurde die externe Festplatte getrennt oder hat sie kurz die Verbindung verloren?")
{
    public string Drive { get; } = drive;
    public bool IsTarget { get; } = isTarget;
}

/// <summary>
/// Kopiert Dateien mit Fortschrittsanzeige. Gesperrte/unlesbare Dateien werden protokolliert und übersprungen,
/// Verknüpfungen (Junctions/Symlinks) werden nicht verfolgt, reine OneDrive-Cloud-Dateien werden nicht heruntergeladen.
/// </summary>
public sealed class CopyEngine
{
    public const string TempSuffix = ".bytebote-tmp";

    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private static readonly PathFilter StandardFilter = PathFilter.Standard();

    private readonly IProgress<CopyProgress>? _progress;
    private readonly OperationLog? _log;
    private readonly CancellationToken _ct;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly byte[] _buffer = new byte[1 << 20];
    private long _lastReportMs = -10_000;
    private long _bytesDone;
    private long _filesDone;
    private string? _currentFile;

    public long BytesTotal { get; set; }
    public long BytesDone => _bytesDone;

    /// <summary>So lange wird auf ein verschwundenes Laufwerk gewartet, bevor abgebrochen wird.</summary>
    public TimeSpan DriveWaitTimeout { get; set; } = TimeSpan.FromMinutes(2);
    internal TimeSpan DrivePollInterval { get; set; } = TimeSpan.FromSeconds(2);
    /// <summary>Prüft, ob ein Laufwerks-Stammverzeichnis erreichbar ist (für Tests austauschbar).</summary>
    internal Func<string, bool> RootExists { get; set; } = Directory.Exists;

    public CopyEngine(long bytesTotal, IProgress<CopyProgress>? progress, OperationLog? log, CancellationToken ct)
    {
        BytesTotal = bytesTotal;
        _progress = progress;
        _log = log;
        _ct = ct;
    }

    public static bool IsCloudOnly(FileAttributes attributes) =>
        (attributes & (RecallOnDataAccess | RecallOnOpen | FileAttributes.Offline)) != 0;

    /// <summary>Ermittelt Größe und Anzahl der Dateien, die kopiert würden.</summary>
    public static MeasureResult Measure(IEnumerable<CopyJob> jobs, CancellationToken ct)
    {
        var result = new MeasureResult();
        foreach (var job in jobs)
        {
            foreach (var (file, _) in Enumerate(job, null, ct, dir => result.SkippedProgramData.Add(dir)))
            {
                if (IsCloudOnly(file.Attributes))
                {
                    result.CloudOnlyFiles++;
                    continue;
                }
                long len = file.Length;
                result.Files++;
                result.Bytes += len;
                if (len > result.LargestFile)
                {
                    result.LargestFile = len;
                    result.LargestFileName = file.FullName;
                }
            }
        }
        return result;
    }

    /// <summary>Führt die Kopieraufträge aus.</summary>
    public CopyStats Run(IEnumerable<CopyJob> jobs, ConflictMode mode)
    {
        var stats = new CopyStats();
        foreach (var job in jobs)
        {
            _ct.ThrowIfCancellationRequested();
            bool exists = job.IsSingleFile ? File.Exists(job.Source) : Directory.Exists(job.Source);
            if (!exists)
            {
                _log?.Detail($"Nicht vorhanden, übersprungen: {job.Source}");
                continue;
            }

            void OnEnumerateError(string msg)
            {
                // Ordner nicht lesbar, weil die Festplatte weg ist? Dann warten statt Fehler sammeln.
                if (FindLostDrive(job.Source, job.Destination) is { } lost) WaitForDrive(lost.Root, lost.IsTarget);
                stats.AddError(msg);
                _log?.Warn(msg);
            }

            void OnProgramDataSkipped(string dir)
            {
                if (stats.SkippedProgramData.Count < 100) stats.SkippedProgramData.Add(dir);
                _log?.Info($"AppData-Ordner übersprungen (nur .pst-Dateien daraus werden gesichert): {dir}");
            }

            foreach (var (file, relative) in Enumerate(job, OnEnumerateError, _ct, OnProgramDataSkipped))
            {
                string dest = job.IsSingleFile ? job.Destination : Path.Combine(job.Destination, relative);
                ProcessFile(file, dest, mode, stats);
            }
        }
        Report(force: true);
        return stats;
    }

    internal static IEnumerable<(FileInfo File, string Relative)> Enumerate(CopyJob job, Action<string>? onError, CancellationToken ct,
        Action<string>? onProgramDataSkipped = null)
    {
        if (job.IsSingleFile)
        {
            var single = new FileInfo(job.Source);
            if (single.Exists) yield return (single, single.Name);
            yield break;
        }

        var root = new DirectoryInfo(job.Source);
        if (!root.Exists) yield break;

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = false,
            AttributesToSkip = 0,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
        };
        bool skipProgramData = job.Filter?.SkipProgramData == true;
        var stack = new Stack<(DirectoryInfo Dir, string Relative, bool InProgramData)>();
        stack.Push((root, "", false));

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, rel, inProgramData) = stack.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = dir.EnumerateFileSystemInfos("*", options).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                onError?.Invoke($"Ordner nicht lesbar: {dir.FullName} ({ex.Message})");
                continue;
            }

            // Unterordner in umgekehrter Reihenfolge auf den Stack, damit alphabetisch abgearbeitet wird
            var subDirs = new List<(DirectoryInfo, string, bool)>();
            foreach (var entry in entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
            {
                string childRel = rel.Length == 0 ? entry.Name : Path.Combine(rel, entry.Name);
                if (entry is DirectoryInfo d)
                {
                    if (IsLink(d)) continue;
                    if (job.Filter != null && job.Filter.IsDirExcluded(d.Name)) continue;
                    bool childInProgramData = inProgramData;
                    if (inProgramData)
                    {
                        if (PathFilter.IsProgramDataCacheDir(d.Name)) continue;
                    }
                    else if (skipProgramData && PathFilter.IsProgramDataDir(d.Name))
                    {
                        childInProgramData = true;
                        onProgramDataSkipped?.Invoke(d.FullName);
                    }
                    subDirs.Add((d, childRel, childInProgramData));
                }
                else if (entry is FileInfo f)
                {
                    if (inProgramData && !PathFilter.KeepFromProgramData(f.Name)) continue;
                    if (StandardFilter.IsFileExcluded(f.Name)) continue;
                    if (job.Filter != null && job.Filter.IsFileExcluded(f.Name)) continue;
                    if (IsLink(f)) continue;
                    yield return (f, childRel);
                }
            }
            for (int i = subDirs.Count - 1; i >= 0; i--) stack.Push(subDirs[i]);
        }
    }

    /// <summary>Echte Verknüpfungen (Junction, Symlink) – aber NICHT OneDrive-Platzhalter, die auch Reparse-Points sind.</summary>
    private static bool IsLink(FileSystemInfo info)
    {
        if ((info.Attributes & FileAttributes.ReparsePoint) == 0) return false;
        try
        {
            return info.LinkTarget != null;
        }
        catch
        {
            return true;
        }
    }

    private void ProcessFile(FileInfo src, string dest, ConflictMode mode, CopyStats stats)
    {
        _ct.ThrowIfCancellationRequested();
        if (IsCloudOnly(src.Attributes))
        {
            stats.FilesCloudOnly++;
            _log?.Detail($"Nur in OneDrive/Cloud, nicht kopiert: {src.FullName}");
            return;
        }

        long length = src.Length;
        _currentFile = src.FullName;
        for (int attempt = 0; ; attempt++)
        {
            long written = 0;
            try
            {
                var existing = new FileInfo(dest);
                if (existing.Exists)
                {
                    bool same = existing.Length == length &&
                                Math.Abs((existing.LastWriteTimeUtc - src.LastWriteTimeUtc).TotalSeconds) <= 2;
                    if (same)
                    {
                        stats.FilesUnchanged++;
                        stats.BytesUnchanged += length;
                        Advance(length);
                        return;
                    }
                    bool keep = mode == ConflictMode.SkipExisting ||
                                (mode == ConflictMode.NewerOrMissing && src.LastWriteTimeUtc <= existing.LastWriteTimeUtc.AddSeconds(2));
                    if (keep)
                    {
                        stats.FilesKeptExisting++;
                        _log?.Detail($"Vorhandene Datei behalten: {dest}");
                        Advance(length);
                        return;
                    }
                }

                CopyFileCore(src, dest, ref written);
                stats.FilesCopied++;
                stats.BytesCopied += written;
                _filesDone++;
                Advance(length - written); // falls sich die Datei während des Kopierens geändert hat
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not DriveLostException)
            {
                // Ist die Festplatte weg? Dann warten, bis sie wieder da ist, und die Datei erneut versuchen.
                if (attempt < 3 && FindLostDrive(src.FullName, dest) is { } lost)
                {
                    Advance(-written);
                    WaitForDrive(lost.Root, lost.IsTarget);
                    continue;
                }
                stats.AddError($"{src.FullName}: {ex.Message}");
                _log?.Warn($"Nicht kopiert: {src.FullName} – {ex.Message}");
                Advance(length - written);
                return;
            }
        }
    }

    /// <summary>Gibt das Laufwerk zurück, das nicht mehr erreichbar ist (Quelle oder Ziel), sonst null.</summary>
    private (string Root, bool IsTarget)? FindLostDrive(string source, string destination)
    {
        string? destRoot = SafeRoot(destination);
        if (destRoot != null && !RootExists(destRoot)) return (destRoot, true);
        string? srcRoot = SafeRoot(source);
        if (srcRoot != null && !RootExists(srcRoot)) return (srcRoot, false);
        return null;

        static string? SafeRoot(string path)
        {
            try { return Path.GetPathRoot(Path.GetFullPath(path)); } catch { return null; }
        }
    }

    /// <summary>Wartet, bis das Laufwerk wieder auftaucht – oder wirft <see cref="DriveLostException"/>.</summary>
    private void WaitForDrive(string root, bool isTarget)
    {
        _log?.Warn($"Laufwerk {root} ist nicht mehr erreichbar – warte bis zu {Format.Duration(DriveWaitTimeout)}, ob es zurückkommt …");
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < DriveWaitTimeout)
        {
            _progress?.Report(new CopyProgress(_bytesDone, Math.Max(BytesTotal, _bytesDone), _filesDone, _currentFile, root));
            if (_ct.WaitHandle.WaitOne(DrivePollInterval)) _ct.ThrowIfCancellationRequested();
            if (RootExists(root))
            {
                // Windows braucht nach dem Wiederverbinden oft einen Moment, bis Schreiben klappt
                if (_ct.WaitHandle.WaitOne(DrivePollInterval)) _ct.ThrowIfCancellationRequested();
                _log?.Info($"Laufwerk {root} ist wieder da – es geht weiter.");
                Report(force: true);
                return;
            }
        }
        throw new DriveLostException(root, isTarget);
    }

    private void CopyFileCore(FileInfo src, string dest, ref long written)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        string temp = dest + TempSuffix;
        try
        {
            using (var input = new FileStream(src.FullName, FileMode.Open, FileAccess.Read,
                       FileShare.ReadWrite | FileShare.Delete, 0, FileOptions.SequentialScan))
            using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 0, FileOptions.SequentialScan))
            {
                int n;
                while ((n = input.Read(_buffer, 0, _buffer.Length)) > 0)
                {
                    _ct.ThrowIfCancellationRequested();
                    output.Write(_buffer, 0, n);
                    written += n;
                    Advance(n);
                }
            }

            if (File.Exists(dest))
            {
                var attr = File.GetAttributes(dest);
                if ((attr & FileAttributes.ReadOnly) != 0) File.SetAttributes(dest, attr & ~FileAttributes.ReadOnly);
            }
            File.Move(temp, dest, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch { /* egal */ }
            throw;
        }

        try
        {
            File.SetCreationTimeUtc(dest, src.CreationTimeUtc);
            File.SetLastWriteTimeUtc(dest, src.LastWriteTimeUtc);
            var keep = src.Attributes & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System);
            if (keep != 0) File.SetAttributes(dest, keep | FileAttributes.Archive);
        }
        catch (Exception ex)
        {
            _log?.Detail($"Zeitstempel/Attribute nicht übernommen: {dest} ({ex.Message})");
        }
    }

    private void Advance(long bytes)
    {
        _bytesDone += bytes;
        Report(force: false);
    }

    private void Report(bool force)
    {
        long now = _clock.ElapsedMilliseconds;
        if (!force && now - _lastReportMs < 150) return;
        _lastReportMs = now;
        _progress?.Report(new CopyProgress(_bytesDone, Math.Max(BytesTotal, _bytesDone), _filesDone, _currentFile));
    }
}
