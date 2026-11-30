using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using WearableDistributor.Assignments;
using WearableDistributor.Builds;
using WearableDistributor.Desktop.Session;

namespace WearableDistributor.Desktop.Rules;

/// <summary>One step of the rule history ("Rule deleted"), restorable by undo and redo.</summary>
public sealed record WorkspaceEdit(string Label, string BuildId, string Before, string After);

/// <summary>
/// The builds and their rules for the UI: wraps Core's <see cref="BuildStore"/> (settings schema 8, saved on every
/// change), keeps a global undo/redo history of rule and build edits, and loads the <see cref="BuildEnvironment"/>
/// that checking and saving need. Every page reads the active build from here; <see cref="Changed"/> fires after
/// any edit so lists and the sidebar summary refresh.
/// </summary>
public sealed partial class BuildWorkspace : ObservableObject
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly SessionHost host;
    private readonly Stack<WorkspaceEdit> undo = new();
    private readonly Stack<WorkspaceEdit> redo = new();
    private readonly Dictionary<string, Task<BuildEnvironment>> environments = new(StringComparer.OrdinalIgnoreCase);
    private int sessionGeneration;

    public BuildWorkspace(SessionHost host, string? settingsPath = null)
    {
        this.host = host;
        SettingsPath = settingsPath ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(host.SettingsPath)) ?? PlatformPaths.SettingsRoot, "settings.json");
        Store = OpenStore(SettingsPath);
        host.Opened += (_, _) => { sessionGeneration++; environments.Clear(); FillDefaultFolders(); RaiseChanged(); };
        host.CategoriesChanged += (_, _) => { environments.Clear(); RaiseChanged(); };
    }

    public string SettingsPath { get; }
    public BuildStore Store { get; }
    public SessionHost Host => host;
    public IReadOnlyList<Build> Builds => Store.Builds;
    /// <summary>The build being edited; one is created ("My Build") when there is none yet.</summary>
    public Build Active => Store.Active ?? CreateDefault();
    public bool IsReadOnly => Store.IsReadOnly;

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public string? UndoLabel => undo.TryPeek(out var edit) ? edit.Label : null;
    public string? RedoLabel => redo.TryPeek(out var edit) ? edit.Label : null;

    /// <summary>Raised after every change to builds or rules (and after a new scan).</summary>
    public event EventHandler? Changed;

    private static BuildStore OpenStore(string path)
    {
        try { return BuildStore.Open(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            _ = e; // The read-only store keeps the original file untouched; the page shows SaveError.
            return BuildStore.For(path, new AppPreferences(), readOnly: true);
        }
    }

    // ------------------------------------------------------------------ builds

    private Build CreateDefault()
    {
        var build = new Build { Name = Loc.T("My Build") };
        build.Slug = Build.MakeSlug(build.Name);
        build.OutputFolder = DefaultOutputFolder(build.Name);
        Store.Preferences.Builds.Add(build);
        Store.Preferences.ActiveBuildId = build.Id;
        TrySave();
        return build;
    }

    /// <summary>
    /// A new mod folder for the build: inside MO2's <c>mods</c> folder when the setup is MO2 (and the demo), otherwise
    /// in the app's own folder, so nothing is ever written into the game's Data folder unasked.
    /// </summary>
    public string DefaultOutputFolder(string buildName)
    {
        var folderName = OutputFolderGuard.FolderNameFor(buildName);
        var setup = host.Session.ResolvedSetup;
        if (setup is { IsMo2: true, Mo2ModsPath.Length: > 0 }) return Path.Combine(setup.Mo2ModsPath, folderName);
        return host.Session.IsOpen ? Path.Combine(PlatformPaths.LocalApplicationData, PlatformPaths.AppFolderName, "Builds", folderName) : "";
    }

    /// <summary>Null when <paramref name="buildName"/> may be saved into <paramref name="folder"/>; otherwise why not (game, another mod, overwrite…).</summary>
    public OutputFolderProblem? CheckOutputFolder(string folder, string buildName) =>
        host.Session.IsOpen ? host.Session.CheckOutputFolder(folder, buildName) : OutputFolderGuard.Check(folder, null, buildName);

    /// <summary>
    /// After a folder picker: the folder to use, or null. A refused folder (game, another mod, overwrite) is explained
    /// and the build's own folder is offered instead.
    /// </summary>
    public async Task<string?> ConfirmOutputFolderAsync(Dialogs.IAppDialog dialog, string? picked, string buildName)
    {
        if (string.IsNullOrWhiteSpace(picked)) return null;
        if (CheckOutputFolder(picked, buildName) is not { } problem) return picked;
        var answer = await dialog.ShowAsync(new Dialogs.DialogRequest(Loc.T("Your build can't be saved in this folder"),
            problem.Message + "\n\n" + Loc.F($"Use this folder instead? {problem.SuggestedFolder}"),
            [new Dialogs.DialogButton(Loc.T("Pick another folder"), "cancel", IsCancel: true), new Dialogs.DialogButton(Loc.T("Use the suggested folder"), "suggested", IsPrimary: true)],
            Controls.NoticeSeverity.ShouldFix));
        return answer == "suggested" && CheckOutputFolder(problem.SuggestedFolder, buildName) is null ? problem.SuggestedFolder : null;
    }

    /// <summary>
    /// "Move these rules into a new build": the migrated build becomes a normal build with its own new folder (undoable).
    /// The earlier patch files are left alone; the user is told to turn them off once the new build is saved.
    /// </summary>
    public async Task<bool> MoveLegacyToNewBuildAsync(Dialogs.IAppDialog dialog, Build build)
    {
        if (!build.IsLegacy) return false;
        var folder = DefaultOutputFolder(build.Name);
        var answer = await dialog.ShowAsync(new Dialogs.DialogRequest(Loc.T("Move these rules into a new build?"),
            Loc.F($"The rules get new file names and a folder of their own: {folder}") + "\n\n" +
            Loc.T("Your earlier patch files are not changed or removed. Until you turn the earlier patch off in your mod manager, both would dress the same people. You can undo this move."),
            [new Dialogs.DialogButton(Loc.T("Keep it as it is"), "cancel", IsCancel: true), new Dialogs.DialogButton(Loc.T("Move the rules"), "ok", IsPrimary: true)],
            Controls.NoticeSeverity.Fyi));
        if (answer != "ok") return false;
        IReadOnlyList<string> notes = [];
        Edit(build, Loc.T("Rules moved into a new build"), b => notes = LegacyBuildGenerator.MoveToNewBuild(b, folder, FindOutfit),
            after: b => b.Slug = UniqueSlug(b.Slug, b));
        if (notes.Count > 1) await dialog.ShowAsync(Dialogs.DialogRequest.Info(Loc.T("Rules moved"), string.Join("\n\n", notes)));
        return true;
    }

    /// <summary>
    /// "Undo the last save": after a confirmation, puts the files of the build's folder back as they were before its last
    /// save (from the backup made first). The rules are not changed. Returns a plain message, or null when cancelled.
    /// </summary>
    public async Task<string?> UndoLastSaveAsync(Dialogs.IAppDialog dialog, Build build)
    {
        var folder = build.OutputFolder;
        if (!BuildGenerator.HasBackup(folder)) return Loc.T("There is no earlier save of this build to go back to.");
        var answer = await dialog.ShowAsync(new Dialogs.DialogRequest(Loc.T("Undo the last save?"),
            Loc.F($"The files in {folder} go back to how they were before the last save. Your rules stay as they are, so you can save again any time."),
            [new Dialogs.DialogButton(Loc.T("Keep the save"), "cancel", IsCancel: true), new Dialogs.DialogButton(Loc.T("Undo the save"), "ok", IsPrimary: true)],
            Controls.NoticeSeverity.Fyi));
        if (answer != "ok") return null;
        try { await Task.Run(() => BuildGenerator.RestoreLastBackup(folder)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            await dialog.ShowAsync(Dialogs.DialogRequest.Info(Loc.T("The save could not be undone"), Loc.T("Nothing was changed. Close programs that use the folder and try again.") + "\n\n" + e.Message));
            return null;
        }
        var manifest = Path.Combine(folder, build.Files.Manifest);
        var restored = File.Exists(manifest) ? BuildManifest.TryRead(manifest) : null;
        Edit(build, Loc.T("Save undone"), b => b.LastPatch = restored is null ? null
            : new LastPatchInfo { ManifestPath = manifest, LoadOrderFingerprint = restored.LoadOrderFingerprint, GeneratedAtUtc = restored.GeneratedAtUtc });
        RaiseChanged();
        return Loc.T("The last save was undone: the folder has its previous files again. Your rules are unchanged.");
    }

    /// <summary>
    /// The mod's own outfit for an outfit the earlier app made from pieces: same name, else the plugin's outfit that uses
    /// none of the pieces the user left out and has the most pieces.
    /// </summary>
    private FormRefData? FindOutfit(LegacyMember member)
    {
        var inPlugin = host.Session.Outfits.Where(o => o.Kind == WearableDistributor.Session.OutfitKind.Outfit && o.Plugin.Equals(member.SourcePlugin, StringComparison.OrdinalIgnoreCase)).ToList();
        var excluded = member.Options.ExcludedPieceFormIds.Select(id => FormRefData.Parse(id)?.Key).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        string KeyOf(Mutagen.Bethesda.Plugins.FormKey key) => new FormRefData(key.ModKey.FileName, key.ID).Key;
        var match = inPlugin.FirstOrDefault(o => o.Name.Equals(member.OutfitName, StringComparison.OrdinalIgnoreCase) || o.EditorId.Equals(member.OutfitName, StringComparison.OrdinalIgnoreCase))
            ?? inPlugin.Where(o => o.Chain is not null && !o.Chain.AllArmor().Any(a => excluded.Contains(KeyOf(a.Source.Key))))
                .OrderByDescending(o => o.Chain!.AllArmor().Count()).FirstOrDefault();
        return match is null ? null : FormRefData.Parse(match.Id, match.EditorId, match.Name);
    }

    private void FillDefaultFolders()
    {
        var changed = false;
        foreach (var build in Store.Builds.Where(b => b.OutputFolder.Length == 0 && !b.IsLegacy))
        {
            build.OutputFolder = DefaultOutputFolder(build.Name);
            changed |= build.OutputFolder.Length > 0;
        }
        if (changed) TrySave();
    }

    public Build CreateBuild(string name) => Record(Loc.T("Build added"), null, () =>
    {
        var build = Store.Create(name, DefaultOutputFolder(name));
        return build;
    });

    public void Switch(Build build)
    {
        if (build.Id == Store.Preferences.ActiveBuildId) return;
        Store.Preferences.ActiveBuildId = build.Id;
        TrySave();
        RaiseChanged();
    }

    public Build Duplicate(Build build) => Record(Loc.T("Build copied"), null, () =>
    {
        var copy = Store.Clone(build.Id);
        copy.OutputFolder = DefaultOutputFolder(copy.Name);
        return copy;
    });

    public void Rename(Build build, string name) => Edit(build, Loc.T("Build renamed"), b => b.Name = name.Trim().Length == 0 ? b.Name : name.Trim(),
        after: b => { if (b.LastPatch is null && !b.IsLegacy) b.Slug = UniqueSlug(Build.MakeSlug(b.Name), b); });

    public void Delete(Build build)
    {
        var before = Serialize(build);
        var index = Store.Preferences.Builds.IndexOf(build);
        var wasActive = Store.Preferences.ActiveBuildId == build.Id;
        Store.Preferences.Builds.Remove(build);
        if (wasActive) Store.Preferences.ActiveBuildId = Store.Preferences.Builds.FirstOrDefault()?.Id ?? "";
        Push(new WorkspaceEdit(Loc.T("Build deleted"), build.Id, before + "\n#index=" + index, ""));
        TrySave();
        RaiseChanged();
    }

    public void Import(string path) => Record(Loc.T("Build imported"), null, () =>
    {
        var build = Store.Import(path);
        if (build.OutputFolder.Length == 0 || Store.Builds.Any(b => b != build && b.OutputFolder.Equals(build.OutputFolder, StringComparison.OrdinalIgnoreCase)))
            build.OutputFolder = DefaultOutputFolder(build.Name);
        return build;
    });

    public void Export(Build build, string path) => Store.Export(build.Id, path);

    // ------------------------------------------------------------------ edits with undo

    /// <summary>Changes <paramref name="build"/> in place and records the change for undo.</summary>
    public void Edit(Build build, string label, Action<Build> change, Action<Build>? after = null)
    {
        var before = Serialize(build);
        change(build);
        after?.Invoke(build);
        BuildStore.NormalizeBuild(build);
        var now = Serialize(build);
        if (now == before) return;
        Push(new WorkspaceEdit(label, build.Id, before, now));
        TrySave();
        RaiseChanged();
    }

    /// <summary>Replaces a build with an edited copy (the wizard's draft) and records it for undo.</summary>
    public void Commit(Build draft, string label)
    {
        var index = Store.Preferences.Builds.FindIndex(b => b.Id == draft.Id);
        if (index < 0) throw new KeyNotFoundException(Loc.T("That build no longer exists."));
        var before = Serialize(Store.Preferences.Builds[index]);
        BuildStore.NormalizeBuild(draft);
        Store.Preferences.Builds[index] = draft;
        var now = Serialize(draft);
        if (now != before) Push(new WorkspaceEdit(label, draft.Id, before, now));
        TrySave();
        RaiseChanged();
    }

    /// <summary>A deep copy to edit without touching the stored build until <see cref="Commit"/>.</summary>
    public static Build Copy(Build build) => JsonSerializer.Deserialize<Build>(JsonSerializer.Serialize(build, Json), Json)!;

    public static Assignment Copy(Assignment assignment) => JsonSerializer.Deserialize<Assignment>(JsonSerializer.Serialize(assignment, Json), Json)!;

    public void Undo()
    {
        if (!undo.TryPop(out var edit)) return;
        Restore(edit.BuildId, edit.Before);
        redo.Push(edit);
        AfterHistory();
    }

    public void Redo()
    {
        if (!redo.TryPop(out var edit)) return;
        Restore(edit.BuildId, edit.After);
        undo.Push(edit);
        AfterHistory();
    }

    private void AfterHistory()
    {
        TrySave();
        OnPropertyChanged(nameof(CanUndo)); OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoLabel)); OnPropertyChanged(nameof(RedoLabel));
        RaiseChanged();
    }

    private void Restore(string buildId, string state)
    {
        var builds = Store.Preferences.Builds;
        var existing = builds.FindIndex(b => b.Id == buildId);
        if (state.Length == 0)
        {
            if (existing >= 0) builds.RemoveAt(existing);
            if (Store.Preferences.ActiveBuildId == buildId) Store.Preferences.ActiveBuildId = builds.FirstOrDefault()?.Id ?? "";
            return;
        }
        var marker = state.LastIndexOf("\n#index=", StringComparison.Ordinal);
        var at = marker >= 0 && int.TryParse(state[(marker + 8)..], out var i) ? i : builds.Count;
        var build = JsonSerializer.Deserialize<Build>(marker >= 0 ? state[..marker] : state, Json)!;
        if (existing >= 0) builds[existing] = build;
        else builds.Insert(Math.Clamp(at, 0, builds.Count), build);
        if (builds.Count == 1) Store.Preferences.ActiveBuildId = build.Id;
    }

    private Build Record(string label, Build? before, Func<Build> action)
    {
        var build = action();
        Push(new WorkspaceEdit(label, build.Id, before is null ? "" : Serialize(before), Serialize(build)));
        TrySave();
        RaiseChanged();
        return build;
    }

    private void Push(WorkspaceEdit edit)
    {
        undo.Push(edit);
        redo.Clear();
        OnPropertyChanged(nameof(CanUndo)); OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoLabel)); OnPropertyChanged(nameof(RedoLabel));
    }

    private static string Serialize(Build build) => JsonSerializer.Serialize(build, Json);

    private string UniqueSlug(string slug, Build self)
    {
        var candidate = slug; var n = 2;
        while (Store.Builds.Any(b => !ReferenceEquals(b, self) && b.Slug.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
            candidate = slug[..Math.Min(slug.Length, 29)] + n++;
        return candidate;
    }

    /// <summary>Saves settings; a read-only (newer app) settings file is left alone and reported.</summary>
    public bool TrySave()
    {
        if (Store.IsReadOnly) { SaveError = Loc.T("These settings were made by a newer version of the app, so changes are not saved here."); return false; }
        try { Store.Save(); SaveError = null; return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SaveError = Loc.F($"Your changes could not be saved: {e.Message}"); return false; }
    }

    [ObservableProperty] public partial string? SaveError { get; private set; }

    public void RaiseChanged()
    {
        OnPropertyChanged(nameof(Active)); OnPropertyChanged(nameof(Builds));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ game data

    /// <summary>
    /// What checking and saving need (people, plugins, other mods' distribution files), for one output folder.
    /// Loaded in the background and kept until the next scan.
    /// </summary>
    public async Task<BuildEnvironment?> EnvironmentAsync(Build build)
    {
        if (!host.Session.IsOpen) return null;
        // One per opened session: the session's own people (with group corrections), other mods' files and plugins.
        // The build's own distribution file is left out of "other mods" by name when checking and simulating.
        var key = sessionGeneration.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!environments.TryGetValue(key, out var pending))
        {
            var session = host.Session;
            environments[key] = pending = Task.Run(session.BuildEnvironment);
        }
        return await pending;
    }

    private readonly SemaphoreSlim environmentGate = new(1, 1);

    /// <summary>
    /// Runs <paramref name="work"/> on a background thread while no other page uses the build environment. The
    /// environment (and the session's simulator behind it) caches outfits and wear checks in plain dictionaries, so
    /// the rule check, the Rules suggestions and the People simulation must not use it at the same time.
    /// </summary>
    public async Task<T> RunWithEnvironmentAsync<T>(Func<T> work)
    {
        await environmentGate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(work).ConfigureAwait(false); }
        finally { environmentGate.Release(); }
    }

    /// <summary>People a target reaches, from the open session's people (with the user's group corrections).</summary>
    public ResolvedTarget? Resolve(TargetSpec spec) =>
        host.Session.Database is { } database ? TargetResolver.Resolve(AssignmentCompiler.EffectiveTarget(new Assignment { Who = spec }), database) : null;

    public ResolvedTarget? Resolve(Assignment rule) =>
        host.Session.Database is { } database ? TargetResolver.Resolve(AssignmentCompiler.EffectiveTarget(rule), database) : null;

    /// <summary>"Your mods changed since this build was saved".</summary>
    public bool NeedsRepatch(Build build) =>
        host.Session.Database is { } database && BuildGenerator.NeedsRepatch(build, database.LoadOrderFingerprint);

    /// <summary>Rules and distinct people of the active build, for the sidebar.</summary>
    public (int Rules, int People) Summary()
    {
        var build = Active;
        var rules = build.ActiveAssignments.ToList();
        var people = new HashSet<NpcKey>();
        foreach (var rule in rules)
            if (Resolve(rule) is { } target) people.UnionWith(target.Keys);
        return (rules.Count, people.Count);
    }
}
