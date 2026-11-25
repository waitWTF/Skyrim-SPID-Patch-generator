using WearableDistributor.Desktop.Shares;

namespace WearableDistributor.Desktop.Tests;

/// <summary>Rules from docs/research/05-ux-patterns.md §5.3, plus seeded property tests over random inputs.</summary>
public sealed class ShareRebalancerTests
{
    private static List<ShareRow> Rows(params (int Value, bool Locked)[] outfits)
    {
        var rows = outfits.Select((o, i) => new ShareRow($"o{i}", o.Value, o.Locked)).ToList();
        rows.Add(new ShareRow("keep", 100 - outfits.Sum(o => o.Value), IsKeepNormal: true));
        return rows;
    }

    [Fact]
    public void Raising_takes_from_keep_normal_first()
    {
        var result = ShareRebalancer.SetValue(Rows((40, false), (35, false)), "o0", 50);
        Assert.Equal([50, 35, 15], result.Rows.Select(r => r.Value));
        Assert.False(result.Clamped);
    }

    [Fact]
    public void Remainder_is_taken_proportionally_from_unlocked_outfits()
    {
        // keep = 10; raising o0 by 30 takes 10 from keep, then 20 from o1 (40) and o2 (10) in a 4:1 ratio.
        var result = ShareRebalancer.SetValue(Rows((40, false), (40, false), (10, false)), "o0", 70);
        Assert.Equal([70, 24, 6, 0], result.Rows.Select(r => r.Value));
    }

    [Fact]
    public void Locked_keep_normal_is_skipped()
    {
        var rows = Rows((40, false), (35, false));
        rows[^1] = rows[^1] with { Locked = true };
        var result = ShareRebalancer.SetValue(rows, "o0", 50);
        Assert.Equal([50, 25, 25], result.Rows.Select(r => r.Value));
    }

    [Fact]
    public void Clamps_when_everything_else_is_locked_or_empty()
    {
        var result = ShareRebalancer.SetValue(Rows((40, false), (35, true)), "o0", 90);
        Assert.Equal([65, 35, 0], result.Rows.Select(r => r.Value));
        Assert.True(result.Clamped);
        Assert.Equal(ShareRebalancer.NeedUnlockReason, result.ClampReason);
    }

    [Fact]
    public void Lowering_gives_the_share_back_to_keep_normal()
    {
        var result = ShareRebalancer.SetValue(Rows((40, false), (35, false)), "o0", 10);
        Assert.Equal([10, 35, 55], result.Rows.Select(r => r.Value));
    }

    [Fact]
    public void Adding_takes_an_even_share_and_removing_returns_it()
    {
        var added = ShareRebalancer.Add(Rows((40, false), (35, false)), new ShareRow("new", 0));
        Assert.Equal(33, added.ValueOf("new"));
        Assert.Equal(100, added.Rows.Sum(r => r.Value));
        Assert.Equal("keep", added.Rows[^1].Id); // Keep normal clothes stays last.
        var removed = ShareRebalancer.Remove(added.Rows, "new");
        // keep (25) gave everything first, the last 8 came 4:3 from the outfits; removing returns 33 to keep.
        Assert.Equal([36, 31, 33], removed.Select(r => r.Value));
    }

    [Theory]
    [InlineData(SharePreset.EvenSplit, new[] { 34, 33, 33, 0 })]
    [InlineData(SharePreset.MostlyFirst, new[] { 70, 15, 15, 0 })]
    [InlineData(SharePreset.RareExtra, new[] { 80, 10, 10, 0 })]
    [InlineData(SharePreset.Reset, new[] { 0, 0, 0, 100 })]
    public void Presets_sum_to_100(SharePreset preset, int[] expected)
    {
        var result = ShareRebalancer.ApplyPreset(Rows((10, true), (20, false), (30, false)), preset);
        Assert.Equal(expected, result.Select(r => r.Value));
        Assert.All(result, r => Assert.False(r.Locked));
    }

    [Fact]
    public void Largest_remainder_never_shows_33_33_33()
    {
        Assert.Equal([34, 33, 33], ShareRebalancer.LargestRemainder([1, 1, 1], 100));
    }

    [Fact]
    public void Property_random_moves_keep_every_invariant()
    {
        var random = new Random(20261125);
        for (var run = 0; run < 3000; run++)
        {
            var count = random.Next(1, 7);
            var weights = Enumerable.Range(0, count + 1).Select(_ => random.NextDouble()).ToArray();
            var values = ShareRebalancer.LargestRemainder(weights, 100);
            var rows = values.Select((v, i) => new ShareRow(i == count ? "keep" : $"o{i}", v, random.NextDouble() < .3, i == count)).ToList();
            var target = rows[random.Next(rows.Count)];
            var requested = random.Next(-20, 130);

            var result = ShareRebalancer.SetValue(rows, target.Id, requested);

            Assert.Equal(100, result.Rows.Sum(r => r.Value));
            Assert.All(result.Rows, r => Assert.InRange(r.Value, 0, 100));
            foreach (var before in rows.Where(r => r.Locked && r.Id != target.Id))
                Assert.Equal(before.Value, result.ValueOf(before.Id));
            var clamped = Math.Clamp(requested, 0, 100);
            if (!result.Clamped) Assert.Equal(clamped, result.Applied);
            else
            {
                // Clamped moves go as far as possible in the requested direction, never past it.
                var original = target.Value;
                Assert.True(clamped >= original ? result.Applied >= original && result.Applied < clamped : result.Applied <= original && result.Applied > clamped);
                Assert.NotNull(result.ClampReason);
            }
            // Raising never inflates another row; lowering never shrinks another row.
            foreach (var other in rows.Where(r => r.Id != target.Id))
            {
                if (result.Applied > target.Value) Assert.True(result.ValueOf(other.Id) <= other.Value);
                if (result.Applied < target.Value) Assert.True(result.ValueOf(other.Id) >= other.Value);
            }
        }
    }

    [Fact]
    public void Property_keep_normal_absorbs_first_when_it_can()
    {
        var random = new Random(7);
        for (var run = 0; run < 1000; run++)
        {
            var a = random.Next(0, 60); var b = random.Next(0, 100 - a);
            var rows = Rows((a, false), (b, false));
            var keep = rows[^1].Value;
            var raise = random.Next(1, keep + 1);
            var result = ShareRebalancer.SetValue(rows, "o0", a + raise);
            Assert.Equal(b, result.ValueOf("o1"));
            Assert.Equal(keep - raise, result.ValueOf("keep"));
        }
    }

    [Fact]
    public void Property_add_and_remove_keep_the_sum()
    {
        var random = new Random(99);
        for (var run = 0; run < 500; run++)
        {
            var rows = Rows((random.Next(0, 40), random.NextDouble() < .5), (random.Next(0, 40), random.NextDouble() < .5));
            var added = ShareRebalancer.Add(rows, new ShareRow("x", 0));
            Assert.Equal(100, added.Rows.Sum(r => r.Value));
            var removed = ShareRebalancer.Remove(added.Rows, "x");
            Assert.Equal(100, removed.Sum(r => r.Value));
            Assert.All(rows.Where(r => r.Locked), r => Assert.Equal(r.Value, removed.First(x => x.Id == r.Id).Value));
        }
    }
}
