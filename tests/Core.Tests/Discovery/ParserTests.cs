namespace WearableDistributor.Core.Tests.Discovery;

public sealed class ParserTests
{
    [Fact]
    public void QtIniDecodesByteArraysEscapesAndQuotes()
    {
        var ini = QtSettingsIni.Parse("""
            [General]
            gameName=Skyrim Special Edition
            gamePath=@ByteArray(C:\\Program Files (x86)\\Steam\\steamapps\\common\\Skyrim Special Edition)
            selected_profile=@ByteArray(Main)
            quoted="a, b"
            unicode=Caf\xe9
            blob=@Variant(\0\0\0\x7f)
            [Settings]
            mod_directory=%BASE_DIR%/mods
            """);
        Assert.Equal(@"C:\Program Files (x86)\Steam\steamapps\common\Skyrim Special Edition", ini.Get("General", "gamePath"));
        Assert.Equal("Main", ini.Get("General", "selected_profile"));
        Assert.Equal("a, b", ini.Get("General", "quoted"));
        Assert.Equal("Café", ini.Get("General", "unicode"));
        Assert.Equal("", ini.Get("General", "blob"));
        Assert.Equal("%BASE_DIR%/mods", ini.Get("settings", "MOD_DIRECTORY"));
    }

    [Fact]
    public void ModListKeepsPriorityAndPrefixes()
    {
        var list = Mo2ModList.Parse("# comment\n+Top\n-Off\n*DLC: Dawnguard\n+Armor_separator\nBare\n+Top\n+Bottom\n");
        Assert.Equal(["Top", "Off", "DLC: Dawnguard", "Armor_separator", "Bare", "Bottom"], list.Select(e => e.Name));
        Assert.Equal(Mo2ModState.Unmanaged, list[2].State);
        Assert.True(list[3].IsSeparator);
        Assert.Equal("Armor", list[3].DisplayName);
        Assert.Equal(["Bottom", "Bare", "Top"], Mo2ModList.EnabledAscending(list).Select(e => e.Name));
    }

    [Fact]
    public void WineUserRegYieldsCurrentInstance()
    {
        var text = """
            WINE REGISTRY Version 2
            [Software\\Valve\\Steam] 1700000000
            "SteamPath"="c:\\program files (x86)\\steam"

            [Software\\Mod Organizer Team\\Mod Organizer] 1700000001
            #time=1da0
            "CurrentInstance"="Skyrim SE"
            "other"=dword:00000001
            """;
        Assert.Equal("Skyrim SE", WineRegistryFile.ReadString(text, @"Software\Mod Organizer Team\Mod Organizer", "CurrentInstance"));
        Assert.Equal(@"c:\program files (x86)\steam", WineRegistryFile.ReadString(text, @"Software\Valve\Steam", "steampath"));
        Assert.Null(WineRegistryFile.ReadString(text, @"Software\Mod Organizer Team\Mod Organizer", "other"));
    }

    [Fact]
    public void SteamLibraryFoldersFindsTheSkyrimLibrary()
    {
        var libraries = SteamLibraryFolders.Parse("""
            "libraryfolders"
            {
                "0" { "path" "C:\\Program Files (x86)\\Steam" "apps" { "228980" "1" } }
                "1" { "path" "D:\\SteamLibrary" "label" "" "apps" { "489830" "123456" } }
            }
            """);
        Assert.Equal(2, libraries.Count);
        Assert.Equal(@"D:\SteamLibrary", libraries.Single(l => l.HasSkyrim).Path);
    }

    [Fact]
    public void VortexFolderNamesYieldNexusIds()
    {
        var meta = ModMeta.FromVortexFolderName("Cool Robes-12345-1-2-1700000000");
        Assert.Equal(12345, meta!.NexusId);
        Assert.Equal("1.2", meta.Version);
        Assert.Null(ModMeta.FromVortexFolderName("Hand made"));
    }
}
