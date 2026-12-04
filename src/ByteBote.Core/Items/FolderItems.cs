namespace ByteBote.Core.Items;

/// <summary>Gemeinsame Basis für Ordner, die als normale Dateien gesichert werden.</summary>
public abstract class FolderItem : MigrationItem
{
    /// <summary>AppData-Unterordner (z. B. alte Profilkopien) überspringen – nur .pst-Dateien daraus mitnehmen.</summary>
    public bool SkipProgramData { get; set; } = true;

    protected PathFilter? BackupFilter => SkipProgramData ? new PathFilter { SkipProgramData = true } : null;
}

/// <summary>Ein Windows-Benutzerordner (Desktop, Dokumente …).</summary>
public sealed class KnownFolderItem : FolderItem
{
    private readonly KnownFolder _folder;
    private readonly string _subFolder;

    private KnownFolderItem(KnownFolder folder, string id, string title, string subFolder, string description)
    {
        _folder = folder;
        Id = id;
        Title = title;
        _subFolder = subFolder;
        Description = description;
    }

    public override string Id { get; }
    public override string Title { get; }
    public override string Description { get; }
    public override string Category => Categories.Files;

    public static IEnumerable<KnownFolderItem> CreateAll() =>
    [
        new(KnownFolder.Desktop, "folder.desktop", "Desktop", "Desktop", "Alle Dateien und Verknüpfungen auf dem Desktop"),
        new(KnownFolder.Documents, "folder.documents", "Dokumente", "Dokumente", "Briefe, Office-Dateien, PDFs …"),
        new(KnownFolder.Pictures, "folder.pictures", "Bilder", "Bilder", "Fotos und Bilder"),
        new(KnownFolder.Music, "folder.music", "Musik", "Musik", "Musiksammlung"),
        new(KnownFolder.Videos, "folder.videos", "Videos", "Videos", "Eigene Videos"),
        new(KnownFolder.Downloads, "folder.downloads", "Downloads", "Downloads", "Heruntergeladene Dateien (oft viele alte Installationsdateien)"),
    ];

    public override IEnumerable<CopyJob> GetBackupJobs(UserProfile profile, string backupRoot)
    {
        yield return new CopyJob(profile.GetFolder(_folder), Path.Combine(backupRoot, "Dateien", _subFolder), BackupFilter);
    }

    public override IEnumerable<CopyJob> GetRestoreJobs(RestoreContext ctx)
    {
        yield return new CopyJob(Path.Combine(ctx.BackupRoot, "Dateien", _subFolder), ctx.Profile.GetFolder(_folder));
    }

    public override Task BackupExtraAsync(BackupContext ctx, ItemResult result, CancellationToken ct)
    {
        string path = ctx.Profile.GetFolder(_folder);
        if (path.Contains("OneDrive", StringComparison.OrdinalIgnoreCase))
            result.Notes.Add($"Dieser Ordner liegt in OneDrive ({path}). Dateien, die nur in der Cloud liegen, werden nicht kopiert – sie erscheinen nach der OneDrive-Anmeldung auf dem neuen PC.");
        return Task.CompletedTask;
    }
}

/// <summary>Ein vom Benutzer zusätzlich gewählter Ordner, z. B. C:\Fotos.</summary>
public sealed class CustomFolderItem : FolderItem
{
    private readonly string _folderName;
    private readonly string? _oldProfilePath;

    public CustomFolderItem(string path, string? folderName = null, string? oldProfilePath = null)
    {
        OriginalPath = path;
        _folderName = folderName ?? Format.SafeFileName(path);
        _oldProfilePath = oldProfilePath;
    }

    public string OriginalPath { get; }
    public override string Id => "custom." + _folderName;
    public override string Title => "Ordner: " + OriginalPath;
    public override string Category => Categories.Custom;
    public override string Description => "Zusätzlich ausgewählter Ordner";
    public override bool IsAvailable(UserProfile profile) => Directory.Exists(OriginalPath);

    public override Dictionary<string, string> GetManifestData() => new()
    {
        ["original"] = OriginalPath,
        ["folder"] = _folderName,
    };

    public override IEnumerable<CopyJob> GetBackupJobs(UserProfile profile, string backupRoot)
    {
        yield return new CopyJob(OriginalPath, Path.Combine(backupRoot, "Dateien", "Weitere", _folderName), BackupFilter);
    }

    public override IEnumerable<CopyJob> GetRestoreJobs(RestoreContext ctx)
    {
        string target = ResolveTarget(OriginalPath, _oldProfilePath ?? ctx.Manifest.ProfilePath, ctx.Profile.ProfilePath,
            ctx.ExtraFolder, _folderName, root => Directory.Exists(root));
        yield return new CopyJob(Path.Combine(ctx.BackupRoot, "Dateien", "Weitere", _folderName), target);
    }

    public override Task AfterRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct)
    {
        foreach (var job in GetRestoreJobs(ctx)) result.Notes.Add($"Wiederhergestellt nach: {job.Destination}");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Wohin kommt der Ordner auf dem neuen PC?
    /// Im alten Profil → gleiche Stelle im neuen Profil; Laufwerk vorhanden → gleicher Pfad; sonst → "Vom alten PC".
    /// </summary>
    internal static string ResolveTarget(string original, string oldProfile, string newProfile, string fallbackBase,
        string folderName, Func<string, bool> driveExists)
    {
        string o = original.TrimEnd('\\');
        string op = oldProfile.TrimEnd('\\');
        if (op.Length > 0 && (o.Equals(op, StringComparison.OrdinalIgnoreCase) || o.StartsWith(op + "\\", StringComparison.OrdinalIgnoreCase)))
            return newProfile.TrimEnd('\\') + o[op.Length..];

        // Liegt in einem anderen Benutzerprofil des alten PCs → nicht dorthin schreiben
        string profilesRoot = op.Contains('\\') ? op[..op.LastIndexOf('\\')] : "";
        bool otherProfile = profilesRoot.Length > 0 && o.StartsWith(profilesRoot + "\\", StringComparison.OrdinalIgnoreCase);

        if (!otherProfile && o.Length >= 2 && char.IsLetter(o[0]) && o[1] == ':')
        {
            string root = o[..2] + "\\";
            if (driveExists(root)) return o.Length == 2 ? root : o;
        }
        return fallbackBase.TrimEnd('\\') + "\\" + folderName;
    }
}
