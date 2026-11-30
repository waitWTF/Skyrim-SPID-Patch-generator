using CommunityToolkit.Mvvm.ComponentModel;

namespace WearableDistributor.Desktop.ViewModels;

/// <summary>
/// Base for every page shown in the shell's content host. A page has a title (20 SemiBold), one muted helper line,
/// and optionally one primary action that Enter triggers (Esc goes back through <see cref="GoBack"/>).
/// Views are found by name: <c>FooViewModel</c> → <c>Views/FooView</c> (see ViewLocator).
/// </summary>
public abstract partial class PageViewModel(string title, string helper) : ObservableObject
{
    public string Title { get; } = title;
    public string Helper { get; } = helper;

    /// <summary>Label of the page's primary action, or null when Enter has nothing to do on this page.</summary>
    public virtual string? PrimaryActionText => null;
    public virtual Task PrimaryAsync() => Task.CompletedTask;

    /// <summary>
    /// True when the primary action writes files (Save). Enter typed in a text box then does nothing, so a name can't
    /// save by accident; the button or Ctrl+Enter still does.
    /// </summary>
    public virtual bool PrimaryWritesFiles => false;

    /// <summary>Handle Esc inside the page (close a sub-state). Return false to let the shell go back.</summary>
    public virtual bool GoBack() => false;
}
