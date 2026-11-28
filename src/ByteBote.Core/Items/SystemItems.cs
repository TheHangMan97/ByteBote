using System.Text.Json;

namespace ByteBote.Core.Items;

public sealed class WifiItem : MigrationItem
{
    public override string Id => "system.wifi";
    public override string Title => "WLAN-Profile & Passwörter";
    public override string Category => Categories.System;
    public override string Description => "Gespeicherte WLAN-Netze inkl. Passwort – der neue PC verbindet sich automatisch";
    public override string? Hint => "Die Sicherung enthält die WLAN-Passwörter im Klartext. Festplatte sicher aufbewahren bzw. Sicherung danach löschen.";
    public override bool IsSmall => true;

    private static string Dir(string root) => Path.Combine(root, "WLAN");

    public override async Task BackupExtraAsync(BackupContext ctx, ItemResult result, CancellationToken ct)
    {
        int n = await Wifi.ExportAsync(Dir(ctx.BackupRoot), ctx.Log, ct);
        if (n == 0) result.Notes.Add("Keine WLAN-Profile gefunden (PC ohne WLAN oder nur per Kabel verbunden).");
        else result.Notes.Add($"{n} WLAN-Profil{(n == 1 ? "" : "e")} gesichert.");
    }

    public override async Task AfterRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct)
    {
        var imported = await Wifi.ImportAsync(Dir(ctx.BackupRoot), ct);
        foreach (var (name, ok, message) in imported)
        {
            if (ok) result.Notes.Add($"WLAN „{name}“ eingerichtet.");
            else result.Problems.Add($"WLAN „{name}“ konnte nicht eingerichtet werden: {message}");
        }
        if (imported.Count == 0) result.Notes.Add("Keine WLAN-Profile in der Sicherung.");
    }
}

public sealed class ProgramsItem : MigrationItem
{
    public const string WingetFile = "winget.json";

    public override string Id => "system.programs";
    public override string Title => "Liste der installierten Programme";
    public override string Category => Categories.System;
    public override string Description => "Übersicht aller Programme + automatische Neuinstallation (winget) auf dem neuen PC";
    public override string? Hint => "Programme selbst lassen sich nicht kopieren – sie werden auf dem neuen PC neu installiert. Lizenzschlüssel (z. B. Office) bereithalten.";
    public override bool IsSmall => true;

    public static string Dir(string root) => Path.Combine(root, "Programme");

    public override async Task BackupExtraAsync(BackupContext ctx, ItemResult result, CancellationToken ct)
    {
        string dir = Dir(ctx.BackupRoot);
        Directory.CreateDirectory(dir);

        var programs = InstalledPrograms.Read(ctx.Profile);
        await File.WriteAllTextAsync(Path.Combine(dir, "Programme.txt"), InstalledPrograms.ToText(programs), ct);
        await File.WriteAllTextAsync(Path.Combine(dir, "programme.json"), JsonSerializer.Serialize(programs, new JsonSerializerOptions { WriteIndented = true }), ct);
        await File.WriteAllTextAsync(Path.Combine(dir, "Programme.html"), ReportWriter.ProgramList(programs, ctx.Manifest), ct);
        result.Notes.Add($"{programs.Count} installierte Programme erfasst.");

        string? winget = Winget.Locate();
        if (winget == null)
        {
            result.Notes.Add("winget (Windows-Paketmanager) wurde nicht gefunden – es wurde nur die Liste erstellt.");
            return;
        }
        ctx.Log.Info("Ermittle Programme für die automatische Neuinstallation (winget) …");
        string file = Path.Combine(dir, WingetFile);
        if (await Winget.ExportAsync(winget, file, ctx.Log, ct))
        {
            int n = Winget.ParseExport(await File.ReadAllTextAsync(file, ct)).Count;
            result.Notes.Add($"{n} Programme können auf dem neuen PC automatisch installiert werden.");
        }
        else
        {
            result.Problems.Add("winget-Export fehlgeschlagen – nur die Programmliste wurde erstellt.");
        }
    }

    public override Task AfterRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct)
    {
        string list = Path.Combine(Dir(ctx.BackupRoot), "Programme.html");
        if (File.Exists(list))
        {
            Directory.CreateDirectory(ctx.ExtraFolder);
            File.Copy(list, Path.Combine(ctx.ExtraFolder, "Programmliste alter PC.html"), overwrite: true);
            result.Notes.Add($"Programmliste liegt in „{ctx.ExtraFolder}“.");
        }
        if (File.Exists(Path.Combine(Dir(ctx.BackupRoot), WingetFile)))
            result.Notes.Add("Programme lassen sich über „Programme installieren …“ automatisch neu installieren.");
        return Task.CompletedTask;
    }
}

public sealed class WallpaperItem : MigrationItem
{
    public override string Id => "system.wallpaper";
    public override string Title => "Desktop-Hintergrundbild";
    public override string Category => Categories.System;
    public override string Description => "Das aktuelle Hintergrundbild wird übernommen";
    public override bool IsSmall => true;

    private static string Dir(string root) => Path.Combine(root, "Extras");

    public override bool IsAvailable(UserProfile profile) => Wallpaper.Find(profile) != null;

    public override Task BackupExtraAsync(BackupContext ctx, ItemResult result, CancellationToken ct)
    {
        string? source = Wallpaper.Find(ctx.Profile);
        if (source == null)
        {
            result.Notes.Add("Kein Hintergrundbild gefunden.");
            return Task.CompletedTask;
        }
        Directory.CreateDirectory(Dir(ctx.BackupRoot));
        File.Copy(source, Path.Combine(Dir(ctx.BackupRoot), "Hintergrundbild" + Wallpaper.DetectExtension(source)), overwrite: true);
        result.Notes.Add("Hintergrundbild gesichert.");
        return Task.CompletedTask;
    }

    public override Task AfterRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct)
    {
        var file = Directory.Exists(Dir(ctx.BackupRoot)) ? Directory.GetFiles(Dir(ctx.BackupRoot), "Hintergrundbild.*").FirstOrDefault() : null;
        if (file == null) return Task.CompletedTask;
        string pictures = ctx.Profile.GetFolder(KnownFolder.Pictures);
        Directory.CreateDirectory(pictures);
        string target = Path.Combine(pictures, "Hintergrundbild vom alten PC" + Path.GetExtension(file));
        File.Copy(file, target, overwrite: true);
        result.Notes.Add(Wallpaper.Apply(ctx.Profile, target));
        return Task.CompletedTask;
    }
}

public sealed class PrintersItem : MigrationItem
{
    public override string Id => "system.printers";
    public override string Title => "Druckerliste (zur Info)";
    public override string Category => Categories.System;
    public override string Description => "Welche Drucker am alten PC eingerichtet waren";
    public override string? Hint => "Drucker werden nur aufgelistet – Treiber bitte auf dem neuen PC installieren (oft automatisch).";
    public override bool IsSmall => true;

    public override Task BackupExtraAsync(BackupContext ctx, ItemResult result, CancellationToken ct)
    {
        var printers = Printers.Read(ctx.Profile);
        string? standard = Printers.ReadDefault(ctx.Profile);
        ctx.Manifest.Printers = printers;
        ctx.Manifest.DefaultPrinter = standard;
        string dir = Path.Combine(ctx.BackupRoot, "Extras");
        Directory.CreateDirectory(dir);
        var lines = printers.Select(p => p.Equals(standard, StringComparison.OrdinalIgnoreCase) ? p + "   (Standarddrucker)" : p);
        File.WriteAllLines(Path.Combine(dir, "Drucker.txt"), lines);
        result.Notes.Add(printers.Count == 0 ? "Keine Drucker gefunden." : $"Drucker: {string.Join(", ", printers)}");
        return Task.CompletedTask;
    }

    public override Task AfterRestoreAsync(RestoreContext ctx, ItemResult result, CancellationToken ct)
    {
        if (ctx.Manifest.Printers.Count == 0)
        {
            result.Notes.Add("Am alten PC waren keine Drucker eingerichtet.");
            return Task.CompletedTask;
        }
        foreach (var p in ctx.Manifest.Printers)
        {
            bool isDefault = p.Equals(ctx.Manifest.DefaultPrinter, StringComparison.OrdinalIgnoreCase);
            result.Notes.Add($"Drucker vom alten PC: {p}{(isDefault ? " (Standarddrucker)" : "")}");
        }
        result.Notes.Add("Drucker bitte über Einstellungen → Bluetooth und Geräte → Drucker und Scanner hinzufügen.");
        return Task.CompletedTask;
    }
}

public static class ItemCatalog
{
    public static List<MigrationItem> Standard() =>
    [
        .. KnownFolderItem.CreateAll(),
        new ChromiumBrowserItem("browser.chrome", "Google Chrome", @"Google\Chrome\User Data", "Chrome", "chrome",
            "Tipp: Vorher in Chrome mit dem Google-Konto anmelden und Synchronisierung aktivieren."),
        new ChromiumBrowserItem("browser.edge", "Microsoft Edge", @"Microsoft\Edge\User Data", "Edge", "msedge",
            "Tipp: Vorher in Edge mit dem Microsoft-Konto anmelden und Synchronisierung aktivieren."),
        new ChromiumBrowserItem("browser.brave", "Brave", @"BraveSoftware\Brave-Browser\User Data", "Brave", "brave"),
        MozillaProfileItem.Firefox(),
        new OutlookItem(),
        MozillaProfileItem.Thunderbird(),
        new WifiItem(),
        new ProgramsItem(),
        new WallpaperItem(),
        new PrintersItem(),
    ];

    public static MigrationItem? FromManifest(ManifestItem item, BackupManifest manifest)
    {
        if (item.Id.StartsWith("custom.", StringComparison.Ordinal))
        {
            return item.Data.TryGetValue("original", out var original)
                ? new CustomFolderItem(original, item.Data.GetValueOrDefault("folder"), manifest.ProfilePath)
                : null;
        }
        return Standard().FirstOrDefault(i => i.Id == item.Id);
    }
}
