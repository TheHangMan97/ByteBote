using ByteBote.Core;
using ByteBote.Core.Items;

namespace ByteBote.UI;

/// <summary>Programme vom alten PC per winget neu installieren.</summary>
internal sealed class ProgramsPage : UserControl
{
    private readonly MainForm _main;
    private readonly string _backupRoot;
    private readonly ListView _list = Ui.ItemList(("Programm (winget-ID)", 360, HorizontalAlignment.Left), ("Quelle", 90, HorizontalAlignment.Left), ("Status", 200, HorizontalAlignment.Left));
    private readonly TextBox _log = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 9F),
        BackColor = Color.White,
    };
    private readonly Label _status;
    private readonly Button _install = Ui.Primary("Ausgewählte installieren");
    private readonly Button _stop = Ui.Secondary("Nach diesem Programm stoppen");
    private readonly Button _back = Ui.Secondary("←  Zur Startseite");
    private readonly string? _winget;
    private bool _stopRequested;
    private bool _running;

    public ProgramsPage(MainForm main, string backupRoot)
    {
        _main = main;
        _backupRoot = backupRoot;
        BackColor = Theme.Background;
        _winget = Winget.Locate();

        var layout = Ui.Table(1);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Ui.AddFull(layout, Ui.Wrapping(
            "Diese Programme waren auf dem alten PC installiert und können automatisch über den Windows-Paketmanager (winget) " +
            "in der aktuellen Version installiert werden. Laufzeitbibliotheken und Store-Apps sind nicht vorausgewählt. " +
            "Was hier fehlt, steht in der kompletten Programmliste.", layout, Theme.Base, Theme.Text));

        _status = Ui.Wrapping("", layout, Theme.Heading, Theme.Text);
        Ui.AddFull(layout, _status);
        Ui.AddFull(layout, _list, SizeType.Percent, 65);

        var all = Ui.Secondary("Alle");
        var none = Ui.Secondary("Keine");
        var fullList = Ui.Secondary("Komplette Programmliste öffnen");
        Ui.AddFull(layout, Ui.Flow(all, none, fullList));
        Ui.AddFull(layout, _log, SizeType.Percent, 35);

        _stop.Visible = false;
        Ui.AddFull(layout, Ui.NavBar(_back, _install, _stop));
        Controls.Add(layout);

        all.Click += (_, _) => SetAll(true);
        none.Click += (_, _) => SetAll(false);
        fullList.Click += (_, _) =>
        {
            string file = Path.Combine(ProgramsItem.Dir(_backupRoot), "Programme.html");
            if (File.Exists(file)) Ui.Open(file);
        };
        _back.Click += (_, _) => _main.ShowStart();
        _install.Click += async (_, _) => await InstallAsync();
        _stop.Click += (_, _) =>
        {
            _stopRequested = true;
            _stop.Enabled = false;
            _stop.Text = "Stoppt nach aktuellem Programm …";
        };
        _list.ItemChecked += (_, _) => UpdateStatus();

        Load += (_, _) => LoadPackages();
    }

    private void LoadPackages()
    {
        string file = Path.Combine(ProgramsItem.Dir(_backupRoot), ProgramsItem.WingetFile);
        List<WingetPackage> packages = new();
        try
        {
            if (File.Exists(file)) packages = Winget.ParseExport(File.ReadAllText(file));
        }
        catch (Exception ex)
        {
            AppendLog("Programmliste nicht lesbar: " + ex.Message);
        }

        _list.BeginUpdate();
        foreach (var p in packages)
        {
            var lvi = new ListViewItem(p.Id) { Tag = p, Checked = Winget.IsDefaultSelected(p), UseItemStyleForSubItems = false };
            lvi.SubItems.Add(p.IsStore ? "MS Store" : p.Source);
            lvi.SubItems.Add("");
            _list.Items.Add(lvi);
        }
        _list.EndUpdate();
        Ui.FillLastColumn(_list);

        if (_winget == null)
        {
            _status.Text = "winget wurde auf diesem PC nicht gefunden. Bitte im Microsoft Store die App „App-Installer“ installieren/aktualisieren und diese Seite erneut öffnen.";
            _status.ForeColor = Theme.Error;
            _install.Enabled = false;
            return;
        }
        if (packages.Count == 0)
        {
            _status.Text = "In der Sicherung sind keine automatisch installierbaren Programme enthalten.";
            _install.Enabled = false;
            return;
        }
        UpdateStatus();
    }

    private void SetAll(bool on)
    {
        if (_running) return;
        foreach (ListViewItem lvi in _list.Items) lvi.Checked = on;
    }

    private void UpdateStatus()
    {
        if (_running || _winget == null) return;
        int n = _list.CheckedItems.Count;
        _status.Text = $"{n} von {_list.Items.Count} Programmen ausgewählt. Die Installation läuft im Hintergrund und kann einige Minuten dauern.";
        _status.ForeColor = Theme.Text;
        _install.Enabled = n > 0;
    }

    private void AppendLog(string line)
    {
        if (IsDisposed) return;
        if (_log.TextLength > 300_000) _log.Text = _log.Text[^150_000..];
        _log.AppendText(line + Environment.NewLine);
    }

    private async Task InstallAsync()
    {
        if (_winget == null) return;
        var items = _list.CheckedItems.Cast<ListViewItem>().ToList();
        if (items.Count == 0) return;

        _running = true;
        _stopRequested = false;
        _main.IsBusy = true;
        _install.Enabled = false;
        _back.Enabled = false;
        _stop.Visible = true;
        _stop.Enabled = true;
        _stop.Text = "Nach diesem Programm stoppen";
        SystemHelper.PreventSleep(true);

        int ok = 0, failed = 0, index = 0;
        var log = new Progress<string>(AppendLog);
        IProgress<string> logger = log;
        try
        {
            foreach (var lvi in items)
            {
                if (_stopRequested || IsDisposed) break;
                index++;
                var p = (WingetPackage)lvi.Tag!;
                lvi.SubItems[2].Text = "Wird installiert …";
                lvi.SubItems[2].ForeColor = Theme.Accent;
                lvi.EnsureVisible();
                _status.Text = $"Installiere {index} von {items.Count}: {p.Id}";
                AppendLog($"── {p.Id} ──");

                int code;
                try
                {
                    (code, _) = await Winget.InstallAsync(_winget, p, line => { if (!Winget.IsNoise(line)) logger.Report("  " + line.Trim()); }, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    code = -2;
                    AppendLog("  " + ex.Message);
                }
                if (IsDisposed) return;
                bool success = Winget.IsSuccess(code);
                lvi.SubItems[2].Text = code == -2 ? "Fehler beim Start" : Winget.DescribeExitCode(code);
                lvi.SubItems[2].ForeColor = success ? Theme.Success : Theme.Error;
                if (success)
                {
                    ok++;
                    lvi.Checked = false;
                }
                else
                {
                    failed++;
                }
            }
        }
        finally
        {
            _running = false;
            _main.IsBusy = false;
            SystemHelper.PreventSleep(false);
        }
        if (IsDisposed) return;

        _stop.Visible = false;
        _back.Enabled = true;
        _install.Enabled = _list.CheckedItems.Count > 0;
        _install.Text = failed > 0 ? "Fehlgeschlagene erneut versuchen" : "Ausgewählte installieren";
        _status.Text = $"Fertig: {ok} installiert" + (failed > 0 ? $", {failed} fehlgeschlagen (noch angehakt – evtl. manuell installieren)." : ".") +
                       (_stopRequested ? " (vorzeitig gestoppt)" : "");
        _status.ForeColor = failed > 0 ? Theme.Warning : Theme.Success;
    }
}
