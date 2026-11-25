using Avalonia;
using Avalonia.Controls;

namespace WearableDistributor.Desktop.Controls;

/// <summary>Code-side DynamicResource: keeps theme tokens (and the font scale) live for code-built controls.</summary>
public static class Resource
{
    public static T Bind<T>(T control, AvaloniaProperty property, string key) where T : Control
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }
}
