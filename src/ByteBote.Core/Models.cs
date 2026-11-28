using System.Text.Json;
using System.Text.Json.Serialization;

namespace ByteBote.Core;

public sealed class ManifestItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public long SizeBytes { get; set; }
    public long FileCount { get; set; }
    public bool Complete { get; set; } = true;
    public Dictionary<string, string> Data { get; set; } = new();
}

/// <summary>Beschreibung einer Sicherung (bytebote.json im Sicherungsordner).</summary>
public sealed class BackupManifest
{
    public const string FileName = "bytebote.json";
    public const string RootFolderName = "ByteBote";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public int FormatVersion { get; set; } = 1;
    public string ToolVersion { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string ComputerName { get; set; } = "";
    public string UserName { get; set; } = "";
    public string ProfilePath { get; set; } = "";
    public string WindowsVersion { get; set; } = "";
    public bool Complete { get; set; }
    public List<ManifestItem> Items { get; set; } = new();
    public List<string> Printers { get; set; } = new();
    public string? DefaultPrinter { get; set; }

    [JsonIgnore]
    public long TotalBytes => Items.Sum(i => i.SizeBytes);

    public void Save(string directory)
    {
        string target = Path.Combine(directory, FileName);
        string temp = target + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
        File.Move(temp, target, overwrite: true);
    }

    public static BackupManifest Load(string file) =>
        JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(file), Options)
        ?? throw new InvalidDataException("Die Sicherungsbeschreibung ist ungültig.");
}

/// <summary>Ergebnis eines einzelnen Bereichs (z. B. "Dokumente").</summary>
public sealed class ItemResult
{
    public required string Title { get; init; }
    public CopyStats Stats { get; set; } = new();
    /// <summary>Hinweise für den Bericht.</summary>
    public List<string> Notes { get; } = new();
    /// <summary>Probleme, die keine einzelne Datei betreffen.</summary>
    public List<string> Problems { get; } = new();
    public bool Failed { get; set; }
    public bool Cancelled { get; set; }

    public bool HasWarnings => Stats.FilesFailed > 0 || Problems.Count > 0;

    public string StatusText =>
        Cancelled ? "Abgebrochen" : Failed ? "Fehlgeschlagen" : HasWarnings ? "Mit Warnungen" : "OK";
}

public sealed class OperationResult
{
    public required bool IsRestore { get; init; }
    public required string BackupRoot { get; init; }
    public List<ItemResult> Items { get; } = new();
    public DateTime Started { get; init; } = DateTime.Now;
    public DateTime Finished { get; set; }
    public bool Cancelled { get; set; }
    /// <summary>Grund für einen Abbruch, den nicht der Benutzer ausgelöst hat (z. B. Festplatte getrennt).</summary>
    public string? AbortReason { get; set; }
    public string? ReportPath { get; set; }
    public string? LogPath { get; set; }
    /// <summary>Für die Wiederherstellung: Zielordner "Vom alten PC".</summary>
    public string? ExtraFolder { get; set; }

    public string Kind => IsRestore ? "Wiederherstellung" : "Sicherung";
    public bool HasWarnings => Items.Any(i => i.Failed || i.HasWarnings);
    public long BytesCopied => Items.Sum(i => i.Stats.BytesCopied);
    public long FilesCopied => Items.Sum(i => i.Stats.FilesCopied);
}

public readonly record struct OperationProgress(int Step, int StepCount, string StepTitle, CopyProgress Copy);

public sealed class BackupContext
{
    public required UserProfile Profile { get; init; }
    public required string BackupRoot { get; init; }
    public required OperationLog Log { get; init; }
    public required BackupManifest Manifest { get; init; }
}

public sealed class RestoreContext
{
    public required UserProfile Profile { get; init; }
    public required string BackupRoot { get; init; }
    public required OperationLog Log { get; init; }
    public required BackupManifest Manifest { get; init; }
    public ConflictMode ConflictMode { get; init; } = ConflictMode.NewerOrMissing;

    /// <summary>Ablage für Dinge ohne festen Platz (Lesezeichen-Export, Programmliste …).</summary>
    public string ExtraFolder => Path.Combine(Profile.GetFolder(KnownFolder.Documents), "Vom alten PC");
}
