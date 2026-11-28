using System.Diagnostics;
using ByteBote.Core;
using ByteBote.Core.Items;

namespace ByteBote.UI;

internal static class Theme
{
    public static readonly Color Accent = Color.FromArgb(15, 108, 189);
    public static readonly Color AccentDark = Color.FromArgb(17, 94, 163);
    public static readonly Color AccentLight = Color.FromArgb(235, 243, 252);
    public static readonly Color Background = Color.FromArgb(245, 247, 250);
    public static readonly Color Surface = Color.White;
    public static readonly Color Border = Color.FromArgb(209, 213, 219);
    public static readonly Color Text = Color.FromArgb(32, 32, 32);
    public static readonly Color Muted = Color.FromArgb(96, 96, 96);
    public static readonly Color Warning = Color.FromArgb(157, 93, 0);
    public static readonly Color Error = Color.FromArgb(196, 43, 28);
    public static readonly Color Success = Color.FromArgb(16, 124, 16);
    public static readonly Color Disabled = Color.FromArgb(160, 160, 160);

    public static readonly Font Base = new("Segoe UI", 10F);
    public static readonly Font Small = new("Segoe UI", 9F);
    public static readonly Font Heading = new("Segoe UI Semibold", 11.5F);
    public static readonly Font Title = new("Segoe UI Semibold", 15F);
    public static readonly Font Header = new("Segoe UI Semibold", 18F);
}

internal static class Ui
{
    /// <summary>Skalierungsfaktor für feste Pixelmaße (Bildschirm-DPI / 96).</summary>
    public static float Scale { get; set; } = 1f;

    public static int S(int px) => (int)Math.Round(px * Scale);

    public static Label Text(string text, Font? font = null, Color? color = null) => new()
    {
        Text = text,
        AutoSize = true,
        Font = font ?? Theme.Base,
        ForeColor = color ?? Theme.Text,
        Margin = new Padding(0, S(4), S(8), S(4)),
    };

    /// <summary>Label, das sich an die Breite des Containers anpasst und umbricht.</summary>
    public static Label Wrapping(string text, Control container, Font? font = null, Color? color = null, int reserve = 0)
    {
        var label = Text(text, font, color);
        void Update()
        {
            int w = container.ClientSize.Width - container.Padding.Horizontal - S(12) - reserve;
            if (w > 80) label.MaximumSize = new Size(w, 0);
        }
        container.Resize += (_, _) => Update();
        Update();
        return label;
    }

    public static Label FieldLabel(string text)
    {
        var l = Text(text, Theme.Heading);
        l.Anchor = AnchorStyles.Left;
        l.Margin = new Padding(0, S(6), S(12), S(6));
        return l;
    }

    public static Button Primary(string text)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Accent,
            ForeColor = Color.White,
            Font = Theme.Heading,
            Padding = new Padding(S(16), S(6), S(16), S(6)),
            Margin = new Padding(S(8), S(4), 0, S(4)),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Theme.AccentDark;
        b.EnabledChanged += (_, _) => b.BackColor = b.Enabled ? Theme.Accent : Theme.Disabled;
        return b;
    }

    public static Button Secondary(string text)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.Base,
            Padding = new Padding(S(10), S(4), S(10), S(4)),
            Margin = new Padding(0, S(4), S(8), S(4)),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderColor = Theme.Border;
        b.FlatAppearance.MouseOverBackColor = Theme.AccentLight;
        return b;
    }

    public static ComboBox Combo() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        Font = Theme.Base,
        Margin = new Padding(0, S(6), S(8), S(6)),
        IntegralHeight = false,
        MaxDropDownItems = 12,
    };

    public static ListView ItemList(params (string Title, int Width, HorizontalAlignment Align)[] columns)
    {
        var lv = new ListView
        {
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            ShowItemToolTips = true,
            Dock = DockStyle.Fill,
            Font = Theme.Base,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, S(4), 0, S(4)),
        };
        foreach (var (title, width, align) in columns)
            lv.Columns.Add(title, S(width), align);
        // letzte Spalte füllt die Restbreite
        lv.Resize += (_, _) => FillLastColumn(lv);
        return lv;
    }

    public static void FillLastColumn(ListView lv)
    {
        if (lv.Columns.Count == 0) return;
        int used = 0;
        for (int i = 0; i < lv.Columns.Count - 1; i++) used += lv.Columns[i].Width;
        int w = lv.ClientSize.Width - used - SystemInformation.VerticalScrollBarWidth / 2;
        lv.Columns[^1].Width = Math.Max(S(120), w);
    }

    public static ListViewGroup Group(ListView lv, string category)
    {
        foreach (ListViewGroup g in lv.Groups)
            if (g.Name == category) return g;
        var group = new ListViewGroup(category, category) { Name = category };
        // Gruppen in fester Reihenfolge einsortieren
        int order = Array.IndexOf(Categories.Order, category);
        int index = 0;
        foreach (ListViewGroup g in lv.Groups)
        {
            if (Array.IndexOf(Categories.Order, g.Name) < order) index++;
        }
        lv.Groups.Insert(index, group);
        return group;
    }

    public static TableLayoutPanel Table(int columns)
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns, RowCount = 0, Margin = Padding.Empty, Padding = Padding.Empty };
        return t;
    }

    /// <summary>Fügt eine Zeile hinzu und gibt ihren Index zurück.</summary>
    public static int AddRow(TableLayoutPanel t, SizeType type = SizeType.AutoSize, float height = 0)
    {
        t.RowCount++;
        t.RowStyles.Add(new RowStyle(type, height));
        return t.RowCount - 1;
    }

    public static void AddFull(TableLayoutPanel t, Control c, SizeType type = SizeType.AutoSize, float height = 0)
    {
        int row = AddRow(t, type, height);
        t.Controls.Add(c, 0, row);
        if (t.ColumnCount > 1) t.SetColumnSpan(c, t.ColumnCount);
    }

    /// <summary>Navigationsleiste unten: links "Zurück", rechts die Aktionen.</summary>
    public static Control NavBar(Control? left, params Control[] right)
    {
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, S(10), 0, 0),
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        if (left != null) bar.Controls.Add(left, 0, 0);
        var flow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            Margin = Padding.Empty,
        };
        foreach (var c in right) flow.Controls.Add(c);
        bar.Controls.Add(flow, 1, 0);
        return bar;
    }

    public static FlowLayoutPanel Flow(params Control[] controls)
    {
        var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        flow.Controls.AddRange(controls);
        return flow;
    }

    public static void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Konnte nicht geöffnet werden:\n{path}\n\n{ex.Message}", "ByteBote", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public static void OpenFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose();
        }
        catch { /* egal */ }
    }

    public static string? PickFolder(IWin32Window owner, string description)
    {
        using var dlg = new FolderBrowserDialog { Description = description, UseDescriptionForTitle = true, ShowNewFolderButton = true };
        return dlg.ShowDialog(owner) == DialogResult.OK ? dlg.SelectedPath : null;
    }

    public static bool IsSubPath(string child, string parent)
    {
        try
        {
            string c = Path.GetFullPath(child).TrimEnd('\\') + "\\";
            string p = Path.GetFullPath(parent).TrimEnd('\\') + "\\";
            return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static long FreeSpace(string path)
    {
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            return root == null || root.StartsWith(@"\\") ? -1 : new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return -1;
        }
    }

    public static string? DriveFormat(string path)
    {
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            return root == null || root.StartsWith(@"\\") ? null : new DriveInfo(root).DriveFormat;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Fragt nach, ob laufende Programme (Browser, Outlook …) geschlossen werden sollen.
    /// Gibt false zurück, wenn der Benutzer abbricht.
    /// </summary>
    public static async Task<bool> EnsureProcessesClosed(IWin32Window owner, IEnumerable<MigrationItem> items)
    {
        var running = items
            .SelectMany(i => i.ProcessNames.Select(p => (Process: p, i.Title)))
            .Where(x => ProcessHelper.IsRunning(x.Process))
            .ToList();
        if (running.Count == 0) return true;

        string list = string.Join("\n", running.Select(r => "  •  " + r.Title).Distinct());
        var answer = MessageBox.Show(owner,
            $"Diese Programme sind noch geöffnet:\n\n{list}\n\n" +
            "Sie müssen geschlossen sein, damit ihre Daten vollständig übertragen werden.\n\n" +
            "Jetzt automatisch schließen?\n\n" +
            "Ja = schließen (ungespeicherte Eingaben gehen verloren)\nNein = trotzdem fortfahren\nAbbrechen = zurück",
            "Programme schließen", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

        if (answer == DialogResult.Cancel) return false;
        if (answer == DialogResult.No) return true;

        Cursor.Current = Cursors.WaitCursor;
        await ProcessHelper.CloseAsync(running.Select(r => r.Process).Distinct());
        Cursor.Current = Cursors.Default;

        var still = running.Where(r => ProcessHelper.IsRunning(r.Process)).Select(r => r.Title).Distinct().ToList();
        if (still.Count == 0) return true;
        return MessageBox.Show(owner,
            $"Folgende Programme konnten nicht geschlossen werden:\n\n{string.Join("\n", still.Select(s => "  •  " + s))}\n\nTrotzdem fortfahren?",
            "Programme schließen", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    }
}

/// <summary>Große, klickbare Kachel für die Startseite.</summary>
internal sealed class CardButton : Button
{
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";

    public CardButton()
    {
        FlatStyle = FlatStyle.Flat;
        BackColor = Theme.Surface;
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
        Text = "";
        Dock = DockStyle.Fill;
        Margin = new Padding(0, Ui.S(8), 0, Ui.S(8));
        FlatAppearance.BorderColor = Theme.Border;
        FlatAppearance.MouseOverBackColor = Theme.AccentLight;
        FlatAppearance.MouseDownBackColor = Color.FromArgb(220, 234, 250);
    }

    protected override void OnCreateControl()
    {
        base.OnCreateControl();
        AccessibleName = $"{Title}. {Description}";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

        int pad = Ui.S(22);
        int circle = Ui.S(52);
        var circleRect = new Rectangle(pad, (Height - circle) / 2, circle, circle);
        using (var brush = new SolidBrush(Theme.Accent)) g.FillEllipse(brush, circleRect);
        using (var numFont = new Font("Segoe UI Semibold", 18F))
            TextRenderer.DrawText(g, Number, numFont, circleRect, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        int x = circleRect.Right + pad;
        var area = new Rectangle(x, Ui.S(14), Width - x - pad, Height - Ui.S(28));
        int titleHeight = TextRenderer.MeasureText(Title, Theme.Title).Height;
        int descHeight = TextRenderer.MeasureText(g, Description, Theme.Base, new Size(area.Width, int.MaxValue), TextFormatFlags.WordBreak).Height;
        int top = area.Top + Math.Max(0, (area.Height - titleHeight - descHeight - Ui.S(4)) / 2);
        TextRenderer.DrawText(g, Title, Theme.Title, new Rectangle(area.Left, top, area.Width, titleHeight), Theme.Accent,
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, Description, Theme.Base, new Rectangle(area.Left, top + titleHeight + Ui.S(4), area.Width, descHeight + 2), Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);

        // Pfeil rechts
        TextRenderer.DrawText(g, "›", Theme.Header, new Rectangle(Width - pad - Ui.S(20), 0, Ui.S(24), Height), Theme.Accent,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
    }
}
