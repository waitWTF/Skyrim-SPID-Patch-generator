using System.IO;
using System.Windows.Data;
using WearableDistributor;

// Windows console runner. The synthetic checks live in tests/Core.Tests (xUnit, cross-platform) and are
// linked into this project; this runner keeps the historical command line and the live WPF language checks.
var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "test-results", "integration-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]));
Directory.CreateDirectory(root);
Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(root, "localapp"));
Environment.SetEnvironmentVariable("WEARABLE_DISTRIBUTOR_SETTINGS_DIR", Path.Combine(root, "settings"));
Console.WriteLine("Evidence: " + root);
if (args.FirstOrDefault() == "localization") { LocalizationChecks.Run(root); CheckWpfConverter(); return; }
if (args.FirstOrDefault() is "language-ui" or "language-ui-preview") { LanguageWindowChecks.Run(root, args[0] == "language-ui-preview"); return; }
if (args.FirstOrDefault() == "variant-installed") { InstalledVariantAudit.Run(args[1], args[2], args.Skip(3).ToArray()); return; }
if (args.FirstOrDefault() == "mesh-audit") { MeshRepairAudit.Run(args[1], args[2]); return; }
if (args.FirstOrDefault() == "visibility") { InstalledVisibilityAudit.Run(args[1], args[2]); return; }
if (args.FirstOrDefault() == "audit") { InstalledAudit.Run(args[1], args[2]); return; }
try
{
    GenerationChecks.Run(root);
    GenerationChecks.CheckRuleSemantics(root);
    GenerationChecks.CheckOutputSafety(root);
    ScannerChecks.Run(root);
    ScanReviewChecks.Run(root);
    OutputReviewChecks.Run(root);
    OutfitSelectionChecks.Run();

    MeshSafetyChecks.Run(root);
    VariantChecks.Run(root);
    WardrobeChecks.Run(root);
    CurrentRegressionChecks.Run(root);
    if (CurrentRegressionChecks.Failed > 0) throw new InvalidOperationException("Current regression checks failed: " + CurrentRegressionChecks.Failed);
    LocalizationChecks.Run(root);
    CheckWpfConverter();
    Console.WriteLine("All Wearable Distributor integration checks passed.");
}
finally
{
    Console.WriteLine("Test artifacts retained in " + root);
}

static void CheckWpfConverter()
{
    // WPF-only part of the former localization checks: the display converter never writes back.
    if (!ReferenceEquals(LocUi.ChoiceTextConverter.ConvertBack("translated", typeof(string), null!, Loc.Culture), Binding.DoNothing))
        throw new InvalidOperationException("Localization: display converter cannot overwrite stored enum values");
    Console.WriteLine("PASS localization: display converter cannot overwrite stored enum values");
}
