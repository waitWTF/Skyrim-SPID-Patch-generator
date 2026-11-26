using Mutagen.Bethesda.Skyrim;
using WearableDistributor.Assignments;
using WearableDistributor.Safety;

namespace WearableDistributor.Builds;

/// <summary>
/// The example build for the demo game: farmers and hunters always wear the Ranger outfit; bandit archers get
/// Scrap Plate 40 / Patched Leathers 35 / their own clothes 25, with the race fix the safety check proposes applied.
/// </summary>
public static class DemoBuildFactory
{
    public static Build Create(BuildEnvironment environment, string outputFolder = "")
    {
        FormRefData Outfit(string editorId)
        {
            foreach (var mod in environment.LoadOrder.Reverse())
                if (mod.Outfits.FirstOrDefault(o => o.EditorID == editorId) is { } outfit)
                    return new FormRefData(outfit.FormKey.ModKey.FileName, outfit.FormKey.ID, editorId, Pretty(editorId));
            throw new InvalidDataException("The demo game is missing the outfit " + editorId + ". Recreate it with 'sspg demo'.");
        }
        var build = new Build { Name = "Demo Build", Slug = "DemoBuild", Priority = 10, OutputFolder = outputFolder };
        build.Assignments.Add(new Assignment
        {
            Name = "Farmers & Hunters - everyday", Order = 0,
            Who = new TargetSpec { Categories = [new CategoryPick("townsfolk.farmers"), new CategoryPick("townsfolk.hunters")] },
            Always = Outfit("DemoRangerOutfit"),
        });
        build.Assignments.Add(new Assignment
        {
            Name = "Bandit archers - mixed gear", Order = 1,
            Who = new TargetSpec { Categories = [new CategoryPick("bandits.archers")] },
            Sometimes = new SometimesSpec
            {
                Entries = [new PickOneEntry { Outfit = Outfit("DemoBanditPlateOutfit"), Share = 40 }, new PickOneEntry { Outfit = Outfit("DemoBanditLeatherOutfit"), Share = 35 }],
                KeepOriginalShare = 25, Stability = Stability.StablePerCharacter,
            },
        });
        // Accept the proposed "leave out these races" fixes, as a user clicking [Fix] would.
        if (environment.HasRecords)
        {
            var report = AssignmentCompiler.CheckBuild(build, environment);
            foreach (var item in report.Items.Where(i => i.Group == CheckGroup.ShouldFix && i.Safety?.Rule == SafetyRules.RaceNotCovered))
                if (item.Fixes.FirstOrDefault(f => f.Fix.Kind == AutoFixKind.ExcludeRaces) is { } fix)
                    AssignmentCompiler.ApplyFix(build.Assignments.Single(a => a.Id == item.AssignmentId), fix.Fix);
        }
        return build;
    }

    private static string Pretty(string editorId) => editorId switch
    {
        "DemoRangerOutfit" => "Ranger Outfit",
        "DemoBanditPlateOutfit" => "Scrap Plate",
        "DemoBanditLeatherOutfit" => "Patched Leathers",
        _ => editorId,
    };
}
