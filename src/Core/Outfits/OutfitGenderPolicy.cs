using System.Text.RegularExpressions;

namespace WearableDistributor;

/// <summary>
/// Restricts confirmed one-sex worn models. Does not infer sex from a body preset or thumbnail.
/// Engine rule: an ArmorAddon without a female world model shows its male model on women, so a
/// male-only ARMA is wearable by both sexes (informational note only). An ARMA with a female model
/// and no male model shows nothing on men, so only female-only ARMAs restrict (to Female).
/// </summary>
public static class OutfitGenderPolicy
{
    public const string FemaleUsesMaleModelNote = "Women will use the male model: no female world model is set for this part.";

    /// <summary>Classifies one wearable from its resolved ArmorAddon world models.</summary>
    public static (string Gender, string Evidence) Classify(IReadOnlyCollection<WornModelPaths> models)
    {
        bool Has(string? path) => !string.IsNullOrWhiteSpace(path);
        if (!models.Any(m => Has(m.Male) || Has(m.Female))) return ("Unknown", "No worn model paths found");
        if (models.Any(m => Has(m.Female) && !Has(m.Male)))
            return ("Female", "Effective ArmorAddon third-person model paths: female-only model (men would see nothing)");
        return models.Any(m => Has(m.Male) && !Has(m.Female))
            ? ("Both", "Effective ArmorAddon third-person model paths. " + FemaleUsesMaleModelNote)
            : ("Both", "Effective ArmorAddon third-person model paths");
    }

    /// <summary>True when women wearing this part fall back to its male model.</summary>
    public static bool FemaleUsesMaleModel(WearableRecord piece) =>
        piece.WornModels.Any(m => !string.IsNullOrWhiteSpace(m.Male) && string.IsNullOrWhiteSpace(m.Female));

    /// <summary>Informational (never blocking) note for selected parts that show the male model on women.</summary>
    public static string? InformationalNote(PluginPatchOptions config)
    {
        if (config.DistributeToNpcs && config.Gender == "Male" && config.MerchantCategories.Count == 0) return null;
        var count = config.Pieces.Count(piece => piece.Include && FemaleUsesMaleModel(piece));
        return count == 0 ? null : $"{count} selected part(s) have no female model. Women will use the male model.";
    }

    /// <summary>"Female" when any included part is female-only, otherwise "Any". "Male" never restricts.</summary>
    public static string RequiredGender(IEnumerable<WearableRecord> pieces)
    {
        // Kept as a set for older saved/user-confirmed data: a "Male" value is informational (see Classify).
        var sexes = pieces.Where(piece => piece.Include).Select(piece => piece.SupportedGender)
            .Where(sex => sex is "Female").Distinct().ToList();
        return sexes.FirstOrDefault() ?? "Any";
    }

    public static string? ValidationIssue(PluginPatchOptions config)
    {
        var required = RequiredGender(config.Pieces);
        return required != "Any" && config.Gender != required
            ? $"This outfit has {required.ToLowerInvariant()}-only parts. Choose {required} NPCs to avoid incompatible or invisible equipment."
            : null;
    }

    // Explicit user-confirmed family. A later installed conversion with models for both sexes takes precedence.
    public static string KnownRestriction(string plugin)
    {
        var stem = Regex.Replace(System.IO.Path.GetFileNameWithoutExtension(plugin), "[^a-z0-9]", "", RegexOptions.IgnoreCase);
        return stem.Equals("ObiLunarClawOutfit", StringComparison.OrdinalIgnoreCase) || stem.Equals("ObisLunarClawOutfit", StringComparison.OrdinalIgnoreCase)
            ? "Female" : "Unknown";
    }
}
