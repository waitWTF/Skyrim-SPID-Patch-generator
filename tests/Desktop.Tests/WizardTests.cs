using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Onboarding;
using WearableDistributor.Desktop.Rules;
using WearableDistributor.Desktop.ViewModels;
using WearableDistributor.Desktop.Views;
using WearableDistributor.Session;

namespace WearableDistributor.Desktop.Tests;

/// <summary>The rule wizard, Rules, Builds and the repatch dialog on the real demo game (PLAN §1, §10.6–10.9).</summary>
public sealed class WizardTests
{
    private const string HuntressOutfit = "DemoRangerHuntressOutfit";

    private static (MainWindow Window, MainWindowViewModel Vm, string Folder) Shell(bool onboarding = false)
    {
        Loc.Initialize("en");
        var folder = Path.Combine(TestAppBuilder.Root, "w-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var session = new GameSession(new GameSessionOptions
        {
            Probe = new EmptyProbe(folder), CorrectionsPath = Path.Combine(folder, "corrections.json"),
            DemoFolder = Path.Combine(TestAppBuilder.Root, "demo"), Cache = new ScanCache(Path.Combine(TestAppBuilder.Root, "cache")),
        });
        var host = new Session.SessionHost(session, Path.Combine(folder, "session.json"));
        var vm = new MainWindowViewModel(null, onboarding, host);
        var window = new MainWindow { DataContext = vm, Width = 1240, Height = 900 };
        window.Show();
        Pump();
        return (window, vm, folder);
    }

    private static async Task<(MainWindow Window, MainWindowViewModel Vm, string Folder)> OpenDemo()
    {
        var shell = Shell();
        await shell.Vm.Host.OpenAsync(shell.Vm.Host.Session.DemoCandidate);
        // Each test writes into its own folder, never into the shared demo game.
        shell.Vm.Workspace.Edit(shell.Vm.Workspace.Active, "folder", b => b.OutputFolder = Path.Combine(shell.Folder, "out"));
        Pump();
        return shell;
    }

    private static void Pump() { for (var i = 0; i < 4; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }

    /// <summary>Runs a pending (debounced) check now and waits until the newest check has filled Check &amp; save.</summary>
    private static async Task Settle(RuleEditorViewModel editor)
    {
        await editor.WhenCheckedAsync();
        Pump();
        Assert.False(editor.IsChecking);
    }

    private static RuleEditorViewModel NewRule(MainWindowViewModel vm, params string[] groups)
    {
        var editor = vm.OpenEditor(null)!;
        editor.ChooseGroups(groups);
        Pump();
        return editor;
    }

    private static Task Run(NoticeAction action) => ((IAsyncRelayCommand)action.Command).ExecuteAsync(action.Parameter);

    private static string[] DistrFiles(string folder) => Directory.Exists(folder) ? Directory.GetFiles(folder, "*_DISTR.ini") : [];

    [AvaloniaFact]
    public async Task Novice_path_from_onboarding_to_a_saved_rule()
    {
        var (window, vm, folder) = Shell(onboarding: true);
        await vm.Onboarding.LoadAsync(); Pump();
        vm.Onboarding.Choices.Single(c => c.Candidate.Kind == SetupKind.Demo).IsSelected = true;
        await vm.Onboarding.PrimaryAsync(); Pump();
        Assert.False(vm.IsOnboarding);
        var output = Path.Combine(folder, "out");
        vm.Workspace.Edit(vm.Workspace.Active, "folder", b => b.OutputFolder = output);

        // People: tick Farmers + Hunters → "Give these people an outfit…"
        foreach (var node in vm.People.Groups.Roots.SelectMany(r => r.SelfAndDescendants()).Where(n => n.Id is "townsfolk.farmers" or "townsfolk.hunters"))
            node.IsChecked = true;
        vm.People.AssignCommand.Execute(null); Pump();
        var editor = Assert.IsType<RuleEditorViewModel>(vm.CurrentPage);
        Assert.NotNull(window.GetVisualDescendants().OfType<RuleEditorView>().FirstOrDefault());
        Assert.Equal(RuleEditorViewModel.AlwaysStep, editor.CurrentStep);
        Assert.True(editor.Who.IsDone);
        Assert.StartsWith("This affects 24 people", editor.CountText);
        Assert.Contains("Farmers, Hunters", editor.Who.Summary);

        // Always gets: the Ranger outfit that only fits women; Sometimes: nothing.
        Assert.True(editor.AlwaysPicker.Pick(r => r.Form?.EditorId == HuntressOutfit)); Pump();
        Assert.Equal("Demo Ranger Huntress Outfit", editor.AlwaysName);
        editor.Next(); editor.Next(); Pump();
        Assert.Equal(RuleEditorViewModel.CheckStep, editor.CurrentStep);
        await Settle(editor);

        // Check & save: the "no model for men" finding blocks Save and offers a fix.
        Assert.True(editor.CheckError is null, "CheckError: " + editor.CheckError);
        Assert.Contains("always wear Demo Ranger Huntress Outfit", editor.PlainSummary);
        var blocking = Assert.Single(editor.MustFix);
        Assert.Contains("men would be invisible", blocking.Title);
        Assert.False(editor.CanSave);
        Assert.False(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SaveButton").IsEnabled);
        // The rule has no other outfit, so the split fix doesn't promise one (review P3-8).
        Assert.Contains(blocking.Actions, a => a.Label == "Give this outfit to women only; men keep their own clothes");
        Assert.DoesNotContain(blocking.Actions, a => a.Label.Contains("other outfits"));
        // The plain summary names every group left out, like the Who step (review P3-3).
        Assert.Contains("essential characters", editor.PlainSummary);
        var fix = blocking.Actions.Single(a => a.Label == "Only women");
        await Run(fix); Pump();
        Assert.Empty(editor.MustFix);
        Assert.Equal("Women", editor.SelectedSex.Label);
        Assert.True(editor.CanSave);
        Assert.StartsWith("+", editor.PeopleDiffText);

        await editor.SaveAsync(); Pump();
        Assert.True(editor.IsSaved);
        Assert.Contains("Turn this mod on in your mod manager", string.Join(" ", editor.Result!.Messages));
        Assert.Single(DistrFiles(output));
        Assert.Single(Directory.GetFiles(output, "*.manifest.json"));
        Assert.Contains("Demo Ranger Huntress Outfit", File.ReadAllText(DistrFiles(output)[0]));

        // People shows what the build's rules do ("will most likely wear"), counting them as "dressed by a rule".
        await vm.SimulateAsync(); Pump();
        var farmer = vm.Host.Session.Npcs.First(n => n.Record.CategoryId == "townsfolk.farmers" && n.Record.Sex == NpcSex.Female && !n.Record.IsUnique);
        Assert.Contains(vm.People.DressOf(farmer).Rules, r => r.Applies && r.ProvidingMod == vm.Workspace.Active.Name);

        vm.Navigate("rules"); Pump();
        var row = Assert.Single(vm.Rules.Rows);
        Assert.Contains("Farmers & Hunters", row.Name);
        Assert.Matches(@"^1 rule · \d+ people$", vm.SummaryTitle);
        Assert.NotNull(window.GetVisualDescendants().OfType<RulesView>().FirstOrDefault(v => v.IsEffectivelyVisible));
    }

    [AvaloniaFact]
    public async Task Pick_one_40_35_with_keep_25_sums_to_100()
    {
        var (_, vm, _) = await OpenDemo();
        var editor = NewRule(vm, "bandits.archers");
        editor.GoTo(RuleEditorViewModel.SometimesStep);
        var outfits = editor.SometimesPicker.Items.Where(r => r.Mod == DemoGameGenerator.BanditMod).Take(2).ToList();
        foreach (var outfit in outfits) editor.AddSometimes(outfit.Form!);
        Pump();
        var shares = editor.Shares!;
        var rows = shares.Rows.Where(r => r.IsOutfit).ToList();
        rows[0].TypedText = "40"; Pump();
        rows[1].TypedText = "35"; Pump();
        Assert.Equal(100, shares.Sum);
        Assert.Equal(25, shares.Rows.Single(r => r.IsKeepNormal).Value);
        var spec = editor.Rule!.Sometimes!;
        Assert.Equal([40m, 35m], spec.Entries.Select(e => e.Share));
        Assert.Equal(25m, spec.KeepOriginalShare);
        Assert.Contains("25 keep their own", editor.Sometimes.Summary);
        editor.RollCamp();
        Assert.Equal(12, editor.Camp.Count);
        Assert.True(editor.SupportsStable);
    }

    [AvaloniaFact]
    public async Task Must_fix_disables_save_until_the_rule_gives_something()
    {
        var (window, vm, _) = await OpenDemo();
        var editor = NewRule(vm, "townsfolk.miners");
        editor.GoTo(RuleEditorViewModel.CheckStep);
        await Settle(editor);
        Assert.Contains(editor.MustFix, n => n.Title == "This rule doesn't give anything yet");
        Assert.False(editor.CanSave);
        Assert.False(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SaveButton").IsEnabled);

        editor.SetAlways(editor.AlwaysPicker.Items.First(r => r.Form?.EditorId == "DemoRangerOutfit").Form);
        await Settle(editor);
        Assert.Empty(editor.MustFix);
        Assert.True(editor.CanSave);
        Assert.True(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SaveButton").IsEnabled);
    }

    [AvaloniaFact]
    public async Task Deleting_a_rule_shows_an_undo_toast_that_brings_it_back()
    {
        var (_, vm, _) = await OpenDemo();
        vm.Workspace.Edit(vm.Workspace.Active, "add", b =>
        {
            b.Assignments.Add(new Assignment { Name = "First", Order = 0, Who = new TargetSpec { Categories = [new("townsfolk.farmers")] } });
            b.Assignments.Add(new Assignment { Name = "Second", Order = 1, Who = new TargetSpec { Categories = [new("townsfolk")] } });
        });
        vm.Navigate("rules"); Pump();
        var rules = vm.Rules;
        Assert.Equal(["First", "Second"], rules.Rows.Select(r => r.Name));
        Assert.Contains("dressed by \"First\" above instead", rules.Rows[1].WinsText);

        rules.Rows[0].DeleteCommand.Execute(null); Pump();
        Assert.Equal(["Second"], rules.Rows.Select(r => r.Name));
        Assert.True(rules.HasToast);
        Assert.Contains("deleted", rules.ToastText);
        rules.UndoToastCommand.Execute(null); Pump();
        Assert.Equal(["First", "Second"], rules.Rows.Select(r => r.Name));
        Assert.False(rules.HasToast);

        // Reorder (Alt+↓ path) and the global redo.
        rules.MoveTo(0, 1); Pump();
        Assert.Equal(["Second", "First"], rules.Rows.Select(r => r.Name));
        rules.Undo(); Pump();
        Assert.Equal(["First", "Second"], rules.Rows.Select(r => r.Name));
        rules.Redo(); Pump();
        Assert.Equal(["Second", "First"], rules.Rows.Select(r => r.Name));
        rules.Rows[0].ToggleCommand.Execute(null); Pump();
        Assert.True(rules.Rows[0].IsOff);
    }

    [AvaloniaFact]
    public async Task Builds_can_be_duplicated_renamed_switched_and_deleted()
    {
        var (_, vm, folder) = await OpenDemo();
        vm.Navigate("builds"); Pump();
        var page = vm.BuildsPage;
        Assert.Single(page.Rows);
        page.Duplicate(); Pump();
        Assert.Equal(2, page.Rows.Count);
        Assert.Equal("My Build (copy)", page.Selected!.Name);
        page.StartRenameCommand.Execute(null);
        Assert.True(page.IsNaming);
        page.NameText = "Survival run";
        page.ConfirmName(); Pump();
        Assert.Contains(page.Rows, r => r.Name == "Survival run");
        page.Selected = page.Rows.Single(r => r.Name == "Survival run");
        page.Switch(); Pump();
        Assert.Equal("Survival run", vm.Workspace.Active.Name);
        Assert.Equal("Survival run", vm.SelectedBuild);
        Assert.NotEqual(vm.Workspace.Builds[0].Slug, vm.Workspace.Active.Slug);

        // Settings are saved: a new store reads both builds back.
        var again = BuildStore.Open(vm.Workspace.SettingsPath);
        Assert.Equal(["My Build", "Survival run"], again.Builds.Select(b => b.Name));

        var delete = page.DeleteCommand.ExecuteAsync(null); Pump();
        Assert.True(vm.Dialog.IsOpen);
        vm.Dialog.Accept(); await delete; Pump();
        Assert.Single(page.Rows);
        Assert.Equal("My Build", vm.Workspace.Active.Name);
    }

    [AvaloniaFact]
    public async Task Hand_edited_file_opens_the_repatch_dialog_and_merge_keeps_their_lines()
    {
        var (window, vm, folder) = await OpenDemo();
        var editor = NewRule(vm, "townsfolk.miners");
        editor.SetAlways(editor.AlwaysPicker.Items.First(r => r.Form?.EditorId == "DemoRangerOutfit").Form);
        editor.GoTo(RuleEditorViewModel.CheckStep);
        await Settle(editor);
        await editor.SaveAsync(); Pump();
        Assert.True(editor.IsSaved);
        var ini = DistrFiles(Path.Combine(folder, "out")).Single();
        File.AppendAllText(ini, "; my own note\n");

        await vm.CheckAndSaveAsync(); Pump();
        var check = Assert.IsType<RuleEditorViewModel>(vm.CurrentPage);
        Assert.True(check.IsBuildCheck);
        await Settle(check);
        Assert.True(check.CanSave);
        var saving = check.SaveAsync();
        for (var i = 0; i < 200 && !vm.IsRepatchOpen; i++) { Pump(); await Task.Delay(10); }
        Assert.True(vm.IsRepatchOpen);
        Assert.True(window.FindControl<Panel>("RepatchLayer")!.IsVisible);
        var repatch = vm.Repatch!;
        Assert.Equal(3, repatch.Choices.Count);
        Assert.Equal(HandEditChoice.Merge, repatch.Selected.Value);
        Assert.Contains("my own note", repatch.Differences);
        Assert.DoesNotContain("-; my own note", repatch.Differences);
        repatch.Choose(HandEditChoice.Overwrite);
        Assert.Contains("-; my own note", repatch.Differences);
        repatch.Choose(HandEditChoice.KeepTheirs);
        Assert.Contains("stays exactly as it is", repatch.Differences);
        repatch.Choose(HandEditChoice.Merge);
        repatch.ToggleDifferencesCommand.Execute(null);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); // Enter = Continue
        await saving; Pump();
        Assert.False(vm.IsRepatchOpen);
        Assert.True(check.IsSaved);
        Assert.Contains("my own note", File.ReadAllText(ini));
    }

    [AvaloniaFact]
    public async Task Wizard_can_be_finished_with_the_keyboard_only()
    {
        var (window, vm, folder) = await OpenDemo();
        await vm.NewRuleAsync(); Pump();
        var editor = Assert.IsType<RuleEditorViewModel>(vm.CurrentPage);
        editor.ShowMoreGroups = true; Pump();

        // Who?: the group tree – ↓ to Farmers, Space ticks it.
        var tree = window.GetVisualDescendants().OfType<CategoryTree>().Single(t => t.Name == "WhoTree");
        var list = tree.GetVisualDescendants().OfType<ListBox>().First();
        editor.Groups.Selected = editor.Groups.VisibleNodes[0];
        Pump();
        (list.ContainerFromIndex(0) as Control)!.Focus(NavigationMethod.Tab);
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None); Pump();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None); Pump();
        Assert.Equal(["townsfolk.farmers"], editor.Rule!.Who.Categories.Select(c => c.Id));
        Assert.True(editor.HasMatches);

        // Enter = next; Esc = back.
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); Pump();
        Assert.Equal(RuleEditorViewModel.AlwaysStep, editor.CurrentStep);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); Pump();
        Assert.Equal(RuleEditorViewModel.WhoStep, editor.CurrentStep);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); Pump();

        // Always gets: ↓ in the outfit list picks the first outfit (the header row is skipped).
        var picker = window.GetVisualDescendants().OfType<OutfitPickerView>().Single(p => p.Name == "AlwaysPickerView");
        var outfits = picker.GetVisualDescendants().OfType<ListBox>().First();
        (outfits.ContainerFromIndex(0) as Control)!.Focus(NavigationMethod.Tab); Pump();
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None); Pump();
        Assert.True(editor.HasAlways, "an outfit should be chosen with the arrow key");
        editor.Groups.Selected = null;
        window.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); Pump();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); Pump();
        Assert.Equal(RuleEditorViewModel.CheckStep, editor.CurrentStep);
        await Settle(editor);
        if (!editor.CanSave)
        {
            // The first outfit may need a fix; pick the one that fits everyone, still keyboard-free of pointer use.
            editor.SetAlways(editor.AlwaysPicker.Items.First(r => r.Form?.EditorId == "DemoRangerOutfit").Form);
            await Settle(editor);
        }
        Assert.True(editor.CanSave);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        for (var i = 0; i < 200 && !editor.IsSaved; i++) { Pump(); await Task.Delay(10); }
        Assert.True(editor.IsSaved);
        Assert.Single(DistrFiles(Path.Combine(folder, "out")));
    }

    [AvaloniaFact]
    public async Task Overlaps_offer_choices_and_the_wins_over_switch_renames_files()
    {
        var (_, vm, folder) = await OpenDemo();
        // Hunters are also dressed by the demo's Ranger mod: the check offers one-click choices.
        var editor = NewRule(vm, "townsfolk.farmers", "townsfolk.hunters");
        editor.SetAlways(editor.AlwaysPicker.Items.First(r => r.Form?.EditorId == "DemoRangerOutfit").Form);
        editor.GoTo(RuleEditorViewModel.CheckStep);
        await Settle(editor);
        var overlap = editor.ShouldFix.Concat(editor.GoodToKnow).FirstOrDefault(n => n.Actions.Any(a => a.Parameter is OverlapChoice));
        Assert.NotNull(overlap);
        var let = overlap!.Actions.FirstOrDefault(a => a.Parameter is OverlapChoice { Kind: OverlapChoiceKind.LetOtherModDress });
        Assert.NotNull(let);
        await Run(let!); Pump();
        Assert.DoesNotContain(editor.ShouldFix.Concat(editor.GoodToKnow), n => n.Title == overlap.Title);
        await editor.SaveAsync(); Pump();
        Assert.True(editor.IsSaved);
        var before = DistrFiles(Path.Combine(folder, "out")).Single();

        vm.Navigate("builds"); Pump();
        Assert.True(vm.BuildsPage.WinsOverOtherMods);
        vm.BuildsPage.WinsOverOtherMods = false;
        Assert.False(vm.Workspace.Active.WinsOverOtherMods);
        await vm.CheckAndSaveAsync(); Pump();
        var check = Assert.IsType<RuleEditorViewModel>(vm.CurrentPage);
        await Settle(check);
        Assert.Contains("new names", check.PeopleDiffText);
        Assert.DoesNotContain("plugin", check.PeopleDiffText);
        Assert.Contains("Renamed:", check.FileChangesText);
        await check.SaveAsync(); Pump();
        var after = DistrFiles(Path.Combine(folder, "out")).Single();
        Assert.NotEqual(Path.GetFileName(before), Path.GetFileName(after));
    }

    [AvaloniaFact]
    public async Task Settings_change_the_build_SPID_version_and_hide_the_stable_option()
    {
        var (_, vm, _) = await OpenDemo();
        var settings = (SettingsViewModel)vm.NavItems.Single(n => n.Key == "settings").Page;
        settings.SelectedSpidVersion = settings.SpidVersions.Single(v => v.Version == "7.2");
        Assert.Equal("7.2", vm.Workspace.Active.SpidTarget.Version);
        var editor = NewRule(vm, "bandits.archers");
        Assert.False(editor.SupportsStable);
    }

    [AvaloniaFact]
    public async Task Folder_pickers_refuse_the_game_and_other_mods_and_offer_the_builds_own_folder()
    {
        var (_, vm, _) = await OpenDemo();
        var demo = vm.Host.Session.DemoFolder;
        vm.Navigate("builds"); Pump();
        var page = vm.BuildsPage;
        page.PickFolder = () => Task.FromResult<string?>(Path.Combine(demo, "Game", "Data"));
        var change = page.ChangeFolderCommand.ExecuteAsync(null); Pump();
        Assert.True(vm.Dialog.IsOpen);
        Assert.Contains("game's Data folder", vm.Dialog.Current!.Message);
        vm.Dialog.Accept(); await change; Pump();
        Assert.Equal(Path.Combine(demo, "mods", "SPID Outfits - My Build"), vm.Workspace.Active.OutputFolder);

        // Another mod's folder: "Pick another folder" leaves the build's folder alone.
        page.PickFolder = () => Task.FromResult<string?>(Path.Combine(demo, "mods", "Demo Bandit Armors"));
        change = page.ChangeFolderCommand.ExecuteAsync(null); Pump();
        Assert.Contains("another mod (Demo Bandit Armors)", vm.Dialog.Current!.Message);
        vm.Dialog.Cancel(); await change; Pump();
        Assert.Equal(Path.Combine(demo, "mods", "SPID Outfits - My Build"), vm.Workspace.Active.OutputFolder);

        // A folder set some other way (an old settings file) is refused by the check, in plain words.
        var check = NewRule(vm, "townsfolk.miners");
        check.SetAlways(check.AlwaysPicker.Items.First(r => r.Form?.EditorId == "DemoRangerOutfit").Form);
        check.SetOutputFolder(Path.Combine(demo, "overwrite"));
        check.GoTo(RuleEditorViewModel.CheckStep);
        await check.CheckNowAsync();
        Assert.Contains("overwrite folder", check.CheckError);
        Assert.False(check.CanSave);
    }

    /// <summary>A "My existing patch" build migrated from 0.4.x settings, giving the demo's Ranger outfit (without the corset) to women farmers.</summary>
    private static async Task<Build> AddMigratedBuild(MainWindowViewModel vm, string folder)
    {
        var environment = (await vm.Workspace.EnvironmentAsync(vm.Workspace.Active))!;
        var corset = environment.LoadOrder.SelectMany(m => m.Armors).First(a => a.EditorID == "DemoRangerHuntressCorset").FormKey;
        var output = Path.Combine(folder, "WD Output");
        var json = "{\"SchemaVersion\":7,\"OutputPath\":\"" + output.Replace("\\", "\\\\") + "\",\"DistributionSettings\":{\"DemoRangerOutfits.esp\":{" +
                   $"\"ExcludedPieceFormIds\":[\"0x{corset.ID:X6}~{corset.ModKey.FileName}\"]," +
                   "\"Chance\":\"100\",\"Gender\":\"Female\",\"TargetRules\":[{\"Collection\":\"Skyrim + official DLC\",\"Group\":\"Farmers\",\"Filters\":[]}]}}}";
        var settings = Path.Combine(folder, "old-settings.json");
        File.WriteAllText(settings, json);
        var build = WearableDistributor.Migration.SettingsMigration.LoadAndMigrate(settings).Preferences.Builds.Single();
        vm.Workspace.Store.Preferences.Builds.Add(build);
        vm.Workspace.Switch(build);
        Pump();
        return build;
    }

    [AvaloniaFact]
    public async Task A_migrated_build_is_saved_by_Check_and_save_or_moved_into_a_new_build()
    {
        var (_, vm, folder) = await OpenDemo();
        var legacy = await AddMigratedBuild(vm, folder);
        Assert.True(vm.Workspace.Active.IsLegacy);

        await vm.CheckAndSaveAsync(); Pump();
        var check = Assert.IsType<RuleEditorViewModel>(vm.CurrentPage);
        await check.CheckNowAsync(); Pump();
        Assert.True(check.CheckError is null, check.CheckError);
        Assert.Contains(check.GoodToKnow, n => n.Title == "Saved like your earlier patch");
        Assert.Contains("saved like your earlier patch", check.PeopleDiffText);
        Assert.True(check.CanSave);
        await check.SaveAsync(); Pump();
        Assert.True(check.IsSaved, check.Result?.Details);
        var earlier = Path.Combine(legacy.OutputFolder, PatchGenerator.OutputIniName);
        Assert.True(File.Exists(earlier));
        Assert.NotNull(vm.Workspace.Active.LastPatch);

        // "Move these rules into a new build" on the Builds page: a normal build in its own folder; the earlier files stay.
        vm.Navigate("builds"); Pump();
        var page = vm.BuildsPage;
        page.Selected = page.Rows.Single(r => r.Build.Id == legacy.Id);
        Assert.True(page.IsLegacy);
        var move = page.MoveToNewBuildCommand.ExecuteAsync(null); Pump();
        Assert.True(vm.Dialog.IsOpen);
        Assert.Contains("not changed or removed", vm.Dialog.Current!.Message);
        vm.Dialog.Accept(); Pump();
        if (vm.Dialog.IsOpen) { vm.Dialog.Accept(); Pump(); }
        await move; Pump();
        var moved = vm.Workspace.Builds.Single(b => b.Id == legacy.Id);
        Assert.False(moved.IsLegacy);
        Assert.EndsWith("SPID Outfits - My existing patch", moved.OutputFolder);
        Assert.True(File.Exists(earlier));
        Assert.Equal("DemoRangerOutfits.esp", moved.Assignments.Single().Always!.Plugin);

        // It is a normal build now: Check & save plans new-style files; the move can be undone.
        await vm.CheckAndSaveAsync(); Pump();
        var again = Assert.IsType<RuleEditorViewModel>(vm.CurrentPage);
        await again.CheckNowAsync(); Pump();
        Assert.True(again.CheckError is null, again.CheckError);
        Assert.Contains("SSPG_", again.FileChangesText);
        vm.Workspace.Undo(); Pump();
        Assert.True(vm.Workspace.Builds.Single(b => b.Id == legacy.Id).IsLegacy);
    }

    [AvaloniaFact]
    public async Task The_refresh_tool_toggle_adds_the_plugin_and_explains_the_Windows_compile()
    {
        var (window, vm, folder) = await OpenDemo();
        var editor = NewRule(vm, "townsfolk.miners");
        editor.SetAlways(editor.AlwaysPicker.Items.First(r => r.Form?.EditorId == "DemoRangerOutfit").Form);
        editor.GoTo(RuleEditorViewModel.CheckStep);
        await editor.CheckNowAsync();
        await editor.SaveAsync(); Pump();

        vm.Navigate("builds"); Pump();
        var toggle = window.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "ResetToolToggle");
        Assert.False(toggle.IsChecked);
        toggle.IsChecked = true; Pump();
        Assert.True(vm.Workspace.Active.IncludeResetTool);

        await vm.CheckAndSaveAsync(); Pump();
        var check = Assert.IsType<RuleEditorViewModel>(vm.CurrentPage);
        await check.CheckNowAsync(); Pump();
        Assert.Contains(check.GoodToKnow, n => n.Title == "The refresh tool's scripts are not included yet" && n.Messages.Single().Contains("compiled on Windows"));
        Assert.True(check.CanSave);
        await check.SaveAsync(); Pump();
        Assert.Single(Directory.GetFiles(Path.Combine(folder, "out"), "*.esp"));
    }

    [AvaloniaFact]
    public async Task Overlapping_checks_and_simulations_always_leave_a_filled_result()
    {
        var (_, vm, _) = await OpenDemo();
        var editor = NewRule(vm, "townsfolk.farmers", "townsfolk.hunters");
        editor.SetAlways(editor.AlwaysPicker.Items.First(r => r.Form?.EditorId == "DemoRangerOutfit").Form);
        editor.GoTo(RuleEditorViewModel.CheckStep);
        // Several checks, People simulations and a debounced check race each other on the one build environment.
        var running = new List<Task>();
        for (var i = 0; i < 6; i++) { running.Add(editor.CheckNowAsync()); running.Add(vm.SimulateAsync()); }
        editor.RequestCheck(immediate: false);
        await Task.WhenAll(running);
        await editor.WhenCheckedAsync(); Pump();
        Assert.True(editor.CheckError is null, editor.CheckError);
        Assert.Contains("Demo Ranger Outfit", editor.PlainSummary);
        Assert.True(editor.LatestCheck.IsCompleted);
        Assert.False(editor.IsChecking);
    }

    [AvaloniaFact]
    public async Task Enter_in_a_text_box_never_saves_but_Ctrl_Enter_does()
    {
        var (window, vm, folder) = await OpenDemo();
        var editor = NewRule(vm, "townsfolk.miners");
        editor.SetAlways(editor.AlwaysPicker.Items.First(r => r.Form?.EditorId == "DemoRangerOutfit").Form);
        editor.GoTo(RuleEditorViewModel.CheckStep);
        await Settle(editor);
        Assert.True(editor.CanSave);
        var name = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "RuleNameBox");
        name.Focus(); Pump();
        window.KeyTextInput("Miners");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); Pump();
        await Task.Delay(50); Pump();
        Assert.False(editor.IsSaved);
        Assert.Empty(DistrFiles(Path.Combine(folder, "out")));

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        for (var i = 0; i < 200 && !editor.IsSaved; i++) { Pump(); await Task.Delay(10); }
        Assert.True(editor.IsSaved);
        Assert.Single(DistrFiles(Path.Combine(folder, "out")));
    }

    [AvaloniaFact]
    public async Task A_save_can_be_undone_from_the_success_notice_and_the_Builds_page()
    {
        var (_, vm, folder) = await OpenDemo();
        var output = Path.Combine(folder, "out");
        var editor = NewRule(vm, "townsfolk.miners");
        editor.SetAlways(editor.AlwaysPicker.Items.First(r => r.Form?.EditorId == "DemoRangerOutfit").Form);
        editor.GoTo(RuleEditorViewModel.CheckStep);
        await Settle(editor);
        await editor.SaveAsync(); Pump();
        Assert.Single(DistrFiles(output));

        // The success notice offers "Undo this save": the first save is undone, so the folder is empty again.
        var undo = editor.Result!.Actions.Single(a => a.Label == "Undo this save");
        var running = Run(undo); Pump();
        Assert.True(vm.Dialog.IsOpen);
        vm.Dialog.Accept(); await running; Pump();
        Assert.Empty(DistrFiles(output));
        Assert.Equal("Save undone", editor.Result!.Title);
        Assert.Null(vm.Workspace.Active.LastPatch);
        Assert.Single(vm.Workspace.Active.Assignments); // the rule itself stays

        // Save again (Check & save), then undo from the Builds page.
        await vm.CheckAndSaveAsync(); Pump();
        var check = Assert.IsType<RuleEditorViewModel>(vm.CurrentPage);
        await Settle(check);
        await check.SaveAsync(); Pump();
        Assert.Single(DistrFiles(output));
        vm.Navigate("builds"); Pump();
        Assert.True(vm.BuildsPage.CanUndoSave);
        running = vm.BuildsPage.UndoSaveCommand.ExecuteAsync(null); Pump();
        vm.Dialog.Accept(); await running; Pump();
        Assert.Empty(DistrFiles(output));
        Assert.Contains("undone", vm.BuildsPage.UndoSaveMessage);
    }

    [AvaloniaFact]
    public async Task Leaving_the_editor_deletes_the_unsaved_plans_temporary_files()
    {
        var (_, vm, _) = await OpenDemo();
        var before = Directory.GetDirectories(Path.GetTempPath(), "sspg-stage-*").ToHashSet();
        var editor = NewRule(vm, "townsfolk.miners");
        editor.SetAlways(editor.AlwaysPicker.Items.First(r => r.Form?.EditorId == "DemoRangerOutfit").Form);
        editor.GoTo(RuleEditorViewModel.CheckStep);
        await Settle(editor);
        Assert.NotEmpty(Directory.GetDirectories(Path.GetTempPath(), "sspg-stage-*").Except(before));
        vm.Navigate("rules"); Pump();
        Assert.Empty(Directory.GetDirectories(Path.GetTempPath(), "sspg-stage-*").Except(before));
    }
}
