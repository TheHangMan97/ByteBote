using ByteBote.Core;

namespace ByteBote.Tests;

public sealed class CopyEngineTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bytebote-test-" + Guid.NewGuid().ToString("N"));
    private string Src => Path.Combine(_root, "src");
    private string Dst => Path.Combine(_root, "dst");

    public CopyEngineTests()
    {
        Directory.CreateDirectory(Src);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void Write(string relative, string content, DateTime? time = null)
    {
        string path = Path.Combine(Src, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (time != null) File.SetLastWriteTimeUtc(path, time.Value);
    }

    private static CopyEngine Engine() => new(0, null, null, CancellationToken.None);

    [Fact]
    public void CopiesFilesRecursivelyAndKeepsTimestamps()
    {
        var t = new DateTime(2020, 5, 17, 10, 0, 0, DateTimeKind.Utc);
        Write("a.txt", "hallo", t);
        Write(Path.Combine("Unterordner", "tief", "b.txt"), "welt");

        var stats = Engine().Run([new CopyJob(Src, Dst)], ConflictMode.Overwrite);

        Assert.Equal(2, stats.FilesCopied);
        Assert.Equal(9, stats.BytesCopied);
        Assert.Equal("welt", File.ReadAllText(Path.Combine(Dst, "Unterordner", "tief", "b.txt")));
        Assert.Equal(t, File.GetLastWriteTimeUtc(Path.Combine(Dst, "a.txt")));
        Assert.Empty(Directory.GetFiles(Dst, "*" + CopyEngine.TempSuffix, SearchOption.AllDirectories));
    }

    [Fact]
    public void SecondRunSkipsUnchangedFiles()
    {
        Write("a.txt", "hallo");
        Engine().Run([new CopyJob(Src, Dst)], ConflictMode.Overwrite);

        var stats = Engine().Run([new CopyJob(Src, Dst)], ConflictMode.Overwrite);

        Assert.Equal(0, stats.FilesCopied);
        Assert.Equal(1, stats.FilesUnchanged);
    }

    [Fact]
    public void NewerOrMissingKeepsNewerTargetAndReplacesOlder()
    {
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var recent = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Write("alt.txt", "aus Sicherung (alt)", old);
        Write("neu.txt", "aus Sicherung (neu)", recent);
        Write("fehlt.txt", "fehlt im Ziel");

        Directory.CreateDirectory(Dst);
        File.WriteAllText(Path.Combine(Dst, "alt.txt"), "Ziel ist neuer");
        File.SetLastWriteTimeUtc(Path.Combine(Dst, "alt.txt"), recent);
        File.WriteAllText(Path.Combine(Dst, "neu.txt"), "Ziel ist älter");
        File.SetLastWriteTimeUtc(Path.Combine(Dst, "neu.txt"), old);

        var stats = Engine().Run([new CopyJob(Src, Dst)], ConflictMode.NewerOrMissing);

        Assert.Equal("Ziel ist neuer", File.ReadAllText(Path.Combine(Dst, "alt.txt")));
        Assert.Equal("aus Sicherung (neu)", File.ReadAllText(Path.Combine(Dst, "neu.txt")));
        Assert.True(File.Exists(Path.Combine(Dst, "fehlt.txt")));
        Assert.Equal(2, stats.FilesCopied);
        Assert.Equal(1, stats.FilesKeptExisting);
    }

    [Fact]
    public void SkipExistingNeverOverwrites()
    {
        Write("a.txt", "neu", DateTime.UtcNow);
        Directory.CreateDirectory(Dst);
        File.WriteAllText(Path.Combine(Dst, "a.txt"), "behalten");
        File.SetLastWriteTimeUtc(Path.Combine(Dst, "a.txt"), new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Engine().Run([new CopyJob(Src, Dst)], ConflictMode.SkipExisting);

        Assert.Equal("behalten", File.ReadAllText(Path.Combine(Dst, "a.txt")));
    }

    [Fact]
    public void OverwriteReplacesDifferentFiles()
    {
        Write("a.txt", "neu", new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Directory.CreateDirectory(Dst);
        File.WriteAllText(Path.Combine(Dst, "a.txt"), "neuer, aber egal");

        Engine().Run([new CopyJob(Src, Dst)], ConflictMode.Overwrite);

        Assert.Equal("neu", File.ReadAllText(Path.Combine(Dst, "a.txt")));
    }

    [Fact]
    public void FilterExcludesDirectoriesAndFiles()
    {
        Write(Path.Combine("Default", "Bookmarks"), "{}");
        Write(Path.Combine("Default", "Cache", "data_0"), "cache");
        Write(Path.Combine("Default", "Code Cache", "js", "x"), "cache");
        Write("SingletonLock", "");
        Write("Thumbs.db", "");
        Write("~$Brief.docx", "");

        var stats = Engine().Run([new CopyJob(Src, Dst, BrowserData.ChromiumFilter())], ConflictMode.Overwrite);

        Assert.Equal(1, stats.FilesCopied);
        Assert.True(File.Exists(Path.Combine(Dst, "Default", "Bookmarks")));
        Assert.False(Directory.Exists(Path.Combine(Dst, "Default", "Cache")));
    }

    [Fact]
    public void NonRecursiveFilterWithExtensions()
    {
        Write("Outlook.pst", "pst");
        Write("Outlook.ost", "ost");
        Write(Path.Combine("RoamCache", "x.pst"), "unterordner");

        var filter = new PathFilter { Recursive = false }.OnlyExtensions(".pst");
        var stats = Engine().Run([new CopyJob(Src, Dst, filter)], ConflictMode.Overwrite);

        Assert.Equal(1, stats.FilesCopied);
        Assert.True(File.Exists(Path.Combine(Dst, "Outlook.pst")));
    }

    [Fact]
    public void MeasureMatchesCopiedBytes()
    {
        Write("a.bin", new string('x', 5000));
        Write(Path.Combine("b", "c.bin"), new string('y', 12000));
        var job = new CopyJob(Src, Dst);

        var m = CopyEngine.Measure([job], CancellationToken.None);
        var stats = Engine().Run([job], ConflictMode.Overwrite);

        Assert.Equal(2, m.Files);
        Assert.Equal(17000, m.Bytes);
        Assert.Equal(12000, m.LargestFile);
        Assert.Equal(m.Bytes, stats.BytesCopied);
    }

    [Fact]
    public void ReportsProgressUpToTotal()
    {
        Write("a.bin", new string('x', 3_000_000));
        var reports = new List<CopyProgress>();
        var engine = new CopyEngine(3_000_000, new SyncProgress<CopyProgress>(reports.Add), null, CancellationToken.None);

        engine.Run([new CopyJob(Src, Dst)], ConflictMode.Overwrite);

        Assert.NotEmpty(reports);
        Assert.Equal(3_000_000, reports[^1].BytesDone);
        Assert.Equal(1, reports[^1].FilesDone);
    }

    [Fact]
    public void SymlinkedDirectoriesAreNotFollowed()
    {
        Write("echt.txt", "x");
        string outside = Path.Combine(_root, "woanders");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "fremd.txt"), "nicht kopieren");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(Src, "Link"), outside);
        }
        catch
        {
            return; // Symlinks auf diesem System nicht erlaubt
        }

        var stats = Engine().Run([new CopyJob(Src, Dst)], ConflictMode.Overwrite);

        Assert.Equal(1, stats.FilesCopied);
        Assert.False(Directory.Exists(Path.Combine(Dst, "Link")));
    }

    [Fact]
    public void MissingSourceIsIgnored()
    {
        var stats = Engine().Run([new CopyJob(Path.Combine(_root, "gibtsnicht"), Dst)], ConflictMode.Overwrite);
        Assert.Equal(0, stats.FilesCopied);
        Assert.Equal(0, stats.FilesFailed);
    }

    [Fact]
    public void SingleFileJob()
    {
        Write("bild.jpg", "jpg");
        string target = Path.Combine(Dst, "Extras", "Hintergrund.jpg");

        var stats = Engine().Run([new CopyJob(Path.Combine(Src, "bild.jpg"), target, IsSingleFile: true)], ConflictMode.Overwrite);

        Assert.Equal(1, stats.FilesCopied);
        Assert.Equal("jpg", File.ReadAllText(target));
    }

    [Fact]
    public void CancellationStopsCopy()
    {
        Write("a.txt", "x");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            new CopyEngine(0, null, null, cts.Token).Run([new CopyJob(Src, Dst)], ConflictMode.Overwrite));
    }

    [Fact]
    public void CloudOnlyAttributesAreDetected()
    {
        Assert.True(CopyEngine.IsCloudOnly((FileAttributes)0x00400000 | FileAttributes.ReparsePoint));
        Assert.True(CopyEngine.IsCloudOnly(FileAttributes.Offline));
        Assert.False(CopyEngine.IsCloudOnly(FileAttributes.Archive | FileAttributes.ReparsePoint));
    }

    /// <summary>Progress ohne SynchronizationContext – meldet sofort.</summary>
    private sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }

    [Fact]
    public void SkipsAppDataInsideUserFoldersButKeepsPstFiles()
    {
        // Wie bei Manfred: alte Profilkopie auf dem Desktop
        string old = Path.Combine("Manfred", "Users", "Alt");
        Write(Path.Combine("Manfred", "Winter", "foto.jpg"), "bild");
        Write(Path.Combine(old, "Documents", "brief.docx"), "brief");
        Write(Path.Combine(old, "AppData", "Local", "Microsoft", "Windows", "INetCache", "x.dat"), "cache");
        Write(Path.Combine(old, "AppData", "Local", "Microsoft", "Office", "16.0", "y.xml"), "office");
        Write(Path.Combine(old, "AppData", "Local", "Microsoft", "Outlook", "archiv.pst"), "mails");

        var job = new CopyJob(Src, Dst, new PathFilter { SkipProgramData = true });
        var measured = CopyEngine.Measure([job], CancellationToken.None);
        var stats = Engine().Run([job], ConflictMode.Overwrite);

        Assert.Equal(3, measured.Files);
        Assert.Single(measured.SkippedProgramData);
        Assert.Equal(3, stats.FilesCopied);
        Assert.Single(stats.SkippedProgramData);
        Assert.True(File.Exists(Path.Combine(Dst, "Manfred", "Winter", "foto.jpg")));
        Assert.True(File.Exists(Path.Combine(Dst, old, "Documents", "brief.docx")));
        Assert.True(File.Exists(Path.Combine(Dst, old, "AppData", "Local", "Microsoft", "Outlook", "archiv.pst")));
        Assert.False(Directory.Exists(Path.Combine(Dst, old, "AppData", "Local", "Microsoft", "Windows")));
        Assert.False(Directory.Exists(Path.Combine(Dst, old, "AppData", "Local", "Microsoft", "Office")));
    }

    [Fact]
    public void AppDataIsCopiedWhenOptionIsOff()
    {
        Write(Path.Combine("Alt", "AppData", "Local", "Temp", "x.tmp"), "x");
        Write(Path.Combine("Alt", "AppData", "Roaming", "y.ini"), "y");

        var stats = Engine().Run([new CopyJob(Src, Dst)], ConflictMode.Overwrite);

        Assert.Equal(2, stats.FilesCopied);
        Assert.Empty(stats.SkippedProgramData);
    }

    [Fact]
    public void ExplicitlyChosenAppDataFolderIsNotSkipped()
    {
        // Wählt jemand selbst einen Ordner IN AppData, wird der vollständig gesichert
        Write(Path.Combine("Einstellungen", "a.ini"), "a");

        var stats = Engine().Run([new CopyJob(Src, Dst, new PathFilter { SkipProgramData = true })], ConflictMode.Overwrite);

        Assert.Equal(1, stats.FilesCopied);
    }
}
