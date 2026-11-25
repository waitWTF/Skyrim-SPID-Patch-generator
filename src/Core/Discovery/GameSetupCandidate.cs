using System.Text.Json.Serialization;

namespace WearableDistributor;

/// <summary>How the user's game is set up.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GameSetupKind>))]
public enum GameSetupKind { MO2Portable, MO2Instance, Vortex, PlainData, Demo, Manual }

/// <summary>
/// One possible game setup found by <see cref="GameSetupDiscovery"/>, shown to the user as a plain-language card
/// ("Mod Organizer 2 · profile Main · 412 mods"). Higher <see cref="Score"/> is more likely to be the setup in use.
/// </summary>
public sealed class GameSetupCandidate
{
    public required GameSetupKind Kind { get; init; }

    /// <summary>Plain words for the card title.</summary>
    public required string Label { get; init; }

    /// <summary>Where it was found, in plain words ("CrossOver bottle \"Steam\"", "this PC"). Empty when native.</summary>
    public string Location { get; init; } = "";

    /// <summary>The real game <c>Data</c> folder (layer 0 of the virtual Data).</summary>
    public required string DataPath { get; init; }

    public string GameRoot { get; init; } = "";

    /// <summary>MO2 profile folder; empty for Vortex and plain setups.</summary>
    public string ProfilePath { get; init; } = "";

    /// <summary>The active <c>plugins.txt</c> (MO2 profile, or the game's <c>AppData/Local/&lt;store folder&gt;</c>). Empty when unknown.</summary>
    public string PluginsTxt { get; init; } = "";

    public GameStore Store { get; init; }
    public int Score { get; set; }

    /// <summary>False when the game folder could not be found; the user must pick the Data folder.</summary>
    public bool IsUsable { get; init; } = true;

    public int ModCount { get; init; }
    public DateTime? LastModifiedUtc { get; init; }
    public List<string> Evidence { get; } = [];
    public List<string> Warnings { get; } = [];

    // MO2 details (empty for other kinds).
    public string Mo2IniPath { get; init; } = "";
    public string Mo2ModsPath { get; init; } = "";
    public string Mo2OverwritePath { get; init; } = "";
    public string Mo2ProfileName { get; init; } = "";
    public IReadOnlyList<string> Mo2Profiles { get; init; } = [];
    public bool IsCurrentMo2Instance { get; init; }

    // Vortex details.
    public string VortexManifestPath { get; init; } = "";

    /// <summary>Wine/Proton prefix root, when the setup lives inside one.</summary>
    public string PrefixPath { get; init; } = "";

    /// <summary>Full parsed instance for building the virtual Data. Not serialised.</summary>
    [JsonIgnore] public Mo2Instance? Mo2 { get; init; }

    /// <summary>Stable identity for caches and saved choices.</summary>
    public string Id => Kind switch
    {
        GameSetupKind.MO2Portable or GameSetupKind.MO2Instance => "mo2:" + Mo2IniPath + "|" + Mo2ProfileName,
        GameSetupKind.Vortex => "vortex:" + DataPath,
        _ => Kind.ToString().ToLowerInvariant() + ":" + DataPath
    };

    public bool IsMo2 => Kind is GameSetupKind.MO2Portable or GameSetupKind.MO2Instance;

    public override string ToString() => Label;
}
