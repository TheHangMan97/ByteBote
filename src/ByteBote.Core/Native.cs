using System.Runtime.InteropServices;
using System.Security.Principal;

namespace ByteBote.Core;

internal static class Native
{
    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSQuerySessionInformationW(IntPtr server, uint sessionId, int infoClass, out IntPtr buffer, out uint bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfoW(uint action, uint param, string value, uint winIni);

    private const int WTSUserName = 5;
    private const int WTSDomainName = 7;

    /// <summary>Benutzer, der gerade am Bildschirm angemeldet ist (kann vom Admin abweichen, mit dem das Programm läuft).</summary>
    public static (string? User, string? Sid) GetConsoleUser()
    {
        try
        {
            uint session = WTSGetActiveConsoleSessionId();
            if (session == 0xFFFFFFFF) return (null, null);
            string? user = Query(session, WTSUserName);
            string? domain = Query(session, WTSDomainName);
            if (string.IsNullOrEmpty(user)) return (null, null);
            try
            {
                var account = new NTAccount(string.IsNullOrEmpty(domain) ? user : domain + "\\" + user);
                var sid = (SecurityIdentifier)account.Translate(typeof(SecurityIdentifier));
                return (user, sid.Value);
            }
            catch
            {
                return (user, null);
            }
        }
        catch
        {
            return (null, null);
        }
    }

    private static string? Query(uint session, int infoClass)
    {
        if (!WTSQuerySessionInformationW(IntPtr.Zero, session, infoClass, out var buffer, out _)) return null;
        try
        {
            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    /// <summary>Verhindert Standby, solange ein Vorgang läuft.</summary>
    public static void PreventSleep(bool on)
    {
        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x1;
        try { SetThreadExecutionState(on ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED : ES_CONTINUOUS); } catch { /* nicht kritisch */ }
    }

    public static bool SetWallpaper(string path)
    {
        const uint SPI_SETDESKWALLPAPER = 0x14, SPIF_UPDATEINIFILE = 1, SPIF_SENDCHANGE = 2;
        try { return SystemParametersInfoW(SPI_SETDESKWALLPAPER, 0, path, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE); } catch { return false; }
    }
}

/// <summary>Öffentliche Systemfunktionen für die Oberfläche.</summary>
public static class SystemHelper
{
    public static void PreventSleep(bool on) => Native.PreventSleep(on);

    public static bool IsAdministrator()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static string WindowsVersion()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string product = key?.GetValue("ProductName") as string ?? "Windows";
            string display = key?.GetValue("DisplayVersion") as string ?? "";
            int.TryParse(key?.GetValue("CurrentBuildNumber") as string, out int build);
            // Windows 11 meldet sich in der Registry weiterhin als "Windows 10"
            if (build >= 22000) product = product.Replace("Windows 10", "Windows 11");
            return $"{product} {display} (Build {build})".Trim();
        }
        catch
        {
            return Environment.OSVersion.VersionString;
        }
    }
}
