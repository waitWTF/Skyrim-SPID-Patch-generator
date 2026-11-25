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

public sealed class SchemaVersionTests
{
    private static AppPreferences Prefs(SavedDistributionOptions? setting = null, SavedDistributionOptions? preset = null)
    {
        var prefs = new AppPreferences { SmartFilterRevision = WearableFilterService.Revision };
        if (setting is not null) prefs.DistributionSettings["A.esp"] = setting;
        if (preset is not null) prefs.DistributionPresets["Preset"] = preset;
        return PreferencesService.Normalize(prefs);
    }

    [Fact]
    public void PreferencesUseTheHighestApplicableFeature()
    {
        Assert.Equal(5, Prefs().SchemaVersion);
        Assert.Equal(5, Prefs(new() { MerchantCategories = [MerchantStockService.Clothing] }).SchemaVersion);
        Assert.Equal(5, Prefs(new() { DistributeToNpcs = false }).SchemaVersion);
        Assert.Equal(6, Prefs(new() { MatchVariants = true, MerchantCategories = [MerchantStockService.Clothing], DistributeToNpcs = false }).SchemaVersion);
        Assert.Equal(7, Prefs(new() { WardrobeName = "Pool", MatchVariants = true }).SchemaVersion);
    }

    [Fact]
    public void WardrobeOnlyInAPresetStillMeansSchema7()
    {
        // Before 0.5.0 presets were ignored for schema 7, so a newer feature could be saved under schema 6/5.
        Assert.Equal(7, Prefs(preset: new() { WardrobeName = "Pool" }).SchemaVersion);
        Assert.Equal(7, Prefs(new() { MatchVariants = true }, new() { WardrobeName = "Pool" }).SchemaVersion);
    }

    [Fact]
    public void SchemaNeverDecreasesWhenALaterFeatureIsAbsent()
    {
        // Previously the variant line overwrote the merchant/merchants-only assignments unconditionally.
        var entries = new List<PatchManifestEntry> { new() { DistributeToNpcs = false, MerchantStock = [new("Shop.esp", 1, "Chest", "Gear.esp", 2, "Robe")] } };
        Assert.True(SchemaVersions.ForManifest(entries) >= SchemaVersions.MerchantsOnly);
        entries.Add(new() { MatchVariants = true });
        Assert.Equal(SchemaVersions.MatchingVariants, SchemaVersions.ForManifest(entries));
    }

    [Fact]
    public void GeneratedPlainManifestKeepsBaselineSchema5()
    {
        var root = TestEnvironment.NewFolder();
        var config = GenerationChecks.Configuration("SchemaGear.esp", 0x821, "Bandits");
        PatchGenerator.Generate([config], root, "SPID");
        Assert.Equal(5, PatchInventoryService.ReadManifest(root).SchemaVersion);
    }
}

public sealed class SexInferenceTests
{
    private static WornModelPaths Model(string male, string female) => new(male, female, false, false);

    [Fact]
    public void MaleOnlyAddonIsWornByBothSexesWithANote()
    {
        var (gender, evidence) = OutfitGenderPolicy.Classify([Model(@"armor\robe_1.nif", "")]);
        Assert.Equal("Both", gender);
        Assert.Contains("Women will use the male model", evidence);
    }

    [Fact]
    public void FemaleOnlyAddonBlocksMen()
    {
        Assert.Equal("Female", OutfitGenderPolicy.Classify([Model("", @"armor\dress_1.nif")]).Gender);
        Assert.Equal("Female", OutfitGenderPolicy.Classify([Model(@"a\m.nif", @"a\f.nif"), Model("", @"a\veil.nif")]).Gender);
        Assert.Equal("Both", OutfitGenderPolicy.Classify([Model(@"a\m.nif", @"a\f.nif")]).Gender);
        Assert.Equal("Unknown", OutfitGenderPolicy.Classify([Model("", "")]).Gender);
    }

    [Fact]
    public void PolicyNeverBlocksWomenForMaleOnlyModels()
    {
        var plugin = "UnisexRobe.esp";
        var piece = new WearableRecord { Plugin = plugin, LocalId = 0x800, Name = "Robe", Slots = "Body", Include = true, WornModels = [Model(@"robe\m.nif", "")] };
        piece.SupportedGender = OutfitGenderPolicy.Classify(piece.WornModels).Gender;
        var config = new PluginPatchOptions { Source = new() { Plugin = plugin, Pieces = [piece] }, Pieces = [piece], Gender = "Female" };
        Assert.Equal("Any", OutfitGenderPolicy.RequiredGender(config.Pieces));
        Assert.Null(OutfitGenderPolicy.ValidationIssue(config));
        Assert.NotNull(OutfitGenderPolicy.InformationalNote(config));
        piece.SupportedGender = "Male"; // legacy value: still informational only
        Assert.Null(OutfitGenderPolicy.ValidationIssue(config));
    }

    [Fact]
    public void FemaleOnlyPartsStillRequireFemaleNpcs()
    {
        var piece = new WearableRecord { Plugin = "Dress.esp", LocalId = 0x800, Name = "Dress", Slots = "Body", Include = true, SupportedGender = "Female" };
        var config = new PluginPatchOptions { Source = new() { Plugin = "Dress.esp", Pieces = [piece] }, Pieces = [piece], Gender = "Male" };
        Assert.Equal("Female", OutfitGenderPolicy.RequiredGender(config.Pieces));
        Assert.NotNull(OutfitGenderPolicy.ValidationIssue(config));
        config.Gender = "Female";
        Assert.Null(OutfitGenderPolicy.ValidationIssue(config));
    }
}
