namespace WearableDistributor.Core.Tests;

/// <summary>
/// The synthetic integration checks (formerly the Windows-only console runner), each run against Core
/// in its own temp folder. Every check throws on its first failed assertion with a descriptive message.
/// </summary>
public sealed class IntegrationCheckTests
{
    [Fact] public void GenerateMergeRepatchPackageAndHealth() => GenerationChecks.Run(TestEnvironment.NewFolder());
    [Fact] public void RuleSemantics() => GenerationChecks.CheckRuleSemantics(TestEnvironment.NewFolder());
    [Fact] public void OutputSafety() => GenerationChecks.CheckOutputSafety(TestEnvironment.NewFolder());
    [Fact] public void Package()
    {
        var root = TestEnvironment.NewFolder();
        GenerationChecks.Run(root);
        PackageChecks.Run(root);
    }
    [Fact] public void Scanner() => ScannerChecks.Run(TestEnvironment.NewFolder());
    [Fact] public void UniformedProtection() => UniformedProtectionChecks.Run();
    [Fact] public void ScanReviewWithFixturePlugins() => ScanReviewChecks.Run(TestEnvironment.NewFolder());
    [Fact] public void OutputReview() => OutputReviewChecks.Run(TestEnvironment.NewFolder());
    [Fact] public void OutfitSelection() => OutfitSelectionChecks.Run();
    [Fact] public void MeshSafety() => MeshSafetyChecks.Run(TestEnvironment.NewFolder());
    [Fact] public void Variants() => VariantChecks.Run(TestEnvironment.NewFolder());
    [Fact] public void Wardrobes() => WardrobeChecks.Run(TestEnvironment.NewFolder());
    [Fact] public void Localization() => LocalizationChecks.Run(TestEnvironment.NewFolder());

    [Fact]
    public void CurrentRegressions()
    {
        var failedBefore = CurrentRegressionChecks.Failed;
        var passedBefore = CurrentRegressionChecks.Passed;
        CurrentRegressionChecks.Run(TestEnvironment.NewFolder());
        Assert.Equal(0, CurrentRegressionChecks.Failed - failedBefore);
        Assert.True(CurrentRegressionChecks.Passed > passedBefore);
    }
}
