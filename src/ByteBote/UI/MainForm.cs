using ByteBote.Core;

namespace ByteBote.UI;

internal sealed class MainForm : Form
{
    private readonly Panel _content;
    private readonly Label _title;
    private readonly Label _subtitle;

    /// <summary>Läuft gerade ein Vorgang? Dann fragt das Schließen-Kreuz nach.</summary>
    public bool IsBusy { get; set; }

    public MainForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        Ui.Scale = DeviceDpi / 96f;

        Text = $"ByteBote {AppInfo.Version}";
        Font = Theme.Base;
        BackColor = Theme.Background;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(Ui.S(820), Ui.S(620));
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize = new Size(Math.Min(Ui.S(980), screen.Width - 40), Math.Min(Ui.S(720), screen.Height - 60));
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { /* Standard-Icon */ }

        var header = new Panel { Dock = DockStyle.Top, Height = Ui.S(84), BackColor = Theme.Accent, Padding = new Padding(Ui.S(28), Ui.S(12), Ui.S(28), Ui.S(10)) };
        _title = new Label { Text = "ByteBote", Font = Theme.Header, ForeColor = Color.White, AutoSize = true, Location = new Point(Ui.S(26), Ui.S(12)) };
        _subtitle = new Label
        {
            Text = "",
            Font = Theme.Base,
            ForeColor = Color.FromArgb(225, 238, 250),
            AutoSize = false,
            AutoEllipsis = true,
            Location = new Point(Ui.S(28), Ui.S(50)),
            Size = new Size(Ui.S(600), Ui.S(24)),
        };
        header.Controls.Add(_title);
        header.Controls.Add(_subtitle);
        header.Resize += (_, _) => _subtitle.Width = Math.Max(Ui.S(100), header.ClientSize.Width - _subtitle.Left - Ui.S(28));

        _content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Ui.S(28), Ui.S(18), Ui.S(28), Ui.S(18)) };
        Controls.Add(_content);
        Controls.Add(header);

        ShowStart();
    }

    public void ShowPage(Control page, string title, string subtitle)
    {
        _content.SuspendLayout();
        var old = _content.Controls.Cast<Control>().ToList();
        _content.Controls.Clear();
        foreach (var c in old) c.Dispose();
        page.Dock = DockStyle.Fill;
        _content.Controls.Add(page);
        _content.ResumeLayout();
        _title.Text = title;
        _subtitle.Text = subtitle;
    }

    public void ShowStart() =>
        ShowPage(new StartPage(this), "ByteBote", "Bringt deine Daten sicher vom alten auf den neuen Windows-PC");

    public void ShowBackup() =>
        ShowPage(new BackupPage(this), "Alten PC sichern", "Schritt 1: Daten auf eine externe Festplatte kopieren");

    public void ShowRestore() =>
        ShowPage(new RestorePage(this), "Neuen PC einrichten", "Schritt 2: Daten von der externen Festplatte übernehmen");

    public void ShowPrograms(string backupRoot) =>
        ShowPage(new ProgramsPage(this, backupRoot), "Programme installieren", "Programme vom alten PC automatisch neu installieren (winget)");

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (IsBusy && e.CloseReason == CloseReason.UserClosing)
        {
            var answer = MessageBox.Show(this, "Es läuft noch ein Vorgang. Wirklich beenden?\n\nBereits kopierte Daten bleiben erhalten, die Übertragung ist dann aber unvollständig.",
                "ByteBote", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) e.Cancel = true;
        }
        base.OnFormClosing(e);
    }
}
