using System.Text;
using System.Xml.Linq;
using Microsoft.Win32;

namespace ByteBote.Core;

/// <summary>WLAN-Profile über netsh exportieren/importieren.</summary>
public static class Wifi
{
    private static string Netsh => ProcessRunner.SystemTool("netsh.exe");

    public static async Task<int> ExportAsync(string folder, OperationLog log, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        string target = folder.TrimEnd('\\');
        var (_, output) = await ProcessRunner.RunAsync(Netsh, $"wlan export profile key=clear folder=\"{target}\"",
            TimeSpan.FromMinutes(1), ct, ProcessRunner.OemEncoding);
        int count = Directory.GetFiles(folder, "*.xml").Length;
        if (count == 0) log.Detail("netsh: " + output.Trim());
        return count;
    }

    public static async Task<List<(string Name, bool Ok, string Message)>> ImportAsync(string folder, CancellationToken ct)
    {
        var results = new List<(string, bool, string)>();
        if (!Directory.Exists(folder)) return results;
        foreach (var file in Directory.GetFiles(folder, "*.xml").OrderBy(f => f))
        {
            string name = ReadProfileName(file) ?? Path.GetFileNameWithoutExtension(file);
            var (code, output) = await ProcessRunner.RunAsync(Netsh, $"wlan add profile filename=\"{file}\" user=all",
                TimeSpan.FromSeconds(30), ct, ProcessRunner.OemEncoding);
            results.Add((name, code == 0, output.Trim()));
        }
        return results;
    }

    internal static string? ReadProfileName(string xmlFile)
    {
        try
        {
            var root = XDocument.Load(xmlFile).Root;
            return root?.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value;
        }
        catch
        {
            return null;
        }
    }
}

public sealed record InstalledProgram(string Name, string? Version, string? Publisher, string? InstallDate);

/// <summary>Liest die installierten Programme aus der Registry (wie "Programme und Features").</summary>
public static class InstalledPrograms
{
    private const string UninstallPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

    public static List<InstalledProgram> Read(UserProfile profile)
    {
        var result = new List<InstalledProgram>();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = hklm.OpenSubKey(UninstallPath);
                ReadKey(key, result);
            }
            catch { /* ignorieren */ }
        }
        using (var user = profile.OpenUserKey(UninstallPath)) ReadKey(user, result);

        return result
            .GroupBy(p => (p.Name.ToLowerInvariant(), p.Version))
            .Select(g => g.First())
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static void ReadKey(RegistryKey? key, List<InstalledProgram> result)
    {
        if (key == null) return;
        foreach (var sub in key.GetSubKeyNames())
        {
            try
            {
                using var k = key.OpenSubKey(sub);
                if (k == null) continue;
                if (k.GetValue("DisplayName") is not string name || string.IsNullOrWhiteSpace(name)) continue;
                if (k.GetValue("SystemComponent") is int sc && sc == 1) continue;
                if (k.GetValue("ParentKeyName") != null) continue;
                string? release = k.GetValue("ReleaseType") as string;
                if (release is "Update" or "Hotfix" or "Security Update") continue;
                if (name.StartsWith("KB", StringComparison.Ordinal) && name.Length < 12) continue;
                string? date = k.GetValue("InstallDate") as string;
                if (date is { Length: 8 }) date = $"{date[6..8]}.{date[4..6]}.{date[..4]}";
                result.Add(new InstalledProgram(name.Trim(), k.GetValue("DisplayVersion") as string,
                    k.GetValue("Publisher") as string, date));
            }
            catch { /* einzelner kaputter Eintrag */ }
        }
    }

    public static string ToText(IEnumerable<InstalledProgram> programs)
    {
        var sb = new StringBuilder();
        foreach (var p in programs)
            sb.AppendLine($"{p.Name}\t{p.Version}\t{p.Publisher}");
        return sb.ToString();
    }
}

/// <summary>Druckerliste (nur zur Information – Treiber lassen sich nicht sinnvoll kopieren).</summary>
public static class Printers
{
    private static readonly string[] Virtual =
    [
        "Microsoft Print to PDF", "Microsoft XPS Document Writer", "OneNote", "Fax", "An OneNote senden",
        "Send To OneNote", "Microsoft Shared Fax",
    ];

    public static List<string> Read(UserProfile profile)
    {
        var list = new List<string>();
        try
        {
            using var local = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Print\Printers");
            if (local != null) list.AddRange(local.GetSubKeyNames());
        }
        catch { /* ignorieren */ }

        using (var connections = profile.OpenUserKey(@"Printers\Connections"))
        {
            if (connections != null)
                list.AddRange(connections.GetSubKeyNames().Select(n => n.Replace(',', '\\'))); // ",,server,drucker" → "\\server\drucker"
        }
        return list
            .Where(n => !Virtual.Any(v => n.StartsWith(v, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static string? ReadDefault(UserProfile profile)
    {
        using var key = profile.OpenUserKey(@"Software\Microsoft\Windows NT\CurrentVersion\Windows");
        return (key?.GetValue("Device") as string)?.Split(',')[0];
    }
}

public static class Wallpaper
{
    public static string? Find(UserProfile profile)
    {
        using (var key = profile.OpenUserKey(@"Control Panel\Desktop"))
        {
            if (key?.GetValue("WallPaper") is string w && w.Length > 0 && File.Exists(w)) return w;
        }
        string transcoded = Path.Combine(profile.RoamingAppData, @"Microsoft\Windows\Themes\TranscodedWallpaper");
        return File.Exists(transcoded) ? transcoded : null;
    }

    /// <summary>Dateiendung anhand des Dateiinhalts (TranscodedWallpaper hat keine).</summary>
    public static string DetectExtension(string file)
    {
        string ext = Path.GetExtension(file);
        if (ext.Length > 0) return ext;
        try
        {
            using var fs = File.OpenRead(file);
            var head = new byte[4];
            int n = fs.Read(head, 0, 4);
            if (n >= 2 && head[0] == 0xFF && head[1] == 0xD8) return ".jpg";
            if (n >= 4 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47) return ".png";
            if (n >= 2 && head[0] == 'B' && head[1] == 'M') return ".bmp";
        }
        catch { /* Standard */ }
        return ".jpg";
    }

    public static string Apply(UserProfile profile, string imagePath)
    {
        using var key = profile.OpenUserKey(@"Control Panel\Desktop", writable: true);
        if (key == null) return "Der Benutzer ist nicht angemeldet – Hintergrund bitte von Hand setzen (Rechtsklick auf das Bild → Als Desktophintergrund festlegen).";
        key.SetValue("WallPaper", imagePath);
        if (profile.IsProcessUser && Native.SetWallpaper(imagePath)) return "Hintergrundbild wurde gesetzt.";
        return "Hintergrundbild wird nach der nächsten Anmeldung angezeigt.";
    }
}
