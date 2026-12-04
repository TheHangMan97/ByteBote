# ByteBote

**Bringt deine Daten sicher vom alten auf den neuen Windows-PC.** 📦➡️💻

Ein kleines Windows-Programm (eine einzige `.exe`, keine Installation) für alle, die Freunden, Familie oder Kunden
beim Umstieg auf einen neuen PC helfen. Am alten PC wird alles Wichtige auf eine externe Festplatte gesichert,
am neuen PC mit wenigen Klicks wieder eingespielt – inklusive Bericht, was übertragen wurde und was noch zu tun ist.

## Download

👉 **[Neueste Version herunterladen](https://github.com/TheHangMan97/bytebote/releases/latest)** → `ByteBote.exe`

Die Datei am besten direkt auf die externe Festplatte bzw. den USB-Stick legen – dann ist sie an beiden PCs zur Hand.

> **Windows-SmartScreen:** Da die Datei nicht digital signiert ist, warnt Windows beim ersten Start.
> Klick auf **„Weitere Informationen“ → „Trotzdem ausführen“**.
> Das Programm fragt nach Administratorrechten (nötig für WLAN-Passwörter, Programminstallation und andere Benutzerkonten).

## So funktioniert's

### Schritt 1 – am alten PC: „Alten PC sichern“
1. Externe Festplatte anschließen, `ByteBote.exe` starten.
2. Benutzerkonto und Ziel-Laufwerk wählen.
3. Haken setzen, was mitgenommen werden soll – die Größe wird automatisch berechnet.
   Über **„Weiteren Ordner hinzufügen“** kommen auch Ordner wie `C:\Fotos` oder `D:\Archiv` mit.
4. **„Sicherung starten“** – geöffnete Browser/Outlook werden auf Wunsch automatisch geschlossen.

### Schritt 2 – am neuen PC: „Neuen PC einrichten“
1. Festplatte anschließen, `ByteBote.exe` starten – die Sicherung wird automatisch gefunden.
2. Zielbenutzer wählen, Bereiche auswählen, **„Wiederherstellen“**.
3. Danach **„Programme installieren …“**: Die Programme vom alten PC werden per winget automatisch in der aktuellen Version installiert.

Am Ende öffnet sich jeweils ein **HTML-Bericht** mit Übersicht, Problemen und einer „Noch zu tun“-Liste.

## Was wird übertragen?

| Bereich | Details |
|---|---|
| **Persönliche Dateien** | Desktop, Dokumente, Bilder, Musik, Videos, Downloads – auch wenn sie nach OneDrive umgeleitet sind |
| **Weitere Ordner** | Beliebige zusätzliche Ordner; landen am neuen PC an derselben Stelle (bzw. unter *Dokumente\Vom alten PC*) |
| **Google Chrome, Microsoft Edge, Brave** | Lesezeichen, Verlauf, Erweiterungen, Einstellungen (ohne Caches) + Lesezeichen zusätzlich als HTML-Datei |
| **Mozilla Firefox** | Komplettes Profil inkl. gespeicherter Passwörter |
| **Mozilla Thunderbird** | Alle Konten, E-Mails, Adressbücher und Passwörter |
| **Outlook (klassisch)** | PST-Datendateien und E-Mail-Signaturen |
| **WLAN** | Alle gespeicherten WLAN-Netze inkl. Passwort – der neue PC verbindet sich automatisch |
| **Programme** | Liste aller installierten Programme (HTML zum Abhaken) + automatische Neuinstallation über winget |
| **Hintergrundbild** | Wird übernommen und gesetzt |
| **Drucker** | Liste der eingerichteten Drucker (zur Info) |

### Was geht (technisch) nicht?

- **Browser-Passwörter von Chrome/Edge/Brave**: Windows verschlüsselt sie an den alten PC gebunden.
  → Vorher im Browser anmelden und **Synchronisierung aktivieren** oder Passwörter exportieren. (Firefox-Passwörter funktionieren.)
- **Programme kopieren**: Programme müssen neu installiert werden – dafür gibt es die winget-Liste. Lizenzschlüssel bereithalten!
- **E-Mail-Konten in Outlook** müssen neu eingerichtet werden (PST-Dateien werden übertragen).
- **Dateien, die nur in OneDrive (Cloud) liegen**, werden nicht heruntergeladen – sie sind nach der OneDrive-Anmeldung am neuen PC wieder da.

## Sicherheit & Verhalten

- Am neuen PC wird **nichts gelöscht**: Vorhandene Browser-/Mailprofile werden umbenannt (`… .vor-ByteBote-Datum`), bei
  normalen Dateien bestimmt man selbst, ob vorhandene Dateien überschrieben werden (Standard: nur fehlende und neuere).
- Geöffnete/gesperrte Dateien werden übersprungen und im Bericht aufgelistet, Verknüpfungen (Junctions) nicht verfolgt.
- **AppData-Ordner innerhalb von Desktop, Dokumente & Co.** (typisch: Kopie eines alten Benutzerordners auf dem Desktop)
  werden standardmäßig übersprungen – sie bestehen fast nur aus Caches und Programmresten mit zehntausenden kleinen Dateien.
  Outlook-Datendateien (`.pst`) daraus werden trotzdem gesichert. Abschaltbar per Haken auf der Sicherungsseite.
- Während des Kopierens geht der PC nicht in den Standby.
- **Festplatte kurz getrennt?** ByteBote wartet bis zu 2 Minuten, bis sie wieder da ist, und macht dann automatisch weiter.
  Bleibt sie weg, wird sauber abgebrochen – beim nächsten Start bietet ByteBote an, die **Sicherung fortzusetzen**
  (bereits kopierte Dateien werden übersprungen).
- ⚠️ Die Sicherung enthält **WLAN-Passwörter im Klartext** (und ggf. Firefox-Profile). Festplatte sicher aufbewahren
  bzw. die Sicherung nach erfolgreichem Umzug löschen.

## Aufbau einer Sicherung

```
E:\ByteBote\ALTER-PC_Oma_2026-11-28_14-03\
├── bytebote.json            Beschreibung der Sicherung
├── LIESMICH.txt
├── Bericht_Sicherung.html
├── Protokoll_Sicherung.txt
├── Dateien\                 Desktop, Dokumente, Bilder … (normale Dateien – auch ohne Programm nutzbar)
├── Browser\                 Chrome, Edge, Firefox, Lesezeichen als HTML
├── Mail\                    Outlook (PST, Signaturen), Thunderbird
├── WLAN\                    WLAN-Profile (XML)
├── Programme\               Programme.html, Programme.txt, winget.json
└── Extras\                  Hintergrundbild, Drucker.txt
```

## Systemvoraussetzungen

- Windows 10 oder 11 (64 Bit)
- Externe Festplatte/USB-Stick, idealerweise NTFS oder exFAT (FAT32 kann keine Dateien über 4 GB – das Programm warnt)

## Selbst bauen

Benötigt das [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
dotnet test
```

```bash
dotnet publish src/ByteBote/ByteBote.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

Die fertige Datei liegt dann unter `publish/ByteBote.exe`.

Jeder Push auf `main` baut die `.exe` automatisch (GitHub Actions → Artefakt „ByteBote“).
Wird auf GitHub ein **Release veröffentlicht**, hängt der Workflow `ByteBote.exe` automatisch daran an.
Für ein bestehendes Release: Actions → Build → „Run workflow“ und den Tag eintragen.

### Projektstruktur

```
src/ByteBote.Core/     Logik: Kopier-Engine, Benutzerprofile, Browser, WLAN, winget, Bericht
src/ByteBote.Core/Items/  Die einzelnen Bereiche (Ordner, Browser, Mail, System)
src/ByteBote/          Windows-Oberfläche (WinForms)
tests/ByteBote.Tests/  Unit- und End-to-End-Tests
```

Einen neuen Bereich hinzufügen: Klasse von `MigrationItem` ableiten und in `ItemCatalog.Standard()` eintragen.

## Lizenz

[MIT](LICENSE) – frei nutzbar, auch für die gewerbliche PC-Hilfe.
