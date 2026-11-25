using WearableDistributor.Spid;

namespace WearableDistributor.Core.Tests.Spid;

public sealed class ChanceMathTests
{
    [Fact]
    public void WorkedExampleFromTheMethod()
    {
        // A 40 / B 35 / keep 25 → 40, 58.3333 (01 §3.3, PLAN §4.2).
        var plan = ChanceMath.Plan([40m, 35m]);
        Assert.Equal([40m, 58.3333m], plan.Chances);
        Assert.Equal(40m, plan.EffectiveShares[0]);
        Assert.Equal(35m, Math.Round(plan.EffectiveShares[1], 3));
        Assert.Equal(25m, Math.Round(plan.EffectiveKeepOriginal, 3));
    }

    [Fact]
    public void LastShareIsExactlyHundredWhenNothingIsKept()
    {
        Assert.Equal([33.3333m, 50m, 100m], ChanceMath.ConditionalChances([100m / 3, 100m / 3, 100m / 3]));
        Assert.Equal([20m, 25m, 33.3333m, 50m, 100m], ChanceMath.ConditionalChances([20m, 20m, 20m, 20m, 20m]));
        Assert.Equal(0m, ChanceMath.Plan([70m, 30m]).EffectiveKeepOriginal);
    }

    [Fact]
    public void ZeroSharesAreDropped()
    {
        var plan = ChanceMath.Plan([0m, 40m, 0m, 35m]);
        Assert.Equal([1, 3], plan.SourceIndices);
        Assert.Equal([40m, 58.3333m], plan.Chances);
    }

    [Theory]
    [InlineData(new[] { 60.0, 50.0 })]
    [InlineData(new[] { -1.0, 10.0 })]
    [InlineData(new[] { 0.0, 0.0 })]
    [InlineData(new[] { 101.0 })]
    public void InvalidSharesAreRejected(double[] shares)
    {
        var values = shares.Select(s => (decimal)s).ToList();
        Assert.False(ChanceMath.Validate(values).IsValid);
        Assert.Throws<ArgumentException>(() => ChanceMath.Plan(values));
    }

    [Fact]
    public void ValidationReportsKeepShare()
    {
        var validation = ChanceMath.Validate([40m, 35m]);
        Assert.True(validation.IsValid);
        Assert.Equal(25m, validation.KeepOriginal);
    }

    [Fact]
    public void RandomSharesReproduceTheirTargetsWithinAHundredthOfAPercent()
    {
        var random = new Random(20261125);
        for (var run = 0; run < 5000; run++)
        {
            var count = random.Next(1, 13);
            var raw = Enumerable.Range(0, count).Select(_ => random.NextDouble()).ToList();
            var keep = random.Next(3) == 0 ? 0 : random.NextDouble();
            var total = raw.Sum() + keep;
            var shares = raw.Select(r => Math.Round((decimal)(r / total * 100), 2)).ToList();
            if (shares.Sum() > 100m) shares[^1] -= shares.Sum() - 100m;
            if (shares.All(s => s <= 0)) continue;
            var plan = ChanceMath.Plan(shares);
            for (var k = 0; k < plan.Shares.Count; k++)
                Assert.InRange(Math.Abs(plan.EffectiveShares[k] - plan.Shares[k]), 0m, 0.01m);
            Assert.InRange(Math.Abs(plan.EffectiveKeepOriginal - (100m - plan.Shares.Sum())), 0m, 0.01m);
            Assert.All(plan.Chances, c => Assert.InRange(c, 0m, 100m));
        }
    }

    [Fact]
    public void SweepOfNEqualOutfits()
    {
        for (var n = 1; n <= 20; n++)
        {
            var share = Math.Round(100m / (n + 1), 4);
            var plan = ChanceMath.Plan(Enumerable.Repeat(share, n).ToList());
            Assert.All(plan.EffectiveShares, s => Assert.InRange(Math.Abs(s - share), 0m, 0.01m));
            Assert.Equal(n, plan.Chances.Count);
        }
    }

    [Fact]
    public void EffectiveSharesIsTheInverse()
    {
        var effective = ChanceMath.EffectiveShares([40m, 58.3333m, 100m]);
        Assert.Equal(40m, effective[0]);
        Assert.Equal(34.99998m, Math.Round(effective[1], 6));
        Assert.Equal(0m, ChanceMath.KeepOriginal([40m, 58.3333m, 100m]));
    }

    [Fact]
    public void IndependentExtras()
    {
        var odds = ChanceMath.Independent([30m, 30m]);
        Assert.Equal(9m, odds.All);
        Assert.Equal(51m, odds.AtLeastOne);
        Assert.Equal(49m, odds.None);
        Assert.Equal(42m, odds.ExactlyOne);
        Assert.Equal(100m, odds.ExactlyK.Sum());
        Assert.Equal(0m, ChanceMath.Independent([]).All);
    }

    [Fact]
    public void FirstWinsMatchesTheFormula()
    {
        var p = ChanceMath.FirstWins([0.4, 0.583333, 1.0], out var none);
        Assert.Equal(0.4, p[0], 6);
        Assert.Equal(0.35, p[1], 5);
        Assert.Equal(0.25, p[2], 5);
        Assert.Equal(0, none, 9);
    }
}
