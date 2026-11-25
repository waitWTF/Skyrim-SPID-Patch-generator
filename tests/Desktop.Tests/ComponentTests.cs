using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WearableDistributor.Desktop.Categories;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Shares;

namespace WearableDistributor.Desktop.Tests;

public sealed class ComponentTests
{
    private static ShareSliderListViewModel Shares() => new("bandit archers", [("Hide Armor", 40), ("Fur Armor", 35)], startTimers: false);

    [AvaloniaFact]
    public void Typing_a_number_locks_the_row_and_dragging_does_not()
    {
        var vm = Shares();
        vm.Rows[1].SliderValue = 30; Dispatcher.UIThread.RunJobs();
        Assert.False(vm.Rows[1].IsLocked);
        vm.Rows[0].TypedText = "45"; Dispatcher.UIThread.RunJobs();
        Assert.True(vm.Rows[0].IsLocked);
        Assert.Equal(100, vm.Sum);
        Assert.Equal("Out of 100 bandit archers…", vm.Caption);
    }

    [AvaloniaFact]
    public void Side_effects_show_delta_chips_and_big_moves_offer_undo()
    {
        var vm = Shares();
        vm.Rows[0].SliderValue = 80; // keep 25 → 0, then 15 from Fur Armor
        Assert.Equal([80, 20, 0], vm.Rows.Select(r => r.Value));
        Assert.Null(vm.Rows[0].DeltaText);
        Assert.Equal("−15", vm.Rows[1].DeltaText);
        Assert.Equal("−25", vm.Rows[2].DeltaText);
        Assert.True(vm.CanUndo);
        vm.UndoCommand.Execute(null);
        Assert.Equal([40, 35, 25], vm.Rows.Select(r => r.Value));
        Assert.False(vm.CanUndo);
    }

    [AvaloniaFact]
    public void Clamped_move_explains_how_to_continue()
    {
        var vm = Shares();
        vm.Rows[1].IsLocked = true;
        vm.Rows[0].SliderValue = 95;
        Assert.Equal(65, vm.Rows[0].Value);
        Assert.Equal("Unlock another outfit to give this one more.", vm.Message);
    }

    [AvaloniaFact]
    public void Share_slider_list_renders_with_a_bar_and_one_slider_per_outfit()
    {
        var window = new Window { Content = new ShareSliderList { DataContext = Shares() }, Width = 700, Height = 500 };
        window.Show(); Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, window.GetVisualDescendants().OfType<Slider>().Count(s => s.IsVisible));
        var bar = window.GetVisualDescendants().OfType<ShareBar>().Single();
        Assert.Equal("Out of 100 bandit archers… Hide Armor 40, Fur Armor 35, Keep normal clothes 25", Avalonia.Automation.AutomationProperties.GetName(bar));
    }

    [AvaloniaFact]
    public void Category_tree_propagates_tri_state_and_flattens_on_expand()
    {
        var farmers = new CategoryNode("Farmers", 38);
        var hunters = new CategoryNode("Hunters", 21);
        var townsfolk = new CategoryNode("Townsfolk", 59, [farmers, hunters]);
        var tree = new CategoryTreeViewModel([townsfolk, new CategoryNode("Guards", 310)]);
        Assert.Equal(2, tree.VisibleNodes.Count);

        tree.ExpandOrEnter(townsfolk);
        Assert.Equal(["Townsfolk", "Farmers", "Hunters", "Guards"], tree.VisibleNodes.Select(n => n.Name));

        farmers.IsChecked = true;
        Assert.Null(townsfolk.IsChecked);              // some
        townsfolk.IsChecked = false;                     // clicking "some" checks all
        Assert.True(townsfolk.IsChecked);
        Assert.True(hunters.IsChecked);
        Assert.Equal(59, tree.CheckedCount);
        tree.Toggle(townsfolk);
        Assert.False(farmers.IsChecked);

        tree.Selected = farmers;
        tree.CollapseOrLeave(farmers);
        Assert.Same(townsfolk, tree.Selected);
        tree.CollapseOrLeave(townsfolk);
        Assert.Equal(2, tree.VisibleNodes.Count);
    }

    [AvaloniaFact]
    public void Notice_card_shows_icon_word_and_hides_when_empty()
    {
        var card = new NoticeCard { Severity = NoticeSeverity.Blocking, Title = "Some women would be invisible", Messages = new[] { "x" } };
        var window = new Window { Content = card }; window.Show(); Dispatcher.UIThread.RunJobs();
        Assert.Equal("Must fix", card.SeverityWord);
        Assert.True(card.IsEffectivelyVisible);
        Assert.Equal("Must fix: Some women would be invisible", Avalonia.Automation.AutomationProperties.GetName(card));
        card.Severity = NoticeSeverity.Fyi;
        Assert.Equal("Good to know", card.SeverityWord);
        card.Title = null; card.Messages = null; Dispatcher.UIThread.RunJobs();
        Assert.False(card.IsVisible);
    }
}
