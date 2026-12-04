using ByteBote.Core;
using ByteBote.Core.Items;

namespace ByteBote.UI;

internal sealed class BackupPage : UserControl
{
    private const long Fat32Limit = 4L * 1024 * 1024 * 1024 - 1;

    private readonly MainForm _main;
    private readonly ComboBox _profiles = Ui.Combo();
    private readonly ComboBox _targets = Ui.Combo();
    private readonly ListView _list = Ui.ItemList(("Bereich", 300, HorizontalAlignment.Left), ("Größe", 110, HorizontalAlignment.Right), ("Hinweis", 300, HorizontalAlignment.Left));
    private readonly Label _summary;
    private readonly Label _warning;
    private readonly Button _start = Ui.Primary("Sicherung starten  →");
    private readonly CheckBox _skipAppData = new()
    {
        Text = "AppData-Ordner in den Datei-Ordnern überspringen – spart viel Zeit (.pst-Dateien werden trotzdem gesichert)",
        Checked = true,
        AutoSize = true,
        Font = Theme.Base,
        ForeColor = Theme.Text,
        Margin = new Padding(0, Ui.S(4), 0, 0),
    };
    private readonly Dictionary<MigrationItem, MeasureResult> _sizes = new();
    private readonly HashSet<MigrationItem> _available = new();
    private readonly List<CustomFolderItem> _custom = new();
    private CancellationTokenSource? _measureCts;
    private string? _customTarget;
    private bool _loading;

    private sealed record TargetChoice(string? Path, string Display)
    {
        public override string ToString() => Display;
    }

    public BackupPage(MainForm main)
    {
        _main = main;
        BackColor = Theme.Background;

        var layout = Ui.Table(3);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        int row = Ui.AddRow(layout);
        layout.Controls.Add(Ui.FieldLabel("Benutzerkonto:"), 0, row);
        layout.Controls.Add(_profiles, 1, row);
        layout.SetColumnSpan(_profiles, 2);

        row = Ui.AddRow(layout);
        layout.Controls.Add(Ui.FieldLabel("Sichern auf:"), 0, row);
        layout.Controls.Add(_targets, 1, row);
        var browse = Ui.Secondary("Ordner wählen …");
        var refresh = Ui.Secondary("↻ Aktualisieren");
        var targetButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Left };
        targetButtons.Controls.AddRange([browse, refresh]);
        layout.Controls.Add(targetButtons, 2, row);

        var heading = Ui.Text("Was soll gesichert werden?", Theme.Heading);
        heading.Margin = new Padding(0, Ui.S(12), 0, Ui.S(2));
        Ui.AddFull(layout, heading);
        Ui.AddFull(layout, _list, SizeType.Percent, 100);

        var addFolder = Ui.Secondary("+ Weiteren Ordner hinzufügen …");
        var all = Ui.Secondary("Alle auswählen");
        var none = Ui.Secondary("Nichts auswählen");
        Ui.AddFull(layout, Ui.Flow(addFolder, all, none));
        Ui.AddFull(layout, _skipAppData);
        new ToolTip { AutoPopDelay = 20000 }.SetToolTip(_skipAppData,
            "Liegt z. B. auf dem Desktop eine Kopie eines alten Benutzerordners, enthält dessen AppData-Ordner\n" +
            "oft zehntausende Cache- und Programmdateien. Die nützen auf dem neuen PC nichts und machen die Sicherung sehr langsam.\n" +
            "Browser, Outlook und Thunderbird werden davon unabhängig über ihre eigenen Bereiche gesichert.");

        _summary = Ui.Text("", Theme.Heading);
        Ui.AddFull(layout, _summary);
        _warning = Ui.Wrapping("", layout, Theme.Base, Theme.Error);
        _warning.Visible = false;
        Ui.AddFull(layout, _warning);

        var back = Ui.Secondary("←  Zurück");
        Ui.AddFull(layout, Ui.NavBar(back, _start));
        Controls.Add(layout);

        back.Click += (_, _) => { _measureCts?.Cancel(); _main.ShowStart(); };
        browse.Click += (_, _) => BrowseTarget();
        refresh.Click += (_, _) => LoadTargets();
        addFolder.Click += (_, _) => AddCustomFolder();
        all.Click += (_, _) => SetAll(true);
        none.Click += (_, _) => SetAll(false);
        _profiles.SelectedIndexChanged += (_, _) => BuildList();
        _targets.SelectedIndexChanged += (_, _) => UpdateSummary();
        _list.ItemCheck += (_, e) =>
        {
            if (!_loading && _list.Items[e.Index].Tag is MigrationItem item && !_available.Contains(item))
                e.NewValue = CheckState.Unchecked;
        };
        _list.ItemChecked += (_, _) => { if (!_loading) UpdateSummary(); };
        _skipAppData.CheckedChanged += (_, _) => ApplySkipAppData();
        _start.Click += async (_, _) => await StartAsync();

        Load += (_, _) =>
        {
            LoadProfiles();
            LoadTargets();
        };
    }

    private UserProfile? SelectedProfile => _profiles.SelectedItem as UserProfile;

    private void LoadProfiles()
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
    }

    private void LoadTargets()
    {
        string? previous = (_targets.SelectedItem as TargetChoice)?.Path;
        _targets.Items.Clear();
        if (_customTarget != null)
            _targets.Items.Add(new TargetChoice(_customTarget, $"Ordner: {_customTarget}"));

        string systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var drives = DriveInfo.GetDrives()
            .Where(d => d.DriveType is DriveType.Removable or DriveType.Fixed or DriveType.Network)
            .Where(d => !d.Name.Equals(systemRoot, StringComparison.OrdinalIgnoreCase))
            .Where(d => { try { return d.IsReady; } catch { return false; } })
            .OrderBy(d => d.DriveType == DriveType.Removable ? 0 : d.DriveType == DriveType.Fixed ? 1 : 2)
            .ThenBy(d => d.Name);
        foreach (var d in drives)
        {
            try
            {
                string type = d.DriveType switch
                {
                    DriveType.Removable => "USB/Wechseldatenträger",
                    DriveType.Network => "Netzlaufwerk",
                    _ => "Festplatte",
                };
                string label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "" : $"„{d.VolumeLabel}“  ";
                _targets.Items.Add(new TargetChoice(d.RootDirectory.FullName,
                    $"{d.Name.TrimEnd('\\')}  {label}–  {Format.Bytes(d.AvailableFreeSpace)} frei von {Format.Bytes(d.TotalSize)}  ({type}, {d.DriveFormat})"));
            }
            catch { /* Laufwerk nicht bereit */ }
        }

        if (_targets.Items.Count == 0)
            _targets.Items.Add(new TargetChoice(null, "Kein externes Laufwerk gefunden – bitte anschließen und „Aktualisieren“ klicken"));

        int index = 0;
        for (int i = 0; i < _targets.Items.Count; i++)
            if (((TargetChoice)_targets.Items[i]!).Path == previous) index = i;
        _targets.SelectedIndex = index;
    }

    private void BrowseTarget()
    {
        string? path = Ui.PickFolder(this, "Wohin soll die Sicherung gespeichert werden?");
        if (path == null) return;
        _customTarget = path;
        LoadTargets();
        _targets.SelectedIndex = 0;
    }

    private void BuildList()
    {
        var profile = SelectedProfile;
        if (profile == null) return;
        _measureCts?.Cancel();
        _sizes.Clear();
        _available.Clear();

        _loading = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        _list.Groups.Clear();
        foreach (var item in ItemCatalog.Standard().Concat(_custom))
            AddListItem(item, profile);
        _list.EndUpdate();
        _loading = false;
        Ui.FillLastColumn(_list);

        UpdateSummary();
        _ = MeasureAsync(profile);
    }

    private void ApplySkipAppData()
    {
        var profile = SelectedProfile;
        if (profile == null) return;
        var folders = _list.Items.Cast<ListViewItem>().Select(l => l.Tag).OfType<FolderItem>().ToList();
        foreach (var f in folders)
        {
            f.SkipProgramData = _skipAppData.Checked;
            if (!_available.Contains(f)) continue;
            _sizes.Remove(f);
            SetSizeText(f, "wird berechnet …", null);
            var lvi = Find(f);
            if (lvi != null)
            {
                lvi.SubItems[2].Text = f.Hint ?? f.Description;
                lvi.SubItems[2].ForeColor = f.Hint != null ? Theme.Warning : lvi.ForeColor;
            }
        }
        UpdateSummary();
        _ = MeasureAsync(profile, folders.Where(_available.Contains).ToList());
    }

    private void AddListItem(MigrationItem item, UserProfile profile)
    {
        if (item is FolderItem folder) folder.SkipProgramData = _skipAppData.Checked;
        bool available;
        try { available = item.IsAvailable(profile); } catch { available = false; }
        if (available) _available.Add(item);

        var lvi = new ListViewItem(item.Title)
        {
            Tag = item,
            Group = Ui.Group(_list, item.Category),
            Checked = available && item.DefaultSelected,
            ToolTipText = string.Join("\n", new[] { item.Description, item.Hint }.Where(s => !string.IsNullOrEmpty(s))),
        };
        lvi.SubItems.Add(!available ? "–" : item.IsSmall ? "klein" : "wird berechnet …");
        lvi.SubItems.Add(!available ? "Nicht vorhanden" : item.Hint ?? item.Description);
        if (!available) lvi.ForeColor = Theme.Disabled;
        else if (item.Hint != null) lvi.SubItems[2].ForeColor = Theme.Warning;
        lvi.UseItemStyleForSubItems = !available;
        _list.Items.Add(lvi);
    }

    private async Task MeasureAsync(UserProfile profile, IEnumerable<MigrationItem>? only = null)
    {
        var cts = new CancellationTokenSource();
        if (only == null)
        {
            _measureCts = cts;
        }
        var items = (only ?? _available).Where(i => !i.IsSmall).ToList();
        foreach (var item in items)
        {
            if (cts.IsCancellationRequested || IsDisposed) return;
            var jobs = item.GetBackupJobs(profile, "").ToList();
            try
            {
                var result = await Task.Run(() => CopyEngine.Measure(jobs, (_measureCts ?? cts).Token));
                if (IsDisposed || (_measureCts ?? cts).IsCancellationRequested) return;
                _sizes[item] = result;
                SetSize(item, result);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                SetSizeText(item, "?", ex.Message);
            }
            UpdateSummary();
        }
    }

    private ListViewItem? Find(MigrationItem item) => _list.Items.Cast<ListViewItem>().FirstOrDefault(l => l.Tag == item);

    private void SetSize(MigrationItem item, MeasureResult m)
    {
        var notes = new List<string>();
        if (m.CloudOnlyFiles > 0) notes.Add($"{Format.Number(m.CloudOnlyFiles)} Dateien nur in OneDrive (werden nicht kopiert)");
        if (m.SkippedProgramData.Count > 0)
            notes.Add(m.SkippedProgramData.Count == 1
                ? $"AppData-Ordner übersprungen: {m.SkippedProgramData[0]}"
                : $"{m.SkippedProgramData.Count} AppData-Ordner übersprungen");
        string extra = string.Join(" · ", notes);
        SetSizeText(item, Format.Bytes(m.Bytes), extra);
    }

    private void SetSizeText(MigrationItem item, string size, string? hintAddition)
    {
        var lvi = Find(item);
        if (lvi == null) return;
        lvi.SubItems[1].Text = size;
        if (!string.IsNullOrEmpty(hintAddition))
        {
            lvi.SubItems[2].Text = hintAddition + (item.Hint != null ? " · " + item.Hint : "");
            lvi.SubItems[2].ForeColor = Theme.Warning;
        }
    }

    private List<MigrationItem> SelectedItems() =>
        _list.CheckedItems.Cast<ListViewItem>().Select(l => (MigrationItem)l.Tag!).Where(_available.Contains).ToList();

    private void SetAll(bool on)
    {
        _loading = true;
        foreach (ListViewItem lvi in _list.Items)
            lvi.Checked = on && _available.Contains((MigrationItem)lvi.Tag!);
        _loading = false;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        if (IsDisposed) return;
        var selected = SelectedItems();
        bool pending = selected.Any(i => !i.IsSmall && !_sizes.ContainsKey(i));
        long total = selected.Sum(i => _sizes.TryGetValue(i, out var m) ? m.Bytes : 0);
        string text = $"Ausgewählt: {selected.Count} Bereiche · {Format.Bytes(total)}{(pending ? " (wird noch berechnet …)" : "")}";
        var warnings = new List<string>();

        string? target = (_targets.SelectedItem as TargetChoice)?.Path;
        if (target != null)
        {
            long free = Ui.FreeSpace(target);
            if (free >= 0)
            {
                text += $"   ·   Frei auf dem Ziel: {Format.Bytes(free)}";
                if (total > free) warnings.Add($"Auf dem Ziel ist nicht genug Platz (es fehlen {Format.Bytes(total - free)}). Bitte weniger auswählen oder eine größere Festplatte verwenden.");
            }
            if (Ui.DriveFormat(target) == "FAT32" && selected.Any(i => _sizes.TryGetValue(i, out var m) && m.LargestFile > Fat32Limit))
                warnings.Add("Das Ziel ist mit FAT32 formatiert und kann keine Dateien über 4 GB speichern. Besser eine mit NTFS/exFAT formatierte Festplatte nehmen.");
        }
        else
        {
            warnings.Add("Bitte ein Ziel (externe Festplatte oder Ordner) auswählen.");
        }

        _summary.Text = text;
        _warning.Text = string.Join("\n", warnings);
        _warning.Visible = warnings.Count > 0;
        _start.Enabled = selected.Count > 0 && target != null;
    }

    private void AddCustomFolder()
    {
        var profile = SelectedProfile;
        if (profile == null) return;
        string? path = Ui.PickFolder(this, "Welchen zusätzlichen Ordner sichern? (z. B. C:\\Fotos)");
        if (path == null) return;

        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string[] blocked =
        [
            windows,
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        ];
        if (blocked.Any(b => !string.IsNullOrEmpty(b) && Ui.IsSubPath(path, b)))
        {
            MessageBox.Show(this, "Windows- und Programmordner lassen sich nicht durch Kopieren übertragen.\nProgramme bitte auf dem neuen PC neu installieren.",
                "ByteBote", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (Path.GetPathRoot(path)?.Equals(path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) == true &&
            MessageBox.Show(this, $"Wirklich das ganze Laufwerk {path} sichern?", "ByteBote", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        if (Ui.IsSubPath(path, profile.ProfilePath) &&
            MessageBox.Show(this, "Der Ordner liegt im Benutzerprofil. Desktop, Dokumente usw. werden ohnehin gesichert – " +
                                  "AppData & Co. enthalten viele gesperrte Dateien.\n\nTrotzdem hinzufügen?",
                "ByteBote", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        if (_custom.Any(c => c.OriginalPath.Equals(path, StringComparison.OrdinalIgnoreCase))) return;

        var item = new CustomFolderItem(path);
        _custom.Add(item);
        _loading = true;
        AddListItem(item, profile);
        _loading = false;
        UpdateSummary();
        _ = MeasureAsync(profile, [item]);
    }

    private async Task StartAsync()
    {
        var profile = SelectedProfile;
        string? target = (_targets.SelectedItem as TargetChoice)?.Path;
        var selected = SelectedItems();
        if (profile == null || target == null || selected.Count == 0) return;

        if (selected.Any(i => !i.IsSmall && !_sizes.ContainsKey(i)))
        {
            MessageBox.Show(this, "Die Größe wird noch berechnet – bitte einen Moment warten.", "ByteBote", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string backupRoot = Path.Combine(target, BackupManifest.RootFolderName,
            $"{Format.SafeFileName(Environment.MachineName)}_{Format.SafeFileName(profile.UserName)}_{DateTime.Now:yyyy-MM-dd_HH-mm}");

        // Unterbrochene Sicherung (z. B. Festplatte getrennt) fortsetzen?
        long alreadySaved = 0;
        var resumable = await Task.Run(() => BackupService.FindResumable(target, Environment.MachineName, profile.UserName));
        if (resumable is { } res)
        {
            var answer = MessageBox.Show(this,
                $"Auf dem Ziel liegt eine unvollständige Sicherung dieses PCs (Benutzer {profile.UserName}) vom {res.Manifest.CreatedAt:dd.MM.yyyy} um {res.Manifest.CreatedAt:HH:mm} Uhr " +
                $"({Format.Bytes(res.Manifest.TotalBytes)} bereits gesichert).\n\n" +
                "Fortsetzen? Bereits kopierte Dateien werden übersprungen – das geht viel schneller.\n\n" +
                "Ja = fortsetzen\nNein = neue, separate Sicherung anlegen\nAbbrechen = zurück",
                "Sicherung fortsetzen?", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel) return;
            if (answer == DialogResult.Yes)
            {
                backupRoot = res.Root;
                alreadySaved = res.Manifest.TotalBytes;
            }
        }

        // Sicherung darf nicht in einem der Quellordner liegen (Endlosschleife)
        foreach (var item in selected)
        {
            foreach (var job in item.GetBackupJobs(profile, ""))
            {
                if (Ui.IsSubPath(backupRoot, job.Source))
                {
                    MessageBox.Show(this, $"Das Sicherungsziel liegt innerhalb von „{job.Source}“ ({item.Title}).\nBitte ein anderes Ziel wählen.",
                        "ByteBote", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
        }

        long total = selected.Sum(i => _sizes.TryGetValue(i, out var m) ? m.Bytes : 0);
        long free = Ui.FreeSpace(target);
        long needed = Math.Max(0, total - alreadySaved);
        if (free >= 0 && needed > free)
        {
            MessageBox.Show(this, $"Nicht genug Platz auf dem Ziel.\n\nBenötigt: {Format.Bytes(needed)}\nFrei: {Format.Bytes(free)}",
                "ByteBote", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (Ui.DriveFormat(target) == "FAT32" && selected.Any(i => _sizes.TryGetValue(i, out var m) && m.LargestFile > Fat32Limit) &&
            MessageBox.Show(this, "Das Ziel ist FAT32-formatiert. Dateien über 4 GB werden nicht kopiert.\n\nTrotzdem fortfahren?",
                "ByteBote", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        if (!await Ui.EnsureProcessesClosed(this, selected)) return;

        _measureCts?.Cancel();
        var page = new ProgressPage(_main, isRestore: false, backupRoot,
            (progress, log, ct) => BackupService.RunAsync(profile, backupRoot, selected, total, progress, log, ct));
        _main.ShowPage(page, "Sicherung läuft …", $"Benutzer {profile.UserName} → {backupRoot}");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _measureCts?.Cancel();
        base.Dispose(disposing);
    }
}
