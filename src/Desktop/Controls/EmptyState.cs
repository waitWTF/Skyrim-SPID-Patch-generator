using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.Primitives;

namespace WearableDistributor.Desktop.Controls;

/// <summary>
/// Empty state (PLAN §10.1): centred title (20 SemiBold) + one muted sentence + one button.
/// Copy comes from docs/research/05-ux-patterns.md §4.2. Template: Themes/Controls.axaml.
/// <code>&lt;c:EmptyState Title="…" Text="…" ActionText="{l:Tr 'Scan my mods'}" Command="{Binding ScanCommand}" /&gt;</code>
/// </summary>
public class EmptyState : TemplatedControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(Title));
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(Text));
    public static readonly StyledProperty<string?> ActionTextProperty = AvaloniaProperty.Register<EmptyState, string?>(nameof(ActionText));
    public static readonly StyledProperty<ICommand?> CommandProperty = AvaloniaProperty.Register<EmptyState, ICommand?>(nameof(Command));
    public static readonly StyledProperty<object?> CommandParameterProperty = AvaloniaProperty.Register<EmptyState, object?>(nameof(CommandParameter));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    /// <summary>Label of the single button; the button is hidden when this is empty.</summary>
    public string? ActionText { get => GetValue(ActionTextProperty); set => SetValue(ActionTextProperty, value); }
    public ICommand? Command { get => GetValue(CommandProperty); set => SetValue(CommandProperty, value); }
    public object? CommandParameter { get => GetValue(CommandParameterProperty); set => SetValue(CommandParameterProperty, value); }
}
