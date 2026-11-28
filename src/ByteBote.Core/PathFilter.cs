using System.Text.RegularExpressions;

namespace ByteBote.Core;

/// <summary>Legt fest, welche Ordner/Dateien beim Kopieren ausgelassen werden.</summary>
public sealed class PathFilter
{
    private readonly HashSet<string> _excludedDirs = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Regex> _excludedFiles = new();
    private HashSet<string>? _onlyExtensions;

    /// <summary>false = nur Dateien direkt im Quellordner, keine Unterordner.</summary>
    public bool Recursive { get; init; } = true;

    public PathFilter ExcludeDirs(params string[] names)
    {
        foreach (var n in names) _excludedDirs.Add(n);
        return this;
    }

    /// <summary>Platzhalter * und ? sind erlaubt, z. B. "*.tmp".</summary>
    public PathFilter ExcludeFiles(params string[] patterns)
    {
        foreach (var p in patterns) _excludedFiles.Add(WildcardToRegex(p));
        return this;
    }

    /// <summary>Nur Dateien mit diesen Endungen (z. B. ".pst").</summary>
    public PathFilter OnlyExtensions(params string[] extensions)
    {
        _onlyExtensions ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in extensions) _onlyExtensions.Add(e.StartsWith('.') ? e : "." + e);
        return this;
    }

    public bool IsDirExcluded(string name) => !Recursive || _excludedDirs.Contains(name);

    public bool IsFileExcluded(string name)
    {
        if (_onlyExtensions != null && !_onlyExtensions.Contains(Path.GetExtension(name))) return true;
        foreach (var r in _excludedFiles)
            if (r.IsMatch(name)) return true;
        return false;
    }

    /// <summary>Dateien, die nie kopiert werden.</summary>
    public static PathFilter Standard() => new PathFilter().ExcludeFiles("Thumbs.db", "*" + CopyEngine.TempSuffix, "~$*");

    private static Regex WildcardToRegex(string pattern) =>
        new("^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
