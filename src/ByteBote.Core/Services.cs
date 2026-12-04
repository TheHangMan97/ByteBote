using System.Reflection;
using ByteBote.Core.Items;

namespace ByteBote.Core;

public static class AppInfo
{
    public const string RepositoryUrl = "https://github.com/TheHangMan97/bytebote";

    public static string Version
    {
        get
        {
            var v = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 0, 0);
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }
}

/// <summary>Leitet den Kopierfortschritt mit Schritt-Informationen weiter.</summary>
internal sealed class StepProgress(IProgress<OperationProgress> target) : IProgress<CopyProgress>
{
    private int _step, _count;
    private string _title = "";
    private CopyProgress _last;

    public void SetStep(int step, int count, string title)
    {
        _step = step;
        _count = count;
        _title = title;
        target.Report(new OperationProgress(_step, _count, _title, _last with { CurrentFile = null, WaitingFor = null }));
    }

    public void Report(CopyProgress value)
    {
        _last = value;
        target.Report(new OperationProgress(_step, _count, _title, value));
    }
}

public static class BackupService
{
    public static Task<OperationResult> RunAsync(UserProfile profile, string backupRoot, IReadOnlyList<MigrationItem> items,
        long estimatedBytes, IProgress<OperationProgress> progress, IProgress<string> uiLog, CancellationToken ct) =>
        Task.Run(() => RunCoreAsync(profile, backupRoot, items, estimatedBytes, progress, uiLog, ct), CancellationToken.None);

    private static async Task<OperationResult> RunCoreAsync(UserProfile profile, string backupRoot, IReadOnlyList<MigrationItem> items,
        long estimatedBytes, IProgress<OperationProgress> progress, IProgress<string> uiLog, CancellationToken ct)
    {
        Directory.CreateDirectory(backupRoot);
        var result = new OperationResult { IsRestore = false, BackupRoot = backupRoot };
        using var log = new OperationLog(Path.Combine(backupRoot, "Protokoll_Sicherung.txt"), uiLog);
        result.LogPath = log.FilePath;

        // Unvollständige Sicherung im selben Ordner? Dann fortsetzen – bereits kopierte Dateien werden übersprungen.
        var manifest = TryLoadManifest(backupRoot);
        bool resumed = manifest != null;
        manifest ??= new BackupManifest
        {
            CreatedAt = DateTime.Now,
            ComputerName = Environment.MachineName,
            UserName = profile.UserName,
            ProfilePath = profile.ProfilePath,
        };
        manifest.ToolVersion = AppInfo.Version;
        manifest.WindowsVersion = SystemHelper.WindowsVersion();
        manifest.Complete = false;
        manifest.Save(backupRoot);
        WriteReadme(backupRoot);

        log.Info(resumed
            ? $"Setze unvollständige Sicherung vom {manifest.CreatedAt:dd.MM.yyyy HH:mm} fort ({backupRoot}). Bereits gesicherte Dateien werden übersprungen."
            : $"Sicherung von PC „{manifest.ComputerName}“, Benutzer „{profile.UserName}“ nach {backupRoot}");
        var ctx = new BackupContext { Profile = profile, BackupRoot = backupRoot, Log = log, Manifest = manifest };
        var steps = new StepProgress(progress);
        var engine = new CopyEngine(estimatedBytes, steps, log, ct);

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var r = new ItemResult { Title = item.Title };
            result.Items.Add(r);
            steps.SetStep(i + 1, items.Count, item.Title);
            log.Info($"── {item.Title} ──");
            try
            {
                await item.BackupExtraAsync(ctx, r, ct);
                var jobs = item.GetBackupJobs(profile, backupRoot).ToList();
                if (jobs.Count > 0) r.Stats = engine.Run(jobs, ConflictMode.Overwrite);
                var skipped = r.Stats.SkippedProgramData;
                if (skipped.Count > 0)
                    r.Notes.Add("AppData-Ordner übersprungen (Programmreste und Caches – nur Outlook-Datendateien .pst daraus gesichert): " +
                                string.Join(", ", skipped.Take(5)) + (skipped.Count > 5 ? $" und {skipped.Count - 5} weitere" : ""));
            }
            catch (OperationCanceledException)
            {
                r.Cancelled = true;
                result.Cancelled = true;
            }
            catch (DriveLostException ex)
            {
                r.Cancelled = true;
                result.Cancelled = true;
                result.AbortReason = ex.Message;
                log.Error(ex.Message);
            }
            catch (Exception ex)
            {
                r.Failed = true;
                r.Problems.Add(ex.Message);
                log.Error($"{item.Title}: {ex.Message}");
            }

            LogSummary(log, r);
            manifest.Items.RemoveAll(m => m.Id == item.Id);
            manifest.Items.Add(new ManifestItem
            {
                Id = item.Id,
                Title = item.Title,
                SizeBytes = r.Stats.BytesCopied + r.Stats.BytesUnchanged,
                FileCount = r.Stats.FilesCopied + r.Stats.FilesUnchanged,
                Complete = !r.Cancelled && !r.Failed,
                Data = item.GetManifestData(),
            });
            TrySave(manifest, backupRoot, log);
            if (result.Cancelled) break;
        }

        manifest.Complete = !result.Cancelled;
        TrySave(manifest, backupRoot, log);
        result.Finished = DateTime.Now;
        log.Info(result.AbortReason != null
            ? "Sicherung unterbrochen. Externe Festplatte wieder anschließen und ByteBote erneut starten – die Sicherung kann dann fortgesetzt werden."
            : result.Cancelled ? "Sicherung abgebrochen." : $"Sicherung abgeschlossen: {Format.Bytes(result.BytesCopied)} in {Format.Duration(result.Finished - result.Started)}.");
        result.ReportPath = ReportWriter.Write(result, manifest, Path.Combine(backupRoot, "Bericht_Sicherung.html"));
        return result;
    }

    private static BackupManifest? TryLoadManifest(string backupRoot)
    {
        string file = Path.Combine(backupRoot, BackupManifest.FileName);
        try { return File.Exists(file) ? BackupManifest.Load(file) : null; }
        catch { return null; }
    }

    private static void TrySave(BackupManifest manifest, string backupRoot, OperationLog log)
    {
        try
        {
            manifest.Save(backupRoot);
        }
        catch (Exception ex)
        {
            log.Warn($"Sicherungsbeschreibung konnte nicht gespeichert werden: {ex.Message}");
        }
    }

    /// <summary>Unvollständige Sicherung desselben PCs/Benutzers auf dem Ziel (zum Fortsetzen).</summary>
    public static (string Root, BackupManifest Manifest)? FindResumable(string target, string computerName, string userName) =>
        RestoreService.FindBackups([target])
            .Where(b => !b.Manifest.Complete &&
                        b.Manifest.ComputerName.Equals(computerName, StringComparison.OrdinalIgnoreCase) &&
                        b.Manifest.UserName.Equals(userName, StringComparison.OrdinalIgnoreCase))
            .Select(b => ((string, BackupManifest)?)b)
            .FirstOrDefault();

    private static void WriteReadme(string root)
    {
        try
        {
            File.WriteAllText(Path.Combine(root, "LIESMICH.txt"),
                $"""
                Sicherung erstellt mit ByteBote {AppInfo.Version}
                {AppInfo.RepositoryUrl}

                So geht es weiter:
                  1. Diese Festplatte an den neuen PC anschließen.
                  2. ByteBote.exe starten und „Neuen PC einrichten“ wählen.

                Inhalt:
                  Dateien\      Desktop, Dokumente, Bilder … (normale Dateien, auch direkt nutzbar)
                  Browser\      Browserprofile und Lesezeichen (HTML)
                  Mail\         Outlook-PST-Dateien, Signaturen, Thunderbird
                  WLAN\         WLAN-Profile – ACHTUNG: enthalten Passwörter im Klartext!
                  Programme\    Liste der installierten Programme
                  Extras\       Hintergrundbild, Druckerliste

                Nach erfolgreichem Umzug sollte diese Sicherung sicher aufbewahrt oder gelöscht werden.
                """);
        }
        catch { /* nicht wichtig */ }
    }

    internal static void LogSummary(OperationLog log, ItemResult r)
    {
        foreach (var note in r.Notes) log.Info("  " + note);
        foreach (var p in r.Problems) log.Warn("  " + p);
        var s = r.Stats;
        if (s.FilesCopied + s.FilesUnchanged + s.FilesKeptExisting + s.FilesFailed > 0)
        {
            log.Info($"  {Format.Number(s.FilesCopied)} Dateien kopiert ({Format.Bytes(s.BytesCopied)})" +
                     (s.FilesUnchanged > 0 ? $", {Format.Number(s.FilesUnchanged)} unverändert" : "") +
                     (s.FilesKeptExisting > 0 ? $", {Format.Number(s.FilesKeptExisting)} vorhandene behalten" : "") +
                     (s.FilesFailed > 0 ? $", {Format.Number(s.FilesFailed)} Fehler" : ""));
        }
        if (s.FilesCloudOnly > 0)
            log.Info($"  {Format.Number(s.FilesCloudOnly)} Dateien liegen nur in OneDrive (Cloud) und wurden nicht kopiert.");
    }
}

public static class RestoreService
{
    public static Task<OperationResult> RunAsync(UserProfile profile, string backupRoot, BackupManifest manifest,
        IReadOnlyList<MigrationItem> items, ConflictMode mode, IProgress<OperationProgress> progress, IProgress<string> uiLog, CancellationToken ct) =>
        Task.Run(() => RunCoreAsync(profile, backupRoot, manifest, items, mode, progress, uiLog, ct), CancellationToken.None);

    private static async Task<OperationResult> RunCoreAsync(UserProfile profile, string backupRoot, BackupManifest manifest,
        IReadOnlyList<MigrationItem> items, ConflictMode mode, IProgress<OperationProgress> progress, IProgress<string> uiLog, CancellationToken ct)
    {
        var result = new OperationResult { IsRestore = true, BackupRoot = backupRoot };
        string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm");
        string reportDir = IsWritable(backupRoot) ? backupRoot : Path.Combine(Path.GetTempPath(), "ByteBote");
        using var log = new OperationLog(Path.Combine(reportDir, $"Protokoll_Wiederherstellung_{stamp}.txt"), uiLog);
        result.LogPath = log.FilePath;

        var ctx = new RestoreContext { Profile = profile, BackupRoot = backupRoot, Log = log, Manifest = manifest, ConflictMode = mode };
        result.ExtraFolder = ctx.ExtraFolder;
        log.Info($"Wiederherstellung der Sicherung von „{manifest.ComputerName}“ ({manifest.CreatedAt:dd.MM.yyyy HH:mm}) für Benutzer „{profile.UserName}“");

        long total = items.Sum(i => manifest.Items.FirstOrDefault(m => m.Id == i.Id)?.SizeBytes ?? 0);
        var steps = new StepProgress(progress);
        var engine = new CopyEngine(total, steps, log, ct);

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var r = new ItemResult { Title = item.Title };
            result.Items.Add(r);
            steps.SetStep(i + 1, items.Count, item.Title);
            log.Info($"── {item.Title} ──");
            try
            {
                await item.BeforeRestoreAsync(ctx, r, ct);
                var jobs = item.GetRestoreJobs(ctx).ToList();
                if (jobs.Count > 0) r.Stats = engine.Run(jobs, item.ForcedRestoreMode ?? mode);
                await item.AfterRestoreAsync(ctx, r, ct);
            }
            catch (OperationCanceledException)
            {
                r.Cancelled = true;
                result.Cancelled = true;
            }
            catch (DriveLostException ex)
            {
                r.Cancelled = true;
                result.Cancelled = true;
                result.AbortReason = ex.Message;
                log.Error(ex.Message);
            }
            catch (Exception ex)
            {
                r.Failed = true;
                r.Problems.Add(ex.Message);
                log.Error($"{item.Title}: {ex.Message}");
            }
            BackupService.LogSummary(log, r);
            if (result.Cancelled) break;
        }

        result.Finished = DateTime.Now;
        log.Info(result.Cancelled ? "Wiederherstellung abgebrochen." : $"Wiederherstellung abgeschlossen: {Format.Bytes(result.BytesCopied)} in {Format.Duration(result.Finished - result.Started)}.");
        result.ReportPath = ReportWriter.Write(result, manifest, Path.Combine(reportDir, $"Bericht_Wiederherstellung_{stamp}.html"));
        return result;
    }

    private static bool IsWritable(string dir)
    {
        try
        {
            string probe = Path.Combine(dir, ".bytebote-schreibtest");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Sucht Sicherungen auf allen Laufwerken (Ordner "ByteBote").</summary>
    public static List<(string Root, BackupManifest Manifest)> FindBackups(IEnumerable<string> searchRoots)
    {
        var found = new List<(string, BackupManifest)>();
        foreach (var root in searchRoots)
        {
            try
            {
                string direct = Path.Combine(root, BackupManifest.FileName);
                if (File.Exists(direct))
                {
                    TryAdd(root);
                    continue;
                }
                foreach (var baseDir in new[] { Path.Combine(root, BackupManifest.RootFolderName), root })
                {
                    if (!Directory.Exists(baseDir)) continue;
                    foreach (var dir in Directory.GetDirectories(baseDir))
                        if (File.Exists(Path.Combine(dir, BackupManifest.FileName))) TryAdd(dir);
                }
            }
            catch { /* Laufwerk nicht lesbar */ }
        }
        return found
            .DistinctBy(f => Path.GetFullPath(f.Item1).TrimEnd('\\', '/'), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(f => f.Item2.CreatedAt)
            .ToList();

        void TryAdd(string dir)
        {
            try { found.Add((dir, BackupManifest.Load(Path.Combine(dir, BackupManifest.FileName)))); }
            catch { /* defekte Beschreibung ignorieren */ }
        }
    }
}
