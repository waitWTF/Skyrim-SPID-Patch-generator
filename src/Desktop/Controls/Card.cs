using Avalonia;
using Avalonia.Controls;

namespace WearableDistributor.Desktop.Controls;

/// <summary>
/// The one card token pair from PLAN §10.1: SurfaceBrush, 1 px BorderBrush, radius 10, padding 18.
/// Optional <see cref="Header"/> renders as a section header (17 SemiBold). Template lives in AppTheme.axaml.
/// <code>&lt;c:Card Header="{l:Tr 'Who?'}"&gt; … &lt;/c:Card&gt;</code>
/// </summary>
public class Card : ContentControl
{
    public static readonly StyledProperty<string?> HeaderProperty = AvaloniaProperty.Register<Card, string?>(nameof(Header));

    public string? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
}
