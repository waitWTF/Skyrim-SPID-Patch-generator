using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Onboarding;
using WearableDistributor.Desktop.Session;
using WearableDistributor.Desktop.ViewModels;
using WearableDistributor.Desktop.Views;
using WearableDistributor.Session;

namespace WearableDistributor.Desktop.Tests;

/// <summary>No game anywhere: discovery finds nothing, so only the demo and "Choose a folder myself…" are offered.</summary>
internal sealed class EmptyProbe(string home) : IPlatformProbe
{
    public string? ReadRegistryString(string keyPath, string valueName) => null;
    public string? FindLoadedModuleDirectory(IReadOnlyCollection<string> moduleNames) => null;
    public IReadOnlyList<string> FixedDriveRoots() => [];
    public PlatformKind Kind => PlatformKind.MacOS;
    public string HomeDirectory => home;
    public string? GetEnvironmentVariable(string name) => null;
    public IReadOnlyList<string> ContextFolders => [];
}

/// <summary>People and Outfits with the real demo game (PLAN §10.3–10.5), headless.</summary>
public sealed class SessionPagesTests
{
    /// <summary>One shared demo folder and scan cache (fast after the first test); settings and corrections per test.</summary>
    private static (MainWindow Window, MainWindowViewModel Vm, string Folder) Shell(bool onboarding = false)
    {
        var folder = Path.Combine(TestAppBuilder.Root, "t-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var session = new GameSession(new GameSessionOptions
        {
            Probe = new EmptyProbe(folder), CorrectionsPath = Path.Combine(folder, "corrections.json"),
            DemoFolder = Path.Combine(TestAppBuilder.Root, "demo"), Cache = new ScanCache(Path.Combine(TestAppBuilder.Root, "cache")),
        });
        var host = new SessionHost(session, Path.Combine(folder, "session.json"));
        var vm = new MainWindowViewModel(null, onboarding, host);
        var window = new MainWindow { DataContext = vm, Width = 1240, Height = 820 };
        window.Show();
        Pump();
        return (window, vm, folder);
    }

    private static async Task<(MainWindow Window, MainWindowViewModel Vm, string Folder)> OpenDemo()
    {
        var shell = Shell();
        await shell.Vm.Host.OpenAsync(shell.Vm.Host.Session.DemoCandidate);
        Pump();
        return shell;
    }

    private static void Pump() { for (var i = 0; i < 4; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }

    private static IEnumerable<T> Visible<T>(Control root) where T : Control => root.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);

    [AvaloniaFact]
    public async Task Onboarding_demo_opens_People_with_real_categories_and_counts()
    {
        var (window, vm, folder) = Shell(onboarding: true);
        await vm.Onboarding.LoadAsync(); Pump();
        Assert.Equal([SetupKind.Demo, SetupKind.ChooseFolder], vm.Onboarding.Choices.Select(c => c.Candidate.Kind));

        vm.Onboarding.Choices.Single(c => c.Candidate.Kind == SetupKind.Demo).IsSelected = true;
        await vm.Onboarding.PrimaryAsync(); Pump();

        Assert.False(vm.IsOnboarding);
        Assert.Equal("Demo game · no Skyrim needed", vm.SetupLabel);
        Assert.Equal("0 rules · 0 people", vm.SummaryTitle);
        Assert.StartsWith("No rules of yours yet.", vm.SummaryText);
        var bandits = vm.People.Groups.Roots.Single(r => r.Id == "bandits");
        Assert.Equal("Bandits", bandits.Name);
        Assert.True(bandits.Count > 0);
        Assert.Equal(bandits.Count, bandits.Children.Sum(c => c.Count));
        Assert.Contains(vm.People.Groups.Roots.Single(r => r.Id == TaxonomyTree.UncategorizedGroupId).Children, c => c.Name == $"Uncategorized (from {DemoGameGenerator.FolkMod})");
        Assert.NotEmpty(Visible<CategoryTree>(window));
        Assert.True(vm.People.Rows.Count > 0);

        var saved = SessionSettings.Load(Path.Combine(folder, "session.json"));
        Assert.True(saved.FirstRunDone);
        Assert.Equal(GameSetupKind.Demo, saved.SetupKind);
    }

    [AvaloniaFact]
    public async Task Choosing_a_folder_that_is_no_game_shows_what_to_do()
    {
        var (_, vm, folder) = Shell(onboarding: true);
        await vm.Onboarding.LoadAsync();
        vm.Onboarding.PickFolder = () => Task.FromResult<string?>(folder);
        foreach (var choice in vm.Onboarding.Choices) choice.IsSelected = choice.Candidate.Kind == SetupKind.ChooseFolder;
        await vm.Onboarding.PrimaryAsync();
        Assert.True(vm.Onboarding.HasScanProblems, $"{vm.Onboarding.State} {vm.IsOnboarding} {vm.Host.State} {vm.Host.ErrorDetails} {vm.SetupLabel}");
        Assert.True(vm.Onboarding.ScanFailed);
        Assert.False(vm.Onboarding.CanContinue);
        Assert.Contains("doesn't look like a Skyrim setup", vm.Onboarding.ProblemText);
        Assert.True(vm.IsOnboarding);
    }

    [AvaloniaFact]
    public async Task Confirming_an_uncategorized_suggestion_takes_one_click_and_persists()
    {
        var (_, vm, folder) = await OpenDemo();
        var people = vm.People;
        people.Groups.Selected = people.Groups.VisibleNodes.First(n => n.Id == TaxonomyTree.UncategorizedFromPrefix + DemoGameGenerator.FolkMod);
        var before = people.Rows.Count;
        var row = people.Rows.First(r => r.HasSuggestion);
        var target = row.Record.SuggestedCategoryId!;
        Assert.StartsWith("Suggested: ", row.SuggestionText);

        row.ConfirmCommand.Execute(null); Pump();

        Assert.Equal(target, row.Record.CategoryId);
        Assert.Equal(CategoryStatus.Corrected, row.Record.Status);
        Assert.Equal(before - 1, people.Rows.Count);
        Assert.DoesNotContain(row, people.Rows);
        Assert.True(File.Exists(Path.Combine(folder, "corrections.json")));

        var again = new GameSession(new GameSessionOptions { CorrectionsPath = Path.Combine(folder, "corrections.json"), DemoFolder = Path.Combine(TestAppBuilder.Root, "demo"), Cache = new ScanCache(Path.Combine(TestAppBuilder.Root, "cache")) });
        await again.OpenAsync(again.DemoCandidate);
        Assert.Equal(target, again.Find(row.Npc.Key)!.Record.CategoryId);
    }

    [AvaloniaFact]
    public async Task Change_puts_a_person_into_another_group()
    {
        var (_, vm, _) = await OpenDemo();
        var people = vm.People;
        people.Groups.Selected = people.Groups.VisibleNodes.First(n => n.Id == TaxonomyTree.UncategorizedFromPrefix + DemoGameGenerator.FolkMod);
        var row = people.Rows.First();
        row.ChangeCommand.Execute(null);
        Assert.True(people.IsChanging);
        people.ChangeTo = people.LeafOptions.Single(o => o.Id == "townsfolk.farmers");
        people.SaveChangeCommand.Execute(null); Pump();
        Assert.False(people.IsChanging);
        Assert.Equal("townsfolk.farmers", row.Record.CategoryId);
    }

    [AvaloniaFact]
    public async Task Already_dressed_tab_shows_people_dressed_by_the_demo_distribution_files()
    {
        var (window, vm, _) = await OpenDemo();
        var people = vm.People;
        Assert.StartsWith("No rule yet (", people.NotDressedTabText);
        people.SelectedTab = 1; Pump();
        Assert.Matches(@"^Dressed by a rule \(\d+\)$", people.DressedTabText);
        Assert.NotEmpty(people.Rows);
        Assert.All(people.Rows, r => Assert.True(r.Npc.Dress.IsDressedByRule));
        Assert.Contains(people.Rows, r => r.Npc.Dress.Rules.Any(rule => rule.Applies && rule.ProvidingMod == DemoGameGenerator.BanditMod));

        var hunter = people.Rows.First(r => r.Npc.Dress.Rules.Any(rule => rule.Applies && rule.ProvidingMod == DemoGameGenerator.RangerMod));
        var list = Visible<ListBox>(window).Single(l => l.Name == "PeopleList");
        list.SelectedItem = hunter; Pump();
        var detail = people.Detail!;
        Assert.Equal(hunter.Name, detail.Title);
        Assert.Contains(detail.Rules, line => line.Contains("about 60 of 100 times", StringComparison.Ordinal) && line.EndsWith($"from {DemoGameGenerator.RangerMod}", StringComparison.Ordinal));
        Assert.StartsWith("Demo Ranger Outfit", detail.MostLikely);
        Assert.Contains("Game ID (FormID)", detail.Technical);
        var technical = Visible<Expander>(window).Single(e => (string?)e.Header == "Technical details");
        Assert.False(technical.IsExpanded);

        string[] jargon = ["FormID", "EditorID", "OTFT", "keyword", "faction", "LVLN", "_DISTR"];
        var shown = Visible<TextBlock>(window).Where(t => !t.GetVisualAncestors().OfType<Expander>().Any()).Select(t => t.Text ?? "").ToList();
        Assert.DoesNotContain(shown, text => jargon.Any(j => text.Contains(j, StringComparison.OrdinalIgnoreCase)));
    }

    [AvaloniaFact]
    public async Task Search_and_filters_narrow_the_list_after_the_debounce()
    {
        var (_, vm, _) = await OpenDemo();
        var people = vm.People;
        var all = people.Rows.Count;
        var name = people.Rows.First(r => r.Name.Length > 6 && people.Rows.Count(o => o.Name == r.Name) == 1).Name;
        people.SearchText = name;
        Assert.Equal(all, people.Rows.Count); // debounced: nothing happens on the keystroke itself
        people.FlushSearch();
        Assert.All(people.Rows, r => Assert.Contains(name, r.Name, StringComparison.CurrentCultureIgnoreCase));
        Assert.True(people.Rows.Count < all);

        people.ClearFiltersCommand.Execute(null);
        people.SelectedSex = people.SexOptions.Single(o => o.Key == "female");
        Assert.All(people.Rows, r => Assert.Equal(NpcSex.Female, r.Record.Sex));
        people.SelectedShow = people.ShowOptions.Single(o => o.Key == "named");
        Assert.All(people.Rows, r => Assert.True(r.Record.IsUnique));

        people.ClearFiltersCommand.Execute(null);
        var named = people.NamedCharacters.First();
        Assert.Contains(" · from ", named.Label);
        people.SelectedNamed = named;
        Assert.Equal([named.Npc], people.SelectedPeople.Select(r => r.Npc));
        Assert.Equal(named.Npc.Name, people.Detail!.Title);
    }

    [AvaloniaFact]
    public async Task Give_these_people_an_outfit_raises_AssignRequested()
    {
        var (_, vm, _) = await OpenDemo();
        AssignTargets? raised = null;
        vm.People.AssignRequested += (_, t) => raised = t;
        vm.People.Groups.VisibleNodes.First(n => n.Id == "townsfolk.farmers").IsChecked = true;
        vm.People.Groups.Selected = vm.People.Groups.VisibleNodes.First(n => n.Id == "townsfolk.farmers");
        vm.People.AssignCommand.Execute(null);
        Assert.NotNull(raised);
        Assert.Contains("townsfolk.farmers", raised.CategoryIds);
        Assert.Equal(vm.People.Rows.Count, raised.People.Count);
        vm.Dialog.Cancel();

        AssignTargets? outfits = null;
        vm.Outfits.AssignRequested += (_, t) => outfits = t;
        vm.Outfits.Show(vm.Host.Session.Outfits[0].Id);
        vm.Outfits.AssignCommand.Execute(null);
        Assert.Equal([vm.Host.Session.Outfits[0].Id], outfits!.OutfitIds);
        vm.Dialog.Cancel();
    }

    [AvaloniaFact]
    public async Task Outfits_shows_the_women_only_outfit_with_a_word_and_its_warning()
    {
        var (window, vm, _) = await OpenDemo();
        vm.Navigate("outfits"); Pump();
        var outfits = vm.Outfits;
        Assert.Contains(outfits.Mods, m => m.Label == DemoGameGenerator.RangerMod && m.Count == 2);
        var huntress = vm.Host.Session.Outfits.Single(o => o.EditorId == "DemoRangerHuntressOutfit");
        outfits.Show(huntress.Id); Pump();
        var card = outfits.SelectedCard!;
        Assert.Equal("♀ women only", card.SexBadge);
        Assert.True(card.HasWarning);
        Assert.Contains(Visible<TextBlock>(window), t => t.Text == "♀ women only");
        Assert.Equal("Fits: women only", outfits.Detail!.Fits);
        var blocking = outfits.Detail.Notices.First(n => n.Severity == NoticeSeverity.Blocking);
        Assert.Contains("men would be invisible", blocking.Title);
        Assert.Contains(blocking.Actions, a => a.Label == "Leave men out");
        Assert.Contains(Visible<NoticeCard>(window), n => n.Severity == NoticeSeverity.Blocking);

        outfits.SelectedTab = 1; Pump();
        var ranger = outfits.Cards.Single(c => c.Entry.EditorId == "DemoRangerOutfit");
        Assert.Equal("♂♀ men and women", ranger.SexBadge);
        outfits.SelectedCard = ranger;
        Assert.Contains(outfits.Detail!.WhoGetsIt, line => line.StartsWith("Hunters · about 60 of 100 times", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Changed_mods_show_the_banner_and_Check_and_update_clears_it()
    {
        var (window, vm, _) = await OpenDemo();
        Assert.False(vm.ShowChangedBanner);
        var distr = Path.Combine(TestAppBuilder.Root, "demo", "mods", DemoGameGenerator.BanditMod, "DemoBanditArmors_DISTR.ini");
        File.SetLastWriteTimeUtc(distr, DateTime.UtcNow.AddMinutes(5));
        vm.CheckForChanges(); Pump();
        Assert.True(vm.ShowChangedBanner);
        Assert.True(window.FindControl<NoticeCard>("ChangedBanner")!.IsEffectivelyVisible);
        await vm.ScanAsync(); Pump();
        Assert.False(vm.ShowChangedBanner);
        Assert.False(window.FindControl<NoticeCard>("ChangedBanner")!.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task Keyboard_reaches_every_control_on_People_and_Outfits()
    {
        var (window, vm, _) = await OpenDemo();
        foreach (var (page, names) in new[]
        {
            ("people", new[] { "SearchBox", "NamedPicker", "ShowFilter", "SexFilter", "GroupTree", "Tabs", "PeopleList", "AssignButton" }),
            ("outfits", new[] { "SearchBox", "FitsFilter", "ModList", "Tabs", "SelectAllVisible", "CardList", "AssignButton" }),
        })
        {
            vm.Navigate(page); Pump();
            if (page == "people") vm.People.SelectedTab = 1;
            if (page == "outfits") vm.Outfits.SelectedCard = vm.Outfits.Cards[0]; // the button is off until an outfit is chosen
            Pump();
            var view = (Control)Visible<UserControl>(window).First(v => v is PeopleView or OutfitsView);
            var targets = names.Select(n => view.GetVisualDescendants().OfType<Control>().First(c => c.Name == n)).ToList();
            targets[0].Focus(NavigationMethod.Tab); Pump();
            var reached = new HashSet<Control>();
            for (var i = 0; i < 80 && reached.Count < targets.Count; i++)
            {
                if (window.FocusManager?.GetFocusedElement() is Control focused)
                    foreach (var target in targets.Where(t => t == focused || focused.GetVisualAncestors().Contains(t))) reached.Add(target);
                window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None); Pump();
            }
            Assert.Equal(names, targets.Where(reached.Contains).Select(t => t.Name));
        }
    }

    [AvaloniaFact]
    public async Task Every_interactive_control_has_a_name_with_the_demo_open()
    {
        var (window, vm, _) = await OpenDemo();
        vm.People.Groups.Selected = vm.People.Groups.VisibleNodes.First(n => n.Id.StartsWith(TaxonomyTree.UncategorizedFromPrefix, StringComparison.Ordinal));
        foreach (var key in new[] { "people", "outfits", "settings" })
        {
            vm.Navigate(key); Pump();
            if (key == "outfits") { vm.Outfits.Show(vm.Host.Session.Outfits[0].Id); Pump(); }
            var unnamed = window.GetVisualDescendants().OfType<Control>()
                .Where(c => c.IsEffectivelyVisible && c.Focusable && c is Button or ComboBox or TextBox or CheckBox or ListBox or RadioButton or AutoCompleteBox or Avalonia.Controls.Primitives.TabStrip)
                .Where(c => string.IsNullOrWhiteSpace(Avalonia.Automation.AutomationProperties.GetName(c)) && c is not Button { Content: string })
                .Where(c => !c.GetVisualAncestors().Any(a => a is AutoCompleteBox or ComboBox))
                .Select(c => $"{key}: {c.GetType().Name} {c.Name}").ToList();
            Assert.Empty(unnamed);
        }
    }

    [AvaloniaFact]
    public async Task Outfits_can_be_ticked_and_only_the_chosen_ones_are_given()
    {
        var (window, vm, _) = await OpenDemo();
        vm.Navigate("outfits"); Pump();
        var page = vm.Outfits;
        AssignTargets? raised = null;
        page.AssignRequested += (_, t) => raised = t;

        // Nothing chosen: the button is off and a hint says what to do (it no longer sends every visible outfit).
        page.SelectedCard = null; Pump();
        Assert.False(page.CanAssign);
        Assert.False(page.AssignCommand.CanExecute(null));
        Assert.False(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AssignButton").IsEffectivelyEnabled);
        await page.PrimaryAsync();
        Assert.Null(raised);

        // Tick two cards: both are sent, the selection doesn't matter.
        page.Cards[0].IsChecked = true; page.Cards[1].IsChecked = true;
        page.SelectedCard = page.Cards[2]; Pump();
        Assert.Equal("Give these outfits to people… ▸", page.PrimaryActionText);
        page.AssignCommand.Execute(null);
        Assert.Equal([page.Cards[0].Entry.Id, page.Cards[1].Entry.Id], raised!.OutfitIds);

        // Select all visible ticks every card shown; Clear unticks; then only the selected card is sent.
        page.SelectAllVisibleCommand.Execute(null);
        Assert.All(page.Cards, c => Assert.True(c.IsChecked));
        Assert.Equal(page.Cards.Count, page.CheckedCount);
        page.ClearChosenCommand.Execute(null);
        Assert.Equal(0, page.CheckedCount);
        page.AssignCommand.Execute(null);
        Assert.Equal([page.Cards[2].Entry.Id], raised!.OutfitIds);
        Assert.Equal("Give this outfit to people… ▸", page.PrimaryActionText);
    }

    [AvaloniaFact]
    public async Task At_150_percent_the_sub_tabs_stay_on_one_row_and_the_detail_panel_grows()
    {
        var (window, vm, _) = await OpenDemo();
        vm.Navigate("people"); Pump();
        double DetailWidth() => window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AssignButton" && b.IsEffectivelyVisible)
            .GetVisualAncestors().OfType<Card>().First().Bounds.Width;
        var normal = DetailWidth();
        try
        {
            Themes.FontScale.Apply(Avalonia.Application.Current, 1.5); Pump(); Pump();
            Assert.True(DetailWidth() > normal);
            var tabs = window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.TabStripItem>().Where(t => t.IsEffectivelyVisible).ToList();
            Assert.Equal(2, tabs.Count);
            Assert.Equal(tabs[0].Bounds.Y, tabs[1].Bounds.Y); // one row, not wrapped
            // Rows carry only the one-click ✓; "Change" lives in the panel on the right.
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "PeopleList").GetVisualDescendants().OfType<Button>(),
                b => b.Content as string == "Change");
        }
        finally { Themes.FontScale.Apply(Avalonia.Application.Current, 1.0); Pump(); }
    }
}
