using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Desktop.Categories;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Dialogs;
using WearableDistributor.Desktop.Shares;

namespace WearableDistributor.Desktop.ViewModels;

/// <summary>
/// Not in the sidebar: a review page that shows every shared piece with sample data
/// (rendered by --screenshots, and a living reference for the page implementations).
/// </summary>
public sealed partial class GalleryViewModel(IAppDialog dialog) : PageViewModel(Loc.T("Shared pieces"), Loc.T("Every building block the pages use, with sample data."))
{
    public ShareSliderListViewModel Shares { get; } = new(Loc.T("bandit archers"), [(Loc.T("Hide Armor"), 40), (Loc.T("Fur Armor"), 35)], startTimers: false);
    public CategoryTreeViewModel Groups { get; } = new(SampleData.Categories());
    public IReadOnlyList<string> ManyPeople { get; } = SampleData.ManyPeople();

    public IReadOnlyList<string> BlockingMessages { get; } = [Loc.T("\"Ranger Hood\" has no model for women, so 3 female farmers would be invisible.")];
    public IReadOnlyList<string> ShouldFixMessages { get; } = [Loc.T("Hunters also match your rule Whiterun citizens. Only one outfit can apply to each person.")];
    public IReadOnlyList<string> FyiMessages { get; } = [Loc.T("3 people have no everyday outfit, so rules can't change them.")];
    public IReadOnlyList<NoticeAction> BlockingActions => [new(Loc.T("Leave women out of this rule"), FixCommand), new(Loc.T("Pick another outfit for women"), FixCommand), new(Loc.T("Why?"), FixCommand)];
    public IReadOnlyList<NoticeAction> ShouldFixActions => [new(Loc.T("Use Hunters rule"), FixCommand), new(Loc.T("Use Citizens rule"), FixCommand), new(Loc.T("Mix them randomly"), FixCommand)];
    public string Details => "RangerHood_ArmorAddon (RangerOutfits.esp)\nmeshes\\ranger\\hood_1.nif: male model only";

    [RelayCommand] private Task Fix() => dialog.ShowAsync(DialogRequest.Info(Loc.T("Fixes come later"), Loc.T("This button is a sample. The safety checks arrive in a later step.")));

    [RelayCommand] private Task ShowDialog() => dialog.ShowAsync(DialogRequest.Confirm(Loc.T("Delete this rule?"),
        Loc.T("\"Bandit archers\" will be removed from My Build. You can undo this right after."), Loc.T("Delete rule"), Loc.T("Keep it")));

    [RelayCommand] private void AddOutfit() => Shares.AddOutfit(Loc.T("Studded Armor"));
}
