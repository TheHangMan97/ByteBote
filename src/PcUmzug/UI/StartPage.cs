using PcUmzug.Core;

namespace PcUmzug.UI;

internal sealed class StartPage : UserControl
{
    public StartPage(MainForm main)
    {
        BackColor = Theme.Background;
        var layout = Ui.Table(1);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        Ui.AddFull(layout, Ui.Wrapping(
            "Willkommen! Dieses Programm überträgt persönliche Dateien, Browserdaten, E-Mails, WLAN-Zugänge und " +
            "die Programmliste von einem alten auf einen neuen Windows-PC – über eine externe Festplatte oder einen USB-Stick.",
            layout, Theme.Base, Theme.Text));

        var backup = new CardButton
        {
            Number = "1",
            Title = "Alten PC sichern",
            Description = "Am ALTEN PC: Daten auswählen und auf die externe Festplatte kopieren.",
        };
        backup.Click += (_, _) => main.ShowBackup();
        Ui.AddFull(layout, backup, SizeType.Absolute, Ui.S(128));

        var restore = new CardButton
        {
            Number = "2",
            Title = "Neuen PC einrichten",
            Description = "Am NEUEN PC: Sicherung von der Festplatte übernehmen und Programme neu installieren.",
        };
        restore.Click += (_, _) => main.ShowRestore();
        Ui.AddFull(layout, restore, SizeType.Absolute, Ui.S(128));

        var tips = Ui.Wrapping(
            "Tipps:  •  Vorher im Browser Synchronisierung aktivieren (für Passwörter).   " +
            "•  Programme auf dem alten PC schließen.   " +
            "•  Laptop ans Netzteil – große Sicherungen können dauern.",
            layout, Theme.Small, Theme.Muted);
        tips.Margin = new Padding(0, Ui.S(10), 0, 0);
        Ui.AddFull(layout, tips);

        if (!SystemHelper.IsAdministrator())
        {
            var admin = Ui.Wrapping("Hinweis: Das Programm läuft ohne Administratorrechte. WLAN-Passwörter und andere Benutzerkonten sind dann evtl. nicht verfügbar.",
                layout, Theme.Base, Theme.Warning);
            Ui.AddFull(layout, admin);
        }

        Ui.AddRow(layout, SizeType.Percent, 100);

        var link = new LinkLabel { Text = AppInfo.RepositoryUrl, AutoSize = true, Font = Theme.Small, LinkColor = Theme.Accent, Margin = new Padding(0, Ui.S(4), 0, 0) };
        link.LinkClicked += (_, _) => Ui.Open(AppInfo.RepositoryUrl);
        var footer = Ui.Flow(Ui.Text($"PC-Umzug {AppInfo.Version}  ·  Open Source (MIT)  ·", Theme.Small, Theme.Muted), link);
        Ui.AddFull(layout, footer);

        Controls.Add(layout);
    }
}
