using System.Text.Json;
using System.Text.Json.Serialization;

namespace WearableDistributor.Spid;

/// <summary>
/// A simple JSON format for actors and the forms they reference (used by <c>sspg simulate</c> and tests):
/// <code>
/// { "forms":  [ { "kind": "Faction", "editorId": "BanditFaction", "formId": "0x1BCC0~Skyrim.esm", "name": "Bandits" } ],
///   "actors": [ { "editorId": "Bandit01", "name": "Bandit", "race": "NordRace", "sex": "F", "level": 10,
///                 "factions": ["BanditFaction", "SomeFaction:2"], "keywords": ["ActorTypeNPC"], "outfit": "BanditOutfit",
///                 "skills": { "Destruction": 50 }, "unique": false, "child": false, "cannotWear": ["0x801~MyOutfits.esp"] } ] }
/// </code>
/// Form references are EditorIDs or <c>0xID~Plugin.esp</c>. An actor without "outfit" has no default outfit.
/// </summary>
public static class SpidActorJson
{
    public sealed record Loaded(DictionaryFormResolver Resolver, IReadOnlyList<SpidActor> Actors, SpidCanWear CanWear);

    public sealed class FormDto
    {
        public string Kind { get; set; } = "Unknown";
        public string? EditorId { get; set; }
        public string? FormId { get; set; }
        public string? Name { get; set; }
        public List<string>? Members { get; set; }
    }

    public sealed class ActorDto
    {
        public string? FormId { get; set; }
        public string? EditorId { get; set; }
        public string? Name { get; set; }
        public string? Plugin { get; set; }
        public List<string>? Keywords { get; set; }
        public List<string>? Factions { get; set; }
        public string? Race { get; set; }
        public string? Class { get; set; }
        public string? CombatStyle { get; set; }
        public string? Outfit { get; set; }
        public List<string>? Templates { get; set; }
        public string? Sex { get; set; }
        public int Level { get; set; } = 1;
        public bool PcLevelMult { get; set; }
        public Dictionary<string, int>? Skills { get; set; }
        public bool Unique { get; set; }
        public bool Summonable { get; set; }
        public bool Child { get; set; }
        public bool Teammate { get; set; }
        public bool Dead { get; set; }
        public bool Essential { get; set; }
        public bool Protected { get; set; }
        public bool? Follower { get; set; }
        public List<string>? CannotWear { get; set; }
    }

    public sealed class FileDto
    {
        public List<FormDto>? Forms { get; set; }
        public List<ActorDto>? Actors { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static Loaded Load(string json)
    {
        var dto = JsonSerializer.Deserialize<FileDto>(json, Json) ?? throw new InvalidDataException("The actor file is empty.");
        var resolver = new DictionaryFormResolver();
        foreach (var form in dto.Forms ?? [])
        {
            if (!Enum.TryParse<SpidFormKind>(form.Kind, true, out var kind))
                throw new InvalidDataException($"Unknown form kind '{form.Kind}'. Use one of: {string.Join(", ", Enum.GetNames<SpidFormKind>())}.");
            var formId = form.FormId is null ? null : SpidParser.ParseFormRef(form.FormId);
            if (formId is { Kind: not SpidFormRefKind.FormIdPlugin }) throw new InvalidDataException($"'{form.FormId}' is not a 0xID~Plugin.esp reference.");
            if (form.EditorId is null && formId is null) throw new InvalidDataException("Every form needs an editorId or a formId.");
            resolver.Add(kind, form.EditorId, formId, form.Name, form.Members?.Select(SpidParser.ParseFormRef));
        }

        var cannotWear = new Dictionary<SpidActor, List<SpidFormRef>>(ReferenceEqualityComparer.Instance);
        var actors = new List<SpidActor>();
        var index = 0;
        foreach (var a in dto.Actors ?? [])
        {
            index++;
            var formRef = a.FormId is null ? SpidFormRef.EditorId(a.EditorId ?? "Actor" + index) : SpidParser.ParseFormRef(a.FormId);
            var actor = new SpidActor
            {
                FormRef = formRef,
                EditorId = a.EditorId ?? "",
                Name = a.Name ?? "",
                Plugin = a.Plugin ?? (formRef.Kind == SpidFormRefKind.FormIdPlugin ? formRef.Plugin : ""),
                Keywords = a.Keywords ?? [],
                Factions = (a.Factions ?? []).Select(ParseFaction).ToList(),
                Race = Ref(a.Race),
                Class = Ref(a.Class),
                CombatStyle = Ref(a.CombatStyle),
                Outfit = Ref(a.Outfit),
                TemplateEditorIds = a.Templates ?? [],
                Sex = a.Sex?.Trim().ToUpperInvariant() switch
                {
                    "F" or "FEMALE" => SpidSex.Female,
                    null or "" or "M" or "MALE" => SpidSex.Male,
                    _ => throw new InvalidDataException($"Unknown sex '{a.Sex}'. Use 'M' or 'F'."),
                },
                Level = a.Level,
                IsPCLevelMult = a.PcLevelMult,
                Skills = (a.Skills ?? []).ToDictionary(kv => ParseSkill(kv.Key), kv => kv.Value),
                IsUnique = a.Unique,
                IsSummonable = a.Summonable,
                IsChild = a.Child,
                IsTeammate = a.Teammate,
                IsDead = a.Dead,
                IsEssential = a.Essential,
                IsProtected = a.Protected,
                IsFollower = a.Follower ?? a.Teammate,
            };
            actors.Add(actor);
            cannotWear[actor] = (a.CannotWear ?? []).Select(SpidParser.ParseFormRef).ToList();
        }

        bool CanWear(ISpidActor actor, SpidFormRef outfit) =>
            actor is not SpidActor known || !cannotWear.TryGetValue(known, out var blocked) ||
            !blocked.Any(b => SpidFilterEvaluator.Same(b, outfit, resolver));
        return new Loaded(resolver, actors, CanWear);
    }

    private static SpidFormRef? Ref(string? text) => string.IsNullOrWhiteSpace(text) ? null : SpidParser.ParseFormRef(text.Trim());

    private static SpidFactionRank ParseFaction(string text)
    {
        var colon = text.LastIndexOf(':');
        if (colon > 0 && int.TryParse(text[(colon + 1)..], out var rank)) return new SpidFactionRank(SpidParser.ParseFormRef(text[..colon].Trim()), rank);
        return new SpidFactionRank(SpidParser.ParseFormRef(text.Trim()));
    }

    private static SpidSkill ParseSkill(string text) =>
        int.TryParse(text, out var number) && number is >= 0 and < 18 ? (SpidSkill)number
        : Enum.TryParse<SpidSkill>(text, true, out var skill) ? skill
        : throw new InvalidDataException($"Unknown skill '{text}'. Use a name like 'Destruction' or a number 0–17.");
}
