using Avalonia.Markup.Xaml;

namespace WearableDistributor.Desktop.Localization;

/// <summary>
/// <c>{l:Tr 'English text'}</c>: looks the English source text up in Core's <see cref="Loc"/> catalogs,
/// which are keyed by English text, so the five existing translations work unchanged.
/// The value is resolved once when the view loads; live switching re-creates the views (later workstream).
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension() { }
    public TrExtension(string text) => Text = text;

    /// <summary>The English source text (also the catalog key).</summary>
    public string Text { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Text);
}

/// <summary>Code-side twin of <see cref="TrExtension"/> for view models.</summary>
public static class Tr
{
    public static string T(string english) => Loc.T(english);
    public static string F(FormattableString message) => Loc.F(message);
}
