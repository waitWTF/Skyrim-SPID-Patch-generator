using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WearableDistributor.Desktop.Themes;

/// <summary>
/// One global text-size setting (100 / 125 / 150 %). It rewrites the type-ramp resources from AppTheme.axaml,
/// and every style uses them through DynamicResource, so the whole UI rescales at once.
/// </summary>
public static class FontScale
{
    public static readonly IReadOnlyList<double> Steps = [1.0, 1.25, 1.5];

    /// <summary>Base sizes at 100 %. Minimum for any text is 11.</summary>
    public static readonly IReadOnlyDictionary<string, double> BaseSizes = new Dictionary<string, double>
    {
        ["FontSizePageTitle"] = 20,
        ["FontSizeSectionHeader"] = 17,
        ["FontSizeNoticeTitle"] = 15,
        ["FontSizeBody"] = 13,
        ["FontSizeCaption"] = 12,
        ["FontSizeOverline"] = 11,
        ["FontSizeBrand"] = 16,
        ["ControlContentThemeFontSize"] = 13,
        ["ListRowHeight"] = 36,
    };

    /// <summary>
    /// Side columns of the three-column pages: (width at 100 %, how much of the text growth they follow). The detail
    /// panel grows a quarter as fast as the text; the left list keeps its width (its labels have tooltips), so bigger
    /// text does not squeeze the list in the middle.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (double Width, double Follow)> BaseWidths = new Dictionary<string, (double, double)>
    {
        ["SideColumnWidth"] = (250, 0),
        ["DetailColumnWidth"] = (300, 0.25),
        ["WideDetailColumnWidth"] = (340, 0.25),
    };

    public static double Current { get; private set; } = 1.0;

    public static void Apply(IResourceHost? host, double scale)
    {
        scale = Steps.OrderBy(s => Math.Abs(s - scale)).First();
        Current = scale;
        var resources = host switch
        {
            Application app => app.Resources,
            StyledElement element => element.Resources,
            _ => null
        };
        if (resources is null) return;
        foreach (var (key, size) in BaseSizes) resources[key] = Math.Round(size * scale, 1);
        foreach (var (key, (width, follow)) in BaseWidths) resources[key] = Math.Round(width * (1 + (scale - 1) * follow));
    }

    /// <summary>Segoe UI on Windows; the system UI font elsewhere (San Francisco on macOS, the desktop font on Linux).</summary>
    public static void ApplyPlatformFont(Application app)
    {
        app.Resources["AppFontFamily"] = OperatingSystem.IsWindows() ? new FontFamily("Segoe UI") : FontFamily.Default;
    }
}
