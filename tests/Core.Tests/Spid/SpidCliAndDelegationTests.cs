using System.Text.Json;
using System.Text.RegularExpressions;
using WearableDistributor.Spid;
using CliProgram = WearableDistributor.Cli.Program;

namespace WearableDistributor.Core.Tests.Spid;

public sealed class SpidCliAndDelegationTests
{
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var output = new StringWriter(); var error = new StringWriter();
        var code = CliProgram.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private static string DistrFolder()
    {
        var folder = TestEnvironment.NewFolder();
        File.WriteAllText(Path.Combine(folder, "SSPG_10_Bandits_DISTR.ini"),
            "; generated\r\nOutfit = 0x801~Test.esp|NONE|BanditFaction|NONE|-C|NONE|40\r\nOutfit = 0x802~Test.esp|NONE|BanditFaction|NONE|-C|NONE|58.3333\r\n");
        File.WriteAllText(Path.Combine(folder, "notes.ini"), "Outfit = Ignored\n");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.WriteAllText(Path.Combine(folder, "sub", "Deep_DISTR.ini"), "Outfit = Ignored\n");
        return folder;
    }

    [Fact]
    public void CheckListsFilesDiagnosticsAndSuggestions()
    {
        var folder = DistrFolder();
        File.WriteAllText(Path.Combine(folder, "broken_DISTR.ini"), "outfit = A\nOutfit = Test.esp|0x801\n");
        var (code, output, _) = Run("check", "--distr", folder);
        Assert.Equal(CliProgram.Failure, code);
        Assert.Contains("1. SSPG_10_Bandits_DISTR.ini", output);
        Assert.Contains("2. broken_DISTR.ini", output);
        Assert.DoesNotContain("notes.ini", output);
        Assert.DoesNotContain("Deep_DISTR", output);
        Assert.Contains("Write '0x801~Test.esp'", output);
        Assert.Contains("case-sensitive", output);
    }

    [Fact]
    public void CheckPassesACleanFolder()
    {
        var (code, output, _) = Run("check", "--distr", DistrFolder(), "--spid", "7.2");
        Assert.Equal(CliProgram.Ok, code);
        Assert.Contains("0 error(s)", output);
    }

    [Fact]
    public void SimulatePrintsOddsAndWritesJson()
    {
        var folder = DistrFolder();
        var actors = Path.Combine(folder, "actors.json");
        File.WriteAllText(actors, """
            {
              "forms": [
                { "kind": "Faction", "editorId": "BanditFaction" },
                { "kind": "Outfit", "formId": "0x801~Test.esp", "name": "Leather set" },
                { "kind": "Outfit", "formId": "0x802~Test.esp", "name": "Fur set" }
              ],
              "actors": [
                { "name": "Bandit", "factions": ["BanditFaction"], "outfit": "BanditOutfit", "race": "NordRace" },
                { "name": "Khajiit bandit", "factions": ["BanditFaction:1"], "outfit": "BanditOutfit", "cannotWear": ["0x801~Test.esp"] },
                { "name": "Hermit", "outfit": "BanditOutfit", "sex": "F", "skills": { "Destruction": 20 } }
              ]
            }
            """);
        var json = Path.Combine(folder, "out", "result.json");
        var (code, output, error) = Run("simulate", "--distr", folder, "--actors", actors, "--json", json);
        Assert.True(code == CliProgram.Ok, error);
        Assert.Contains("Bandit most likely wears Leather set (40 %)", output);
        Assert.Contains("58.33 %  Fur set", output);
        Assert.Contains("can't wear Leather set", output);
        Assert.Contains("No outfit line fits Hermit", output);
        using var report = JsonDocument.Parse(File.ReadAllText(json));
        Assert.Equal(3, report.RootElement.GetArrayLength());
    }

    [Theory]
    [InlineData("check")]
    [InlineData("simulate")]
    public void MissingArgumentsAreUsageErrors(string command) => Assert.Equal(CliProgram.Usage, Run(command).Code);

    [Fact]
    public void BadVersionIsAUsageError() => Assert.Equal(CliProgram.Usage, Run("check", "--distr", DistrFolder(), "--spid", "5").Code);

    // ---- WearableFilterService delegates operand extraction to SpidParser; behaviour must not change ----

    private static readonly string Corpus = string.Join("\n",
        "Outfit = 0x801~MyOutfits.esp|NONE|BanditFaction",
        "Item = 0x00ABC~Loot.esm",
        "outfit = 0X12~Lower.esp|x",
        "Outfit=0xfe000801~Light.esl",
        "Outfit = MyOutfit ; inline comment",
        "Item = LItemBanditBossShield||BanditFaction",
        "Outfit = NONE",
        "Outfit = My Outfit|x",
        "Outfit = Plugin.esp|0x800",
        "FinalOutfit = 0x900~Final.esp",
        "DeathItem = 0x901~Death.esp",
        "Keyword = 0x902~Kw.esp",
        "; Outfit = 0x903~Commented.esp",
        "Outfit = 0x904~ Spaced.esp |x",
        "Outfit = ArmorElvenOutfit|Whiterun Guard",
        "filterByNpcs=Skyrim.esm|0x13BBF:outfitDefault=Mine.esp|0x800");

    [Fact]
    public void SuppliedFormsMatchTheFormerRegexReader() =>
        Assert.Equal(LegacySuppliedForms(Corpus), WearableFilterService.SuppliedForms(Corpus));

    [Fact]
    public void SuppliedEditorIdsMatchTheFormerRegexReader() =>
        Assert.Equal(LegacySuppliedEditorIds(Corpus), WearableFilterService.SuppliedEditorIds(Corpus));

    // Verbatim copies of the pre-WS2 implementation (minus SkyPatcher, which is unchanged) as the oracle.
    private static IEnumerable<string> LegacySuppliedEditorIds(string text)
    {
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var match = Regex.Match(raw.Split(';', 2)[0].Trim(), @"^(?:Outfit|Item)\s*=\s*([a-z_][a-z0-9_]*)\s*(?:\||$)", RegexOptions.IgnoreCase);
            if (match.Success && !match.Groups[1].Value.Equals("NONE", StringComparison.OrdinalIgnoreCase)) yield return match.Groups[1].Value;
        }
    }

    private static IEnumerable<string> LegacySuppliedForms(string text)
    {
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Split(';', 2)[0].Trim();
            var spid = Regex.Match(line, @"^(?:Outfit|Item)\s*=\s*(0x[0-9a-f]+)~([^|]+)", RegexOptions.IgnoreCase);
            if (spid.Success) yield return Normalize(spid.Groups[1].Value, spid.Groups[2].Value.Trim());
            foreach (Match match in Regex.Matches(line, @"(?:^|:)\s*(?:outfitDefault|outfitSleep|addToOutfits|addToLLs|addToContainers)\s*=\s*([^|:]+[.]es[mpl])\|(?:0x)?([0-9a-f]+)(?:[~,:]|$)", RegexOptions.IgnoreCase))
                yield return Normalize("0x" + match.Groups[2].Value, match.Groups[1].Value.Trim());
        }
        static string Normalize(string hex, string plugin) => uint.TryParse(hex[2..], System.Globalization.NumberStyles.HexNumber, null, out var id) ? $"0x{id:X6}~{plugin}" : hex + "~" + plugin;
    }
}
