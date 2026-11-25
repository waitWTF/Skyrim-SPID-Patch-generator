namespace WearableDistributor.Spid;

/// <summary>Which part of a line decided a non-match.</summary>
public enum SpidFilterSection { None, Line, Strings, Forms, Levels, Traits }

/// <summary>Result of checking one line's filters against one actor, with a plain-English reason when it fails.</summary>
public sealed record SpidMatch(bool Matches, SpidFilterSection FailedSection = SpidFilterSection.None, string? Reason = null)
{
    public static readonly SpidMatch Yes = new(true);
    public static SpidMatch No(SpidFilterSection section, string reason) => new(false, section, reason);
}

/// <summary>
/// SPID's filter semantics (01 §1.5–1.8): string filters (name, EditorIDs, template EditorIDs, keywords incl. race
/// keywords; exact = case-insensitive, <c>*</c> = substring), form filters (faction, race, class, combat style,
/// initial outfit, NPC/templates, ACHR, voice, spell, perk, skin, editor location, form lists, plugin), level and
/// skill ranges, and traits. Chance is not part of filtering; see <see cref="SpidSimulator"/>.
/// </summary>
public static class SpidFilterEvaluator
{
    /// <summary>EditorID and FormID of vanilla PotentialFollowerFaction, which also counts as teammate (01 §1.8).</summary>
    public const string PotentialFollowerFactionEditorId = "PotentialFollowerFaction";
    public static readonly SpidFormRef PotentialFollowerFaction = SpidFormRef.FormId(0x5C84D, "Skyrim.esm");

    public static bool Matches(SpidLine line, ISpidActor actor, IFormResolver resolver, SpidOptions? options = null, IReadOnlyCollection<string>? extraKeywords = null) =>
        Evaluate(line.Entry, actor, resolver, options, extraKeywords).Matches;

    public static bool Matches(SpidEntry entry, ISpidActor actor, IFormResolver resolver, SpidOptions? options = null, IReadOnlyCollection<string>? extraKeywords = null) =>
        Evaluate(entry, actor, resolver, options, extraKeywords).Matches;

    /// <summary>Checks every filter section in SPID's order and explains the first failure.</summary>
    public static SpidMatch Evaluate(SpidEntry entry, ISpidActor actor, IFormResolver resolver, SpidOptions? options = null, IReadOnlyCollection<string>? extraKeywords = null)
    {
        options ??= SpidOptions.Default;
        var strings = StringCandidates(actor, extraKeywords);
        if (!Combine(entry.StringFilters, atom => MatchString(atom, strings), options))
            return SpidMatch.No(SpidFilterSection.Strings, $"its name/keyword filter ({Describe(entry.StringFilters, a => a.ToString())}) does not fit");

        var unresolved = entry.FormFilters.Clauses.SelectMany(clause => clause.AllOf)
            .Where(form => form.Kind != SpidFormRefKind.PluginName && resolver.Resolve(form) is null).ToList();
        if (unresolved.Count > 0 && options.UnresolvedFilter == SpidUnresolvedFilter.DropLine)
            return SpidMatch.No(SpidFilterSection.Line, $"SPID skips the line because the filter {string.Join(", ", unresolved)} does not exist in your load order");
        if (!Combine(entry.FormFilters, form => MatchForm(form, actor, resolver, 0), options))
            return SpidMatch.No(SpidFilterSection.Forms, $"its NPC filter ({Describe(entry.FormFilters, f => f.Text)}) does not fit");

        if (entry.LevelFilters.ActorLevel is { } level && !level.Contains(actor.Level))
            return SpidMatch.No(SpidFilterSection.Levels, $"the level {actor.Level} is outside {level}");
        foreach (var skill in entry.LevelFilters.Skills)
        {
            if (skill.IsWeight)
            {
                if (!actor.SkillWeights.TryGetValue(skill.Skill, out var weight) || !skill.Range.Contains(weight))
                    return SpidMatch.No(SpidFilterSection.Levels, $"the {skill.Skill} skill weight is outside {skill.Range}");
            }
            else if (!skill.Range.Contains(actor.Skills.GetValueOrDefault(skill.Skill)))
                return SpidMatch.No(SpidFilterSection.Levels, $"the {skill.Skill} skill {actor.Skills.GetValueOrDefault(skill.Skill)} is outside {skill.Range}");
        }

        var traitFailure = TraitFailure(entry.Traits, actor, resolver);
        return traitFailure is null ? SpidMatch.Yes : SpidMatch.No(SpidFilterSection.Traits, traitFailure);
    }

    /// <summary>True for children by SPID's rule: the child flag, or a race EditorID containing "RaceChild".</summary>
    public static bool IsChild(ISpidActor actor, IFormResolver resolver)
    {
        if (actor.IsChild) return true;
        if (actor.Race is null) return false;
        var raceId = resolver.Resolve(actor.Race)?.EditorId ?? (actor.Race.Kind == SpidFormRefKind.EditorId ? actor.Race.Text : "");
        return raceId.Contains("RaceChild", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Teammate by SPID's rule: the teammate flag or membership in PotentialFollowerFaction.</summary>
    public static bool IsTeammate(ISpidActor actor, IFormResolver resolver) =>
        actor.IsTeammate || actor.Factions.Any(f =>
            Same(f.Faction, PotentialFollowerFaction, resolver) ||
            (resolver.Resolve(f.Faction)?.EditorId ?? f.Faction.Text).Equals(PotentialFollowerFactionEditorId, StringComparison.OrdinalIgnoreCase));

    private static string? TraitFailure(SpidTraits traits, ISpidActor actor, IFormResolver resolver)
    {
        if (traits.Sex != SpidSex.Any && actor.Sex != traits.Sex) return traits.Sex == SpidSex.Female ? "the line is for women only" : "the line is for men only";
        static string? Check(bool? wanted, bool actual, string yes, string no) => wanted is null || wanted == actual ? null : wanted.Value ? yes : no;
        return Check(traits.Unique, actor.IsUnique, "the line is for unique NPCs only", "the line excludes unique NPCs")
            ?? Check(traits.Summonable, actor.IsSummonable, "the line is for summons only", "the line excludes summons")
            ?? Check(traits.Child, IsChild(actor, resolver), "the line is for children only", "the line excludes children")
            ?? Check(traits.Leveled, actor.IsPCLevelMult, "the line is for leveled (PC-level) NPCs only", "the line excludes leveled (PC-level) NPCs")
            ?? Check(traits.Teammate, IsTeammate(actor, resolver), "the line is for followers only", "the line excludes followers")
            ?? Check(traits.Dead, actor.IsDead, "the line is for dead NPCs only", "the line excludes dead NPCs");
    }

    private static List<string> StringCandidates(ISpidActor actor, IReadOnlyCollection<string>? extra)
    {
        var list = new List<string>(8 + actor.Keywords.Count);
        if (actor.Name.Length > 0) list.Add(actor.Name);
        if (actor.EditorId.Length > 0) list.Add(actor.EditorId);
        list.AddRange(actor.TemplateEditorIds);
        list.AddRange(actor.Keywords);
        if (extra is not null) list.AddRange(extra);
        return list;
    }

    private static bool MatchString(SpidStringAtom atom, List<string> candidates) => atom.Partial
        ? candidates.Any(text => text.Contains(atom.Text, StringComparison.OrdinalIgnoreCase))
        : candidates.Any(text => text.Equals(atom.Text, StringComparison.OrdinalIgnoreCase));

    private static bool Combine<T>(SpidFilter<T> filter, Func<T, bool> match, SpidOptions options)
    {
        if (filter.IsEmpty) return true;
        if (filter.Negative.Any(clause => clause.AllOf.All(match))) return false;
        var positive = filter.Positive.ToList();
        if (positive.Count == 0) return true;
        if (options.FilterCombination == SpidFilterCombination.Expression)
            return positive.Any(clause => clause.AllOf.All(match));
        // Legacy buckets: every '+' atom required; at least one plain atom; at least one wildcard atom.
        var all = positive.Where(c => c.AllOf.Count > 1).SelectMany(c => c.AllOf).ToList();
        var singles = positive.Where(c => c.AllOf.Count == 1).Select(c => c.AllOf[0]).ToList();
        var wildcards = singles.Where(a => a is SpidStringAtom { Partial: true }).ToList();
        var plain = singles.Except(wildcards).ToList();
        return all.All(match) && (plain.Count == 0 || plain.Any(match)) && (wildcards.Count == 0 || wildcards.Any(match));
    }

    private static bool MatchForm(SpidFormRef filter, ISpidActor actor, IFormResolver resolver, int depth)
    {
        if (filter.Kind == SpidFormRefKind.PluginName) return actor.Plugin.Equals(filter.Plugin, StringComparison.OrdinalIgnoreCase);
        var resolved = resolver.Resolve(filter);
        if (resolved is null || depth > 16) return false;
        var id = resolved.Identity;
        bool Is(SpidFormRef? actorRef) => actorRef is not null && Same(actorRef, id, resolver);
        return resolved.Kind switch
        {
            SpidFormKind.Faction => actor.Factions.Any(f => Is(f.Faction)),
            SpidFormKind.Race => Is(actor.Race),
            SpidFormKind.Class => Is(actor.Class),
            SpidFormKind.CombatStyle => Is(actor.CombatStyle),
            SpidFormKind.Outfit => Is(actor.Outfit),
            SpidFormKind.Npc => Is(actor.FormRef) || actor.TemplateForms.Any(Is),
            SpidFormKind.ActorRef => actor.ActorRefs.Any(Is),
            SpidFormKind.VoiceType => Is(actor.VoiceType),
            SpidFormKind.Spell => actor.Spells.Any(Is),
            SpidFormKind.Perk => actor.Perks.Any(Is),
            SpidFormKind.Armor => Is(actor.Skin),
            SpidFormKind.Location => Is(actor.EditorLocation),
            SpidFormKind.FormList => resolved.Members?.Any(member => MatchForm(member, actor, resolver, depth + 1)) ?? false,
            SpidFormKind.Plugin => actor.Plugin.Equals(id.Plugin, StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    /// <summary>True when two references point at the same record (after resolving EditorIDs).</summary>
    public static bool Same(SpidFormRef a, SpidFormRef b, IFormResolver resolver)
    {
        if (a.IdentityKey == b.IdentityKey) return true;
        var ra = resolver.Resolve(a)?.Identity ?? a;
        var rb = resolver.Resolve(b)?.Identity ?? b;
        return ra.IdentityKey == rb.IdentityKey;
    }

    private static string Describe<T>(SpidFilter<T> filter, Func<T, string> text) =>
        string.Join(",", filter.Clauses.Select(c => (c.Negated ? "-" : "") + string.Join("+", c.AllOf.Select(text))));
}
