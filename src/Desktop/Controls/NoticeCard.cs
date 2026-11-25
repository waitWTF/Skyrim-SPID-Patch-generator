using System.Collections;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace WearableDistributor.Desktop.Controls;

/// <summary>Severity tiers from PLAN §10.6. Shown as icon + word, never colour alone.</summary>
public enum NoticeSeverity { Blocking, ShouldFix, Fyi }

/// <summary>A fix button on a notice, e.g. "Leave women out of this rule".</summary>
public sealed record NoticeAction(string Label, ICommand Command, object? Parameter = null);

/// <summary>
/// Port of src/Wpf/ValidationNotice.cs, extended with severity tiers, fix buttons and a details expander.
/// Card + icon + severity word ("Must fix" / "Should fix" / "Good to know") + title + bullet list,
/// then fix buttons, then "Show details" with read-only text (file names stay behind the expander).
/// Hidden (:empty) when it has no title and no messages. Template: Themes/Controls.axaml.
/// </summary>
public class NoticeCard : TemplatedControl
{
    public static readonly StyledProperty<NoticeSeverity> SeverityProperty = AvaloniaProperty.Register<NoticeCard, NoticeSeverity>(nameof(Severity), NoticeSeverity.ShouldFix);
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<NoticeCard, string?>(nameof(Title));
    public static readonly StyledProperty<IEnumerable?> MessagesProperty = AvaloniaProperty.Register<NoticeCard, IEnumerable?>(nameof(Messages));
    public static readonly StyledProperty<IEnumerable?> ActionsProperty = AvaloniaProperty.Register<NoticeCard, IEnumerable?>(nameof(Actions));
    public static readonly StyledProperty<string?> DetailsProperty = AvaloniaProperty.Register<NoticeCard, string?>(nameof(Details));
    public static readonly StyledProperty<string> DetailsHeaderProperty = AvaloniaProperty.Register<NoticeCard, string>(nameof(DetailsHeader), Loc.T("Show details"));
    public static readonly StyledProperty<bool> IsDetailsExpandedProperty = AvaloniaProperty.Register<NoticeCard, bool>(nameof(IsDetailsExpanded));
    public static readonly DirectProperty<NoticeCard, string> SeverityWordProperty =
        AvaloniaProperty.RegisterDirect<NoticeCard, string>(nameof(SeverityWord), o => o.SeverityWord);

    private string severityWord = WordFor(NoticeSeverity.ShouldFix);

    static NoticeCard()
    {
        SeverityProperty.Changed.AddClassHandler<NoticeCard>((card, _) => card.UpdateSeverity());
        TitleProperty.Changed.AddClassHandler<NoticeCard>((card, _) => card.UpdateVisibility());
        MessagesProperty.Changed.AddClassHandler<NoticeCard>((card, _) => card.UpdateVisibility());
    }

    public NoticeCard()
    {
        UpdateSeverity();
        UpdateVisibility();
    }

    public NoticeSeverity Severity { get => GetValue(SeverityProperty); set => SetValue(SeverityProperty, value); }
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    /// <summary>Plain-language bullet lines (strings).</summary>
    public IEnumerable? Messages { get => GetValue(MessagesProperty); set => SetValue(MessagesProperty, value); }
    /// <summary><see cref="NoticeAction"/> items rendered as quiet buttons.</summary>
    public IEnumerable? Actions { get => GetValue(ActionsProperty); set => SetValue(ActionsProperty, value); }
    /// <summary>Technical details (file names, IDs), only shown when the user expands them.</summary>
    public string? Details { get => GetValue(DetailsProperty); set => SetValue(DetailsProperty, value); }
    public string DetailsHeader { get => GetValue(DetailsHeaderProperty); set => SetValue(DetailsHeaderProperty, value); }
    public bool IsDetailsExpanded { get => GetValue(IsDetailsExpandedProperty); set => SetValue(IsDetailsExpandedProperty, value); }
    public string SeverityWord { get => severityWord; private set => SetAndRaise(SeverityWordProperty, ref severityWord, value); }

    public static string WordFor(NoticeSeverity severity) => severity switch
    {
        NoticeSeverity.Blocking => Loc.T("Must fix"),
        NoticeSeverity.ShouldFix => Loc.T("Should fix"),
        _ => Loc.T("Good to know"),
    };

    private void UpdateSeverity()
    {
        SeverityWord = WordFor(Severity);
        PseudoClasses.Set(":blocking", Severity == NoticeSeverity.Blocking);
        PseudoClasses.Set(":shouldfix", Severity == NoticeSeverity.ShouldFix);
        PseudoClasses.Set(":fyi", Severity == NoticeSeverity.Fyi);
        Avalonia.Automation.AutomationProperties.SetName(this, string.IsNullOrEmpty(Title) ? SeverityWord : $"{SeverityWord}: {Title}");
    }

    private void UpdateVisibility()
    {
        var hasMessages = Messages?.Cast<object>().Any() == true;
        // A style (not a local value) hides empty cards, so an IsVisible binding on the card still wins.
        PseudoClasses.Set(":empty", !hasMessages && string.IsNullOrWhiteSpace(Title));
        UpdateSeverity();
    }
}
