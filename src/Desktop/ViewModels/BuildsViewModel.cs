using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WearableDistributor.Builds;
using WearableDistributor.Desktop.Controls;
using WearableDistributor.Desktop.Dialogs;
using WearableDistributor.Desktop.Rules;

namespace WearableDistributor.Desktop.ViewModels;

/// <summary>One build in the list: name, folder, MO2 profile, rule count, last save and "your mods changed since".</summary>
public sealed class BuildRow(Build build, bool isActive, bool needsUpdate)
{
    public Build Build { get; } = build;
    public bool IsActive { get; } = isActive;
    public string Name => Build.Name;
    public string Marker => IsActive ? "●" : "○";
    public string ActiveText => IsActive ? Loc.T("in use") : "";
    public string FolderText => Build.OutputFolder.Length == 0 ? Loc.T("No folder chosen yet") : Loc.F($"Saves to {Build.OutputFolder}");
    public string ProfileText => Build.Mo2ProfileLink is { Profile.Length: > 0 } link ? Loc.F($"Mod manager profile {link.Profile}") : Loc.T("(no profile)");
    public string DetailText
    {
        get
        {
            var rules = Build.Assignments.Count == 1 ? Loc.T("1 rule") : Loc.F($"{Build.Assignments.Count} rules");
            var saved = Build.LastPatch?.GeneratedAtUtc is { } at ? Loc.F($"last saved {Ago(at)}") : Loc.T("not saved yet");
            return $"{rules} · {saved}";
        }
    }
    public bool NeedsUpdate { get; } = needsUpdate;
    public string UpdateText => Loc.T("⚠ Your mods changed since this build was saved.");
    public string AccessibleName => $"{Name}, {(IsActive ? Loc.T("in use") + ", " : "")}{DetailText}{(NeedsUpdate ? ", " + UpdateText : "")}";

    private static string Ago(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        return span.TotalMinutes < 2 ? Loc.T("just now") : span.TotalHours < 1 ? Loc.F($"{(int)span.TotalMinutes} minutes ago")
            : span.TotalDays < 1 ? Loc.F($"{(int)span.TotalHours} hours ago") : Loc.F($"{(int)span.TotalDays} days ago");
    }
}

/// <summary>A build the "who wins" box can choose.</summary>
public sealed record BuildChoice(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// Builds (PLAN §10.8): one build = one mod folder. New / Switch / Duplicate / Rename / Export… / Import… / Delete
/// (confirmed), the output folder, the MO2 profile link, which build wins over the others, and "Update" when the
/// mods changed since the last save.
/// </summary>
public sealed partial class BuildsViewModel : PageViewModel
{
    private readonly BuildWorkspace workspace;
    private readonly IShellActions shell;
    private readonly IAppDialog dialog;
    private bool refreshing;

    public BuildsViewModel(IShellActions shell, BuildWorkspace workspace, IAppDialog dialog)
        : base(Loc.T("Builds"), Loc.T("A build is a saved set of rules. Each build becomes one mod you turn on in your mod manager."))
    {
        this.shell = shell; this.workspace = workspace; this.dialog = dialog;
        workspace.Changed += (_, _) => Refresh();
        Refresh();
    }

    [ObservableProperty] public partial IReadOnlyList<BuildRow> Rows { get; private set; } = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSelection), nameof(IsLegacy))] public partial BuildRow? Selected { get; set; }
    public bool HasSelection => Selected is not null;
    /// <summary>The selected build came from the earlier app ("My existing patch") and keeps its file names.</summary>
    public bool IsLegacy => Selected?.Build.IsLegacy == true;
    public string LegacyHelp => Loc.T("This build came from the earlier version of the app and is saved the same way as before. Move its rules into a new build to use all the new options; your earlier files are not touched.");
    [ObservableProperty] public partial IReadOnlyList<BuildChoice> WinnerChoices { get; private set; } = [];
    [ObservableProperty] public partial BuildChoice? Winner { get; set; }
    public bool HasSeveralBuilds => Rows.Count > 1;
    [ObservableProperty] public partial IReadOnlyList<string> Profiles { get; private set; } = [];
    [ObservableProperty] public partial string? SelectedProfile { get; set; }
    public bool HasProfiles => Profiles.Count > 0;
    public string NoProfilesText => Loc.T("Profiles show up here when your mod manager uses profiles (Mod Organizer 2 does).");

    /// <summary>Inline name box for New and Rename (Esc cancels).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsNaming))] public partial string? NamingMode { get; private set; }
    [ObservableProperty] public partial string NameText { get; set; } = "";
    public bool IsNaming => NamingMode is not null;
    public string NamingTitle => NamingMode == "rename" ? Loc.T("New name for this build") : Loc.T("Name of the new build");

    public Func<Task<string?>>? PickFolder { get; set; }
    public Func<string, Task<string?>>? PickSaveFile { get; set; }
    public Func<Task<string?>>? PickOpenFile { get; set; }

    public override string PrimaryActionText => IsNaming ? Loc.T("Save name") : Loc.T("+ New build");
    public override Task PrimaryAsync() { if (IsNaming) ConfirmName(); else StartNew(); return Task.CompletedTask; }
    public override bool GoBack() { if (!IsNaming) return false; NamingMode = null; return true; }

    public void Refresh()
    {
        refreshing = true;
        try
        {
            var active = workspace.Active;
            var keep = Selected?.Build.Id ?? active.Id;
            Rows = workspace.Builds.Select(b => new BuildRow(b, b.Id == active.Id, workspace.NeedsRepatch(b))).ToList();
            Selected = Rows.FirstOrDefault(r => r.Build.Id == keep) ?? Rows.FirstOrDefault();
            WinnerChoices = Rows.Select(r => new BuildChoice(r.Build.Id, r.Name)).ToList();
            var winner = workspace.Builds.Where(b => !b.IsLegacy).OrderBy(b => b.Priority).FirstOrDefault();
            Winner = WinnerChoices.FirstOrDefault(c => c.Id == winner?.Id);
            var setup = workspace.Host.Session.ResolvedSetup;
            Profiles = setup?.IsMo2 == true ? setup.Mo2Profiles : [];
            SelectedProfile = Selected?.Build.Mo2ProfileLink?.Profile;
            OnPropertyChanged(nameof(HasSeveralBuilds)); OnPropertyChanged(nameof(HasProfiles)); OnPropertyChanged(nameof(WinsOverOtherMods)); OnPropertyChanged(nameof(IncludeResetTool)); OnPropertyChanged(nameof(CanUndoSave));
        }
        finally { refreshing = false; }
    }

    /// <summary>"My rules win over other mods' outfit rules" (on for new builds). Changing it renames the files on the next save.</summary>
    public bool WinsOverOtherMods
    {
        get => Selected?.Build.WinsOverOtherMods ?? true;
        set
        {
            if (Selected is not { } row || row.Build.WinsOverOtherMods == value) return;
            workspace.Edit(row.Build, value ? Loc.T("Your rules win over other mods") : Loc.T("Other mods win over your rules"), b => b.WinsOverOtherMods = value);
        }
    }

    /// <summary>"Include the 'refresh outfits' tool" (off by default): adds the reset power to the build's plugin.</summary>
    public bool IncludeResetTool
    {
        get => Selected?.Build.IncludeResetTool ?? false;
        set
        {
            if (Selected is not { } row || row.Build.IncludeResetTool == value) return;
            workspace.Edit(row.Build, value ? Loc.T("Refresh tool added") : Loc.T("Refresh tool removed"), b => b.IncludeResetTool = value);
        }
    }

    public string ResetToolHelp => Loc.T("Adds a power, \"Refresh outfits nearby\", that dresses people you have already met in their new outfit. Needs SKSE and powerofthree's Papyrus Extender. The build then always comes with a small plugin.");

    public string WinsHelp => Loc.T("When another mod also gives these people an outfit, yours is used. Changing this gives the build's files new names the next time you save.");

    partial void OnSelectedChanged(BuildRow? value)
    {
        OnPropertyChanged(nameof(WinsOverOtherMods)); OnPropertyChanged(nameof(IncludeResetTool)); OnPropertyChanged(nameof(CanUndoSave));
        if (refreshing) return;
        refreshing = true;
        try { SelectedProfile = value?.Build.Mo2ProfileLink?.Profile; } finally { refreshing = false; }
    }

    partial void OnSelectedProfileChanged(string? value)
    {
        if (refreshing || Selected is not { } row) return;
        var instance = workspace.Host.Session.ResolvedSetup?.Mo2IniPath is { Length: > 0 } ini ? Path.GetDirectoryName(ini) ?? "" : "";
        workspace.Edit(row.Build, Loc.T("Profile linked"), b => b.Mo2ProfileLink = string.IsNullOrWhiteSpace(value) ? null : new Mo2ProfileLink { Instance = instance, Profile = value });
    }

    partial void OnWinnerChanged(BuildChoice? value)
    {
        if (refreshing || value is null) return;
        _ = MakeWinnerAsync(value);
    }

    /// <summary>SPID reads build files in name order and the first match wins, so the winner gets the lowest number.</summary>
    private async Task MakeWinnerAsync(BuildChoice choice)
    {
        // Between our own builds; "wins over other mods" is the separate WinsOverOtherMods switch.
        var build = workspace.Builds.First(b => b.Id == choice.Id);
        var others = workspace.Builds.Where(b => b != build && !b.IsLegacy).ToList();
        if (others.Count == 0 || others.All(o => o.Priority > build.Priority)) return;
        var target = others.Min(o => o.Priority) - 1;
        if (target < 0 || build.LastPatch is not null)
        {
            await dialog.ShowAsync(DialogRequest.Info(Loc.T("This build can't move up"),
                Loc.T("This build was already saved, and its place in the order is part of its file names. Duplicate it to give the copy a different place, or let another build win.")));
            Refresh();
            return;
        }
        workspace.Edit(build, Loc.T("Build order changed"), b => b.Priority = target);
    }

    [RelayCommand] private void StartNew() { NamingMode = "new"; NameText = Loc.F($"Build {workspace.Builds.Count + 1}"); OnPropertyChanged(nameof(NamingTitle)); OnPropertyChanged(nameof(PrimaryActionText)); }
    [RelayCommand] private void StartRename() { if (Selected is null) return; NamingMode = "rename"; NameText = Selected.Name; OnPropertyChanged(nameof(NamingTitle)); OnPropertyChanged(nameof(PrimaryActionText)); }
    [RelayCommand] private void CancelName() { NamingMode = null; OnPropertyChanged(nameof(PrimaryActionText)); }

    [RelayCommand]
    public void ConfirmName()
    {
        var name = NameText.Trim();
        if (name.Length == 0 || NamingMode is null) return;
        if (NamingMode == "rename" && Selected is { } row) workspace.Rename(row.Build, name);
        else { var build = workspace.CreateBuild(name); workspace.Switch(build); }
        NamingMode = null;
        OnPropertyChanged(nameof(PrimaryActionText));
    }

    [RelayCommand] public void Switch() { if (Selected is { } row) workspace.Switch(row.Build); }

    [RelayCommand]
    public void Duplicate()
    {
        if (Selected is not { } row) return;
        var copy = workspace.Duplicate(row.Build);
        Selected = Rows.FirstOrDefault(r => r.Build.Id == copy.Id);
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (Selected is not { } row) return;
        var answer = await dialog.ShowAsync(new DialogRequest(Loc.F($"Delete the build \"{row.Name}\"?"),
            Loc.T("Its rules are removed from the app. Files it already saved stay in their folder; turn that mod off in your mod manager if you don't want it any more."),
            [new DialogButton(Loc.T("Keep it"), "cancel", IsCancel: true), new DialogButton(Loc.T("Delete build"), "ok", IsPrimary: true)], NoticeSeverity.ShouldFix));
        if (answer == "ok") workspace.Delete(row.Build);
    }

    [RelayCommand]
    private async Task ChangeFolder()
    {
        if (Selected is not { } row || PickFolder is null) return;
        var folder = await workspace.ConfirmOutputFolderAsync(dialog, await PickFolder(), row.Build.Name);
        if (folder is null) return;
        workspace.Edit(row.Build, Loc.T("Folder changed"), b => b.OutputFolder = folder);
    }

    /// <summary>The selected build's folder has a backup from a save, so the save can be undone.</summary>
    public bool CanUndoSave => Selected is { } row && BuildGenerator.HasBackup(row.Build.OutputFolder);
    [ObservableProperty] public partial string UndoSaveMessage { get; private set; } = "";

    [RelayCommand]
    private async Task UndoSave()
    {
        if (Selected is not { } row) return;
        if (await workspace.UndoLastSaveAsync(dialog, row.Build) is { } message) UndoSaveMessage = message;
    }

    [RelayCommand]
    private async Task MoveToNewBuild()
    {
        if (Selected is { Build.IsLegacy: true } row) await workspace.MoveLegacyToNewBuildAsync(dialog, row.Build);
    }

    [RelayCommand]
    private async Task Export()
    {
        if (Selected is not { } row || PickSaveFile is null) return;
        var path = await PickSaveFile(row.Build.Slug + BuildStore.ExportExtension);
        if (string.IsNullOrWhiteSpace(path)) return;
        try { workspace.Export(row.Build, path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await dialog.ShowAsync(DialogRequest.Info(Loc.T("The build could not be exported"), e.Message));
        }
    }

    [RelayCommand]
    private async Task Import()
    {
        if (PickOpenFile is null) return;
        var path = await PickOpenFile();
        if (string.IsNullOrWhiteSpace(path)) return;
        try { workspace.Import(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            await dialog.ShowAsync(DialogRequest.Info(Loc.T("This file can't be imported"), e.Message));
        }
    }

    /// <summary>"Your mods changed since → [Update]": open Check &amp; save for that build.</summary>
    [RelayCommand]
    private Task Update(BuildRow? row)
    {
        if (row is not null) workspace.Switch(row.Build);
        return shell.CheckAndSaveAsync();
    }
}
