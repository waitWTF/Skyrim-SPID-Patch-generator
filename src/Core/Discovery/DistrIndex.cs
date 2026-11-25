namespace WearableDistributor;

/// <summary>One <c>*_DISTR.ini</c> the game will load, with the mod that provides it. Not parsed here (WS2 parses).</summary>
public sealed record DistrIndexEntry(string FileName, string AbsolutePath, string Provider, IReadOnlyList<string> OverriddenProviders, ModMeta? Meta, int SortOrder);

/// <summary>
/// Every <c>*_DISTR.ini</c> in the root of the virtual Data (SPID reads only Data root files), in the order SPID
/// reads them: case-sensitive ASCII (ordinal) order of the file names.
/// </summary>
public static class DistrIndex
{
    public const string Suffix = "_DISTR.ini";

    public static IReadOnlyList<DistrIndexEntry> Build(VirtualDataView view)
        => view.EnumerateFiles("*" + Suffix)
            .OrderBy(file => file.FileName, StringComparer.Ordinal)
            .Select((file, index) => new DistrIndexEntry(file.FileName, file.AbsolutePath, file.Provider, file.OverriddenProviders, file.Meta, index))
            .ToList();

    public static bool IsDistrFile(string fileName) => fileName.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase) && fileName.Length > Suffix.Length;
}
