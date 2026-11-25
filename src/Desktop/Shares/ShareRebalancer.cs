namespace WearableDistributor.Desktop.Shares;

/// <summary>One row of a "pick one at random" share list. Values are whole numbers out of 100.</summary>
public sealed record ShareRow(string Id, int Value, bool Locked = false, bool IsKeepNormal = false);

/// <summary>Result of a rebalance: the new rows, the value the target really got, and why it was limited.</summary>
public sealed record ShareResult(IReadOnlyList<ShareRow> Rows, int Applied, bool Clamped, string? ClampReason)
{
    public int ValueOf(string id) => Rows.First(r => r.Id == id).Value;
}

/// <summary>
/// Pure, UI-free implementation of the linked-slider rules in docs/research/05-ux-patterns.md §5.3.
/// Invariants (covered by property tests): the rows always sum to exactly 100, every value stays in 0..100,
/// and locked rows other than the one the user changed are never touched.
/// <list type="number">
/// <item>Raising a row takes from "Keep normal clothes" first (unless it is locked).</item>
/// <item>Any remainder is taken proportionally from the other unlocked rows (largest-remainder rounding).</item>
/// <item>If nothing else can give, the row is clamped and <see cref="ShareResult.ClampReason"/> says why.</item>
/// <item>Lowering a row gives the freed share to "Keep normal clothes" (or, if that is locked or is the row
/// being changed, proportionally to the other unlocked rows).</item>
/// </list>
/// </summary>
public static class ShareRebalancer
{
    public const int Total = 100;
    public const string NeedUnlockReason = "Unlock another outfit to give this one more.";
    public const string NeedReceiverReason = "Unlock another outfit to take this share.";

    /// <summary>Set one row to <paramref name="requested"/> and rebalance the others.</summary>
    public static ShareResult SetValue(IReadOnlyList<ShareRow> rows, string id, int requested)
    {
        var list = Normalize(rows).ToList();
        var index = list.FindIndex(r => r.Id == id);
        if (index < 0) throw new ArgumentException($"No share row with id '{id}'.", nameof(id));
        var target = list[index];
        requested = Math.Clamp(requested, 0, Total);
        var delta = requested - target.Value;
        if (delta == 0) return new ShareResult(list, target.Value, false, null);

        var values = list.Select(r => r.Value).ToArray();
        var keep = list.FindIndex(r => r.IsKeepNormal);
        var keepUsable = keep >= 0 && keep != index && !list[keep].Locked;
        var others = Enumerable.Range(0, list.Count).Where(i => i != index && i != keep && !list[i].Locked).ToList();
        string? reason = null;

        if (delta > 0)
        {
            var available = (keepUsable ? values[keep] : 0) + others.Sum(i => values[i]);
            if (delta > available) { delta = available; reason = NeedUnlockReason; }
            var remaining = delta;
            if (keepUsable)
            {
                var fromKeep = Math.Min(values[keep], remaining);
                values[keep] -= fromKeep; remaining -= fromKeep;
            }
            if (remaining > 0) TakeProportionally(values, others, remaining);
            values[index] += delta;
        }
        else
        {
            var freed = -delta;
            if (keepUsable) values[keep] += freed;
            else if (others.Count > 0) GiveProportionally(values, others, freed);
            else { freed = 0; reason = NeedReceiverReason; }
            values[index] -= freed;
            delta = -freed;
        }

        var result = list.Select((r, i) => r with { Value = values[i] }).ToList();
        return new ShareResult(result, values[index], delta != requested - target.Value, reason);
    }

    /// <summary>Add a row with an even share, taken from "Keep normal clothes" first, then proportionally.</summary>
    public static ShareResult Add(IReadOnlyList<ShareRow> rows, ShareRow row)
    {
        var list = Normalize(rows).ToList();
        if (list.Any(r => r.Id == row.Id)) throw new ArgumentException($"Duplicate share row id '{row.Id}'.", nameof(row));
        var keep = list.FindIndex(r => r.IsKeepNormal);
        var insertAt = keep >= 0 ? keep : list.Count;
        list.Insert(insertAt, row with { Value = 0, IsKeepNormal = false });
        var outfitCount = list.Count(r => !r.IsKeepNormal);
        var even = (int)Math.Round(Total / (double)outfitCount, MidpointRounding.AwayFromZero);
        return SetValue(list, row.Id, even);
    }

    /// <summary>Remove a row; its share goes back to "Keep normal clothes" (or the other unlocked rows).</summary>
    public static IReadOnlyList<ShareRow> Remove(IReadOnlyList<ShareRow> rows, string id)
    {
        var list = Normalize(rows).ToList();
        var index = list.FindIndex(r => r.Id == id);
        if (index < 0 || list[index].IsKeepNormal) return list;
        var freed = list[index].Value;
        list.RemoveAt(index);
        var values = list.Select(r => r.Value).ToArray();
        var keep = list.FindIndex(r => r.IsKeepNormal);
        var unlocked = Enumerable.Range(0, list.Count).Where(i => i != keep && !list[i].Locked).ToList();
        if (keep >= 0 && !list[keep].Locked) values[keep] += freed;
        else if (unlocked.Count > 0) GiveProportionally(values, unlocked, freed);
        else if (keep >= 0) values[keep] += freed; // Everything locked: the share must still land somewhere.
        else if (values.Length > 0) values[^1] += freed;
        return list.Select((r, i) => r with { Value = values[i] }).ToList();
    }

    /// <summary>Presets ignore locks on purpose (a preset is a fresh start) and unlock every row.</summary>
    public static IReadOnlyList<ShareRow> ApplyPreset(IReadOnlyList<ShareRow> rows, SharePreset preset)
    {
        var outfits = rows.Where(r => !r.IsKeepNormal).ToList();
        int[] values = new int[outfits.Count];
        var keepValue = 0;
        switch (preset)
        {
            case SharePreset.EvenSplit when outfits.Count > 0:
                values = LargestRemainder(outfits.Select(_ => 1.0).ToArray(), Total);
                break;
            case SharePreset.MostlyFirst when outfits.Count > 0:
                values = outfits.Count == 1 ? [Total] : LargestRemainder(outfits.Select((_, i) => i == 0 ? 70.0 : 30.0 / (outfits.Count - 1)).ToArray(), Total);
                break;
            case SharePreset.RareExtra when outfits.Count > 0:
                // Every outfit after the first is a rare 10 %, the first takes the rest (floored at 0).
                var extras = Math.Min(outfits.Count - 1, Total / 10);
                for (var i = 1; i < outfits.Count; i++) values[i] = i <= extras ? 10 : 0;
                values[0] = Total - values.Skip(1).Sum();
                break;
            default:
                keepValue = Total;
                break;
        }
        var result = new List<ShareRow>();
        var o = 0;
        foreach (var r in rows) result.Add(r.IsKeepNormal ? r with { Value = keepValue, Locked = false } : r with { Value = values[o++], Locked = false });
        if (!rows.Any(r => r.IsKeepNormal) && keepValue > 0 && result.Count > 0) result[^1] = result[^1] with { Value = result[^1].Value + keepValue };
        return result;
    }

    /// <summary>Bring arbitrary input to a valid state: clamp each value and fix the sum via "Keep normal clothes".</summary>
    public static IReadOnlyList<ShareRow> Normalize(IReadOnlyList<ShareRow> rows)
    {
        if (rows.Count == 0) return rows;
        var values = rows.Select(r => Math.Clamp(r.Value, 0, Total)).ToArray();
        var sum = values.Sum();
        if (sum == Total) return rows.Select((r, i) => r with { Value = values[i] }).ToList();
        var keep = rows.ToList().FindIndex(r => r.IsKeepNormal);
        var diff = Total - sum;
        if (keep >= 0 && values[keep] + diff is >= 0 and <= Total) values[keep] += diff;
        else values = LargestRemainder(values.Select(v => (double)v).ToArray(), Total);
        return rows.Select((r, i) => r with { Value = values[i] }).ToList();
    }

    /// <summary>Whole numbers proportional to <paramref name="weights"/> that sum to exactly <paramref name="total"/>.</summary>
    public static int[] LargestRemainder(IReadOnlyList<double> weights, int total)
    {
        var result = new int[weights.Count];
        if (weights.Count == 0) return result;
        var sum = weights.Sum(w => Math.Max(0, w));
        var exact = sum <= 0 ? weights.Select(_ => total / (double)weights.Count).ToArray() : weights.Select(w => Math.Max(0, w) * total / sum).ToArray();
        for (var i = 0; i < exact.Length; i++) result[i] = (int)Math.Floor(exact[i] + 1e-9);
        var left = total - result.Sum();
        foreach (var i in Enumerable.Range(0, exact.Length).OrderByDescending(i => exact[i] - result[i]).ThenBy(i => i).Take(left)) result[i]++;
        return result;
    }

    private static void TakeProportionally(int[] values, IReadOnlyList<int> from, int amount)
    {
        var pool = from.Sum(i => values[i]);
        if (pool <= 0 || amount <= 0) return;
        var take = new int[from.Count];
        var exact = from.Select(i => amount * (double)values[i] / pool).ToArray();
        for (var k = 0; k < from.Count; k++) take[k] = (int)Math.Floor(exact[k] + 1e-9);
        var left = amount - take.Sum();
        foreach (var k in Enumerable.Range(0, from.Count).Where(k => take[k] < values[from[k]]).OrderByDescending(k => exact[k] - take[k]).ThenByDescending(k => values[from[k]]).ThenBy(k => k))
        {
            if (left == 0) break;
            take[k]++; left--;
        }
        // Defensive: if rounding left anything (it cannot when amount <= pool), take it from whoever still has some.
        for (var k = 0; left > 0 && k < from.Count; k++) { var extra = Math.Min(left, values[from[k]] - take[k]); take[k] += extra; left -= extra; }
        for (var k = 0; k < from.Count; k++) values[from[k]] -= take[k];
    }

    private static void GiveProportionally(int[] values, IReadOnlyList<int> to, int amount)
    {
        var shares = LargestRemainder(to.Select(i => (double)values[i]).ToArray(), amount);
        for (var k = 0; k < to.Count; k++) values[to[k]] += shares[k];
    }
}

public enum SharePreset { EvenSplit, MostlyFirst, RareExtra, Reset }
