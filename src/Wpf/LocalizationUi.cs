using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;

namespace WearableDistributor;

/// <summary>WPF helpers over the UI-neutral Core <see cref="Loc"/> catalog.</summary>
public static class LocUi
{
    public static IValueConverter ChoiceTextConverter => new ChoiceConverter();

    public static DataTemplate ChoiceTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding { Converter = new ChoiceConverter() });
        return new DataTemplate { VisualTree = text };
    }

    /// <summary>Display-only translation of stored enum-like values; never writes back.</summary>
    public sealed class ChoiceConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is string s ? Loc.T(s) : value;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension : MarkupExtension
{
    public string Key { get; set; } = "";
    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Key);
}

/// <summary>Allow longer translations to wrap without changing button Content or control-valued labels.</summary>
public sealed class WrappingTextTemplateSelector : DataTemplateSelector
{
    private readonly DataTemplate textTemplate;
    public WrappingTextTemplateSelector()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding());
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
        text.SetValue(FrameworkElement.MaxWidthProperty, 240d);
        textTemplate = new DataTemplate { VisualTree = text };
    }
    public override DataTemplate SelectTemplate(object item, DependencyObject container) => item is string ? textTemplate : base.SelectTemplate(item, container);
}
