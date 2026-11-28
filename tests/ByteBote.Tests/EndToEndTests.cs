using ByteBote.Core;
using ByteBote.Core.Items;

namespace ByteBote.Tests;

/// <summary>Sicherung eines (künstlichen) Benutzerprofils und Wiederherstellung in ein anderes.</summary>
public sealed class EndToEndTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bytebote-e2e-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }

    [Fact]
    public async Task BackupAndRestoreRoundTrip()
    {
        // altes Profil mit Daten
        var oldProfile = new UserProfile { Sid = "S-1-5-21-1", ProfilePath = Path.Combine(_root, "alt", "Oma") };
        File.WriteAllText(Touch(oldProfile.ProfilePath, "Desktop", "Einkaufsliste.txt"), "Milch");
        File.WriteAllText(Touch(oldProfile.ProfilePath, "Documents", "Briefe", "Brief an Anna.txt"), "Liebe Anna");
        File.WriteAllText(Touch(oldProfile.ProfilePath, "Pictures", "Urlaub", "IMG_0001.jpg"), new string('x', 50_000));
        File.WriteAllText(Touch(oldProfile.ProfilePath, "AppData", "Local", "Google", "Chrome", "User Data", "Default", "Bookmarks"), "{\"roots\":{}}");
        File.WriteAllText(Touch(oldProfile.ProfilePath, "AppData", "Local", "Google", "Chrome", "User Data", "Default", "Cache", "data_1"), "cache");
        File.WriteAllText(Touch(oldProfile.ProfilePath, "AppData", "Local", "Google", "Chrome", "User Data", "Local State"), "{\"os_crypt\":{\"encrypted_key\":\"x\"}}");

        var catalog = ItemCatalog.Standard();
        var selected = catalog.Where(i => i is KnownFolderItem || i.Id == "browser.chrome").Where(i => i.IsAvailable(oldProfile)).ToList();
        Assert.Contains(selected, i => i.Id == "browser.chrome");

        string backupRoot = Path.Combine(_root, "usb", BackupManifest.RootFolderName, "ALT_Oma");
        var progress = new List<OperationProgress>();
        var log = new List<string>();
        var backup = await BackupService.RunAsync(oldProfile, backupRoot, selected, 0,
            new SyncProgress<OperationProgress>(progress.Add), new SyncProgress<string>(log.Add), CancellationToken.None);

        Assert.False(backup.Cancelled);
        Assert.False(backup.HasWarnings, string.Join("\n", log));
        Assert.True(File.Exists(Path.Combine(backupRoot, "Dateien", "Dokumente", "Briefe", "Brief an Anna.txt")));
        Assert.False(Directory.Exists(Path.Combine(backupRoot, "Browser", "Chrome", "Default", "Cache")));
        Assert.True(File.Exists(backup.ReportPath));
        Assert.True(File.Exists(Path.Combine(backupRoot, "LIESMICH.txt")));
        Assert.NotEmpty(progress);

        var manifest = BackupManifest.Load(Path.Combine(backupRoot, BackupManifest.FileName));
        Assert.True(manifest.Complete);
        Assert.Equal(selected.Count, manifest.Items.Count);

        // neues Profil, Edge/Chrome hat dort schon ein leeres Profil angelegt
        var newProfile = new UserProfile { Sid = "S-1-5-21-2", ProfilePath = Path.Combine(_root, "neu", "Anna") };
        File.WriteAllText(Touch(newProfile.ProfilePath, "AppData", "Local", "Google", "Chrome", "User Data", "Default", "Preferences"), "{}");
        File.WriteAllText(Touch(newProfile.ProfilePath, "Documents", "Briefe", "Brief an Anna.txt"), "neuere Version auf dem neuen PC");
        File.SetLastWriteTimeUtc(Path.Combine(newProfile.ProfilePath, "Documents", "Briefe", "Brief an Anna.txt"), DateTime.UtcNow.AddDays(1));

        var found = RestoreService.FindBackups([Path.Combine(_root, "usb")]);
        var (root, m) = Assert.Single(found);
        var restoreItems = m.Items.Select(mi => ItemCatalog.FromManifest(mi, m)!).ToList();

        var restore = await RestoreService.RunAsync(newProfile, root, m, restoreItems, ConflictMode.NewerOrMissing,
            new SyncProgress<OperationProgress>(_ => { }), new SyncProgress<string>(log.Add), CancellationToken.None);

        Assert.False(restore.Cancelled);
        Assert.Equal("Milch", File.ReadAllText(Path.Combine(newProfile.ProfilePath, "Desktop", "Einkaufsliste.txt")));
        Assert.True(File.Exists(Path.Combine(newProfile.ProfilePath, "Pictures", "Urlaub", "IMG_0001.jpg")));
        // neuere Datei auf dem neuen PC wurde nicht überschrieben
        Assert.Equal("neuere Version auf dem neuen PC", File.ReadAllText(Path.Combine(newProfile.ProfilePath, "Documents", "Briefe", "Brief an Anna.txt")));

        string userData = Path.Combine(newProfile.ProfilePath, "AppData", "Local", "Google", "Chrome", "User Data");
        Assert.True(File.Exists(Path.Combine(userData, "Default", "Bookmarks")));
        Assert.DoesNotContain("os_crypt", File.ReadAllText(Path.Combine(userData, "Local State")));
        // bisheriges Chrome-Profil wurde aufgehoben, nicht gelöscht
        Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(userData)!, "User Data.vor-ByteBote-*"));
        Assert.True(File.Exists(restore.ReportPath));
    }

    [Fact]
    public async Task CancelledBackupIsMarkedIncomplete()
    {
        var profile = new UserProfile { Sid = "S-1-5-21-3", ProfilePath = Path.Combine(_root, "p") };
        File.WriteAllText(Touch(profile.ProfilePath, "Documents", "a.txt"), "a");
        string backupRoot = Path.Combine(_root, "b");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await BackupService.RunAsync(profile, backupRoot, KnownFolderItem.CreateAll().ToList(), 0,
            new SyncProgress<OperationProgress>(_ => { }), new SyncProgress<string>(_ => { }), cts.Token);

        Assert.True(result.Cancelled);
        Assert.False(BackupManifest.Load(Path.Combine(backupRoot, BackupManifest.FileName)).Complete);
    }

    private static string Touch(string root, params string[] parts)
    {
        string path = Path.Combine([root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }
}
