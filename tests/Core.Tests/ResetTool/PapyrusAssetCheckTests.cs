using System.Text;
using WearableDistributor.ResetTool;

namespace WearableDistributor.Core.Tests.ResetTool;

public sealed class PapyrusAssetCheckTests
{
    /// <summary>Finds the repository's papyrus folder by walking up from the test output directory.</summary>
    internal static string FindPapyrusRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "papyrus", PapyrusAssetCheck.ManifestFileName);
            if (File.Exists(candidate))
                return Path.GetDirectoryName(candidate)!;
        }
        throw new DirectoryNotFoundException("papyrus/hashes.json not found above the test output directory.");
    }

    private static string NewRoot(string scriptText = "ScriptName SSPG_Test extends Quest\n")
    {
        var root = Path.Combine(TestEnvironment.Root, "papyrus-check", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "source"));
        Directory.CreateDirectory(Path.Combine(root, "pex"));
        File.WriteAllText(Path.Combine(root, "source", "SSPG_Test.psc"), scriptText);
        return root;
    }

    private static string Pex(string root) => Path.Combine(root, "pex", "SSPG_Test.pex");
    private static string Psc(string root) => Path.Combine(root, "source", "SSPG_Test.psc");

    private static PapyrusAssetFinding Single(string root) => Assert.Single(PapyrusAssetCheck.Check(root));

    [Fact]
    public void ShippedManifestMatchesTheCurrentScripts()
    {
        var root = FindPapyrusRoot();
        var manifest = PapyrusAssetCheck.ReadManifest(root);
        var expected = PapyrusAssetCheck.CreateManifest(root, previous: manifest);
        Assert.Equal(expected.Scripts.Select(s => (s.Name, s.SourceSha256)), manifest.Scripts.Select(s => (s.Name, s.SourceSha256)));
        Assert.DoesNotContain(PapyrusAssetCheck.Check(root), f => f.State is PapyrusAssetState.ManifestOutdated or PapyrusAssetState.SourceMissing);
    }

    [Fact]
    public void LineEndingsDoNotChangeTheSourceHash()
    {
        Assert.Equal(PapyrusAssetCheck.HashText(Encoding.UTF8.GetBytes("a\nb\n")), PapyrusAssetCheck.HashText(Encoding.UTF8.GetBytes("a\r\nb\r\n")));
    }

    [Fact]
    public void UncompiledScriptIsReportedAsNotCompiled()
    {
        var root = NewRoot();
        PapyrusAssetCheck.WriteManifest(root, PapyrusAssetCheck.CreateManifest(root));
        var finding = Single(root);
        Assert.Equal(PapyrusAssetState.NotCompiled, finding.State);
        Assert.True(finding.IsProblem);
    }

    [Fact]
    public void FreshlyCompiledPexIsUpToDate()
    {
        var root = NewRoot();
        File.WriteAllBytes(Pex(root), [0xFA, 0x57, 0xC0, 0xDE]);
        File.SetLastWriteTimeUtc(Pex(root), File.GetLastWriteTimeUtc(Psc(root)).AddMinutes(1));
        PapyrusAssetCheck.WriteManifest(root, PapyrusAssetCheck.CreateManifest(root, recordCompiledPex: true, compiler: "test"));
        var finding = Single(root);
        Assert.Equal(PapyrusAssetState.UpToDate, finding.State);
        Assert.False(finding.IsProblem);
    }

    [Fact]
    public void EditedSourceWithoutManifestUpdateIsReported()
    {
        var root = NewRoot();
        File.WriteAllBytes(Pex(root), [1, 2, 3]);
        PapyrusAssetCheck.WriteManifest(root, PapyrusAssetCheck.CreateManifest(root, recordCompiledPex: true));
        File.AppendAllText(Psc(root), "; changed\n");
        Assert.Equal(PapyrusAssetState.ManifestOutdated, Single(root).State);
    }

    [Fact]
    public void PexCompiledFromAnOlderSourceIsStale()
    {
        var root = NewRoot();
        File.WriteAllBytes(Pex(root), [1, 2, 3]);
        var compiled = PapyrusAssetCheck.CreateManifest(root, recordCompiledPex: true);
        File.AppendAllText(Psc(root), "; changed\n");
        // The manifest is refreshed for the new source but the .pex was not recompiled.
        PapyrusAssetCheck.WriteManifest(root, PapyrusAssetCheck.CreateManifest(root, previous: compiled));
        Assert.Equal(PapyrusAssetState.PexStale, Single(root).State);
    }

    [Fact]
    public void ReplacedPexBytesAreReportedAsMismatch()
    {
        var root = NewRoot();
        File.WriteAllBytes(Pex(root), [1, 2, 3]);
        PapyrusAssetCheck.WriteManifest(root, PapyrusAssetCheck.CreateManifest(root, recordCompiledPex: true));
        File.WriteAllBytes(Pex(root), [9, 9, 9]);
        Assert.Equal(PapyrusAssetState.PexMismatch, Single(root).State);
    }

    [Fact]
    public void MissingPexIsReported()
    {
        var root = NewRoot();
        File.WriteAllBytes(Pex(root), [1, 2, 3]);
        PapyrusAssetCheck.WriteManifest(root, PapyrusAssetCheck.CreateManifest(root, recordCompiledPex: true));
        File.Delete(Pex(root));
        Assert.Equal(PapyrusAssetState.PexMissing, Single(root).State);
    }

    [Fact]
    public void PexOlderThanItsSourceIsReported()
    {
        var root = NewRoot();
        File.WriteAllBytes(Pex(root), [1, 2, 3]);
        PapyrusAssetCheck.WriteManifest(root, PapyrusAssetCheck.CreateManifest(root, recordCompiledPex: true));
        File.SetLastWriteTimeUtc(Pex(root), File.GetLastWriteTimeUtc(Psc(root)).AddHours(-1));
        Assert.Equal(PapyrusAssetState.PexOlderThanSource, Single(root).State);
    }

    [Fact]
    public void MissingSourceIsReported()
    {
        var root = NewRoot();
        PapyrusAssetCheck.WriteManifest(root, PapyrusAssetCheck.CreateManifest(root));
        File.Delete(Psc(root));
        Assert.Equal(PapyrusAssetState.SourceMissing, Single(root).State);
    }
}
