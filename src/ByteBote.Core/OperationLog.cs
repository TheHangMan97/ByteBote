using System.Text;

namespace ByteBote.Core;

/// <summary>
/// Protokoll: schreibt in eine Datei und (optional) an die Oberfläche.
/// Darf niemals den eigentlichen Vorgang stoppen – auch nicht, wenn das Laufwerk mit der Protokolldatei verschwindet.
/// </summary>
public sealed class OperationLog : IDisposable
{
    private static readonly Encoding Utf8Bom = new UTF8Encoding(true);
    private readonly IProgress<string>? _ui;
    private readonly object _lock = new();
    private StreamWriter? _file;
    private bool _broken;

    public string? FilePath { get; }

    public OperationLog(string? filePath, IProgress<string>? ui)
    {
        _ui = ui;
        if (filePath == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            _file = Open(filePath);
            FilePath = filePath;
        }
        catch
        {
            _file = null;
        }
    }

    private static StreamWriter Open(string path) => new(path, append: true, Utf8Bom) { AutoFlush = true };

    public void Info(string message) => Write("", message, toUi: true);
    public void Warn(string message) => Write("WARNUNG: ", message, toUi: true);
    public void Error(string message) => Write("FEHLER: ", message, toUi: true);

    /// <summary>Nur in die Datei (für Details, die die Oberfläche fluten würden).</summary>
    public void Detail(string message) => Write("", message, toUi: false);

    private void Write(string prefix, string message, bool toUi)
    {
        string line = $"{DateTime.Now:HH:mm:ss}  {prefix}{message}";
        lock (_lock)
        {
            if (FilePath != null)
            {
                try
                {
                    // Nach einem Fehler (z. B. Festplatte kurz getrennt) die Datei neu öffnen
                    if (_broken || _file == null)
                    {
                        try { _file?.Dispose(); } catch { /* ungültiger Handle */ }
                        _file = Open(FilePath);
                        _broken = false;
                    }
                    _file.WriteLine(line);
                }
                catch
                {
                    _broken = true;
                }
            }
        }
        if (toUi) _ui?.Report(line);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            try { _file?.Dispose(); } catch { /* Laufwerk evtl. weg – egal */ }
            _file = null;
        }
    }
}
