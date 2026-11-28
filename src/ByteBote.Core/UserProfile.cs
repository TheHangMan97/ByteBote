using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ByteBote.Core;

public enum KnownFolder { Desktop, Documents, Pictures, Music, Videos, Downloads }

/// <summary>Ein Windows-Benutzerprofil (C:\Users\Name).</summary>
public sealed class UserProfile
{
    private static readonly Dictionary<KnownFolder, (string Registry, string Default)> FolderMap = new()
    {
        [KnownFolder.Desktop] = ("Desktop", "Desktop"),
        [KnownFolder.Documents] = ("Personal", "Documents"),
        [KnownFolder.Pictures] = ("My Pictures", "Pictures"),
        [KnownFolder.Music] = ("My Music", "Music"),
        [KnownFolder.Videos] = ("My Video", "Videos"),
        [KnownFolder.Downloads] = ("{374DE290-123F-4565-9164-39C4925E467B}", "Downloads"),
    };

    public required string Sid { get; init; }
    public required string ProfilePath { get; init; }
    /// <summary>Das Programm läuft unter diesem Konto.</summary>
    public bool IsProcessUser { get; init; }
    /// <summary>Dieses Konto ist gerade am Bildschirm angemeldet.</summary>
    public bool IsConsoleUser { get; init; }

    public string UserName => Path.GetFileName(ProfilePath.TrimEnd('\\', '/'));
    public string RoamingAppData => Path.Combine(ProfilePath, "AppData", "Roaming");
    public string LocalAppData => Path.Combine(ProfilePath, "AppData", "Local");

    public override string ToString()
    {
        string tag = IsConsoleUser ? "  – gerade angemeldet" : IsProcessUser ? "  – Administrator dieses Programms" : "";
        return $"{UserName}   ({ProfilePath}){tag}";
    }

    /// <summary>Öffnet einen Schlüssel in der Registry dieses Benutzers (nur möglich, wenn er angemeldet ist).</summary>
    public RegistryKey? OpenUserKey(string subPath, bool writable = false)
    {
        try
        {
            return IsProcessUser
                ? Registry.CurrentUser.OpenSubKey(subPath, writable)
                : Registry.Users.OpenSubKey(Sid + "\\" + subPath, writable);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Tatsächlicher Pfad eines Benutzerordners – berücksichtigt Umleitungen (z. B. nach OneDrive).</summary>
    public string GetFolder(KnownFolder folder)
    {
        var (regName, defaultName) = FolderMap[folder];
        using var key = OpenUserKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
        if (key?.GetValue(regName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string raw && raw.Length > 0)
        {
            string path = ExpandForProfile(raw, ProfilePath, IsProcessUser);
            if (!path.Contains('%') && IsAbsoluteWindowsPath(path)) return path;
        }
        return Path.Combine(ProfilePath, defaultName);
    }

    internal static string ExpandForProfile(string raw, string profilePath, bool expandProcessVariables)
    {
        string result = Regex.Replace(raw, "%USERPROFILE%", profilePath.Replace("$", "$$"), RegexOptions.IgnoreCase);
        if (result.Contains('%') && expandProcessVariables) result = Environment.ExpandEnvironmentVariables(result);
        return result;
    }

    internal static bool IsAbsoluteWindowsPath(string path) =>
        (path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && path[2] == '\\') || path.StartsWith(@"\\");
}

public static class UserProfiles
{
    /// <summary>Alle echten Benutzerprofile dieses PCs; der angemeldete Benutzer steht oben.</summary>
    public static List<UserProfile> Enumerate()
    {
        string? processSid = null;
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            processSid = id.User?.Value;
        }
        catch { /* ignorieren */ }

        var (consoleUser, consoleSid) = Native.GetConsoleUser();
        var list = new List<UserProfile>();

        using (var profileList = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList"))
        {
            if (profileList != null)
            {
                foreach (string sid in profileList.GetSubKeyNames())
                {
                    // S-1-5-21: lokale/Domänen-Konten, S-1-12-1: Microsoft Entra (Azure AD)
                    bool realUser = sid.StartsWith("S-1-5-21-") || sid.StartsWith("S-1-12-1-");
                    if (!realUser || sid.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
                    using var key = profileList.OpenSubKey(sid);
                    if (key?.GetValue("ProfileImagePath") is not string path || !Directory.Exists(path)) continue;
                    bool isConsole = consoleSid != null
                        ? sid == consoleSid
                        : consoleUser != null && Path.GetFileName(path).Equals(consoleUser, StringComparison.OrdinalIgnoreCase);
                    list.Add(new UserProfile { Sid = sid, ProfilePath = path, IsProcessUser = sid == processSid, IsConsoleUser = isConsole });
                }
            }
        }

        if (processSid != null && !list.Any(p => p.IsProcessUser))
        {
            list.Add(new UserProfile
            {
                Sid = processSid,
                ProfilePath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                IsProcessUser = true,
                IsConsoleUser = processSid == consoleSid,
            });
        }

        return list
            .OrderByDescending(p => p.IsConsoleUser)
            .ThenByDescending(p => p.IsProcessUser)
            .ThenBy(p => p.UserName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
