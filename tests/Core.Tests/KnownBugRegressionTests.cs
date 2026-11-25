namespace WearableDistributor.Core.Tests;

/// <summary>Regression tests for the bugs listed in docs/research/00-codebase-map.md §5.4.</summary>
public sealed class DetectedPatchExplanationTests
{
    [Fact]
    public void ExplanationKeepsEvidenceAfterHealthText()
    {
        var root = TestEnvironment.NewFolder();
        var result = PatchGenerator.Generate([GenerationChecks.Configuration("ExplainGear.esp", 0x820, "Bandits")], root, "SPID");
        var detected = DetectedPatchReader.Read([result.PluginPath]).Single();
        Assert.Contains("Source equipment is linked by the generated ESP.", detected.Explanation);
        Assert.Contains("Distribution file is present.", detected.Explanation);
        Assert.Contains("profile activation and in-game behavior are not established", detected.Explanation);
    }

    [Fact]
    public void PluginIssueReplacesEvidenceButKeepsHealthText()
    {
        var text = DetectedPatchReader.Explain("Checked.", "Generated ESP is missing.", false, false, false);
        Assert.Equal("Checked. Generated ESP is missing.", text);
        Assert.StartsWith("Incomplete inventory metadata", DetectedPatchReader.Explain("", null, true, true, true));
    }
}
