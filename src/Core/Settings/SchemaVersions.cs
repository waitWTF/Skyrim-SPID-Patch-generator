namespace WearableDistributor;

/// <summary>
/// Settings and manifest schema numbers are computed from the features in use: the highest applicable
/// feature wins. Readers accept 1–7. Every 0.4.x writer emitted at least 5, which stays the floor.
/// </summary>
internal static class SchemaVersions
{
    public const int Merchants = 3, MerchantsOnly = 4, Baseline = 5, MatchingVariants = 6, Wardrobes = 7, Latest = 7;

    public static int ForPreferences(AppPreferences preferences)
    {
        var all = preferences.DistributionSettings.Values.Concat(preferences.DistributionPresets.Values).ToList();
        return Max(all.Any(s => s.MerchantCategories.Count > 0), all.Any(s => !s.DistributeToNpcs),
            all.Any(s => s.MatchVariants), all.Any(s => !string.IsNullOrWhiteSpace(s.WardrobeName)));
    }

    /// <summary>Wardrobe pools raise the manifest to 7 separately, when pool records are actually written.</summary>
    public static int ForManifest(IEnumerable<PatchManifestEntry> entries)
    {
        var all = entries.ToList();
        return Max(all.Any(e => e.MerchantStock.Count > 0), all.Any(e => !e.DistributeToNpcs), all.Any(e => e.MatchVariants), wardrobes: false);
    }

    private static int Max(bool merchants, bool merchantsOnly, bool variants, bool wardrobes)
    {
        var version = Baseline;
        if (merchants) version = Math.Max(version, Merchants);
        if (merchantsOnly) version = Math.Max(version, MerchantsOnly);
        if (variants) version = Math.Max(version, MatchingVariants);
        if (wardrobes) version = Math.Max(version, Wardrobes);
        return version;
    }
}
