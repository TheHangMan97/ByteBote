using System.Diagnostics;
using System.Text;
using ByteBote.Core;
using ByteBote.Core.Items;

namespace ByteBote.UI;

internal sealed class ProgressPage : UserControl
{
    private readonly MainForm _main;
    private readonly bool _isRestore;
    private readonly string _backupRoot;
    private readonly Func<IProgress<OperationProgress>, IProgress<string>, CancellationToken, Task<OperationResult>> _run;
    private readonly CancellationTokenSource _cts = new();

    private readonly Label _status;
    private readonly Label _step;
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Fill, Maximum = 1000, Style = ProgressBarStyle.Continuous };
    private readonly Label _file;
    private readonly Label _stats;
    private readonly TextBox _log = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 9F),
        BackColor = Color.White,
        WordWrap = false,
    };
    private readonly Button _cancel = Ui.Secondary("Abbrechen");
    private readonly Button _report = Ui.Primary("Bericht öffnen");
    private readonly Button _folder = Ui.Secondary("Ordner öffnen");
    private readonly Button _programs = Ui.Primary("Programme installieren …");
    private readonly Button _home = Ui.Secondary("Zur Startseite");

    private readonly StringBuilder _pendingLog = new();
    private readonly System.Windows.Forms.Timer _logTimer = new() { Interval = 250 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Queue<(double Seconds, long Bytes)> _samples = new();
    private OperationResult? _result;

    public ProgressPage(MainForm main, bool isRestore, string backupRoot,
        Func<IProgress<OperationProgress>, IProgress<string>, CancellationToken, Task<OperationResult>> run)
    {
        _main = main;
        _isRestore = isRestore;
        _backupRoot = backupRoot;
        _run = run;
        BackColor = Theme.Background;

        var layout = Ui.Table(1);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _status = Ui.Text(isRestore ? "Daten werden übernommen …" : "Daten werden gesichert …", Theme.Title, Theme.Accent);
        Ui.AddFull(layout, _status);
        _step = Ui.Wrapping("Vorbereitung …", layout, Theme.Heading);
        Ui.AddFull(layout, _step);
        Ui.AddFull(layout, _bar, SizeType.Absolute, Ui.S(30));
        _file = new Label { AutoSize = false, AutoEllipsis = true, Dock = DockStyle.Fill, Font = Theme.Small, ForeColor = Theme.Muted, Margin = new Padding(0, Ui.S(4), 0, 0) };
        Ui.AddFull(layout, _file, SizeType.Absolute, Ui.S(24));
        _stats = Ui.Wrapping("", layout, Theme.Base);
        Ui.AddFull(layout, _stats);

        var logLabel = Ui.Text("Protokoll:", Theme.Small, Theme.Muted);
        logLabel.Margin = new Padding(0, Ui.S(10), 0, Ui.S(2));
        Ui.AddFull(layout, logLabel);
        Ui.AddFull(layout, _log, SizeType.Percent, 100);

        _report.Visible = _folder.Visible = _programs.Visible = _home.Visible = false;
        Ui.AddFull(layout, Ui.NavBar(_cancel, _report, _programs, _folder, _home));
        Controls.Add(layout);

        _cancel.Click += (_, _) => Cancel();
        _report.Click += (_, _) => { if (_result?.ReportPath != null) Ui.Open(_result.ReportPath); };
        _folder.Click += (_, _) => Ui.OpenFolder(_isRestore && _result?.ExtraFolder is { } extra && Directory.Exists(extra) ? extra : _backupRoot);
        _programs.Click += (_, _) => _main.ShowPrograms(_backupRoot);
        _home.Click += (_, _) => _main.ShowStart();
        _logTimer.Tick += (_, _) => FlushLog();

        Load += async (_, _) => await RunAsync();
    }

    private async Task RunAsync()
    {
        _main.IsBusy = true;
        SystemHelper.PreventSleep(true);
        _logTimer.Start();
        var progress = new Progress<OperationProgress>(OnProgress);
        var log = new Progress<string>(line =>
        {
            lock (_pendingLog) _pendingLog.AppendLine(line);
        });

        try
        {
            _result = await _run(progress, log, _cts.Token);
        }
        catch (Exception ex)
        {
            lock (_pendingLog) _pendingLog.AppendLine("FEHLER: " + ex);
            MessageBox.Show(this, "Der Vorgang ist fehlgeschlagen:\n\n" + ex.Message, "ByteBote", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _main.IsBusy = false;
            SystemHelper.PreventSleep(false);
        }

        if (IsDisposed) return;
        FlushLog();
        _logTimer.Stop();
        ShowFinished();
    }

    private void OnProgress(OperationProgress p)
    {
        if (IsDisposed) return;
        _step.Text = $"Schritt {p.Step} von {p.StepCount}:  {p.StepTitle}";
        var c = p.Copy;
        if (c.BytesTotal > 0)
            _bar.Value = (int)Math.Clamp(c.BytesDone * 1000 / c.BytesTotal, 0, 1000);
        if (c.WaitingFor != null)
        {
            _file.Text = $"⚠  Laufwerk {c.WaitingFor} ist nicht erreichbar – bitte Kabel/Anschluss prüfen. ByteBote wartet und macht automatisch weiter …";
            _file.ForeColor = Theme.Error;
            return;
        }
        _file.ForeColor = Theme.Muted;
        _file.Text = c.CurrentFile ?? "";

        double now = _clock.Elapsed.TotalSeconds;
        _samples.Enqueue((now, c.BytesDone));
        while (_samples.Count > 2 && now - _samples.Peek().Seconds > 8) _samples.Dequeue();
        var first = _samples.Peek();
        double speed = now - first.Seconds > 0.5 ? (c.BytesDone - first.Bytes) / (now - first.Seconds) : 0;

        string text = $"{Format.Bytes(c.BytesDone)} von {Format.Bytes(c.BytesTotal)}   ·   {Format.Number(c.FilesDone)} Dateien";
        if (speed > 1024)
        {
            text += $"   ·   {Format.Bytes((long)speed)}/s";
            long remaining = c.BytesTotal - c.BytesDone;
            if (remaining > 0) text += $"   ·   noch ca. {Format.Duration(TimeSpan.FromSeconds(remaining / speed))}";
        }
        _stats.Text = text;
    }

    private void FlushLog()
    {
        string text;
        lock (_pendingLog)
        {
            if (_pendingLog.Length == 0) return;
            text = _pendingLog.ToString();
            _pendingLog.Clear();
        }
        if (_log.TextLength > 400_000) _log.Text = _log.Text[^200_000..];
        _log.AppendText(text);
    }

    private void Cancel()
    {
        if (MessageBox.Show(this, "Vorgang wirklich abbrechen?\n\nBereits kopierte Daten bleiben erhalten.", "ByteBote",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        _cts.Cancel();
        _cancel.Enabled = false;
        _cancel.Text = "Wird abgebrochen …";
    }

    private void ShowFinished()
    {
        _cancel.Visible = false;
        _home.Visible = true;
        _file.Text = "";

        if (_result == null)
        {
            _status.Text = "Fehlgeschlagen";
            _status.ForeColor = Theme.Error;
            _folder.Visible = Directory.Exists(_backupRoot);
            return;
        }

        _report.Visible = _result.ReportPath != null;
        _folder.Visible = true;
        _folder.Text = _isRestore ? "„Vom alten PC“ öffnen" : "Sicherung öffnen";
        if (_isRestore && !(_result.ExtraFolder is { } extra && Directory.Exists(extra))) _folder.Visible = false;
        _programs.Visible = _isRestore && !_result.Cancelled &&
                            File.Exists(Path.Combine(ProgramsItem.Dir(_backupRoot), ProgramsItem.WingetFile));

        var duration = Format.Duration(_result.Finished - _result.Started);
        if (_result.AbortReason != null)
        {
            _status.Text = "Unterbrochen – Festplatte nicht erreichbar";
            _status.ForeColor = Theme.Error;
            _step.Text = _result.AbortReason + "\n\n" + (_isRestore
                ? "Festplatte wieder anschließen und die Wiederherstellung erneut starten – bereits übertragene Dateien werden übersprungen."
                : "Festplatte wieder anschließen, „Alten PC sichern“ erneut starten und dasselbe Ziel wählen – ByteBote bietet dann an, die Sicherung fortzusetzen. Bereits kopierte Dateien werden übersprungen.");
            _report.Visible = _result.ReportPath != null && File.Exists(_result.ReportPath);
            _folder.Visible = false;
        }
        else if (_result.Cancelled)
        {
            _status.Text = "Abgebrochen";
            _status.ForeColor = Theme.Error;
            _step.Text = "Der Vorgang wurde abgebrochen – nicht alle Daten wurden übertragen.";
        }
        else if (_result.HasWarnings)
        {
            _bar.Value = 1000;
            _status.Text = "Fertig – mit Hinweisen";
            _status.ForeColor = Theme.Warning;
            int failed = (int)_result.Items.Sum(i => i.Stats.FilesFailed);
            _step.Text = failed > 0
                ? $"{Format.Number(failed)} Dateien konnten nicht kopiert werden (meist geöffnete Dateien). Details im Bericht."
                : "Einige Punkte brauchen Aufmerksamkeit – siehe Bericht.";
        }
        else
        {
            _bar.Value = 1000;
            _status.Text = _isRestore ? "Fertig! Der neue PC ist eingerichtet." : "Fertig! Die Sicherung ist komplett.";
            _status.ForeColor = Theme.Success;
            _step.Text = _isRestore
                ? "Jetzt noch Programme installieren und im Browser anmelden – siehe „Noch zu tun“ im Bericht."
                : "Nächster Schritt: Festplatte an den neuen PC anschließen und dort „Neuen PC einrichten“ wählen.";
        }
        _stats.Text = $"{Format.Number(_result.FilesCopied)} Dateien · {Format.Bytes(_result.BytesCopied)} · Dauer {duration}";

        if (!_result.Cancelled && _result.ReportPath != null) Ui.Open(_result.ReportPath);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _logTimer.Dispose();
            _cts.Dispose();
        }
        base.Dispose(disposing);
    }
}
