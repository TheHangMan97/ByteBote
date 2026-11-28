using System.Text;

namespace ByteBote.Core;

/// <summary>Protokoll: schreibt in eine Datei und (optional) an die Oberfläche.</summary>
public sealed class OperationLog : IDisposable
{
    private readonly StreamWriter? _file;
    private readonly IProgress<string>? _ui;
    private readonly object _lock = new();

    public string? FilePath { get; }

    public OperationLog(string? filePath, IProgress<string>? ui)
    {
        _ui = ui;
        if (filePath != null)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
                _file = new StreamWriter(filePath, append: true, new UTF8Encoding(true)) { AutoFlush = true };
                FilePath = filePath;
            }
            catch
            {
                _file = null;
            }
        }
    }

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
            try { _file?.WriteLine(line); } catch { /* Protokoll darf nie den Vorgang stoppen */ }
        }
        if (toUi) _ui?.Report(line);
    }

    public void Dispose()
    {
        lock (_lock) _file?.Dispose();
    }
}
