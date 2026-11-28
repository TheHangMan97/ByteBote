using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ByteBote.Core;

/// <summary>Hilfen rund um Browser-Profile.</summary>
public static class BrowserData
{
    /// <summary>Chrome/Edge/Brave: Caches und große, automatisch neu ladbare Daten auslassen.</summary>
    public static PathFilter ChromiumFilter() => new PathFilter()
        .ExcludeDirs(
            "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "GraphiteDawnCache",
            "GrShaderCache", "ShaderCache", "CacheStorage", "ScriptCache", "Crashpad", "Crash Reports",
            "component_crx_cache", "extensions_crx_cache", "optimization_guide_model_store",
            "OptimizationGuidePredictionModels", "OnDeviceHeadSuggestModel", "Safe Browsing", "SwReporter",
            "BrowserMetrics", "Snapshots", "WidevineCdm", "screen_ai", "hyphen-data", "MEIPreload",
            "Subresource Filter", "CertificateRevocation", "FileTypePolicies", "ZxcvbnData", "SSLErrorAssistant",
            "OriginTrials", "TrustTokenKeyCommitments", "PKIMetadata", "FirstPartySetsPreloaded", "pnacl")
        .ExcludeFiles("LOCK", "lockfile", "SingletonLock", "SingletonCookie", "SingletonSocket", "*.tmp",
            "BrowserMetrics*.pma", "CrashpadMetrics*.pma");

    /// <summary>Firefox/Thunderbird: Absturzberichte, Caches und Sperrdateien auslassen.</summary>
    public static PathFilter MozillaFilter() => new PathFilter()
        .ExcludeDirs("Crash Reports", "Pending Pings", "minidumps", "cache2", "startupCache", "thumbnails",
            "saved-telemetry-pings")
        .ExcludeFiles("parent.lock", "lock", ".parentlock", "*.tmp");

    /// <summary>
    /// Entfernt den mit Windows (DPAPI) verschlüsselten Schlüssel aus "Local State".
    /// Er ist auf einem anderen PC ohnehin nicht entschlüsselbar – ohne ihn erzeugt der Browser sauber einen neuen.
    /// </summary>
    public static bool StripOsCrypt(string localStatePath)
    {
        if (!File.Exists(localStatePath)) return false;
        string json = File.ReadAllText(localStatePath);
        string? stripped = StripOsCryptJson(json);
        if (stripped == null) return false;
        File.WriteAllText(localStatePath, stripped);
        return true;
    }

    internal static string? StripOsCryptJson(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject root || !root.ContainsKey("os_crypt")) return null;
        root.Remove("os_crypt");
        return root.ToJsonString();
    }

    /// <summary>Profilordner → Anzeigename (z. B. "Default" → "Person 1").</summary>
    internal static Dictionary<string, string> ReadProfileNames(string localStateJson)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (JsonNode.Parse(localStateJson)?["profile"]?["info_cache"] is JsonObject cache)
            {
                foreach (var (dir, info) in cache)
                {
                    string? name = info?["name"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(name)) names[dir] = name;
                }
            }
        }
        catch (JsonException) { /* egal */ }
        return names;
    }

    /// <summary>
    /// Exportiert die Lesezeichen aller Profile als HTML-Datei – lässt sich in jeden Browser importieren.
    /// Gibt die Anzahl erzeugter Dateien zurück.
    /// </summary>
    public static int ExportChromiumBookmarks(string userDataDir, string browserName, string outputDir)
    {
        if (!Directory.Exists(userDataDir)) return 0;
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string localState = Path.Combine(userDataDir, "Local State");
        if (File.Exists(localState))
        {
            try { names = ReadProfileNames(File.ReadAllText(localState)); } catch (IOException) { }
        }

        int count = 0;
        foreach (var dir in Directory.EnumerateDirectories(userDataDir))
        {
            string bookmarks = Path.Combine(dir, "Bookmarks");
            if (!File.Exists(bookmarks)) continue;
            string profileDir = Path.GetFileName(dir);
            string display = names.TryGetValue(profileDir, out var n) ? n : profileDir;
            string html;
            try
            {
                using var stream = new FileStream(bookmarks, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                html = BookmarksJsonToHtml(reader.ReadToEnd());
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                continue;
            }
            Directory.CreateDirectory(outputDir);
            File.WriteAllText(Path.Combine(outputDir, Format.SafeFileName($"{browserName} - {display}") + ".html"), html, Encoding.UTF8);
            count++;
        }
        return count;
    }

    /// <summary>Wandelt die Chrome-Lesezeichendatei (JSON) ins universelle Netscape-HTML-Format.</summary>
    internal static string BookmarksJsonToHtml(string json)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
        sb.AppendLine("<!-- Erstellt von ByteBote -->");
        sb.AppendLine("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">");
        sb.AppendLine("<TITLE>Bookmarks</TITLE>");
        sb.AppendLine("<H1>Bookmarks</H1>");
        sb.AppendLine("<DL><p>");

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("roots", out var roots))
        {
            (string Key, string Fallback, bool Toolbar)[] order =
            [
                ("bookmark_bar", "Lesezeichenleiste", true),
                ("other", "Weitere Lesezeichen", false),
                ("synced", "Mobile Lesezeichen", false),
            ];
            foreach (var (key, fallback, toolbar) in order)
            {
                if (!roots.TryGetProperty(key, out var node)) continue;
                if (!node.TryGetProperty("children", out var children) || children.GetArrayLength() == 0) continue;
                string name = node.TryGetProperty("name", out var nm) && nm.GetString() is { Length: > 0 } s ? s : fallback;
                WriteFolder(sb, name, node, 1, toolbar);
            }
        }
        sb.AppendLine("</DL><p>");
        return sb.ToString();
    }

    private static void WriteFolder(StringBuilder sb, string name, JsonElement folder, int depth, bool toolbar = false)
    {
        string indent = new(' ', depth * 4);
        string attr = toolbar ? " PERSONAL_TOOLBAR_FOLDER=\"true\"" : "";
        sb.AppendLine($"{indent}<DT><H3{attr}{DateAttr(folder)}>{WebUtility.HtmlEncode(name)}</H3>");
        sb.AppendLine($"{indent}<DL><p>");
        if (folder.TryGetProperty("children", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                string type = child.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
                string childName = child.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (type == "folder")
                {
                    WriteFolder(sb, childName, child, depth + 1);
                }
                else if (type == "url" && child.TryGetProperty("url", out var u))
                {
                    string url = u.GetString() ?? "";
                    sb.AppendLine($"{indent}    <DT><A HREF=\"{WebUtility.HtmlEncode(url)}\"{DateAttr(child)}>{WebUtility.HtmlEncode(childName)}</A>");
                }
            }
        }
        sb.AppendLine($"{indent}</DL><p>");
    }

    private static string DateAttr(JsonElement node)
    {
        // Chrome: Mikrosekunden seit 1601-01-01 → Unix-Sekunden
        if (node.TryGetProperty("date_added", out var d) && long.TryParse(d.GetString(), out long micro) && micro > 0)
        {
            long unix = micro / 1_000_000 - 11_644_473_600;
            if (unix > 0) return $" ADD_DATE=\"{unix}\"";
        }
        return "";
    }
}
