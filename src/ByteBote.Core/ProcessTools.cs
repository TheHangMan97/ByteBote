using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ByteBote.Core;

public static class ProcessRunner
{
    /// <summary>Startet ein Kommandozeilenprogramm unsichtbar und sammelt die Ausgabe.</summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(
        string fileName, string arguments, TimeSpan timeout, CancellationToken ct,
        Encoding? encoding = null, Action<string>? onLine = null)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
        };
        using var process = new Process { StartInfo = psi };
        var output = new StringBuilder();
        var sync = new object();
        void Handle(string? line)
        {
            if (line == null) return;
            lock (sync) output.AppendLine(line);
            onLine?.Invoke(line);
        }
        process.OutputDataReceived += (_, e) => Handle(e.Data);
        process.ErrorDataReceived += (_, e) => Handle(e.Data);

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* bereits beendet */ }
            if (ct.IsCancellationRequested) throw;
            lock (sync) return (-1, output + Environment.NewLine + "[Zeitüberschreitung]");
        }
        lock (sync) return (process.ExitCode, output.ToString());
    }

    /// <summary>Zeichensatz der Windows-Konsole (für netsh & Co.).</summary>
    public static Encoding OemEncoding
    {
        get
        {
            try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
            catch { return Encoding.UTF8; }
        }
    }

    public static string SystemTool(string exe) => Path.Combine(Environment.SystemDirectory, exe);
}

public static class ProcessHelper
{
    public static bool IsRunning(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        bool running = processes.Length > 0;
        foreach (var p in processes) p.Dispose();
        return running;
    }

    /// <summary>Schließt Programme freundlich, notfalls hart.</summary>
    public static async Task CloseAsync(IEnumerable<string> processNames)
    {
        var processes = processNames.SelectMany(Process.GetProcessesByName).ToList();
        foreach (var p in processes)
        {
            try { p.CloseMainWindow(); } catch { /* ignorieren */ }
        }

        var deadline = DateTime.UtcNow.AddSeconds(6);
        while (DateTime.UtcNow < deadline && processes.Any(IsAlive))
            await Task.Delay(300);

        foreach (var p in processes.Where(IsAlive))
        {
            try { p.Kill(entireProcessTree: true); } catch { /* ignorieren */ }
        }
        await Task.Delay(800);
        foreach (var p in processes) p.Dispose();

        static bool IsAlive(Process p)
        {
            try { return !p.HasExited; } catch { return false; }
        }
    }
}
