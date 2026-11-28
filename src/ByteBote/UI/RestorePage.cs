using ByteBote.Core;
using ByteBote.Core.Items;

namespace ByteBote.UI;

internal sealed class RestorePage : UserControl
{
    private readonly MainForm _main;
    private readonly ComboBox _backups = Ui.Combo();
    private readonly ComboBox _profiles = Ui.Combo();
    private readonly ComboBox _conflict = Ui.Combo();
    private readonly Label _info;
    private readonly ListView _list = Ui.ItemList(("Bereich", 320, HorizontalAlignment.Left), ("Größe", 110, HorizontalAlignment.Right), ("Hinweis", 300, HorizontalAlignment.Left));
    private readonly Label _summary;
    private readonly Button _start = Ui.Primary("Wiederherstellen  →");
    private readonly Button _programs = Ui.Secondary("Nur Programme installieren …");
    private readonly List<string> _extraSearchRoots = new();
    private bool _loading;

    private sealed record BackupChoice(string Root, BackupManifest Manifest)
    {
        public override string ToString() =>
            $"{Manifest.CreatedAt:dd.MM.yyyy HH:mm}  –  PC „{Manifest.ComputerName}“, Benutzer {Manifest.UserName}  –  {Format.Bytes(Manifest.TotalBytes)}   ({Root})";
    }

    private sealed record ConflictChoice(ConflictMode Mode, string Text)
    {
        public override string ToString() => Text;
    }

    public RestorePage(MainForm main)
    {
        _main = main;
        BackColor = Theme.Background;

        var layout = Ui.Table(3);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        int row = Ui.AddRow(layout);
        layout.Controls.Add(Ui.FieldLabel("Sicherung:"), 0, row);
        layout.Controls.Add(_backups, 1, row);
        var browse = Ui.Secondary("Ordner wählen …");
        var rescan = Ui.Secondary("↻ Neu suchen");
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Left };
        buttons.Controls.AddRange([browse, rescan]);
        layout.Controls.Add(buttons, 2, row);

        _info = Ui.Wrapping("Suche nach Sicherungen …", layout, Theme.Base, Theme.Muted);
        Ui.AddFull(layout, _info);

        row = Ui.AddRow(layout);
        layout.Controls.Add(Ui.FieldLabel("Für Benutzer:"), 0, row);
        layout.Controls.Add(_profiles, 1, row);
        layout.SetColumnSpan(_profiles, 2);

        var heading = Ui.Text("Was soll übernommen werden?", Theme.Heading);
        heading.Margin = new Padding(0, Ui.S(12), 0, Ui.S(2));
        Ui.AddFull(layout, heading);
        Ui.AddFull(layout, _list, SizeType.Percent, 100);

        row = Ui.AddRow(layout);
        layout.Controls.Add(Ui.FieldLabel("Vorhandene Dateien:"), 0, row);
        layout.Controls.Add(_conflict, 1, row);
        layout.SetColumnSpan(_conflict, 2);
        _conflict.Items.AddRange(
        [
            new ConflictChoice(ConflictMode.NewerOrMissing, "Nur fehlende und neuere Dateien kopieren (empfohlen)"),
            new ConflictChoice(ConflictMode.Overwrite, "Vorhandene Dateien immer überschreiben"),
            new ConflictChoice(ConflictMode.SkipExisting, "Vorhandene Dateien nie überschreiben"),
        ]);
        _conflict.SelectedIndex = 0;

        _summary = Ui.Text("", Theme.Heading);
        Ui.AddFull(layout, _summary);

        var back = Ui.Secondary("←  Zurück");
        Ui.AddFull(layout, Ui.NavBar(back, _start, _programs));
        Controls.Add(layout);

        back.Click += (_, _) => _main.ShowStart();
        rescan.Click += async (_, _) => await ScanAsync();
        browse.Click += async (_, _) => await BrowseAsync();
        _backups.SelectedIndexChanged += (_, _) => BuildList();
        _profiles.SelectedIndexChanged += (_, _) => UpdateSummary();
        _list.ItemChecked += (_, _) => { if (!_loading) UpdateSummary(); };
        _start.Click += async (_, _) => await StartAsync();
        _programs.Click += (_, _) => { if (SelectedBackup is { } b) _main.ShowPrograms(b.Root); };

        Load += async (_, _) =>
        {
            try
            {
                foreach (var p in UserProfiles.Enumerate()) _profiles.Items.Add(p);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Benutzerkonten konnten nicht gelesen werden: " + ex.Message, "ByteBote", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (_profiles.Items.Count > 0) _profiles.SelectedIndex = 0;
            await ScanAsync();
        };
    }

    private BackupChoice? SelectedBackup => _backups.SelectedItem as BackupChoice;
    private UserProfile? SelectedProfile => _profiles.SelectedItem as UserProfile;

    private async Task ScanAsync()
    {
        _info.Text = "Suche nach Sicherungen auf allen Laufwerken …";
        _info.ForeColor = Theme.Muted;
        var roots = DriveInfo.GetDrives()
            .Where(d => { try { return d.IsReady; } catch { return false; } })
            .Select(d => d.RootDirectory.FullName)
            .Concat(_extraSearchRoots)
            .ToList();
        // Auch neben der .exe suchen (Programm läuft oft direkt von der Sicherungsfestplatte)
        roots.Add(AppContext.BaseDirectory);

        var found = await Task.Run(() => RestoreService.FindBackups(roots));
        if (IsDisposed) return;

        string? previous = SelectedBackup?.Root;
        _backups.Items.Clear();
        foreach (var (root, manifest) in found) _backups.Items.Add(new BackupChoice(root, manifest));

        if (_backups.Items.Count == 0)
        {
            _info.Text = "Keine Sicherung gefunden. Bitte die externe Festplatte anschließen und „Neu suchen“ klicken – oder den Sicherungsordner über „Ordner wählen …“ auswählen.";
            _info.ForeColor = Theme.Warning;
            BuildList();
            return;
        }
        int index = 0;
        for (int i = 0; i < _backups.Items.Count; i++)
            if (((BackupChoice)_backups.Items[i]!).Root == previous) index = i;
        _backups.SelectedIndex = index;
    }

    private async Task BrowseAsync()
    {
        string? path = Ui.PickFolder(this, "Ordner mit der Sicherung wählen (enthält bytebote.json)");
        if (path == null) return;
        if (!_extraSearchRoots.Contains(path)) _extraSearchRoots.Add(path);
        await ScanAsync();
        for (int i = 0; i < _backups.Items.Count; i++)
        {
            if (Ui.IsSubPath(((BackupChoice)_backups.Items[i]!).Root, path))
            {
                _backups.SelectedIndex = i;
                return;
            }
        }
        MessageBox.Show(this, "In diesem Ordner wurde keine ByteBote-Sicherung gefunden.", "ByteBote", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void BuildList()
    {
        _loading = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        _list.Groups.Clear();

        var backup = SelectedBackup;
        if (backup != null)
        {
            var m = backup.Manifest;
            _info.Text = $"Gesichert am {m.CreatedAt:dd.MM.yyyy} um {m.CreatedAt:HH:mm} Uhr auf PC „{m.ComputerName}“ ({m.WindowsVersion}), Benutzer „{m.UserName}“." +
                         (m.Complete ? "" : "   ⚠ Diese Sicherung wurde nicht vollständig abgeschlossen.");
            _info.ForeColor = m.Complete ? Theme.Muted : Theme.Warning;

            foreach (var mi in m.Items)
            {
                var item = ItemCatalog.FromManifest(mi, m);
                if (item == null) continue;
                var lvi = new ListViewItem(item.Title)
                {
                    Tag = item,
                    Group = Ui.Group(_list, item.Category),
                    Checked = true,
                    ToolTipText = string.Join("\n", new[] { item.Description, item.Hint }.Where(s => !string.IsNullOrEmpty(s))),
                };
                lvi.SubItems.Add(item.IsSmall ? "klein" : Format.Bytes(mi.SizeBytes));
                string hint = !mi.Complete ? "Unvollständig gesichert" : item.Hint ?? item.Description;
                lvi.SubItems.Add(hint);
                lvi.UseItemStyleForSubItems = false;
                if (!mi.Complete || item.Hint != null) lvi.SubItems[2].ForeColor = Theme.Warning;
                _list.Items.Add(lvi);
            }
            _programs.Enabled = File.Exists(Path.Combine(ProgramsItem.Dir(backup.Root), ProgramsItem.WingetFile));
        }
        else
        {
            _programs.Enabled = false;
        }
        _list.EndUpdate();
        _loading = false;
        Ui.FillLastColumn(_list);
        UpdateSummary();
    }

    private List<MigrationItem> SelectedItems() =>
        _list.CheckedItems.Cast<ListViewItem>().Select(l => (MigrationItem)l.Tag!).ToList();

    private long SelectedBytes(BackupChoice backup, IEnumerable<MigrationItem> items) =>
        items.Sum(i => backup.Manifest.Items.FirstOrDefault(m => m.Id == i.Id)?.SizeBytes ?? 0);

    private void UpdateSummary()
    {
        if (IsDisposed) return;
        var backup = SelectedBackup;
        var profile = SelectedProfile;
        var selected = SelectedItems();
        if (backup == null || profile == null)
        {
            _summary.Text = "";
            _start.Enabled = false;
            return;
        }
        long total = SelectedBytes(backup, selected);
        long free = Ui.FreeSpace(profile.ProfilePath);
        _summary.Text = $"Ausgewählt: {selected.Count} Bereiche · {Format.Bytes(total)}" + (free >= 0 ? $"   ·   Frei auf diesem PC: {Format.Bytes(free)}" : "");
        _summary.ForeColor = free >= 0 && total > free ? Theme.Error : Theme.Text;
        _start.Enabled = selected.Count > 0;
    }

    private async Task StartAsync()
    {
        var backup = SelectedBackup;
        var profile = SelectedProfile;
        var selected = SelectedItems();
        if (backup == null || profile == null || selected.Count == 0) return;
        var m = backup.Manifest;

        if (m.ComputerName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase) &&
            MessageBox.Show(this, $"Diese Sicherung stammt von DIESEM PC („{m.ComputerName}“).\n\nNormalerweise wird sie auf einem NEUEN PC wiederhergestellt. Trotzdem fortfahren?",
                "ByteBote", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        long total = SelectedBytes(backup, selected);
        long free = Ui.FreeSpace(profile.ProfilePath);
        if (free >= 0 && total > free)
        {
            MessageBox.Show(this, $"Auf diesem PC ist nicht genug Platz.\n\nBenötigt: {Format.Bytes(total)}\nFrei: {Format.Bytes(free)}",
                "ByteBote", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool replacesBrowser = selected.Any(i => i.ForcedRestoreMode == ConflictMode.Overwrite);
        if (replacesBrowser &&
            MessageBox.Show(this, "Browser- und Mailprofile werden durch die Daten vom alten PC ersetzt.\n" +
                                  "Vorhandene Profile auf diesem PC werden vorher umbenannt (nicht gelöscht).\n\nFortfahren?",
                "ByteBote", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
            return;

        if (!await Ui.EnsureProcessesClosed(this, selected)) return;

        var mode = (_conflict.SelectedItem as ConflictChoice)?.Mode ?? ConflictMode.NewerOrMissing;
        var page = new ProgressPage(_main, isRestore: true, backup.Root,
            (progress, log, ct) => RestoreService.RunAsync(profile, backup.Root, m, selected, mode, progress, log, ct));
        _main.ShowPage(page, "Wiederherstellung läuft …", $"Sicherung von „{m.ComputerName}“ → Benutzer {profile.UserName}");
    }
}
