using System.Collections;
using System.Globalization;

namespace WearableDistributor.Spid;

// Pure data model of SPID `_DISTR.ini` lines (docs/research/01-spid.md §1, EBNF §6.1).
// No Mutagen types: everything is text, numbers and value-equal records.

/// <summary>An immutable list with value equality, so records that hold lists compare by content.</summary>
public sealed class ValueList<T> : IReadOnlyList<T>, IEquatable<ValueList<T>>
{
    public static readonly ValueList<T> Empty = new([]);
    private readonly T[] items;
    public ValueList(IEnumerable<T> items) => this.items = items.ToArray();
    public T this[int index] => items[index];
    public int Count => items.Length;
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
    public bool Equals(ValueList<T>? other) => other is not null && items.SequenceEqual(other.items);
    public override bool Equals(object? obj) => obj is ValueList<T> other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in items) hash.Add(item);
        return hash.ToHashCode();
    }
    public override string ToString() => "[" + string.Join(", ", items) + "]";
}

public static class ValueList
{
    public static ValueList<T> Of<T>(params T[] items) => new(items);
    public static ValueList<T> ToValueList<T>(this IEnumerable<T> items) => new(items);
}

/// <summary>The record type named by a key (left of <c>=</c>). Keys are case-sensitive in SPID (01 §1.3).</summary>
public enum SpidLineType
{
    Unknown,
    Form,
    Spell,
    Perk,
    Item,
    Shout,
    LevSpell,
    Package,
    Outfit,
    Keyword,
    Faction,
    SleepOutfit,
    Skin,
    /// <summary><c>Linked…</c> / <c>GlobalLinked…</c> (7.0+): separate grammar, kept verbatim, not simulated.</summary>
    Linked,
    /// <summary><c>ExclusiveGroup = Name|forms</c> (7.0+): kept verbatim, not simulated.</summary>
    ExclusiveGroup,
}

/// <summary>A parsed key such as <c>FinalOutfit</c> or <c>DeathItem</c>.</summary>
public sealed record SpidKey(SpidLineType Type, bool IsFinal = false, bool IsDeath = false)
{
    public static readonly SpidKey Outfit = new(SpidLineType.Outfit);
    public static readonly SpidKey FinalOutfit = new(SpidLineType.Outfit, IsFinal: true);
    public static readonly SpidKey SleepOutfit = new(SpidLineType.SleepOutfit);
    public static readonly SpidKey Item = new(SpidLineType.Item);
    public static readonly SpidKey DeathItem = new(SpidLineType.Item, IsDeath: true);
    public static readonly SpidKey Keyword = new(SpidLineType.Keyword);

    /// <summary>Canonical key text, e.g. <c>FinalDeathOutfit</c>.</summary>
    public string Text => (IsFinal ? "Final" : "") + (IsDeath ? "Death" : "") + Type;
    public bool IsOutfitLike => Type is SpidLineType.Outfit;
    public override string ToString() => Text;
}

/// <summary>How a form reference was written (01 §1.4 classification order).</summary>
public enum SpidFormRefKind
{
    /// <summary>Anything that is not a FormID or plugin name.</summary>
    EditorId,
    /// <summary><c>0xID~Plugin.ext</c> (plugin-local ID).</summary>
    FormIdPlugin,
    /// <summary>A plugin file name: valid only in form filters ("NPCs from this plugin").</summary>
    PluginName,
    /// <summary>A bare hex FormID without a plugin: load-order dependent, never generated.</summary>
    RawFormId,
    /// <summary>Could not be understood (bad hex, missing plugin…).</summary>
    Invalid,
}

/// <summary>
/// A reference to a record: an EditorID, <c>0xID~Plugin.ext</c>, a plugin name or a raw FormID.
/// <see cref="LocalId"/> is stored without the load-order byte (01 §1.4).
/// </summary>
public sealed record SpidFormRef(SpidFormRefKind Kind, string Text, uint LocalId = 0, string Plugin = "")
{
    public static SpidFormRef EditorId(string editorId) => new(SpidFormRefKind.EditorId, editorId);
    public static SpidFormRef PluginName(string plugin) => new(SpidFormRefKind.PluginName, plugin, 0, plugin);
    public static SpidFormRef FormId(uint localId, string plugin) => new(SpidFormRefKind.FormIdPlugin, Format(localId, plugin), localId, plugin);

    /// <summary>Canonical SPID text: <c>0x801~My.esp</c> (no leading zeros, SPID strips them and rewrites the file otherwise).</summary>
    public static string Format(uint localId, string plugin) => "0x" + localId.ToString("X", CultureInfo.InvariantCulture) + "~" + plugin;

    /// <summary>A case-insensitive identity used to compare references of the same kind.</summary>
    public string IdentityKey => Kind switch
    {
        SpidFormRefKind.FormIdPlugin => "form:" + LocalId.ToString("X", CultureInfo.InvariantCulture) + "~" + Plugin.ToLowerInvariant(),
        SpidFormRefKind.PluginName => "plugin:" + Plugin.ToLowerInvariant(),
        SpidFormRefKind.RawFormId => "raw:" + LocalId.ToString("X", CultureInfo.InvariantCulture),
        _ => "edid:" + Text.ToLowerInvariant(),
    };

    public override string ToString() => Text;
}

/// <summary>A single atom inside a string filter: exact (case-insensitive) or partial (<c>*</c>).</summary>
public sealed record SpidStringAtom(string Text, bool Partial = false)
{
    public override string ToString() => (Partial ? "*" : "") + Text;
}

/// <summary>
/// One comma-separated clause: either a positive clause (one atom, or several joined by <c>+</c> = AND)
/// or a negated single atom (<c>-X</c>).
/// </summary>
public sealed record SpidFilterClause<T>(ValueList<T> AllOf, bool Negated = false)
{
    public static SpidFilterClause<T> One(T atom, bool negated = false) => new(ValueList.Of(atom), negated);
}

/// <summary>
/// A filter section as an expression: (any positive clause matches, or there are none) AND no negated clause matches
/// (01 §1.5–1.6). Clause order is kept for writing.
/// </summary>
public sealed record SpidFilter<T>(ValueList<SpidFilterClause<T>> Clauses)
{
    public static readonly SpidFilter<T> None = new(ValueList<SpidFilterClause<T>>.Empty);
    public bool IsEmpty => Clauses.Count == 0;
    public IEnumerable<SpidFilterClause<T>> Positive => Clauses.Where(clause => !clause.Negated);
    public IEnumerable<SpidFilterClause<T>> Negative => Clauses.Where(clause => clause.Negated);
}

/// <summary>An inclusive range. <see cref="Max"/> null means "at least Min".</summary>
public sealed record SpidRange(uint Min, uint? Max = null)
{
    public bool Contains(double value) => value >= Min && (Max is null || value <= Max);
    public override string ToString() => Max is null ? Min.ToString(CultureInfo.InvariantCulture) : $"{Min}/{Max}";
}

public enum SpidSkill
{
    OneHanded = 0, TwoHanded, Archery, Block, Smithing, HeavyArmor, LightArmor, Pickpocket, Lockpicking, Sneak,
    Alchemy, Speech, Alteration, Conjuration, Destruction, Illusion, Restoration, Enchanting,
}

/// <summary><c>14(50/100)</c> (skill level) or <c>w14(2/3)</c> (skill weight).</summary>
public sealed record SpidSkillFilter(SpidSkill Skill, SpidRange Range, bool IsWeight = false)
{
    public override string ToString() => (IsWeight ? "w" : "") + (int)Skill + "(" + Range + ")";
}

/// <summary>Section 4. Only the last actor-level expression survives in SPID (01 §1.7).</summary>
public sealed record SpidLevelFilters(SpidRange? ActorLevel, ValueList<SpidSkillFilter> Skills)
{
    public static readonly SpidLevelFilters None = new(null, ValueList<SpidSkillFilter>.Empty);
    public bool IsEmpty => ActorLevel is null && Skills.Count == 0;
}

public enum SpidSex { Any, Male, Female }

/// <summary>Section 5. Null = not constrained, true = must have, false = must not have (01 §1.8).</summary>
public sealed record SpidTraits(
    SpidSex Sex = SpidSex.Any,
    bool? Unique = null,
    bool? Summonable = null,
    bool? Child = null,
    bool? Leveled = null,
    bool? Teammate = null,
    bool? Dead = null)
{
    public static readonly SpidTraits None = new();
    public bool IsEmpty => this == None;
}

/// <summary>Section 6: an item count (<c>N</c> or <c>min-max</c>) or a package index.</summary>
public sealed record SpidCount(int Min, int? Max = null)
{
    public static readonly SpidCount Default = new(1);
    public override string ToString() => Max is null ? Min.ToString(CultureInfo.InvariantCulture) : $"{Min}-{Max}";
}

/// <summary>Section 7: 0–100, default 100. <see cref="Stable"/> is the 7.3+ <c>!</c> suffix (01 §1.9, §3.1).</summary>
public sealed record SpidChance(decimal Percent = 100m, bool Stable = false)
{
    public static readonly SpidChance Always = new();
    /// <summary>Probability 0..1 as SPID applies it (≥ 100 is never rolled; ≤ 0 practically never passes).</summary>
    public double Probability => Percent >= 100m ? 1.0 : Percent <= 0m ? 0.0 : (double)(Percent / 100m);
    public bool IsDefault => Percent == 100m && !Stable;
    public override string ToString() => SpidNumber.Format(Percent) + (Stable ? "!" : "");
}

internal static class SpidNumber
{
    public static string Format(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}

/// <summary>
/// The meaning of a line, independent of where it came from. Two entries are equal when SPID would treat
/// them the same; this is what the round-trip property compares.
/// </summary>
public sealed record SpidEntry(
    SpidKey Key,
    SpidFormRef Target,
    SpidFilter<SpidStringAtom> StringFilters,
    SpidFilter<SpidFormRef> FormFilters,
    SpidLevelFilters LevelFilters,
    SpidTraits Traits,
    SpidCount? Count,
    SpidChance Chance,
    /// <summary>Verbatim value for <see cref="SpidLineType.Linked"/> / <see cref="SpidLineType.ExclusiveGroup"/> / unknown keys.</summary>
    string? RawValue = null,
    /// <summary>The key exactly as written when the type is Linked, ExclusiveGroup or Unknown.</summary>
    string? RawKey = null)
{
    public static SpidEntry Create(SpidKey key, SpidFormRef target) => new(key, target, SpidFilter<SpidStringAtom>.None,
        SpidFilter<SpidFormRef>.None, SpidLevelFilters.None, SpidTraits.None, null, SpidChance.Always);
}

public enum SpidSeverity { Info, Warning, Error }

/// <summary>A plain-English note about a line or file. Error = SPID skips the line.</summary>
public sealed record SpidDiagnostic(SpidSeverity Severity, string Code, string Message, string SourceFile = "", int LineNumber = 0, string? Suggestion = null)
{
    public override string ToString() => $"{(SourceFile.Length > 0 ? Path.GetFileName(SourceFile) + ":" : "")}{(LineNumber > 0 ? LineNumber + ": " : "")}{Severity}: {Message}{(Suggestion is null ? "" : " Fix: " + Suggestion)}";
}

/// <summary>One entry line of a <c>_DISTR.ini</c> with its meaning and where it came from.</summary>
public sealed record SpidLine(SpidEntry Entry, string SourceFile, int LineNumber, string RawText, ValueList<SpidDiagnostic> Diagnostics)
{
    public SpidKey Key => Entry.Key;
    public SpidLineType Type => Entry.Key.Type;
    public bool IsFinal => Entry.Key.IsFinal;
    public bool IsDeath => Entry.Key.IsDeath;
    public SpidFormRef Target => Entry.Target;
    public SpidFilter<SpidStringAtom> StringFilters => Entry.StringFilters;
    public SpidFilter<SpidFormRef> FormFilters => Entry.FormFilters;
    public SpidLevelFilters LevelFilters => Entry.LevelFilters;
    public SpidTraits Traits => Entry.Traits;
    public SpidCount? Count => Entry.Count;
    public SpidChance Chance => Entry.Chance;
    /// <summary>True when SPID rejects the line (any Error diagnostic).</summary>
    public bool IsRejected => Diagnostics.Any(diagnostic => diagnostic.Severity == SpidSeverity.Error);
    /// <summary>True when the line contains the invalid <c>Plugin.esp|0x800</c> form (01 §1.4).</summary>
    public bool HasPluginPipeForm => Diagnostics.Any(diagnostic => diagnostic.Code == SpidCodes.PluginPipeForm);
    /// <summary>"MyMod_DISTR.ini line 12".</summary>
    public string Location => (SourceFile.Length > 0 ? Path.GetFileName(SourceFile) : "(text)") + " line " + LineNumber;
}

/// <summary>A parsed file: entry lines in file order plus file-level notes.</summary>
public sealed record SpidFile(string Path, ValueList<SpidLine> Lines, ValueList<SpidDiagnostic> Diagnostics)
{
    public IEnumerable<SpidDiagnostic> AllDiagnostics => Diagnostics.Concat(Lines.SelectMany(line => line.Diagnostics));
}

/// <summary>Stable diagnostic codes.</summary>
public static class SpidCodes
{
    public const string TooManySections = "SPID001";
    public const string UnknownKey = "SPID002";
    public const string KeyCase = "SPID003";
    public const string FinalOnNonOutfit = "SPID004";
    public const string MissingForm = "SPID005";
    public const string PluginPipeForm = "SPID006";
    public const string PluginAsTarget = "SPID007";
    public const string RawFormId = "SPID008";
    public const string BadFormId = "SPID009";
    public const string LoadOrderByte = "SPID010";
    public const string InlineComment = "SPID011";
    public const string Rewrite = "SPID012";
    public const string SectionIgnored = "SPID013";
    public const string NotAnEntry = "SPID014";
    public const string ModifierMix = "SPID015";
    public const string PartialInForms = "SPID016";
    public const string LevelHalfOpen = "SPID017";
    public const string LevelSyntax = "SPID018";
    public const string LevelRepeated = "SPID019";
    public const string SkillSingle = "SPID020";
    public const string UnknownTrait = "SPID021";
    public const string SexRepeated = "SPID022";
    public const string BadCount = "SPID023";
    public const string BadChance = "SPID024";
    public const string ChanceRange = "SPID025";
    public const string StableNeedsVersion = "SPID026";
    public const string FinalNeedsVersion = "SPID027";
    public const string DeadNeedsVersion = "SPID028";
    public const string FormInference = "SPID029";
    public const string NotSimulated = "SPID030";
    public const string SpacesAroundPlus = "SPID031";
    public const string EmptyAtom = "SPID032";
    public const string CountIgnored = "SPID033";
    public const string LevelFilterOnChance = "SPID034";
}
