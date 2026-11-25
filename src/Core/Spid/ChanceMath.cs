namespace WearableDistributor.Spid;

/// <summary>Result of checking a set of "pick one" shares.</summary>
public sealed record ShareValidation(bool IsValid, decimal Total, decimal KeepOriginal, IReadOnlyList<string> Problems);

/// <summary>A "pick one" plan: the non-zero shares in order with the chance to write for each line.</summary>
public sealed record ConditionalPlan(
    /// <summary>Indices into the input of the shares that got a line (zero shares are dropped).</summary>
    IReadOnlyList<int> SourceIndices,
    IReadOnlyList<decimal> Shares,
    IReadOnlyList<decimal> Chances,
    /// <summary>Shares that the rounded chances actually produce, to show back to the user.</summary>
    IReadOnlyList<decimal> EffectiveShares,
    decimal EffectiveKeepOriginal);

/// <summary>Odds for independent extras (each line rolls on its own).</summary>
public sealed record IndependentOdds(decimal All, decimal AtLeastOne, decimal None, decimal ExactlyOne, IReadOnlyList<decimal> ExactlyK);

/// <summary>
/// Chance arithmetic for SPID first-wins outfit lines and independent item lines (01 §3.2–3.3, PLAN §4.2/§4.4).
/// All values are percentages (0–100).
/// </summary>
public static class ChanceMath
{
    public const int Decimals = 4;

    /// <summary>
    /// Checks shares: each 0–100, total ≤ 100 (the rest is "keeps original"). Zero shares are allowed and dropped later.
    /// </summary>
    public static ShareValidation Validate(IReadOnlyList<decimal> shares)
    {
        var problems = new List<string>();
        if (shares.Any(s => s < 0)) problems.Add("A share can't be below 0 %.");
        if (shares.Any(s => s > 100)) problems.Add("A share can't be above 100 %.");
        var total = shares.Where(s => s > 0).Sum();
        if (total > 100) problems.Add($"The shares add up to {SpidNumber.Format(total)} %, which is more than 100 %. Lower one of them.");
        if (shares.All(s => s <= 0)) problems.Add("Give at least one outfit a share above 0 %.");
        return new ShareValidation(problems.Count == 0, total, Math.Max(0, 100 - total), problems);
    }

    /// <summary>
    /// c_k = p_k / (1 − Σ_{j&lt;k} p_j), as percentages rounded to <paramref name="decimals"/>.
    /// Zero shares are skipped (they get no line and no entry in the result). When the shares total 100,
    /// the last chance is exactly 100.
    /// </summary>
    public static IReadOnlyList<decimal> ConditionalChances(IReadOnlyList<decimal> shares, int decimals = Decimals) =>
        Plan(shares, decimals).Chances;

    public static ConditionalPlan Plan(IReadOnlyList<decimal> shares, int decimals = Decimals)
    {
        var validation = Validate(shares);
        if (!validation.IsValid) throw new ArgumentException(string.Join(" ", validation.Problems), nameof(shares));
        var indices = new List<int>();
        var kept = new List<decimal>();
        for (var i = 0; i < shares.Count; i++)
            if (shares[i] > 0) { indices.Add(i); kept.Add(shares[i]); }
        var chances = new List<decimal>(kept.Count);
        var used = 0m;
        for (var k = 0; k < kept.Count; k++)
        {
            var remaining = 100m - used;
            var chance = remaining <= 0 ? 100m : kept[k] / remaining * 100m;
            chance = Math.Round(chance, decimals, MidpointRounding.AwayFromZero);
            var isLastAndFull = k == kept.Count - 1 && validation.Total == 100m;
            chances.Add(isLastAndFull ? 100m : Math.Clamp(chance, 0m, 100m));
            used += kept[k];
        }
        var effective = EffectiveShares(chances);
        return new ConditionalPlan(indices, kept, chances, effective, KeepOriginal(chances));
    }

    /// <summary>The inverse: share_k = c_k · ∏_{j&lt;k}(1 − c_j), in percent (not rounded).</summary>
    public static IReadOnlyList<decimal> EffectiveShares(IReadOnlyList<decimal> chances)
    {
        var result = new List<decimal>(chances.Count);
        var reach = 1m;
        foreach (var chance in chances)
        {
            var c = Math.Clamp(chance, 0m, 100m) / 100m;
            result.Add(reach * c * 100m);
            reach *= 1m - c;
        }
        return result;
    }

    /// <summary>∏(1 − c_j) in percent: the share that keeps its original outfit.</summary>
    public static decimal KeepOriginal(IReadOnlyList<decimal> chances) =>
        chances.Aggregate(1m, (reach, chance) => reach * (1m - Math.Clamp(chance, 0m, 100m) / 100m)) * 100m;

    /// <summary>First-wins probabilities for arbitrary per-line probabilities 0..1 (already multiplied by filter/wear checks).</summary>
    public static IReadOnlyList<double> FirstWins(IReadOnlyList<double> effectiveChances, out double none)
    {
        var result = new double[effectiveChances.Count];
        var reach = 1.0;
        for (var i = 0; i < result.Length; i++)
        {
            var c = Math.Clamp(effectiveChances[i], 0, 1);
            result[i] = reach * c;
            reach *= 1 - c;
        }
        none = reach;
        return result;
    }

    /// <summary>Independent extras: "all", "at least one", "none", "exactly one" and the full exactly-k distribution, in percent.</summary>
    public static IndependentOdds Independent(IReadOnlyList<decimal> chances)
    {
        var p = chances.Select(c => Math.Clamp(c, 0m, 100m) / 100m).ToList();
        var dist = new decimal[p.Count + 1];
        dist[0] = 1m;
        foreach (var c in p)
            for (var k = dist.Length - 1; k >= 0; k--)
                dist[k] = dist[k] * (1m - c) + (k > 0 ? dist[k - 1] * c : 0m);
        var all = p.Count == 0 ? 0m : p.Aggregate(1m, (a, c) => a * c);
        var none = dist[0];
        return new IndependentOdds(all * 100m, (1m - none) * 100m, none * 100m, (p.Count > 0 ? dist[1] : 0m) * 100m,
            dist.Select(d => d * 100m).ToList());
    }
}
