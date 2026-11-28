namespace ByteBote.Core.Items;

public static class Categories
{
    public const string Files = "Persönliche Dateien";
    public const string Browser = "Browser";
    public const string Mail = "E-Mail";
    public const string System = "Windows & Programme";
    public const string Custom = "Weitere Ordner";

    public static readonly string[] Order = [Files, Custom, Browser, Mail, System];
}

/// <summary>Ein übertragbarer Bereich (z. B. "Dokumente", "Google Chrome", "WLAN").</summary>
public abstract class MigrationItem
{
    public abstract string Id { get; }
    public abstract string Title { get; }
    public abstract string Category { get; }
    public virtual string Description => "";
    /// <summary>Wichtiger Hinweis (wird gelb angezeigt).</summary>
    public virtual string? Hint => null;
    public virtual bool DefaultSelected => true;
    /// <summary>Programme, die vorher geschlossen sein müssen.</summary>
    public virtual IReadOnlyList<string> ProcessNames => [];
    /// <summary>Fest vorgegebene Konfliktregel beim Wiederherstellen (z. B. Browserprofile komplett ersetzen).</summary>
    public virtual ConflictMode? ForcedRestoreMode => null;
    /// <summary>Kopiert keine nennenswerte Datenmenge (z. B. WLAN-Profile).</summary>
    public virtual bool IsSmall => false;

    public virtual bool IsAvailable(UserProfile profile) => true;

    public virtual IEnumerable<CopyJob> GetBackupJobs(UserProfile profile, string backupRoot) => [];
    /// <summary>Zusätzliche Schritte vor dem Kopieren (Export o. Ä.).</summary>
    public virtual Task BackupExtraAsync(BackupContext ctx, ItemResult result, CancellationToken ct) => Task.CompletedTask;
    public virtual Dictionary<string, string> GetManifestData() => new();

    public virtual Task BeforeRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct) => Task.CompletedTask;
    public virtual IEnumerable<CopyJob> GetRestoreJobs(RestoreContext ctx) => [];
    public virtual Task AfterRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Benennt einen vorhandenen (nicht leeren) Ordner um, damit er sauber ersetzt werden kann.</summary>
    protected static void MoveAside(string directory, ItemResult result, OperationLog log)
    {
        if (!Directory.Exists(directory) || !Directory.EnumerateFileSystemEntries(directory).Any()) return;
        string aside = directory.TrimEnd('\\', '/') + ".vor-ByteBote-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        try
        {
            Directory.Move(directory, aside);
        }
        catch (IOException ex)
        {
            throw new IOException($"Der Ordner „{directory}“ ist in Benutzung. Ist das Programm noch geöffnet? ({ex.Message})", ex);
        }
        result.Notes.Add($"Bisherige Daten auf dem neuen PC wurden aufgehoben unter: {aside}");
        log.Info($"Vorhandene Daten verschoben nach {aside}");
    }

    /// <summary>Kopiert alle Dateien eines Ordners (nicht rekursiv) – für kleine Zusatzdateien.</summary>
    protected static int CopyFlat(string sourceDir, string targetDir, string pattern = "*")
    {
        if (!Directory.Exists(sourceDir)) return 0;
        int n = 0;
        foreach (var file in Directory.GetFiles(sourceDir, pattern))
        {
            Directory.CreateDirectory(targetDir);
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
            n++;
        }
        return n;
    }
}
