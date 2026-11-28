using System.Net;
using System.Text;

namespace ByteBote.Core;

/// <summary>Erstellt den HTML-Bericht nach Sicherung/Wiederherstellung.</summary>
public static class ReportWriter
{
    private const string Css = """
        body{font-family:"Segoe UI",Arial,sans-serif;margin:0;background:#f5f7fa;color:#202020;line-height:1.45}
        header{background:#0f6cbd;color:#fff;padding:24px 32px}
        header h1{margin:0;font-size:24px;font-weight:600}
        header p{margin:4px 0 0;opacity:.85}
        main{max-width:1000px;margin:0 auto;padding:24px 32px 48px}
        .card{background:#fff;border:1px solid #e1e4e8;border-radius:8px;padding:16px 20px;margin-bottom:16px}
        .status{font-size:20px;font-weight:600}
        .ok{color:#107c10}.warn{color:#9d5d00}.err{color:#c42b1c}
        table{border-collapse:collapse;width:100%;background:#fff}
        th,td{text-align:left;padding:8px 10px;border-bottom:1px solid #e1e4e8;vertical-align:top}
        th{background:#f0f2f5;font-weight:600}
        td.num{text-align:right;white-space:nowrap}
        dl{display:grid;grid-template-columns:max-content 1fr;gap:4px 16px;margin:0}
        dt{color:#606060}
        h2{font-size:18px;margin:28px 0 10px}
        h3{font-size:15px;margin:0 0 6px}
        ul{margin:6px 0;padding-left:22px}
        details{margin-top:6px}
        summary{cursor:pointer;color:#0f6cbd}
        code{font-size:12px;word-break:break-all}
        .todo li{margin:4px 0}
        footer{color:#808080;font-size:12px;margin-top:32px}
        """;

    public static string Write(OperationResult result, BackupManifest manifest, string path)
    {
        try
        {
            File.WriteAllText(path, Build(result, manifest), new UTF8Encoding(true));
            return path;
        }
        catch
        {
            string fallback = Path.Combine(Path.GetTempPath(), Path.GetFileName(path));
            File.WriteAllText(fallback, Build(result, manifest), new UTF8Encoding(true));
            return fallback;
        }
    }

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    internal static string Build(OperationResult r, BackupManifest m)
    {
        var sb = new StringBuilder();
        string title = $"ByteBote – Bericht {r.Kind}";
        sb.Append($"<!DOCTYPE html><html lang=\"de\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>{E(title)}</title><style>{Css}</style></head><body>");
        sb.Append($"<header><h1>{E(title)}</h1><p>{r.Started:dd.MM.yyyy, HH:mm} Uhr</p></header><main>");

        string statusClass = r.Cancelled ? "err" : r.HasWarnings ? "warn" : "ok";
        string statusText = r.AbortReason != null ? "Unterbrochen – " + r.AbortReason
            : r.Cancelled ? "Abgebrochen – nicht alles wurde übertragen"
            : r.HasWarnings ? "Abgeschlossen – mit Hinweisen (siehe unten)"
            : "Erfolgreich abgeschlossen";
        sb.Append($"<div class=\"card\"><div class=\"status {statusClass}\">{E(statusText)}</div><dl style=\"margin-top:10px\">");
        sb.Append($"<dt>Alter PC</dt><dd>{E(m.ComputerName)} – Benutzer {E(m.UserName)} ({E(m.WindowsVersion)})</dd>");
        if (r.IsRestore) sb.Append($"<dt>Neuer PC</dt><dd>{E(Environment.MachineName)} ({E(SystemHelper.WindowsVersion())})</dd>");
        sb.Append($"<dt>Sicherung</dt><dd><code>{E(r.BackupRoot)}</code></dd>");
        sb.Append($"<dt>Übertragen</dt><dd>{Format.Number(r.FilesCopied)} Dateien, {Format.Bytes(r.BytesCopied)}</dd>");
        sb.Append($"<dt>Dauer</dt><dd>{Format.Duration(r.Finished - r.Started)}</dd>");
        sb.Append("</dl></div>");

        sb.Append("<h2>Übersicht</h2><table><tr><th>Bereich</th><th>Status</th><th>Dateien</th><th>Datenmenge</th><th>Übersprungen</th><th>Fehler</th></tr>");
        foreach (var item in r.Items)
        {
            var s = item.Stats;
            string cls = item.Cancelled || item.Failed ? "err" : item.HasWarnings ? "warn" : "ok";
            long skipped = s.FilesUnchanged + s.FilesKeptExisting + s.FilesCloudOnly;
            sb.Append($"<tr><td>{E(item.Title)}</td><td class=\"{cls}\">{E(item.StatusText)}</td><td class=\"num\">{Format.Number(s.FilesCopied)}</td>" +
                      $"<td class=\"num\">{Format.Bytes(s.BytesCopied)}</td><td class=\"num\">{Format.Number(skipped)}</td><td class=\"num\">{Format.Number(s.FilesFailed)}</td></tr>");
        }
        sb.Append("</table>");

        sb.Append("<h2>Details</h2>");
        foreach (var item in r.Items)
        {
            var s = item.Stats;
            bool any = item.Notes.Count > 0 || item.Problems.Count > 0 || s.Errors.Count > 0 || s.FilesCloudOnly > 0 || s.FilesKeptExisting > 0;
            if (!any) continue;
            sb.Append($"<div class=\"card\"><h3>{E(item.Title)}</h3><ul>");
            foreach (var n in item.Notes) sb.Append($"<li>{E(n)}</li>");
            foreach (var p in item.Problems) sb.Append($"<li class=\"warn\">{E(p)}</li>");
            if (s.FilesCloudOnly > 0)
                sb.Append($"<li>{Format.Number(s.FilesCloudOnly)} Dateien liegen nur in OneDrive (Cloud) und wurden nicht kopiert – nach der OneDrive-Anmeldung sind sie wieder da.</li>");
            if (s.FilesKeptExisting > 0)
                sb.Append($"<li>{Format.Number(s.FilesKeptExisting)} bereits vorhandene Dateien wurden nicht überschrieben.</li>");
            sb.Append("</ul>");
            if (s.Errors.Count > 0)
            {
                sb.Append($"<details><summary>{Format.Number(s.FilesFailed)} Dateien konnten nicht kopiert werden (meist geöffnete oder gesperrte Dateien)</summary><ul>");
                foreach (var e in s.Errors.Take(200)) sb.Append($"<li><code>{E(e)}</code></li>");
                if (s.Errors.Count > 200) sb.Append($"<li>… weitere im Protokoll</li>");
                sb.Append("</ul></details>");
            }
            sb.Append("</div>");
        }

        sb.Append("<h2>Noch zu tun</h2><div class=\"card\"><ul class=\"todo\">");
        if (!r.IsRestore && r.Cancelled)
        {
            sb.Append("<li><b>Sicherung fortsetzen:</b> Festplatte (wieder) anschließen, ByteBote starten, „Alten PC sichern“ wählen und dasselbe Ziel auswählen – ByteBote bietet dann an, die Sicherung fortzusetzen. Bereits kopierte Dateien werden übersprungen.</li>");
            sb.Append("<li>Bricht die Verbindung zur Festplatte öfter ab: anderen USB-Anschluss direkt am PC verwenden (keinen Hub), anderes Kabel probieren, Laptop ans Netzteil.</li>");
        }
        else if (!r.IsRestore)
        {
            sb.Append("<li>Festplatte an den neuen PC anschließen, <b>ByteBote.exe</b> starten und „Neuen PC einrichten“ wählen.</li>");
            sb.Append("<li>Browser-Passwörter: vorher Synchronisierung aktivieren (Google-/Microsoft-Konto) oder Passwörter exportieren.</li>");
            sb.Append("<li>Lizenzschlüssel und Zugangsdaten (E-Mail-Konten, Office, Antivirus …) notieren.</li>");
            sb.Append("<li>Die Sicherung enthält ggf. WLAN-Passwörter im Klartext – Festplatte sicher aufbewahren.</li>");
        }
        else
        {
            sb.Append("<li>Programme installieren (Button „Programme installieren …“ in ByteBote) und Lizenzen aktivieren.</li>");
            sb.Append("<li>Browser öffnen, anmelden und Synchronisierung einschalten – damit kommen auch die Passwörter zurück.</li>");
            sb.Append("<li>E-Mail-Konten in Outlook/Mail-App neu einrichten; PST-Dateien ggf. einbinden.</li>");
            sb.Append("<li>OneDrive anmelden (falls genutzt) und Drucker einrichten.</li>");
            sb.Append("<li>Stichprobe machen: Sind die wichtigsten Dateien da? Danach die Sicherung sicher aufbewahren oder löschen.</li>");
        }
        sb.Append("</ul></div>");

        sb.Append($"<footer>Erstellt mit ByteBote {E(AppInfo.Version)} · {E(AppInfo.RepositoryUrl)}");
        if (r.LogPath != null) sb.Append($"<br>Ausführliches Protokoll: <code>{E(r.LogPath)}</code>");
        sb.Append("</footer></main></body></html>");
        return sb.ToString();
    }

    public static string ProgramList(IReadOnlyList<InstalledProgram> programs, BackupManifest m)
    {
        var sb = new StringBuilder();
        sb.Append($"<!DOCTYPE html><html lang=\"de\"><head><meta charset=\"utf-8\"><title>Programme – {E(m.ComputerName)}</title><style>{Css}</style></head><body>");
        sb.Append($"<header><h1>Installierte Programme</h1><p>PC „{E(m.ComputerName)}“, Stand {m.CreatedAt:dd.MM.yyyy}</p></header><main>");
        sb.Append($"<p>{programs.Count} Programme. Haken setzen, was auf dem neuen PC installiert wurde (Ausdruck als Checkliste).</p>");
        sb.Append("<table><tr><th></th><th>Programm</th><th>Version</th><th>Hersteller</th><th>Installiert</th></tr>");
        foreach (var p in programs)
            sb.Append($"<tr><td><input type=\"checkbox\"></td><td>{E(p.Name)}</td><td>{E(p.Version)}</td><td>{E(p.Publisher)}</td><td>{E(p.InstallDate)}</td></tr>");
        sb.Append("</table></main></body></html>");
        return sb.ToString();
    }
}
