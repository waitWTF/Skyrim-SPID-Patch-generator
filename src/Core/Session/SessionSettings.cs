using System.Text.Json;

namespace WearableDistributor.Session;

/// <summary>
/// The setup the user chose and whether first-run onboarding is done. Stored as <c>session.json</c> in
/// <see cref="PlatformPaths.SettingsRoot"/>, separate from <c>settings.json</c> so older versions never see it.
/// </summary>
public sealed class SessionSettings
{
    public const int CurrentSchema = 1;
    public const string FileName = "session.json";
    /// <summary>Enums are written as names; numbers (older files) are still accepted on read.</summary>
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: true) },
    };

    public int SchemaVersion { get; set; } = CurrentSchema;
    /// <summary>True once the user finished onboarding (opened a setup or the demo).</summary>
    public bool FirstRunDone { get; set; }
    /// <summary><see cref="GameSetupCandidate.Id"/> of the chosen setup.</summary>
    public string SetupId { get; set; } = "";
    public GameSetupKind? SetupKind { get; set; }
    /// <summary>A path <see cref="GameSetupDiscovery.Validate"/> accepts again (ModOrganizer.ini or the Data folder).</summary>
    public string SetupPath { get; set; } = "";
    public string SetupLabel { get; set; } = "";

    public bool HasSetup => SetupKind is not null && (SetupKind == GameSetupKind.Demo || SetupPath.Length > 0);

    public static string DefaultPath => Path.Combine(PlatformPaths.SettingsRoot, FileName);

    public static SessionSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return new SessionSettings();
            var loaded = JsonSerializer.Deserialize<SessionSettings>(File.ReadAllText(path), Json);
            return loaded is null || loaded.SchemaVersion > CurrentSchema ? new SessionSettings() : loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Diagnostics.Write(DiagnosticEvent.PreferencesLoadFailed, ex, DiagnosticLevel.Warning);
            return new SessionSettings();
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, path, true);
    }

    /// <summary>Remembers <paramref name="setup"/> (the candidate the user picked, before demo expansion) and marks onboarding done.</summary>
    public void Remember(GameSetupCandidate setup, string label)
    {
        FirstRunDone = true;
        SetupId = setup.Id;
        SetupKind = setup.Kind;
        SetupPath = setup.Kind == GameSetupKind.Demo ? "" : setup.IsMo2 && setup.Mo2IniPath.Length > 0 ? setup.Mo2IniPath : setup.DataPath;
        SetupLabel = label;
    }
}
