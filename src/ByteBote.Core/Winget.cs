using System.Text;
using System.Text.Json;

namespace ByteBote.Core;

public sealed record WingetPackage(string Id, string Source)
{
    public bool IsStore => Source.Equals("msstore", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Windows-Paketmanager "winget": Programme exportieren und neu installieren.</summary>
public static class Winget
{
    /// <summary>Laufzeitbibliotheken & Co., die meist schon da sind oder automatisch mitkommen.</summary>
    private static readonly string[] NoisePrefixes =
    [
        "Microsoft.VCRedist", "Microsoft.VCLibs", "Microsoft.DotNet", "Microsoft.UI.Xaml", "Microsoft.WindowsAppRuntime",
        "Microsoft.Edge", "Microsoft.EdgeWebView2Runtime", "Microsoft.AppInstaller", "Microsoft.OneDrive",
        "Microsoft.DesktopAppInstaller", "Microsoft.WindowsTerminal", "Microsoft.Teams.Free",
    ];

    public static string? Locate()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string candidate = Path.Combine(dir.Trim(), "winget.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch { /* ungültiger PATH-Eintrag */ }
        }

        string alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
        if (File.Exists(alias)) return alias;

        // Läuft das Programm unter einem anderen Admin-Konto, fehlt der Alias – direkt im WindowsApps-Ordner suchen
        try
        {
            string apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            return Directory.GetDirectories(apps, "Microsoft.DesktopAppInstaller_*__8wekyb3d8bbwe")
                .Select(d => (Dir: d, Version: ParseVersion(Path.GetFileName(d))))
                .OrderByDescending(x => x.Version)
                .Select(x => Path.Combine(x.Dir, "winget.exe"))
                .FirstOrDefault(File.Exists);
        }
        catch
        {
            return null;
        }
    }

    private static Version ParseVersion(string folderName)
    {
        var parts = folderName.Split('_');
        return parts.Length > 1 && Version.TryParse(parts[1], out var v) ? v : new Version(0, 0);
    }

    public static async Task<bool> ExportAsync(string winget, string outputFile, OperationLog log, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputFile)!);
        var (code, output) = await ProcessRunner.RunAsync(winget,
            $"export -o \"{outputFile}\" --accept-source-agreements --disable-interactivity",
            TimeSpan.FromMinutes(5), ct, Encoding.UTF8);
        log.Detail($"winget export (Code {code}): {output.Trim()}");
        return File.Exists(outputFile);
    }

    public static List<WingetPackage> ParseExport(string json)
    {
        var list = new List<WingetPackage>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("Sources", out var sources)) return list;
        foreach (var source in sources.EnumerateArray())
        {
            string sourceName = source.TryGetProperty("SourceDetails", out var details) &&
                                details.TryGetProperty("Name", out var n) ? n.GetString() ?? "winget" : "winget";
            if (!source.TryGetProperty("Packages", out var packages)) continue;
            foreach (var p in packages.EnumerateArray())
            {
                if (p.TryGetProperty("PackageIdentifier", out var id) && id.GetString() is { Length: > 0 } s)
                    list.Add(new WingetPackage(s, sourceName));
            }
        }
        return list
            .DistinctBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p.IsStore)
            .ThenBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Soll das Paket standardmäßig zum Installieren angehakt sein?</summary>
    public static bool IsDefaultSelected(WingetPackage p) =>
        !p.IsStore && !NoisePrefixes.Any(prefix => p.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    public static Task<(int ExitCode, string Output)> InstallAsync(string winget, WingetPackage p, Action<string>? onLine, CancellationToken ct) =>
        ProcessRunner.RunAsync(winget,
            $"install --id \"{p.Id}\" --exact --source \"{p.Source}\" --accept-package-agreements --accept-source-agreements --silent --disable-interactivity",
            TimeSpan.FromMinutes(30), ct, Encoding.UTF8, onLine);

    public static string DescribeExitCode(int code) => unchecked((uint)code) switch
    {
        0 => "Installiert",
        0x8A15002B => "Bereits aktuell",
        0x8A150061 => "Bereits installiert",
        0x8A150014 => "Nicht gefunden",
        0x8A150101 or 0x8A150102 => "Installation läuft bereits / Neustart nötig",
        0x8A150109 => "Neustart erforderlich",
        0xFFFFFFFF => "Zeitüberschreitung",
        _ => $"Fehler (Code 0x{unchecked((uint)code):X8})",
    };

    public static bool IsSuccess(int code) => unchecked((uint)code) is 0 or 0x8A15002B or 0x8A150061 or 0x8A150109;

    /// <summary>Fortschrittsbalken & Spinner aus der winget-Ausgabe aussortieren.</summary>
    public static bool IsNoise(string line)
    {
        string t = line.Trim();
        return t.Length == 0 || t.Length <= 2 || t.Contains('█') || t.Contains('▒') || t is "-" or "\\" or "|" or "/";
    }
}
