namespace WearableDistributor;

/// <summary>Where the game came from (decides the <c>%LOCALAPPDATA%</c> folder name and SKSE support).</summary>
public enum GameStore { Unknown, Steam, Gog, Epic, MicrosoftStore }

/// <summary>What one candidate game folder contains. Built from read-only lookups.</summary>
public sealed record GameRootInfo(string Root, string? DataPath, bool HasExecutable, bool HasMasterFile, GameStore Store,
    bool HasSkse, bool HasSpid, bool IsEnderal, bool IsOtherSkyrim)
{
    /// <summary>Skyrim SE/AE: <c>SkyrimSE.exe</c> and <c>Data/Skyrim.esm</c>.</summary>
    public bool IsValid => HasExecutable && HasMasterFile && !IsEnderal && !IsOtherSkyrim;

    /// <summary>Usable for a scan even without the exe (copied Data folders on a Mac).</summary>
    public bool IsUsable => HasMasterFile && !IsEnderal && !IsOtherSkyrim;

    /// <summary>The <c>%LOCALAPPDATA%</c> and <c>My Games</c> folder name for this store.</summary>
    public string AppDataFolderName => GameRootInspector.AppDataFolderName(Store);
}

public static class GameRootInspector
{
    public const string SteamAppId = "489830";
    public const string SteamFolderName = "Skyrim Special Edition";
    public const string SpidDll = "SKSE/Plugins/po3_SpellPerkItemDistributor.dll";

    public static string AppDataFolderName(GameStore store) => store switch
    {
        GameStore.Gog => "Skyrim Special Edition GOG",
        GameStore.Epic => "Skyrim Special Edition EPIC",
        GameStore.MicrosoftStore => "Skyrim Special Edition MS",
        _ => "Skyrim Special Edition"
    };

    public static GameRootInfo Inspect(string root, IFileSystem fileSystem)
    {
        bool Has(string relative) => fileSystem.ResolveCaseInsensitive(root, relative) is { } path && fileSystem.FileExists(path);
        var data = fileSystem.ResolveCaseInsensitive(root, "Data") is { } d && fileSystem.DirectoryExists(d) ? d : null;
        var store = Has("Galaxy64.dll") ? GameStore.Gog
            : Has("EOSSDK-Win64-Shipping.dll") ? GameStore.Epic
            : Has("appxmanifest.xml") || Has("MicrosoftGame.config") || IsMicrosoftStorePath(root) ? GameStore.MicrosoftStore
            : Has("steam_api64.dll") || FileSystem.ToInternal(root).Contains("/steamapps/common/", StringComparison.OrdinalIgnoreCase) ? GameStore.Steam
            : GameStore.Unknown;
        var enderal = Has("Enderal Launcher.exe") || (data is not null && Has("Data/Enderal - Forgotten Stories.esm"));
        var other = !Has("SkyrimSE.exe") && (Has("SkyrimVR.exe") || Has("TESV.exe"));
        return new GameRootInfo(root, data, Has("SkyrimSE.exe"), data is not null && Has("Data/Skyrim.esm"), store,
            Has("skse64_loader.exe"), data is not null && Has("Data/" + SpidDll), enderal, other);
    }

    /// <summary>Accepts a game root or its Data folder and returns the game root, or null.</summary>
    public static string? GameRootFor(string path, IFileSystem fileSystem)
    {
        if (string.IsNullOrWhiteSpace(path) || !fileSystem.DirectoryExists(path)) return null;
        if (fileSystem.ResolveCaseInsensitive(path, "Data/Skyrim.esm") is { } m && fileSystem.FileExists(m)) return path;
        if (fileSystem.ResolveCaseInsensitive(path, "Skyrim.esm") is { } esm && fileSystem.FileExists(esm)) return Path.GetDirectoryName(Path.GetFullPath(path).TrimEnd('/', '\\'));
        return null;
    }

    private static bool IsMicrosoftStorePath(string root)
    {
        var path = FileSystem.ToInternal(root);
        return path.Contains("/WindowsApps/", StringComparison.OrdinalIgnoreCase) || path.Contains("/XboxGames/", StringComparison.OrdinalIgnoreCase);
    }
}
