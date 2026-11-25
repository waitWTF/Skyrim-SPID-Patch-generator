namespace WearableDistributor.Spid;

/// <summary>The SPID build to imitate (01 §5).</summary>
public enum SpidVersion
{
    /// <summary>6.4 – 7.1.x: files Z→A, lines top→bottom, first wins; no <c>Final</c>, no <c>!</c>, no <c>D</c> trait.</summary>
    V6,
    /// <summary>7.2.x: files A→Z, per-actor outfit manager, <c>FinalOutfit</c>, <c>D</c> trait.</summary>
    V7_2,
    /// <summary>7.3.x (current, default): adds the stable-chance suffix <c>!</c> and ACHR form filters.</summary>
    V7_3,
}

/// <summary>Which file is checked first for outfit lines (01 §2.1, §5 row 2, §7.1).</summary>
public enum SpidCrossFileOrder
{
    /// <summary>Earliest file name first (SPID 7.2+): the earliest file wins.</summary>
    AtoZ,
    /// <summary>Latest file name first (SPID 6.4 – 7.1): the latest file wins.</summary>
    ZtoA,
}

/// <summary>How file paths are sorted (01 §1.11, §7.2).</summary>
public enum SpidPathOrder
{
    /// <summary>Byte-wise, case-sensitive (what the SPID code does): <c>B_DISTR.ini</c> before <c>a_DISTR.ini</c>.</summary>
    Ordinal,
    /// <summary>Case-insensitive "alphabetical" (what the SPID docs say).</summary>
    OrdinalIgnoreCase,
}

/// <summary>How comma clauses combine with <c>+</c> chains and <c>*</c> wildcards. The 7.x code path could not be pinned down exactly.</summary>
public enum SpidFilterCombination
{
    /// <summary>Documented meaning: <c>A+B,C</c> = (A AND B) OR C; <c>A,*B</c> = A OR contains B; negations ANDed (default).</summary>
    Expression,
    /// <summary>Pre-7 bucket model: all <c>+</c> atoms required, AND any plain atom, AND any wildcard, AND no negation.</summary>
    LegacyBuckets,
}

/// <summary>What happens when a filter names a form the resolver does not know.</summary>
public enum SpidUnresolvedFilter
{
    /// <summary>The whole line is skipped (SPID logs an error and drops the entry). Default.</summary>
    DropLine,
    /// <summary>Only that filter atom is dropped (never matches; a negation never excludes).</summary>
    AtomNeverMatches,
}

/// <summary>
/// Settings for parsing, evaluation and simulation. Every value where the SPID docs and code disagree
/// (01 §7) or where the code could not be verified is a flag here, with the code's behaviour as default.
/// </summary>
public sealed record SpidOptions
{
    public SpidVersion Version { get; init; } = SpidVersion.V7_3;
    public SpidCrossFileOrder CrossFileOrder { get; init; } = SpidCrossFileOrder.AtoZ;
    public SpidPathOrder PathOrder { get; init; } = SpidPathOrder.Ordinal;
    public SpidFilterCombination FilterCombination { get; init; } = SpidFilterCombination.Expression;
    public SpidUnresolvedFilter UnresolvedFilter { get; init; } = SpidUnresolvedFilter.DropLine;

    /// <summary>01 §7.3: docs say <c>5/</c> means "5 or more"; the code throws and rejects the line (default false).</summary>
    public bool AcceptHalfOpenLevelRange { get; init; }

    /// <summary>01 §7.4: a comment says <c>14(50)</c> is "exactly 50"; the code treats it as "at least 50" (default false).</summary>
    public bool SingleSkillValueIsExact { get; init; }

    /// <summary>
    /// 01 §1.5 says <c>-A+B</c> is invalid and the code keeps <c>-A</c> as a literal. When true (default) the literal is kept
    /// (it then never matches); when false the modifier is honoured.
    /// </summary>
    public bool ModifiersInsidePlusAreLiteral { get; init; } = true;

    /// <summary>Distributed keywords (100 % lines) are added before outfits are checked (01 §1.12, ref-order). Default true.</summary>
    public bool ApplyDistributedKeywords { get; init; } = true;

    /// <summary>Random keyword lines whose outcome matters are enumerated exactly up to this many; beyond, results are approximate.</summary>
    public int MaxEnumeratedKeywordRolls { get; init; } = 10;

    public static SpidOptions Default { get; } = new();

    /// <summary>Defaults for a SPID version: 6.x checks files Z→A, 7.2+ A→Z.</summary>
    public static SpidOptions For(SpidVersion version) => new()
    {
        Version = version,
        CrossFileOrder = version == SpidVersion.V6 ? SpidCrossFileOrder.ZtoA : SpidCrossFileOrder.AtoZ,
    };

    public bool SupportsFinal => Version >= SpidVersion.V7_2;
    public bool SupportsStableChance => Version >= SpidVersion.V7_3;
    public bool SupportsDeadTrait => Version >= SpidVersion.V7_2;

    public static bool TryParseVersion(string? text, out SpidVersion version)
    {
        version = SpidVersion.V7_3;
        switch (text?.Trim().ToLowerInvariant())
        {
            case null or "" or "7.3" or "7.3.x" or "latest": version = SpidVersion.V7_3; return true;
            case "7.2" or "7.2.x": version = SpidVersion.V7_2; return true;
            case "6" or "6.x" or "7.0" or "7.1" or "legacy": version = SpidVersion.V6; return true;
            default: return false;
        }
    }
}
