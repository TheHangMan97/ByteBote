using System.Globalization;
using System.Text;

namespace ByteBote.Core;

/// <summary>Formatierungshilfen (deutsch).</summary>
public static class Format
{
    public static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static string Bytes(long bytes)
    {
        string[] units = ["Bytes", "KB", "MB", "GB", "TB"];
        if (bytes < 1024) return $"{bytes} Bytes";
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1)
        {
            v /= 1024;
            u++;
        }
        string pattern = v >= 100 ? "0" : v >= 10 ? "0.0" : "0.00";
        return v.ToString(pattern, German) + " " + units[u];
    }

    public static string Duration(TimeSpan t)
    {
        if (t.TotalSeconds < 60) return $"{Math.Max(1, (int)Math.Round(t.TotalSeconds))} Sek.";
        if (t.TotalMinutes < 60) return $"{(int)Math.Round(t.TotalMinutes)} Min.";
        return $"{(int)t.TotalHours} Std. {t.Minutes} Min.";
    }

    public static string Number(long n) => n.ToString("N0", German);

    /// <summary>Macht aus einem beliebigen Text (z. B. einem Pfad) einen gültigen Ordnernamen.</summary>
    public static string SafeFileName(string text)
    {
        const string invalid = "<>:\"/\\|?*";
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
            sb.Append(c < 32 || invalid.Contains(c) ? '_' : c);
        string result = sb.ToString();
        while (result.Contains("__")) result = result.Replace("__", "_");
        result = result.Trim('_', ' ', '.');
        return result.Length == 0 ? "Ordner" : result;
    }
}
