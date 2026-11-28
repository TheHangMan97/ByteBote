using System.Text.Json.Nodes;
using ByteBote.Core;
using ByteBote.Core.Items;

namespace ByteBote.Tests;

public class FormatTests
{
    [Theory]
    [InlineData(0, "0 Bytes")]
    [InlineData(1023, "1023 Bytes")]
    [InlineData(1536, "1,50 KB")]
    [InlineData(10L * 1024 * 1024, "10,0 MB")]
    [InlineData(250L * 1024 * 1024 * 1024, "250 GB")]
    public void Bytes(long value, string expected) => Assert.Equal(expected, Format.Bytes(value));

    [Theory]
    [InlineData(@"C:\Fotos\Urlaub", "C_Fotos_Urlaub")]
    [InlineData(@"D:\", "D")]
    [InlineData("???", "Ordner")]
    [InlineData("Google Chrome - Person 1", "Google Chrome - Person 1")]
    public void SafeFileName(string input, string expected) => Assert.Equal(expected, Format.SafeFileName(input));

    [Fact]
    public void Duration()
    {
        Assert.Equal("45 Sek.", Format.Duration(TimeSpan.FromSeconds(45)));
        Assert.Equal("12 Min.", Format.Duration(TimeSpan.FromMinutes(12.2)));
        Assert.Equal("2 Std. 5 Min.", Format.Duration(TimeSpan.FromMinutes(125)));
    }
}

public class BrowserDataTests
{
    private const string BookmarksJson = """
        {
          "roots": {
            "bookmark_bar": {
              "name": "Lesezeichenleiste", "type": "folder",
              "children": [
                { "type": "url", "name": "Wetter & <News>", "url": "https://example.org/?a=1&b=2", "date_added": "13300000000000000" },
                { "type": "folder", "name": "Bank", "children": [
                  { "type": "url", "name": "Meine Bank", "url": "https://bank.example" }
                ]}
              ]
            },
            "other": { "name": "Weitere Lesezeichen", "type": "folder", "children": [] },
            "synced": { "name": "Mobil", "type": "folder", "children": [
              { "type": "url", "name": "Handy", "url": "https://m.example" }
            ]}
          },
          "version": 1
        }
        """;

    [Fact]
    public void BookmarksAreConvertedToNetscapeHtml()
    {
        string html = BrowserData.BookmarksJsonToHtml(BookmarksJson);

        Assert.StartsWith("<!DOCTYPE NETSCAPE-Bookmark-file-1>", html);
        Assert.Contains("PERSONAL_TOOLBAR_FOLDER=\"true\">Lesezeichenleiste</H3>", html);
        Assert.Contains("HREF=\"https://example.org/?a=1&amp;b=2\"", html);
        Assert.Contains("Wetter &amp; &lt;News&gt;", html);
        Assert.Contains(">Bank</H3>", html);
        Assert.Contains(">Meine Bank</A>", html);
        Assert.Contains(">Mobil</H3>", html);
        Assert.DoesNotContain("Weitere Lesezeichen", html); // leere Ordner auslassen
        Assert.Contains("ADD_DATE=\"1655526400\"", html); // 13300000000000000 µs seit 1601
    }

    [Fact]
    public void OsCryptIsRemovedButRestKept()
    {
        string json = """{"os_crypt":{"encrypted_key":"abc"},"profile":{"info_cache":{"Default":{"name":"Oma"}}}}""";
        string? stripped = BrowserData.StripOsCryptJson(json);

        Assert.NotNull(stripped);
        var node = JsonNode.Parse(stripped!)!;
        Assert.Null(node["os_crypt"]);
        Assert.Equal("Oma", node["profile"]!["info_cache"]!["Default"]!["name"]!.GetValue<string>());
        Assert.Null(BrowserData.StripOsCryptJson("""{"profile":{}}"""));
    }

    [Fact]
    public void ProfileNamesAreRead()
    {
        var names = BrowserData.ReadProfileNames("""{"profile":{"info_cache":{"Default":{"name":"Person 1"},"Profile 2":{"name":"Arbeit"}}}}""");
        Assert.Equal("Person 1", names["Default"]);
        Assert.Equal("Arbeit", names["profile 2"]);
    }

    [Fact]
    public void ExportWritesOneFilePerProfile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bytebote-bm-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "User Data", "Default"));
            Directory.CreateDirectory(Path.Combine(dir, "User Data", "Profile 1"));
            Directory.CreateDirectory(Path.Combine(dir, "User Data", "Crashpad"));
            File.WriteAllText(Path.Combine(dir, "User Data", "Default", "Bookmarks"), BookmarksJson);
            File.WriteAllText(Path.Combine(dir, "User Data", "Profile 1", "Bookmarks"), BookmarksJson);
            File.WriteAllText(Path.Combine(dir, "User Data", "Local State"), """{"profile":{"info_cache":{"Default":{"name":"Oma"}}}}""");

            int n = BrowserData.ExportChromiumBookmarks(Path.Combine(dir, "User Data"), "Google Chrome", Path.Combine(dir, "out"));

            Assert.Equal(2, n);
            Assert.True(File.Exists(Path.Combine(dir, "out", "Google Chrome - Oma.html")));
            Assert.True(File.Exists(Path.Combine(dir, "out", "Google Chrome - Profile 1.html")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

public class WingetTests
{
    private const string Export = """
        {
          "$schema": "https://aka.ms/winget-packages.schema.2.0.json",
          "Sources": [
            { "Packages": [ { "PackageIdentifier": "Mozilla.Firefox" }, { "PackageIdentifier": "Microsoft.VCRedist.2015+.x64" },
                            { "PackageIdentifier": "VideoLAN.VLC" }, { "PackageIdentifier": "videolan.vlc" } ],
              "SourceDetails": { "Name": "winget", "Argument": "https://cdn.winget.microsoft.com/cache" } },
            { "Packages": [ { "PackageIdentifier": "9WZDNCRFJ3PS" } ],
              "SourceDetails": { "Name": "msstore" } }
          ],
          "WinGetVersion": "1.9.25200"
        }
        """;

    [Fact]
    public void ParsesPackagesAndSources()
    {
        var list = Winget.ParseExport(Export);

        Assert.Equal(4, list.Count); // VLC doppelt → einmal
        Assert.Contains(list, p => p.Id == "Mozilla.Firefox" && p.Source == "winget");
        Assert.Equal("9WZDNCRFJ3PS", list[^1].Id); // Store-Apps am Ende
        Assert.True(list[^1].IsStore);
    }

    [Fact]
    public void DefaultSelectionSkipsRuntimesAndStore()
    {
        var list = Winget.ParseExport(Export);
        Assert.True(Winget.IsDefaultSelected(list.Single(p => p.Id == "Mozilla.Firefox")));
        Assert.False(Winget.IsDefaultSelected(list.Single(p => p.Id.StartsWith("Microsoft.VCRedist"))));
        Assert.False(Winget.IsDefaultSelected(list.Single(p => p.IsStore)));
    }

    [Fact]
    public void ExitCodes()
    {
        Assert.Equal("Installiert", Winget.DescribeExitCode(0));
        Assert.Equal("Bereits installiert", Winget.DescribeExitCode(unchecked((int)0x8A150061)));
        Assert.True(Winget.IsSuccess(unchecked((int)0x8A15002B)));
        Assert.False(Winget.IsSuccess(1));
        Assert.StartsWith("Fehler", Winget.DescribeExitCode(5));
    }

    [Theory]
    [InlineData("  ██████████▒▒▒▒  50 MB / 100 MB", true)]
    [InlineData("   -", true)]
    [InlineData("Gefunden Mozilla Firefox [Mozilla.Firefox] Version 133.0", false)]
    public void Noise(string line, bool noise) => Assert.Equal(noise, Winget.IsNoise(line));
}

public class FolderItemTests
{
    private static string Resolve(string original, Func<string, bool>? drives = null) =>
        CustomFolderItem.ResolveTarget(original, @"C:\Users\Oma", @"C:\Users\Anna", @"C:\Users\Anna\Documents\Vom alten PC",
            "Ordner", drives ?? (r => r is @"C:\"));

    [Fact]
    public void FolderInOldProfileMovesToNewProfile() =>
        Assert.Equal(@"C:\Users\Anna\Projekte\2024", Resolve(@"C:\Users\Oma\Projekte\2024"));

    [Fact]
    public void FolderOnExistingDriveKeepsPath() =>
        Assert.Equal(@"C:\Fotos", Resolve(@"C:\Fotos\"));

    [Fact]
    public void FolderOnMissingDriveGoesToFallback() =>
        Assert.Equal(@"C:\Users\Anna\Documents\Vom alten PC\Ordner", Resolve(@"D:\Archiv"));

    [Fact]
    public void FolderOfOtherUserGoesToFallback() =>
        Assert.Equal(@"C:\Users\Anna\Documents\Vom alten PC\Ordner", Resolve(@"C:\Users\Opa\Bilder"));

    [Fact]
    public void ProfileWithSimilarNameIsNotConfused() =>
        Assert.Equal(@"C:\Users\Anna\Documents\Vom alten PC\Ordner", Resolve(@"C:\Users\Oma2\Daten"));

    [Fact]
    public void ManifestRoundTripRecreatesCustomItem()
    {
        var item = new CustomFolderItem(@"D:\Fotos");
        var manifest = new BackupManifest { ProfilePath = @"C:\Users\Oma" };
        var mi = new ManifestItem { Id = item.Id, Title = item.Title, Data = item.GetManifestData() };

        var restored = ItemCatalog.FromManifest(mi, manifest);

        Assert.IsType<CustomFolderItem>(restored);
        Assert.Equal(@"D:\Fotos", ((CustomFolderItem)restored!).OriginalPath);
        Assert.Equal(item.Id, restored.Id);
    }

    [Fact]
    public void AllStandardItemsHaveUniqueIdsAndAreFoundAgain()
    {
        var items = ItemCatalog.Standard();
        Assert.Equal(items.Count, items.Select(i => i.Id).Distinct().Count());
        foreach (var i in items)
            Assert.Equal(i.Id, ItemCatalog.FromManifest(new ManifestItem { Id = i.Id }, new BackupManifest())!.Id);
        Assert.All(items, i => Assert.Contains(i.Category, Categories.Order));
    }

    [Fact]
    public void ExpandForProfileReplacesUserProfile()
    {
        Assert.Equal(@"C:\Users\Oma\OneDrive\Dokumente", UserProfile.ExpandForProfile(@"%USERPROFILE%\OneDrive\Dokumente", @"C:\Users\Oma", false));
        Assert.Equal(@"%OneDrive%\Bilder", UserProfile.ExpandForProfile(@"%OneDrive%\Bilder", @"C:\Users\Oma", false));
        Assert.True(UserProfile.IsAbsoluteWindowsPath(@"D:\Daten"));
        Assert.False(UserProfile.IsAbsoluteWindowsPath(@"%OneDrive%\Bilder"));
    }
}

public class ManifestAndReportTests
{
    [Fact]
    public void ManifestSaveLoad()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bytebote-m-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var m = new BackupManifest
            {
                ComputerName = "ALTER-PC",
                UserName = "Oma",
                CreatedAt = new DateTime(2026, 11, 28, 14, 3, 0),
                Complete = true,
                Items = { new ManifestItem { Id = "folder.documents", Title = "Dokumente", SizeBytes = 1234 } },
                Printers = { "HP OfficeJet" },
            };
            m.Save(dir);
            var loaded = BackupManifest.Load(Path.Combine(dir, BackupManifest.FileName));

            Assert.Equal("ALTER-PC", loaded.ComputerName);
            Assert.Equal(1234, loaded.TotalBytes);
            Assert.Equal("HP OfficeJet", loaded.Printers.Single());
            Assert.True(loaded.Complete);

            var found = RestoreService.FindBackups([Path.GetTempPath(), dir]);
            Assert.Contains(found, f => f.Manifest.ComputerName == "ALTER-PC");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ReportContainsItemsAndEscapesHtml()
    {
        var result = new OperationResult { IsRestore = false, BackupRoot = @"E:\ByteBote\X", Finished = DateTime.Now };
        var item = new ItemResult { Title = "Dokumente <wichtig>" };
        item.Stats.FilesCopied = 3;
        item.Stats.AddError(@"C:\gesperrt.docx: Zugriff verweigert");
        item.Notes.Add("Hinweis & Info");
        result.Items.Add(item);

        string html = ReportWriter.Build(result, new BackupManifest { ComputerName = "ALT", UserName = "Oma" });

        Assert.Contains("Dokumente &lt;wichtig&gt;", html);
        Assert.Contains("Hinweis &amp; Info", html);
        Assert.Contains("gesperrt.docx", html);
        Assert.Contains("Mit Warnungen", html);
        Assert.Contains("Noch zu tun", html);
    }
}

public class MozillaTests
{
    [Fact]
    public void AbsoluteProfilePathsAreRewritten()
    {
        string ini = "[Profile0]\nName=default-release\nIsRelative=0\nPath=C:\\Users\\Oma\\AppData\\Roaming\\Mozilla\\Firefox\\Profiles\\abc.default\n" +
                     "[Profile1]\nIsRelative=1\nPath=Profiles/xyz.default\n[Other]\nPath=C:\\Users\\Oma2\\x\n";

        string result = MozillaProfileItem.ReplaceProfilePath(ini, @"C:\Users\Oma", @"C:\Users\Anna");

        Assert.Contains(@"Path=C:\Users\Anna\AppData\Roaming\Mozilla\Firefox\Profiles\abc.default", result);
        Assert.Contains("Path=Profiles/xyz.default", result);
        Assert.Contains(@"Path=C:\Users\Oma2\x", result); // ähnlicher Name bleibt unberührt
    }
}
