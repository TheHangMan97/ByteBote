namespace ByteBote.Core.Items;

/// <summary>Chrome, Edge, Brave (alle auf Chromium-Basis).</summary>
public sealed class ChromiumBrowserItem : MigrationItem
{
    private readonly string _localPath;
    private readonly string _backupName;
    private readonly string _process;

    public ChromiumBrowserItem(string id, string title, string localPath, string backupName, string process, string? syncTip = null)
    {
        Id = id;
        Title = title;
        _localPath = localPath.Replace('\\', Path.DirectorySeparatorChar);
        _backupName = backupName;
        _process = process;
        Hint = "Passwörter und Anmeldungen kann Windows nicht auf einen anderen PC übertragen (verschlüsselt). " +
               (syncTip ?? "Vorher Synchronisierung aktivieren oder Passwörter exportieren.");
    }

    public override string Id { get; }
    public override string Title { get; }
    public override string Category => Categories.Browser;
    public override string Description => "Lesezeichen, Verlauf, Erweiterungen, Einstellungen";
    public override string? Hint { get; }
    public override IReadOnlyList<string> ProcessNames => [_process];
    public override ConflictMode? ForcedRestoreMode => ConflictMode.Overwrite;

    private string UserData(UserProfile p) => Path.Combine(p.LocalAppData, _localPath);
    private string BackupDir(string root) => Path.Combine(root, "Browser", _backupName);
    private static string BookmarkDir(string root) => Path.Combine(root, "Browser", "Lesezeichen");

    public override bool IsAvailable(UserProfile profile) => Directory.Exists(UserData(profile));

    public override Task BackupExtraAsync(BackupContext ctx, ItemResult result, CancellationToken ct)
    {
        int n = BrowserData.ExportChromiumBookmarks(UserData(ctx.Profile), Title, BookmarkDir(ctx.BackupRoot));
        if (n > 0) result.Notes.Add($"Lesezeichen zusätzlich als HTML-Datei exportiert ({n} Profil{(n == 1 ? "" : "e")}).");
        return Task.CompletedTask;
    }

    public override IEnumerable<CopyJob> GetBackupJobs(UserProfile profile, string backupRoot)
    {
        yield return new CopyJob(UserData(profile), BackupDir(backupRoot), BrowserData.ChromiumFilter());
    }

    public override Task BeforeRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct)
    {
        if (Directory.Exists(BackupDir(ctx.BackupRoot))) MoveAside(UserData(ctx.Profile), result, ctx.Log);
        return Task.CompletedTask;
    }

    public override IEnumerable<CopyJob> GetRestoreJobs(RestoreContext ctx)
    {
        yield return new CopyJob(BackupDir(ctx.BackupRoot), UserData(ctx.Profile));
    }

    public override Task AfterRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct)
    {
        string localState = Path.Combine(UserData(ctx.Profile), "Local State");
        try
        {
            BrowserData.StripOsCrypt(localState);
        }
        catch (Exception ex)
        {
            result.Problems.Add($"„Local State“ konnte nicht angepasst werden: {ex.Message}");
        }

        int n = CopyFlat(BookmarkDir(ctx.BackupRoot), Path.Combine(ctx.ExtraFolder, "Lesezeichen"), Format.SafeFileName(Title) + " - *.html");
        if (n > 0) result.Notes.Add($"Lesezeichen liegen zusätzlich als HTML in „{Path.Combine(ctx.ExtraFolder, "Lesezeichen")}“.");
        result.Notes.Add("Gespeicherte Passwörter bitte über die Browser-Synchronisierung oder einen Passwort-Export übertragen.");
        return Task.CompletedTask;
    }
}

/// <summary>Firefox und Thunderbird (Mozilla-Profile, werden komplett inkl. Passwörtern übertragen).</summary>
public sealed class MozillaProfileItem : MigrationItem
{
    private readonly string _roamingPath;
    private readonly string _backupPath;
    private readonly string _process;

    private MozillaProfileItem(string id, string title, string category, string roamingPath, string backupPath, string process, string description, string hint)
    {
        Id = id;
        Title = title;
        Category = category;
        _roamingPath = roamingPath.Replace('\\', Path.DirectorySeparatorChar);
        _backupPath = backupPath.Replace('\\', Path.DirectorySeparatorChar);
        _process = process;
        Description = description;
        Hint = hint;
    }

    public static MozillaProfileItem Firefox() => new("browser.firefox", "Mozilla Firefox", Categories.Browser,
        @"Mozilla\Firefox", @"Browser\Firefox", "firefox",
        "Lesezeichen, Verlauf, Erweiterungen, gespeicherte Passwörter",
        "Firefox muss auf dem neuen PC installiert sein (vor dem Wiederherstellen).");

    public static MozillaProfileItem Thunderbird() => new("mail.thunderbird", "Mozilla Thunderbird", Categories.Mail,
        "Thunderbird", @"Mail\Thunderbird", "thunderbird",
        "Alle Konten, E-Mails, Adressbücher und Passwörter",
        "Thunderbird muss auf dem neuen PC installiert sein (vor dem Wiederherstellen).");

    public override string Id { get; }
    public override string Title { get; }
    public override string Category { get; }
    public override string Description { get; }
    public override string? Hint { get; }
    public override IReadOnlyList<string> ProcessNames => [_process];
    public override ConflictMode? ForcedRestoreMode => ConflictMode.Overwrite;

    private string Source(UserProfile p) => Path.Combine(p.RoamingAppData, _roamingPath);
    private string BackupDir(string root) => Path.Combine(root, _backupPath);

    public override bool IsAvailable(UserProfile profile) => File.Exists(Path.Combine(Source(profile), "profiles.ini"));

    public override IEnumerable<CopyJob> GetBackupJobs(UserProfile profile, string backupRoot)
    {
        yield return new CopyJob(Source(profile), BackupDir(backupRoot), BrowserData.MozillaFilter());
    }

    public override Task BeforeRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct)
    {
        if (Directory.Exists(BackupDir(ctx.BackupRoot))) MoveAside(Source(ctx.Profile), result, ctx.Log);
        return Task.CompletedTask;
    }

    public override IEnumerable<CopyJob> GetRestoreJobs(RestoreContext ctx)
    {
        yield return new CopyJob(BackupDir(ctx.BackupRoot), Source(ctx.Profile));
    }

    public override Task AfterRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct)
    {
        // Profile mit absolutem Pfad (IsRelative=0) auf das neue Benutzerprofil umbiegen
        foreach (var name in new[] { "profiles.ini", "installs.ini" })
        {
            string file = Path.Combine(Source(ctx.Profile), name);
            if (!File.Exists(file) || string.IsNullOrEmpty(ctx.Manifest.ProfilePath)) continue;
            string text = File.ReadAllText(file);
            string fixedText = ReplaceProfilePath(text, ctx.Manifest.ProfilePath, ctx.Profile.ProfilePath);
            if (fixedText != text) File.WriteAllText(file, fixedText);
        }
        return Task.CompletedTask;
    }

    internal static string ReplaceProfilePath(string text, string oldProfile, string newProfile)
    {
        string op = oldProfile.TrimEnd('\\');
        string np = newProfile.TrimEnd('\\');
        if (op.Equals(np, StringComparison.OrdinalIgnoreCase)) return text;
        return System.Text.RegularExpressions.Regex.Replace(text,
            System.Text.RegularExpressions.Regex.Escape(op) + @"(?=\\)", np.Replace("$", "$$"),
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}

/// <summary>Outlook (klassisch): PST-Datendateien und Signaturen.</summary>
public sealed class OutlookItem : MigrationItem
{
    public override string Id => "mail.outlook";
    public override string Title => "Outlook (PST-Dateien & Signaturen)";
    public override string Category => Categories.Mail;
    public override string Description => "Lokale Outlook-Datendateien (.pst) und E-Mail-Signaturen";
    public override string? Hint => "E-Mail-Konten müssen in Outlook neu eingerichtet werden (Zugangsdaten bereithalten). PST-Dateien im Ordner Dokumente kommen über „Dokumente“ mit.";
    public override IReadOnlyList<string> ProcessNames => ["outlook"];

    private static string PstDir(UserProfile p) => Path.Combine(p.LocalAppData, "Microsoft", "Outlook");
    private static string SignatureDir(UserProfile p) => Path.Combine(p.RoamingAppData, "Microsoft", "Signatures");
    private static string RestorePstDir(UserProfile p) => Path.Combine(p.GetFolder(KnownFolder.Documents), "Outlook-Dateien");

    public override bool IsAvailable(UserProfile profile)
    {
        try
        {
            return (Directory.Exists(PstDir(profile)) && Directory.EnumerateFiles(PstDir(profile), "*.pst").Any())
                   || (Directory.Exists(SignatureDir(profile)) && Directory.EnumerateFileSystemEntries(SignatureDir(profile)).Any());
        }
        catch
        {
            return false;
        }
    }

    public override IEnumerable<CopyJob> GetBackupJobs(UserProfile profile, string backupRoot)
    {
        yield return new CopyJob(PstDir(profile), Path.Combine(backupRoot, "Mail", "Outlook", "Datendateien"),
            new PathFilter { Recursive = false }.OnlyExtensions(".pst"));
        yield return new CopyJob(SignatureDir(profile), Path.Combine(backupRoot, "Mail", "Outlook", "Signaturen"));
    }

    public override IEnumerable<CopyJob> GetRestoreJobs(RestoreContext ctx)
    {
        yield return new CopyJob(Path.Combine(ctx.BackupRoot, "Mail", "Outlook", "Datendateien"), RestorePstDir(ctx.Profile));
        yield return new CopyJob(Path.Combine(ctx.BackupRoot, "Mail", "Outlook", "Signaturen"), SignatureDir(ctx.Profile));
    }

    public override Task AfterRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct)
    {
        string dir = RestorePstDir(ctx.Profile);
        if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.pst").Any())
            result.Notes.Add($"PST-Dateien liegen in „{dir}“. In Outlook einbinden: Datei → Öffnen und exportieren → Outlook-Datendatei öffnen.");
        return Task.CompletedTask;
    }
}
