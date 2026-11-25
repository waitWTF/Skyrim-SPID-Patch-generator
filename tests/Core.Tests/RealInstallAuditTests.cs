namespace WearableDistributor.Core.Tests;

/// <summary>
/// Read-only audits against a real Skyrim SE Data folder. Skipped unless <c>SSPG_REAL_DATA</c> points to one.
/// <c>SSPG_REAL_VARIANT_PLUGINS</c> (semicolon-separated plugin names) enables the variant audit.
/// Reports go to the test temp folder; nothing from the game is committed.
/// </summary>
public sealed class RealInstallAuditTests
{
    private static string RealData()
    {
        var data = Environment.GetEnvironmentVariable("SSPG_REAL_DATA");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(data), "Set SSPG_REAL_DATA to a Skyrim SE Data folder to run real-install audits.");
        Assert.SkipUnless(GameDataLocator.IsGameData(data!), "SSPG_REAL_DATA does not contain Skyrim.esm.");
        return data!;
    }

    private static string Report(string name) => Path.Combine(TestEnvironment.NewFolder(name), name + ".json");

    [Fact] public void InstalledScanAudit() => InstalledAudit.Run(RealData(), Report("audit"));
    [Fact] public void InstalledVisibilityAuditRuns() => InstalledVisibilityAudit.Run(RealData(), Report("visibility"));
    [Fact] public void MeshRepairAuditRuns() => MeshRepairAudit.Run(RealData(), Report("mesh-audit"));

    [Fact]
    public void InstalledVariantAuditRuns()
    {
        var data = RealData();
        var plugins = (Environment.GetEnvironmentVariable("SSPG_REAL_VARIANT_PLUGINS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.SkipWhen(plugins.Length == 0, "Set SSPG_REAL_VARIANT_PLUGINS to run the installed variant audit.");
        InstalledVariantAudit.Run(data, Report("variant-installed"), plugins);
    }
}
