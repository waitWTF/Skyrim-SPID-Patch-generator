using System.Text;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Records;
using Mutagen.Bethesda.Skyrim;
using WearableDistributor.Assignments;
using WearableDistributor.ResetTool;
using WearableDistributor.Spid;

namespace WearableDistributor.Builds;

public enum FileChangeKind { Unchanged, Added, Modified, Removed }

/// <summary>What to do with a file that was changed by hand since the last save.</summary>
public enum HandEditChoice
{
    /// <summary>Leave the hand-edited file as it is (this build's changes to it are not written).</summary>
    KeepTheirs,
    /// <summary>Replace it (a backup is made first).</summary>
    Overwrite,
    /// <summary>INI only: keep the hand-written lines verbatim above the managed block. Plugins are overwritten.</summary>
    Merge,
}

/// <summary>One file of a generation plan. <see cref="Content"/> null = the file is removed.</summary>
public sealed record PlannedFile(string RelativePath, byte[]? Content, byte[]? Existing, FileChangeKind Change, bool HandEdited,
    string? UnifiedDiff, IReadOnlyList<string> RecordSummary)
{
    public bool IsIni => RelativePath.EndsWith("_DISTR.ini", StringComparison.OrdinalIgnoreCase);
    public bool IsPlugin => RelativePath.EndsWith(".esp", StringComparison.OrdinalIgnoreCase);
}

/// <summary>People-level change between the files on disk and the planned files (most likely outfit per NPC).</summary>
public sealed record PeopleDiff(int NewClothes, int Changed, int BackToNormal, IReadOnlyList<string> NewSamples, IReadOnlyList<string> ChangedSamples, IReadOnlyList<string> BackSamples)
{
    public bool Any => NewClothes + Changed + BackToNormal > 0;
    /// <summary>"+38 people get new clothes, 4 change, 2 go back to normal".</summary>
    public string Text => !Any ? Loc.T("Nobody's clothes change.") : Loc.F($"+{NewClothes} people get new clothes, {Changed} change, {BackToNormal} go back to normal");
}

public sealed record GenerationPlan(
    Build Build,
    CompiledBuild Compiled,
    BuildCheckReport Check,
    string OutputFolder,
    IReadOnlyList<PlannedFile> Files,
    BuildManifest Manifest,
    PeopleDiff People,
    /// <summary>A temp folder holding the planned files for inspection (deleted on <see cref="BuildGenerator.Apply"/>).</summary>
    string StagingFolder,
    IReadOnlyList<string> Notes) : IDisposable
{
    public bool HasChanges => Files.Any(f => f.Change != FileChangeKind.Unchanged);
    public IReadOnlyList<PlannedFile> HandEdited => Files.Where(f => f.HandEdited).ToList();
    public bool NeedsWindowsCompile { get; init; }
    /// <summary>The names the build had on disk when this save renames its files (the old files appear as Removed in <see cref="Files"/>).</summary>
    public BuildFileNames? RenamedFrom { get; init; }

    /// <summary>Deletes <see cref="StagingFolder"/> (a plan that won't be applied). Safe to call twice.</summary>
    public void Dispose() => BuildGenerator.DeleteQuietly(StagingFolder);
}

public sealed record ApplyResult(bool NoChanges, IReadOnlyList<string> Written, IReadOnlyList<string> Removed, IReadOnlyList<string> KeptTheirs, string? BackupFolder, string Message);

/// <summary>
/// Plans and writes a build's output folder (PLAN §3.3, §9): <c>SSPG_&lt;prio&gt;_&lt;Slug&gt;_DISTR.ini</c>, an ESL-flagged
/// <c>.esp</c> only when records are needed, and the v8 manifest. Every write goes through <see cref="PatchOutputTransaction"/>
/// with a backup first. Applying the same inputs twice changes nothing.
/// </summary>
public static class BuildGenerator
{
    public const string WindowsCompileNote = "The inventory reset scripts still need to be compiled on Windows (Creation Kit compiler). The build works without them; the reset power does nothing until the compiled scripts are added.";

    /// <summary>True when the mods changed since this build was last saved.</summary>
    public static bool NeedsRepatch(Build build, string currentFingerprint) =>
        build.LastPatch is { LoadOrderFingerprint.Length: > 0 } last && currentFingerprint.Length > 0 &&
        !last.LoadOrderFingerprint.Equals(currentFingerprint, StringComparison.OrdinalIgnoreCase);

    public static GenerationPlan Plan(Build build, BuildEnvironment environment)
    {
        if (build.IsLegacy) throw new InvalidOperationException(Loc.T("This build keeps the file names of your earlier patch, so it is saved like your earlier patch."));
        if (string.IsNullOrWhiteSpace(build.OutputFolder)) throw new InvalidOperationException(Loc.T("Choose a folder for this build first."));
        OutputFolderGuard.EnsureAllowed(build.OutputFolder, environment.Folders, build.Name);
        var root = PatchOutputTransaction.NormalizeRoot(build.OutputFolder);
        var names = build.Files;
        var previous = BuildManifest.TryRead(Path.Combine(root, names.Manifest));
        // File names freeze on the first save; a changed "win over other mods" option (or SPID version) renames them.
        var renamedFrom = previous is null && BuildFileNames.Previous(build) is { } before && File.Exists(Path.Combine(root, before.Manifest)) ? before : null;
        if (renamedFrom is not null) previous = BuildManifest.TryRead(Path.Combine(root, renamedFrom.Manifest));
        var ids = new SortedDictionary<string, uint>(previous?.RecordIds ?? new SortedDictionary<string, uint>(), StringComparer.Ordinal);
        var next = Math.Max(0x800u, ids.Values.DefaultIfEmpty(0x7FFu).Max() + 1);
        var used = new SortedDictionary<string, uint>(StringComparer.Ordinal);
        uint Allocate(string editorId)
        {
            if (!ids.TryGetValue(editorId, out var id)) { id = next++; ids[editorId] = id; }
            if (id > 0xFFF) throw new InvalidDataException(Loc.T("The build's plugin has run out of light-plugin record IDs. Clone the build into a new folder."));
            used[editorId] = id;
            return id;
        }

        var check = AssignmentCompiler.CheckBuild(build, environment);
        var compiled = AssignmentCompiler.Compile(build, environment, Allocate);
        var notes = new List<string>();
        var planned = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        // ---- INI (foreign lines above the managed marker are always kept)
        var layout = AssignmentCompiler.WriteIni(compiled);
        var iniPath = Path.Combine(root, names.Ini);
        var existingIni = File.Exists(iniPath) ? File.ReadAllBytes(iniPath) : null;
        var foreign = existingIni is null ? [] : ForeignPrefix(Encoding.UTF8.GetString(existingIni));
        var oldIniPath = renamedFrom is null ? null : Path.Combine(root, renamedFrom.Ini);
        var oldIni = oldIniPath is not null && File.Exists(oldIniPath) ? File.ReadAllBytes(oldIniPath) : null;
        if (renamedFrom is not null)
        {
            notes.Add(Loc.F($"The files are renamed to {names.Ini} so they sort where your \"win over other mods\" choice needs them; the old {renamedFrom.Ini} is removed (a backup is made first)."));
            if (existingIni is null && oldIni is not null)
            {
                // Every line of the old file that this app did not write moves along, above the managed block.
                foreign = ForeignLines(Encoding.UTF8.GetString(oldIni), previous?.IniLineHashes ?? []);
                if (foreign.Any(l => l.Trim().Length > 0)) notes.Add(Loc.F($"Your own lines in {renamedFrom.Ini} are kept: they move into {names.Ini}."));
            }
            if (compiled.NeedsPlugin)
                notes.Add(Loc.F($"The plugin is renamed too ({renamedFrom.Plugin} → {names.Plugin}). Turn on the new plugin in your mod manager; saves that already locked in an outfit from the old plugin may lose it."));
        }
        planned[names.Ini] = Encoding.UTF8.GetBytes(Join(foreign, layout.Text));

        // ---- plugin (only when records are needed)
        var needsWindowsCompile = false;
        var pex = new List<(string Path, byte[] Bytes)>();
        if (compiled.NeedsPlugin)
        {
            planned[names.Plugin] = WritePlugin(build, compiled, check, environment, Allocate);
            if (build.IncludeResetTool)
            {
                var pexFolder = environment.PapyrusRoot is { } papyrus ? Path.Combine(papyrus, "pex") : null;
                foreach (var script in ResetToolRecords.ScriptNames)
                {
                    var file = pexFolder is null ? null : Path.Combine(pexFolder, script + ".pex");
                    if (file is not null && File.Exists(file)) pex.Add((BuildFileNames.ScriptsFolder + "/" + script + ".pex", File.ReadAllBytes(file)));
                }
                if (pex.Count < ResetToolRecords.ScriptNames.Count) { needsWindowsCompile = true; notes.Add(Loc.T(WindowsCompileNote)); pex.Clear(); }
                foreach (var (path, bytes) in pex) planned[path] = bytes;
            }
        }

        // ---- manifest
        var manifest = new BuildManifest
        {
            AppVersion = environment.AppVersion, BuildId = build.Id, BuildName = build.Name, SpidVersion = build.SpidTarget.Version,
            GeneratedAtUtc = DateTime.UtcNow, LoadOrderFingerprint = environment.LoadOrderFingerprint, RecordIds = ids,
            Files = planned.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new ManifestFile { Path = p.Key, Sha256 = BuildManifest.Sha256(p.Value), SizeBytes = p.Value.Length }).ToList(),
            Assignments = compiled.Assignments.Where(a => layout.AssignmentLines.ContainsKey(a.Assignment.Id)).Select(a => new ManifestAssignment
            {
                Id = a.Assignment.Id, Name = a.Assignment.Name, Hash = a.Hash,
                FirstLine = layout.AssignmentLines[a.Assignment.Id].First,
                LastLine = layout.AssignmentLines[a.Assignment.Id].Last,
            }).ToList(),
            IniLineHashes = SplitLines(layout.Text).Where(l => l.Trim().Length > 0).Select(BuildManifest.LineHash).Distinct().Order(StringComparer.Ordinal).ToList(),
        };

        // ---- compare with disk
        var files = new List<PlannedFile>();
        foreach (var (path, content) in planned.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
            var existing = File.Exists(full) ? File.ReadAllBytes(full) : null;
            var change = existing is null ? FileChangeKind.Added : existing.AsSpan().SequenceEqual(content) ? FileChangeKind.Unchanged : FileChangeKind.Modified;
            var handEdited = existing is not null && change != FileChangeKind.Unchanged && IsHandEdited(path, existing, previous);
            files.Add(new PlannedFile(path, content, existing, change, handEdited,
                path.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) && change != FileChangeKind.Unchanged ? UnifiedDiff(path, existing, content) : null,
                path.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) ? RecordSummary(existing, content, path) : []));
        }
        foreach (var old in previous?.Files ?? [])
        {
            if (planned.ContainsKey(old.Path) || !BuildFileNames.IsBuildFile(old.Path)) continue;
            var full = Path.Combine(root, old.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) continue;
            var existing = File.ReadAllBytes(full);
            // A renamed INI's own lines were carried into the new file, so removing it loses nothing.
            var carried = renamedFrom is not null && old.Path.Equals(renamedFrom.Ini, StringComparison.OrdinalIgnoreCase) && existingIni is null;
            files.Add(new PlannedFile(old.Path, null, existing, FileChangeKind.Removed, !carried && BuildManifest.Sha256(existing) != old.Sha256,
                old.Path.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) ? UnifiedDiff(old.Path, existing, []) : null,
                old.Path.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) ? RecordSummary(existing, null, old.Path) : []));
        }
        if (renamedFrom is not null && File.Exists(Path.Combine(root, renamedFrom.Manifest)))
            files.Add(new PlannedFile(renamedFrom.Manifest, null, File.ReadAllBytes(Path.Combine(root, renamedFrom.Manifest)), FileChangeKind.Removed, false, null, []));
        var manifestPath = Path.Combine(root, names.Manifest);
        var manifestExisting = File.Exists(manifestPath) ? File.ReadAllBytes(manifestPath) : null;
        var manifestSame = previous is not null && previous.ComparableText() == manifest.ComparableText();
        var others = files.All(f => f.Change == FileChangeKind.Unchanged);
        if (manifestSame && others && manifestExisting is not null)
        {
            manifest.GeneratedAtUtc = previous!.GeneratedAtUtc;
            files.Add(new PlannedFile(names.Manifest, manifestExisting, manifestExisting, FileChangeKind.Unchanged, false, null, []));
        }
        else files.Add(new PlannedFile(names.Manifest, manifest.ToBytes(), manifestExisting, manifestExisting is null ? FileChangeKind.Added : FileChangeKind.Modified, false, null, []));

        var staging = Path.Combine(Path.GetTempPath(), "sspg-stage-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(staging);
        foreach (var file in files.Where(f => f.Content is not null))
        {
            var target = Path.Combine(staging, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, file.Content!);
        }
        var people = renamedFrom is not null && existingIni is null
            ? PeopleChanges(build, environment, oldIni, planned[names.Ini], renamedFrom.Ini)
            : PeopleChanges(build, environment, existingIni, planned[names.Ini]);
        return new GenerationPlan(build, compiled, check, root, files, manifest, people, staging, notes) { NeedsWindowsCompile = needsWindowsCompile, RenamedFrom = renamedFrom };
    }

    /// <summary>
    /// Writes the plan through <see cref="PatchOutputTransaction"/> (backup first). Hand-edited files follow <paramref name="handEdits"/>.
    /// Updates <see cref="Build.LastPatch"/> on success.
    /// </summary>
    public static ApplyResult Apply(GenerationPlan plan, HandEditChoice handEdits = HandEditChoice.Merge)
    {
        try
        {
            if (!plan.HasChanges)
                return new ApplyResult(true, [], [], [], null, Loc.T("Everything is already up to date. No files were changed."));
            var root = plan.OutputFolder;
            using var lease = PatchOutputTransaction.Acquire(root);
            PatchOutputTransaction.EnsureNoInterruptedWrite(root);
            var final = new List<(PlannedFile File, byte[]? Content)>();
            var kept = new List<string>();
            var manifestName = plan.Build.Files.Manifest;
            foreach (var file in plan.Files.Where(f => f.RelativePath != manifestName && f.Change != FileChangeKind.Unchanged))
            {
                // The disk may have changed since planning: re-check.
                var full = Path.Combine(root, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                var now = File.Exists(full) ? File.ReadAllBytes(full) : null;
                if (!Same(now, file.Existing)) throw new IOException(Loc.F($"{file.RelativePath} changed while you were reviewing. Check again before saving."));
                if (file.HandEdited && handEdits == HandEditChoice.KeepTheirs) { kept.Add(file.RelativePath); continue; }
                var content = file.Content;
                if (file.HandEdited && handEdits == HandEditChoice.Merge && file.IsIni && content is not null && file.Existing is not null)
                    content = Merge(file.Existing, content, plan.Manifest, PreviousManifest(plan));
                final.Add((file, content));
            }
            if (final.Count == 0)
                return new ApplyResult(true, [], [], kept, null, Loc.T("Your hand-edited files were kept. No files were changed."));

            // The manifest records what is really on disk afterwards (so kept files stay "hand-edited").
            var manifest = plan.Manifest;
            foreach (var (file, content) in final.Where(x => x.Content is not null))
                if (manifest.FileFor(file.RelativePath) is { } entry) { entry.Sha256 = BuildManifest.Sha256(content!); entry.SizeBytes = content!.Length; }
            manifest.Files.RemoveAll(f => final.Any(x => x.Content is null && x.File.RelativePath.Equals(f.Path, StringComparison.OrdinalIgnoreCase)));

            var stage = Path.Combine(root, ".WearableDistributor-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                var staged = new List<string?>(); var destinations = new List<string>();
                void Add(string relative, byte[]? bytes)
                {
                    destinations.Add(PatchOutputTransaction.ManagedPath(root, relative));
                    if (bytes is null) { staged.Add(null); return; }
                    var path = Path.Combine(stage, relative.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllBytes(path, bytes);
                    staged.Add(path);
                }
                foreach (var (file, content) in final) Add(file.RelativePath, content);
                Add(manifestName, manifest.ToBytes());
                PatchOutputTransaction.Commit(root, staged, destinations, "Generate build " + plan.Build.Slug);
            }
            finally { try { Directory.Delete(stage, true); } catch (IOException) { } }

            plan.Build.LastPatch = new LastPatchInfo
            {
                ManifestPath = Path.Combine(root, manifestName), LoadOrderFingerprint = manifest.LoadOrderFingerprint, GeneratedAtUtc = manifest.GeneratedAtUtc,
            };
            var written = final.Where(x => x.Content is not null).Select(x => x.File.RelativePath).Append(manifestName).ToList();
            var removed = final.Where(x => x.Content is null).Select(x => x.File.RelativePath).ToList();
            return new ApplyResult(false, written, removed, kept, PatchOutputTransaction.BackupRootFor(root),
                Loc.F($"Saved {written.Count} file(s) to {root}. A backup of the previous files was made first."));
        }
        finally { try { if (Directory.Exists(plan.StagingFolder)) Directory.Delete(plan.StagingFolder, true); } catch (IOException) { } }
    }

    /// <summary>
    /// What saving does to a hand-edited <paramref name="file"/> with <paramref name="choice"/>, as a unified diff of the
    /// file on disk against what <see cref="Apply"/> will really write: nothing for "keep theirs", the merged file for
    /// "merge" (their lines stay), the planned file for "overwrite". Null when nothing changes.
    /// </summary>
    public static string? DiffFor(GenerationPlan plan, PlannedFile file, HandEditChoice choice)
    {
        if (!file.HandEdited || choice == HandEditChoice.KeepTheirs) return null;
        if (choice == HandEditChoice.Merge && file.IsIni && file.Content is not null && file.Existing is not null)
        {
            var merged = Merge(file.Existing, file.Content, plan.Manifest, PreviousManifest(plan));
            // Their lines move above the managed block; show them as kept, not as removed and added again.
            return merged.AsSpan().SequenceEqual(file.Existing) ? null : UnifiedDiff(file.RelativePath, file.Existing, merged, showMovesAsKept: true);
        }
        return file.UnifiedDiff;
    }

    /// <summary>The prefixes of the app's temporary folders in the system temp folder.</summary>
    public static readonly IReadOnlyList<string> TempPrefixes = ["sspg-stage-", "sspg-esp-", "sspg-read-"];

    internal static void DeleteQuietly(string folder)
    {
        try { if (folder.Length > 0 && Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Write(DiagnosticEvent.TemporaryCleanupFailed, e, DiagnosticLevel.Warning); }
    }

    /// <summary>
    /// Deletes this app's temporary folders (plans that were never saved, plugin reads) older than <paramref name="olderThan"/>,
    /// left behind by a crash or a closed window. Run at start-up. Returns how many were removed.
    /// </summary>
    public static int SweepStaleTempFolders(TimeSpan olderThan, string? tempRoot = null)
    {
        var root = tempRoot ?? Path.GetTempPath();
        var removed = 0;
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                var name = Path.GetFileName(folder);
                if (!TempPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal))) continue;
                if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) < olderThan) continue;
                DeleteQuietly(folder);
                if (!Directory.Exists(folder)) removed++;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Write(DiagnosticEvent.TemporaryCleanupFailed, e, DiagnosticLevel.Warning); }
        return removed;
    }

    /// <summary>Restores the folder's last backup (undo the last save).</summary>
    public static void RestoreLastBackup(string outputFolder) => PatchOutputTransaction.Restore(outputFolder, _ => { });

    /// <summary>True when <see cref="RestoreLastBackup"/> has a backup of this folder to put back.</summary>
    public static bool HasBackup(string outputFolder) => PatchOutputTransaction.HasBackup(outputFolder);

    // ------------------------------------------------------------------ plugin

    private static byte[] WritePlugin(Build build, CompiledBuild compiled, BuildCheckReport check, BuildEnvironment environment, Func<string, uint> allocate)
    {
        var modKey = ModKey.FromFileName(build.Files.Plugin);
        var mod = new SkyrimMod(modKey, SkyrimRelease.SkyrimSE);
        mod.ModHeader.Flags |= SkyrimModHeader.HeaderFlag.Small;
        mod.ModHeader.Author = "Skyrim SPID Patch Generator";
        mod.ModHeader.Description = "Records for the build \"" + build.Name + "\". Keep enabled with " + build.Files.Ini + ".";
        FormKey KeyFor(string editorId) => new(modKey, allocate(editorId));
        foreach (var pool in compiled.Pools)
        {
            var members = pool.Members.Select(m =>
            {
                var items = environment.OutfitItems(m.Outfit) ?? throw new InvalidOperationException(
                    Loc.F($"The outfit {m.Outfit.DisplayName} could not be read, so it can't go into a random list. Load your mods and check again."));
                return (pool.EditorId + "_" + m.Outfit.Plugin.Replace('.', '_') + "_" + m.Outfit.LocalId.ToString("X"), (IReadOnlyList<FormKey>)items, m.Weight);
            }).ToList();
            WardrobePools.WritePool(mod, pool.EditorId, KeyFor, members);
        }
        if (build.IncludeResetTool)
        {
            var raceInvalid = AssignmentCompiler.RaceInvalidArmor(check);
            // Pre-create the tool's records with stable IDs; ResetToolRecords then updates them in place.
            mod.Outfits.Add(new Outfit(KeyFor(ResetToolRecords.EmptyOutfitEditorId), SkyrimRelease.SkyrimSE) { EditorID = ResetToolRecords.EmptyOutfitEditorId });
            foreach (var id in new[] { ResetToolRecords.ManagedOutfitsEditorId, ResetToolRecords.ManagedArmorEditorId, ResetToolRecords.ProcessedActorsEditorId, ResetToolRecords.RaceInvalidArmorEditorId }
                         .Concat(raceInvalid.Select((_, i) => $"{ResetToolRecords.RaceInvalidEntryPrefix}{i + 1:D4}")))
                mod.FormLists.Add(new FormList(KeyFor(id), SkyrimRelease.SkyrimSE) { EditorID = id });
            mod.Quests.Add(new Quest(KeyFor(ResetToolRecords.QuestEditorId), SkyrimRelease.SkyrimSE) { EditorID = ResetToolRecords.QuestEditorId });
            mod.MagicEffects.Add(new MagicEffect(KeyFor(ResetToolRecords.PowerEffectEditorId), SkyrimRelease.SkyrimSE) { EditorID = ResetToolRecords.PowerEffectEditorId });
            mod.Spells.Add(new Spell(KeyFor(ResetToolRecords.PowerEditorId), SkyrimRelease.SkyrimSE) { EditorID = ResetToolRecords.PowerEditorId });
            var outfits = compiled.Outfits.Select(BuildEnvironment.FormKeyOf).OfType<FormKey>()
                .Concat(mod.Outfits.Where(o => o.EditorID != ResetToolRecords.EmptyOutfitEditorId).Select(o => o.FormKey)).Distinct().ToList();
            var armor = compiled.Outfits.SelectMany(o => environment.Chain(o)?.AllArmor().Select(a => a.Source.Key) ?? []).Distinct().ToList();
            ResetToolRecords.AddTo(mod, new ResetToolOptions
            {
                ManagedOutfits = outfits, ManagedArmor = armor, RaceInvalidArmor = raceInvalid,
                ManagedPluginNames = compiled.Outfits.Select(o => o.Plugin).Append(build.Files.Plugin).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList(),
            });
        }
        ((IMod)mod).NextFormID = Math.Max(0x800u, mod.EnumerateMajorRecords().Select(r => r.FormKey.ID).DefaultIfEmpty(0x7FFu).Max() + 1);
        var folder = Path.Combine(Path.GetTempPath(), "sspg-esp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var temp = Path.Combine(folder, build.Files.Plugin);
            mod.BeginWrite.ToPath(temp).WithNoLoadOrder().NoNextFormIDProcessing().Write();
            return File.ReadAllBytes(temp);
        }
        finally { Directory.Delete(folder, true); }
    }

    // ------------------------------------------------------------------ hand edits and merge

    private static bool IsHandEdited(string path, byte[] existing, BuildManifest? previous)
    {
        // A file we never recorded is somebody else's: treat it as hand-made.
        if (previous?.FileFor(path) is not { } entry) return true;
        return !BuildManifest.Sha256(existing).Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static BuildManifest? PreviousManifest(GenerationPlan plan) => BuildManifest.TryRead(Path.Combine(plan.OutputFolder, plan.Build.Files.Manifest))
        ?? (plan.RenamedFrom is { } old ? BuildManifest.TryRead(Path.Combine(plan.OutputFolder, old.Manifest)) : null);

    /// <summary>Lines of an INI this app did not write: everything above the marker, plus unknown lines below it.</summary>
    public static List<string> ForeignLines(string text, IEnumerable<string> ourLineHashes)
    {
        var ours = ourLineHashes.ToHashSet(StringComparer.Ordinal);
        var lines = SplitLines(text);
        var marker = lines.FindIndex(l => l.Trim() == AssignmentCompiler.ManagedMarker);
        var foreign = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (i == marker) continue;
            if (marker >= 0 && i < marker) { foreign.Add(lines[i]); continue; }
            if (lines[i].Trim().Length == 0 || ours.Contains(BuildManifest.LineHash(lines[i]))) continue;
            foreign.Add(lines[i]);
        }
        while (foreign.Count > 0 && foreign[^1].Trim().Length == 0) foreign.RemoveAt(foreign.Count - 1);
        return foreign;
    }

    /// <summary>Lines above the managed marker (kept verbatim on every save).</summary>
    public static List<string> ForeignPrefix(string text)
    {
        var lines = SplitLines(text);
        var marker = lines.FindIndex(l => l.Trim() == AssignmentCompiler.ManagedMarker);
        if (marker <= 0) return [];
        var prefix = lines.Take(marker).ToList();
        while (prefix.Count > 0 && prefix[^1].Trim().Length == 0) prefix.RemoveAt(prefix.Count - 1);
        return prefix;
    }

    /// <summary>
    /// Merge: every line of the hand-edited file that this app did not write (or that sits above the marker) is kept
    /// verbatim above the managed block; the managed block is replaced by the new one.
    /// </summary>
    public static byte[] Merge(byte[] existing, byte[] planned, BuildManifest current, BuildManifest? previous)
    {
        var ours = (previous?.IniLineHashes ?? []).Concat(current.IniLineHashes).ToHashSet(StringComparer.Ordinal);
        var lines = SplitLines(Encoding.UTF8.GetString(existing));
        var marker = lines.FindIndex(l => l.Trim() == AssignmentCompiler.ManagedMarker);
        var foreign = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (i == marker) continue;
            var line = lines[i];
            if (marker >= 0 && i < marker) { foreign.Add(line); continue; }
            if (line.Trim().Length == 0 || ours.Contains(BuildManifest.LineHash(line))) continue;
            foreign.Add(line);
        }
        while (foreign.Count > 0 && foreign[^1].Trim().Length == 0) foreign.RemoveAt(foreign.Count - 1);
        var managed = Encoding.UTF8.GetString(planned);
        var block = managed[Math.Max(0, managed.IndexOf(AssignmentCompiler.ManagedMarker, StringComparison.Ordinal))..];
        return Encoding.UTF8.GetBytes(Join(foreign, block));
    }

    private static string Join(IReadOnlyList<string> foreign, string managed) =>
        foreign.Count == 0 ? managed : string.Join(SpidWriter.WindowsNewLine, foreign) + SpidWriter.WindowsNewLine + SpidWriter.WindowsNewLine + managed;

    private static List<string> SplitLines(string text) => text.Replace("\r\n", "\n").Split('\n').ToList() is var list && list.Count > 0 && list[^1].Length == 0 ? list[..^1] : text.Replace("\r\n", "\n").Split('\n').ToList();

    private static bool Same(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);

    // ------------------------------------------------------------------ diffs

    /// <summary>Unified diff (3 lines of context) between two text files.</summary>
    /// <param name="showMovesAsKept">A non-blank line that is removed in one place and added in another is shown once, unchanged, where it ends up.</param>
    public static string UnifiedDiff(string name, byte[]? before, byte[] after, bool showMovesAsKept = false)
    {
        var a = before is null ? [] : SplitLines(Encoding.UTF8.GetString(before));
        var b = SplitLines(Encoding.UTF8.GetString(after));
        var ops = DiffOps(a, b);
        if (showMovesAsKept)
        {
            var added = ops.Where(o => o.Kind == '+' && o.Line.Trim().Length > 0).Select(o => o.Line).ToHashSet(StringComparer.Ordinal);
            var moved = ops.Where(o => o.Kind == '-' && added.Contains(o.Line)).Select(o => o.Line).ToHashSet(StringComparer.Ordinal);
            ops = ops.Where(o => !(o.Kind == '-' && moved.Contains(o.Line)))
                .Select(o => o.Kind == '+' && moved.Contains(o.Line) ? (' ', o.Line) : o).ToList();
        }
        var builder = new StringBuilder();
        builder.Append("--- ").Append(before is null ? "/dev/null" : "a/" + name).Append('\n').Append("+++ b/").Append(name).Append('\n');
        const int context = 3;
        var i = 0;
        while (i < ops.Count)
        {
            if (ops[i].Kind == ' ') { i++; continue; }
            var start = Math.Max(0, i - context);
            var end = i;
            while (end < ops.Count)
            {
                if (ops[end].Kind != ' ') { end++; continue; }
                var run = end; while (run < ops.Count && ops[run].Kind == ' ') run++;
                if (run - end > context * 2 || run == ops.Count) { end = Math.Min(ops.Count, end + context); break; }
                end = run;
            }
            var hunk = ops.Skip(start).Take(end - start).ToList();
            var aStart = ops.Take(start).Count(o => o.Kind != '+') + 1;
            var bStart = ops.Take(start).Count(o => o.Kind != '-') + 1;
            var aCount = hunk.Count(o => o.Kind != '+'); var bCount = hunk.Count(o => o.Kind != '-');
            builder.Append($"@@ -{(aCount == 0 ? aStart - 1 : aStart)},{aCount} +{(bCount == 0 ? bStart - 1 : bStart)},{bCount} @@\n");
            foreach (var op in hunk) builder.Append(op.Kind).Append(op.Line).Append('\n');
            i = end;
        }
        return builder.ToString();
    }

    private static List<(char Kind, string Line)> DiffOps(List<string> a, List<string> b)
    {
        if ((long)a.Count * b.Count > 25_000_000)
            return a.Select(l => ('-', l)).Concat(b.Select(l => ('+', l))).ToList();
        var lcs = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
            for (var j = b.Count - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var ops = new List<(char, string)>();
        int x = 0, y = 0;
        while (x < a.Count && y < b.Count)
        {
            if (a[x] == b[y]) { ops.Add((' ', a[x])); x++; y++; }
            else if (lcs[x + 1, y] >= lcs[x, y + 1]) ops.Add(('-', a[x++]));
            else ops.Add(('+', b[y++]));
        }
        while (x < a.Count) ops.Add(('-', a[x++]));
        while (y < b.Count) ops.Add(('+', b[y++]));
        return ops;
    }

    /// <summary>"+ Outfit SSPG_DemoBuild_…_Pick", "- FormList …", "~ LeveledItem …" between two plugin versions.</summary>
    public static IReadOnlyList<string> RecordSummary(byte[]? before, byte[]? after, string pluginName = "SSPG_Build.esp")
    {
        Dictionary<string, string> Records(byte[]? bytes)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (bytes is null) return result;
            var folder = Path.Combine(Path.GetTempPath(), "sspg-read-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var temp = Path.Combine(folder, pluginName);
            File.WriteAllBytes(temp, bytes);
            try
            {
                var mod = SkyrimMod.CreateFromBinary(new ModPath(temp), SkyrimRelease.SkyrimSE);
                foreach (var record in mod.EnumerateMajorRecords())
                    result[record.Registration.Name + " " + (record.EditorID ?? record.FormKey.ToString())] = RecordText(record);
                return result;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException) { return result; }
            finally { Directory.Delete(folder, true); }
        }
        var a = Records(before); var b = Records(after);
        var lines = new List<string>();
        foreach (var key in b.Keys.Order(StringComparer.Ordinal)) if (!a.ContainsKey(key)) lines.Add("+ " + key); else if (a[key] != b[key]) lines.Add("~ " + key);
        foreach (var key in a.Keys.Order(StringComparer.Ordinal)) if (!b.ContainsKey(key)) lines.Add("- " + key);
        return lines;
    }

    private static string RecordText(IMajorRecordGetter record) => record.FormKey + "|" + (record switch
    {
        IOutfitGetter o => string.Join(",", o.Items?.Select(i => i.FormKey.ToString()) ?? []),
        ILeveledItemGetter l => l.Flags + ":" + string.Join(",", l.Entries?.Select(e => e.Data?.Reference.FormKey.ToString()) ?? []),
        IFormListGetter f => string.Join(",", f.Items.Select(i => i.FormKey.ToString())),
        _ => ""
    });

    /// <summary>Simulates the files before and after (with every other mod's file) and compares each NPC's most likely result.</summary>
    /// <param name="beforeName">The file name <paramref name="before"/> has on disk (when a save renames the files); defaults to the current name.</param>
    public static PeopleDiff PeopleChanges(Build build, BuildEnvironment environment, byte[]? before, byte[] after, string? beforeName = null)
    {
        var options = build.SpidTarget.ToOptions();
        var simulator = new SpidSimulator(options, environment.World.Resolver, environment.CanWear());
        var others = environment.OtherDistrFiles.Where(f => !BuildFileNames.IsOwnIni(build, f.Path)
            && (beforeName is null || !Path.GetFileName(f.Path).Equals(beforeName, StringComparison.OrdinalIgnoreCase))).ToList();
        IReadOnlyList<SpidActorResult> Run(byte[]? ini, string name) => simulator.Simulate(ini is null ? others : others.Append(new SpidSourceFile(name, Encoding.UTF8.GetString(ini))),
            environment.World.Actors).Actors;
        var a = Run(before, beforeName ?? build.Files.Ini); var b = Run(after, build.Files.Ini);
        var added = new List<string>(); var changed = new List<string>(); var back = new List<string>();
        for (var i = 0; i < a.Count; i++)
        {
            var x = a[i].MostLikely; var y = b[i].MostLikely;
            var name = SpidSimulator.ActorName(b[i].Actor);
            if (x.IsOriginal && !y.IsOriginal) added.Add(name);
            else if (!x.IsOriginal && y.IsOriginal) back.Add(name);
            else if (!x.IsOriginal && !y.IsOriginal && x.Outfit?.IdentityKey != y.Outfit?.IdentityKey) changed.Add(name);
        }
        static IReadOnlyList<string> Sample(List<string> names) => names.Distinct().Take(5).ToList();
        return new PeopleDiff(added.Count, changed.Count, back.Count, Sample(added), Sample(changed), Sample(back));
    }
}
