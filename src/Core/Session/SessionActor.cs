using System.Text.RegularExpressions;
using WearableDistributor.Spid;

namespace WearableDistributor.Session;

/// <summary>
/// An <see cref="NpcRecord"/> as SPID sees it. Leveled NPCs use their most common race, class and outfit;
/// factions and keywords that only some outcomes carry are included (an approximation the UI labels "about").
/// </summary>
public sealed class SessionActor : ISpidActor
{
    public SessionActor(NpcRecord record)
    {
        Record = record;
        FormRef = SpidFormRef.FormId(record.Key.LocalId, record.Key.Plugin);
        Keywords = record.Keywords.Concat(record.RaceKeywords).Select(k => k.EditorId).Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Factions = record.Factions.Where(f => f.Form.Length > 0).Select(f => new SpidFactionRank(SpidParser.ParseFormRef(f.Form), f.Rank)).ToList();
        Race = Ref(record.Race?.Form);
        Class = Ref(record.Class?.Form);
        CombatStyle = Ref(record.CombatStyle?.Form);
        Outfit = Ref(record.DefaultOutfit?.Form);
        VoiceType = Ref(record.VoiceType?.Form);
        TemplateEditorIds = record.Template?.ChainEditorIds ?? [];
        TemplateForms = record.Template is { } template
            ? template.LeveledAncestry.Select(a => a.Form).Append(template.TemplateForm).Where(f => f.Length > 0).Select(SpidParser.ParseFormRef).ToList()
            : [];
    }

    public NpcRecord Record { get; }
    public SpidFormRef FormRef { get; }
    public string EditorId => Record.EditorId;
    public string Name => Record.Name;
    public string Plugin => Record.OriginPlugin;
    public IReadOnlyList<string> Keywords { get; }
    public IReadOnlyList<SpidFactionRank> Factions { get; }
    public SpidFormRef? Race { get; }
    public SpidFormRef? Class { get; }
    public SpidFormRef? CombatStyle { get; }
    public SpidFormRef? Outfit { get; }
    public IReadOnlyList<string> TemplateEditorIds { get; }
    public SpidSex Sex => Record.Sex switch { NpcSex.Male => SpidSex.Male, NpcSex.Female => SpidSex.Female, _ => SpidSex.Any };
    public int Level => Record.PcLevelMult is null ? Record.Level : Math.Max(1, (int)Record.CalcMinLevel);
    public bool IsPCLevelMult => Record.PcLevelMult is not null;
    public IReadOnlyDictionary<SpidSkill, int> Skills { get; } = new Dictionary<SpidSkill, int>();
    public bool IsUnique => Record.IsUnique;
    public bool IsSummonable => Record.Flags.HasFlag(NpcFlags.Summonable);
    public bool IsChild => Record.IsChild || Record.IsChildRace;
    public bool IsTeammate => false;
    public bool IsDead => false;
    public bool IsEssential => Record.Flags.HasFlag(NpcFlags.Essential);
    public bool IsProtected => Record.Flags.HasFlag(NpcFlags.Protected);
    public IReadOnlyList<SpidFormRef> TemplateForms { get; }
    public SpidFormRef? VoiceType { get; }

    private static SpidFormRef? Ref(string? form) => string.IsNullOrWhiteSpace(form) ? null : SpidParser.ParseFormRef(form);
}

/// <summary>Plain names for records that have none (outfits only have an internal name).</summary>
public static partial class PlainNames
{
    /// <summary>
    /// <c>DemoRangerHuntressOutfit</c> → "Demo Ranger Huntress Outfit", <c>MDF_FarmClothes02</c> → "Farm Clothes".
    /// Drops a short all-caps prefix before an underscore and trailing numbers.
    /// </summary>
    public static string FromEditorId(string editorId)
    {
        if (string.IsNullOrWhiteSpace(editorId)) return "";
        var text = ShortPrefix().Replace(editorId, "");
        var words = Regex.Split(Regex.Replace(Regex.Replace(text, "([A-Z]+)([A-Z][a-z])", "$1 $2"), "([a-z])([A-Z0-9])|([0-9])([A-Za-z])", "$1$3 $2$4"), "[^A-Za-z0-9]+")
            .Where(t => t.Length > 0).ToList();
        if (words.Count == 0) return editorId;
        while (words.Count > 1 && words[^1].All(char.IsAsciiDigit)) words.RemoveAt(words.Count - 1);
        return string.Join(" ", words.Select(word => word.Length > 1 && word.All(char.IsUpper) ? word : char.ToUpperInvariant(word[0]) + word[1..]));
    }

    /// <summary>"Skyrim" for <c>Skyrim.esm</c>; the mod name otherwise.</summary>
    public static string ModOrGame(string provider, string plugin) =>
        provider.Length == 0 || provider == VirtualDataView.GameProvider || provider == VirtualDataView.OverwriteProvider ? Path.GetFileNameWithoutExtension(plugin) : provider;

    [GeneratedRegex("^[A-Z0-9]{2,5}_")]
    private static partial Regex ShortPrefix();
}
