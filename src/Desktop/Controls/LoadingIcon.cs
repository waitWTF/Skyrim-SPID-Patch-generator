using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace WearableDistributor.Desktop.Controls;

/// <summary>
/// Port of src/Wpf/LoadingIcon.cs: the app's vector icon with light travelling from the garment along each
/// distribution branch. Drawn in a 512×512 design space and scaled to the control size.
/// Animates only while visible and <see cref="IsAnimated"/> is true (set false for reduced motion).
/// </summary>
public sealed class LoadingIcon : Control
{
    public static readonly StyledProperty<bool> IsAnimatedProperty = AvaloniaProperty.Register<LoadingIcon, bool>(nameof(IsAnimated), true);

    private static readonly IBrush Ink = new ImmutableSolidColorBrush(Color.FromRgb(0x23, 0x36, 0x2d));
    private static readonly IBrush Gold = new ImmutableSolidColorBrush(Color.FromRgb(0xcd, 0xa9, 0x5c));
    private static readonly IBrush Cream = new ImmutableSolidColorBrush(Color.FromRgb(0xf6, 0xef, 0xd8));
    private static readonly Color GlowColor = Color.FromRgb(0x64, 0xed, 0xc7);
    private static readonly IPen DiscPen = new ImmutablePen(Gold.ToImmutable(), 11);
    private static readonly IPen BranchPen = new ImmutablePen(Gold.ToImmutable(), 13, lineCap: PenLineCap.Round);
    private static readonly IPen SeamPen = new ImmutablePen(Gold.ToImmutable(), 7);
    private static readonly Geometry Branches = Geometry.Parse("M256,308 L256,361 L150,361 L150,404 M256,361 L256,404 M256,361 L362,361 L362,404");
    private static readonly Geometry Shirt = Geometry.Parse("M178,150 L216,122 L242,107 L256,125 L270,107 L296,122 L334,150 L310,196 L291,181 L299,289 L215,289 L223,181 L204,196 Z");
    private static readonly Geometry Collar = Geometry.Parse("M242,107 L256,125 L270,107 L263,139 L256,146 L249,139 Z");
    private static readonly Geometry Seams = Geometry.Parse("M256,147 L256,268 M226,194 L286,194");
    private static readonly double[] Endpoints = [150, 256, 362];
    private const double BeadPeriod = 1.5, BeadDelay = .22, PulsePeriod = .65;

    private TimeSpan? start;
    private TimeSpan elapsed;
    private bool frameRequested;

    static LoadingIcon()
    {
        AffectsRender<LoadingIcon>(IsAnimatedProperty);
        AutomationProperties.NameProperty.OverrideDefaultValue<LoadingIcon>("Loading: distributing outfit parts");
        IsHitTestVisibleProperty.OverrideDefaultValue<LoadingIcon>(false);
    }

    public bool IsAnimated { get => GetValue(IsAnimatedProperty); set => SetValue(IsAnimatedProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = Math.Min(double.IsInfinity(availableSize.Width) ? 24 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 24 : availableSize.Height);
        return new Size(side, side);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        RequestFrame();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty || change.Property == IsAnimatedProperty) RequestFrame();
    }

    private void RequestFrame()
    {
        if (frameRequested || !IsAnimated || !IsEffectivelyVisible) return;
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        frameRequested = true;
        top.RequestAnimationFrame(time =>
        {
            frameRequested = false;
            start ??= time;
            elapsed = time - start.Value;
            InvalidateVisual();
            RequestFrame();
        });
    }

    public override void Render(DrawingContext context)
    {
        var side = Math.Min(Bounds.Width, Bounds.Height);
        if (side <= 0) return;
        var scale = side / 512.0;
        using var _ = context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation((Bounds.Width - side) / 2, (Bounds.Height - side) / 2));
        context.DrawEllipse(Ink, DiscPen, new Point(256, 256), 228, 228);
        context.DrawGeometry(null, BranchPen, Branches);
        context.DrawGeometry(Cream, null, Shirt);
        context.DrawGeometry(Ink, null, Collar);
        context.DrawGeometry(null, SeamPen, Seams);
        context.DrawEllipse(Gold, null, new Point(256, 185), 12, 12);

        var seconds = IsAnimated ? elapsed.TotalSeconds : 0;
        var pulse = .2 + .8 * Triangle(seconds / PulsePeriod);
        context.DrawEllipse(null, new Pen(new SolidColorBrush(GlowColor, IsAnimated ? pulse : .3), 5), new Point(256, 185), 21, 21);
        var bead = new SolidColorBrush(GlowColor, .95);
        for (var i = 0; i < Endpoints.Length; i++)
        {
            var x = Endpoints[i];
            context.DrawEllipse(Gold, null, new Point(x, 424), 23, 23);
            var local = seconds - i * BeadDelay;
            var t = local < 0 ? 0 : local % BeadPeriod / BeadPeriod;
            context.DrawEllipse(bead, null, PointOnBranch(x, t), 10, 10);
        }
    }

    /// <summary>0→1→0 over one unit (AutoReverse in the WPF original).</summary>
    private static double Triangle(double v) { var f = v % 2; return f <= 1 ? f : 2 - f; }

    private static Point PointOnBranch(double x, double t)
    {
        // (256,280) → (256,361) → (x,361) → (x,424), walked at constant speed.
        var a = 81.0; var b = Math.Abs(x - 256); var c = 63.0;
        var d = t * (a + b + c);
        if (d <= a) return new Point(256, 280 + d);
        d -= a;
        if (d <= b) return new Point(256 + Math.Sign(x - 256) * d, 361);
        d -= b;
        return new Point(x, 361 + d);
    }
}
