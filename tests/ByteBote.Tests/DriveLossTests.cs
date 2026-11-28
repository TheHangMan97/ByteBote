using ByteBote.Core;
using ByteBote.Core.Items;

namespace ByteBote.Tests;

/// <summary>Externe Festplatte verliert während des Kopierens die Verbindung.</summary>
public sealed class DriveLossTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bytebote-drive-" + Guid.NewGuid().ToString("N"));

    public DriveLossTests() => Directory.CreateDirectory(Path.Combine(_root, "src"));

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }

    [Fact]
    public void WaitsForDriveAndContinuesWhenItComesBack()
    {
        string src = Path.Combine(_root, "src");
        File.WriteAllText(Path.Combine(src, "a.txt"), "hallo");
        File.WriteAllText(Path.Combine(src, "b.txt"), "welt");
        // Ziel ist (noch) nicht beschreibbar – simuliert die verschwundene Festplatte
        string dst = Path.Combine(_root, "dst");
        File.WriteAllText(dst, "blockiert");

        int calls = 0;
        var reports = new List<CopyProgress>();
        var engine = new CopyEngine(0, new SyncProgress<CopyProgress>(reports.Add), null, CancellationToken.None)
        {
            DrivePollInterval = TimeSpan.FromMilliseconds(10),
            RootExists = _ =>
            {
                if (++calls == 1) return false;     // beim ersten Fehler: Laufwerk weg
                if (File.Exists(dst)) File.Delete(dst); // dann ist es wieder da
                return true;
            },
        };

        var stats = engine.Run([new CopyJob(src, dst)], ConflictMode.Overwrite);

        Assert.Equal(2, stats.FilesCopied);
        Assert.Equal(0, stats.FilesFailed);
        Assert.Contains(reports, r => r.WaitingFor != null);
        Assert.Equal("welt", File.ReadAllText(Path.Combine(dst, "b.txt")));
    }

    [Fact]
    public void GivesUpWithClearErrorInsteadOfThousandsOfFailures()
    {
        string src = Path.Combine(_root, "src");
        for (int i = 0; i < 50; i++) File.WriteAllText(Path.Combine(src, $"{i}.txt"), "x");
        string dst = Path.Combine(_root, "dst");
        File.WriteAllText(dst, "blockiert");

        var engine = new CopyEngine(0, null, null, CancellationToken.None)
        {
            DriveWaitTimeout = TimeSpan.FromMilliseconds(50),
            DrivePollInterval = TimeSpan.FromMilliseconds(10),
            RootExists = _ => false,
        };

        var ex = Assert.Throws<DriveLostException>(() => engine.Run([new CopyJob(src, dst)], ConflictMode.Overwrite));
        Assert.True(ex.IsTarget);
        Assert.Contains("nicht mehr erreichbar", ex.Message);
    }

    [Fact]
    public void CancelWhileWaitingForDrive()
    {
        string src = Path.Combine(_root, "src");
        File.WriteAllText(Path.Combine(src, "a.txt"), "x");
        string dst = Path.Combine(_root, "dst");
        File.WriteAllText(dst, "blockiert");
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var engine = new CopyEngine(0, null, null, cts.Token) { DrivePollInterval = TimeSpan.FromMilliseconds(10), RootExists = _ => false };

        Assert.ThrowsAny<OperationCanceledException>(() => engine.Run([new CopyJob(src, dst)], ConflictMode.Overwrite));
    }

    [Fact]
    public void LogNeverThrowsWhenDriveIsUnavailable()
    {
        // Pfad, der nicht angelegt werden kann (Elternteil ist eine Datei) – wie ein fehlendes Laufwerk
        string blocker = Path.Combine(_root, "keinOrdner");
        File.WriteAllText(blocker, "");
        var lines = new List<string>();
        var log = new OperationLog(Path.Combine(blocker, "p.txt"), new SyncProgress<string>(lines.Add));

        log.Info("eins");
        log.Warn("zwei");
        log.Error("drei");
        log.Dispose();
        log.Dispose();

        Assert.Equal(3, lines.Count); // Oberfläche bekommt trotzdem alles
    }

    [Fact]
    public async Task InterruptedBackupCanBeResumed()
    {
        var profile = new UserProfile { Sid = "S-1-5-21-9", ProfilePath = Path.Combine(_root, "profil", "lenovo") };
        string docs = Path.Combine(profile.ProfilePath, "Documents");
        Directory.CreateDirectory(docs);
        File.WriteAllText(Path.Combine(docs, "1.txt"), "eins");
        File.WriteAllText(Path.Combine(docs, "2.txt"), "zwei");
        var items = KnownFolderItem.CreateAll().Where(i => i.Id == "folder.documents").Cast<MigrationItem>().ToList();
        var noop = new SyncProgress<OperationProgress>(_ => { });
        var log = new SyncProgress<string>(_ => { });

        string target = Path.Combine(_root, "usb");
        string backupRoot = Path.Combine(target, BackupManifest.RootFolderName, Environment.MachineName + "_lenovo_x");
        await BackupService.RunAsync(profile, backupRoot, items, 0, noop, log, CancellationToken.None);

        // so tun, als wäre die erste Sicherung mittendrin abgebrochen
        var m = BackupManifest.Load(Path.Combine(backupRoot, BackupManifest.FileName));
        m.Complete = false;
        m.Save(backupRoot);
        File.WriteAllText(Path.Combine(docs, "3.txt"), "drei");

        var found = BackupService.FindResumable(target, Environment.MachineName, "lenovo");
        Assert.NotNull(found);
        Assert.Equal(backupRoot, found!.Value.Root);

        var result = await BackupService.RunAsync(profile, backupRoot, items, 0, noop, log, CancellationToken.None);

        var stats = result.Items.Single().Stats;
        Assert.Equal(1, stats.FilesCopied);      // nur die neue Datei
        Assert.Equal(2, stats.FilesUnchanged);   // die alten wurden übersprungen
        var after = BackupManifest.Load(Path.Combine(backupRoot, BackupManifest.FileName));
        Assert.True(after.Complete);
        var item = Assert.Single(after.Items);   // kein doppelter Eintrag
        Assert.Equal(3, item.FileCount);
        Assert.Equal(12, item.SizeBytes);
        Assert.Null(BackupService.FindResumable(target, Environment.MachineName, "lenovo"));
    }
}
