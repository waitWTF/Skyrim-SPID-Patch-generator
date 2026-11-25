using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WearableDistributor.Desktop.Controls;

/// <summary>One segment of a <see cref="ShareBar"/>: a whole number out of 100.</summary>
public sealed record ShareSegment(string Label, int Value, IBrush Brush, bool IsKeepNormal = false);

/// <summary>
/// The stacked 100 % bar from docs/research/05-ux-patterns.md §5.1:
/// caption "Out of 100 bandit archers…", one bar whose segments are proportional to their value,
/// and a legend with swatch + name + "40" for every segment. "Keep normal clothes" is hatched and is
/// shown in the legend even at 0. Read by screen readers as one sentence.
/// <code>&lt;c:ShareBar Caption="{Binding Caption}" Segments="{Binding Segments}" /&gt;</code>
/// </summary>
public sealed class ShareBar : UserControl
{
    public static readonly StyledProperty<string?> CaptionProperty = AvaloniaProperty.Register<ShareBar, string?>(nameof(Caption));
    public static readonly StyledProperty<IEnumerable?> SegmentsProperty = AvaloniaProperty.Register<ShareBar, IEnumerable?>(nameof(Segments));

    /// <summary>Stripes for "Keep normal clothes", so the segment is not told apart by colour alone.</summary>
    public static readonly IBrush KeepNormalBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute),
        EndPoint = new RelativePoint(6, 6, RelativeUnit.Absolute),
        SpreadMethod = GradientSpreadMethod.Repeat,
        GradientStops =
        {
            new GradientStop(Color.Parse("#3A4B5C"), 0), new GradientStop(Color.Parse("#3A4B5C"), .5),
            new GradientStop(Color.Parse("#26333F"), .5), new GradientStop(Color.Parse("#26333F"), 1),
        },
    };

    /// <summary>Outfit swatches in order; chosen to stay distinct on the dark surface.</summary>
    public static readonly IReadOnlyList<IBrush> Palette =
    [
        Brush.Parse("#5DD6B0"), Brush.Parse("#CDA95C"), Brush.Parse("#8AB8F0"), Brush.Parse("#C39BEA"),
        Brush.Parse("#F09A7D"), Brush.Parse("#A7D36B"), Brush.Parse("#E68DB8"), Brush.Parse("#6FD0E0"),
    ];

    private readonly TextBlock caption = new() { Classes = { "body" }, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Grid bar = new() { Height = 26 };
    private readonly WrapPanel legend = new() { Margin = new Thickness(0, 8, 0, 0) };
    private INotifyCollectionChanged? observed;

    static ShareBar()
    {
        CaptionProperty.Changed.AddClassHandler<ShareBar>((b, _) => b.Rebuild());
        SegmentsProperty.Changed.AddClassHandler<ShareBar>((b, _) => b.Observe());
    }

    public ShareBar()
    {
        Content = new StackPanel
        {
            Children =
            {
                caption,
                Resource.Bind(new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, BorderThickness = new Thickness(1), Child = bar },
                              Border.BorderBrushProperty, "BorderBrush"),
                legend,
            },
        };
        Focusable = false;
    }

    public string? Caption { get => GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public IEnumerable? Segments { get => GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }

    private void Observe()
    {
        if (observed is not null) observed.CollectionChanged -= OnSegmentsChanged;
        observed = Segments as INotifyCollectionChanged;
        if (observed is not null) observed.CollectionChanged += OnSegmentsChanged;
        Rebuild();
    }

    private void OnSegmentsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        var segments = Segments?.OfType<ShareSegment>().ToList() ?? [];
        caption.Text = Caption;
        caption.IsVisible = !string.IsNullOrEmpty(Caption);
        bar.Children.Clear(); bar.ColumnDefinitions.Clear(); legend.Children.Clear();
        for (var i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            bar.ColumnDefinitions.Add(new ColumnDefinition(Math.Max(0, s.Value), GridUnitType.Star));
            var fill = s.IsKeepNormal ? KeepNormalBrush : s.Brush;
            var cell = new Border
            {
                Background = fill, ClipToBounds = true,
                Child = new TextBlock
                {
                    Text = s.Value.ToString(Loc.Culture), FontWeight = FontWeight.SemiBold,
                    Foreground = s.IsKeepNormal ? Brush.Parse("#EAF0F5") : Brush.Parse("#10251E"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    IsVisible = s.Value >= 6,
                },
            };
            Resource.Bind((Control)cell.Child!, TextBlock.FontSizeProperty, "FontSizeCaption");
            if (i < segments.Count - 1 && s.Value > 0) cell.BorderThickness = new Thickness(0, 0, 1, 0);
            cell.BorderBrush = Brush.Parse("#111820");
            Grid.SetColumn(cell, i);
            bar.Children.Add(cell);

            legend.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 2, 16, 2),
                Children =
                {
                    new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = fill, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = s.Label, Classes = { "caption" }, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = s.Value.ToString(Loc.Culture), Classes = { "caption" }, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                },
            });
        }
        var spoken = string.Join(", ", segments.Select(s => $"{s.Label} {s.Value}"));
        AutomationProperties.SetName(this, string.IsNullOrEmpty(Caption) ? spoken : $"{Caption} {spoken}");
    }
}
