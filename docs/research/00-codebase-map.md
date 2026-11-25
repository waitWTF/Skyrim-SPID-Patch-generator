# 00 – Codebase map (existing WPF app)

Recon date: 2026-11-24. Read-only survey of the repository as it is in `main`. All `file:line` references are relative to the repo root. Line numbers come from the working tree at commit `1fc0f7d`.

> The earlier placeholder in this file said the folder was empty ("greenfield"). That was wrong. There is a mature WPF app of about 10.5k lines of C#/XAML. Plans that assumed no existing data model, theme or settings format need to be revisited: there is a settings file (schema up to 7), a patch manifest format (schema up to 7), an output ESP naming contract, and backup and transaction conventions that existing users already depend on.

---

## 0. TL;DR

| Aspect | State |
|---|---|
| Product | "Skyrim SPID Patch Generator" v0.4.12 (source-only "local language preview"). Internal name and namespace: `WearableDistributor`. |
| Stack | .NET 10, `net10.0-windows`, WPF, C# with nullable and implicit usings. One NuGet dependency: `Mutagen.Bethesda.Skyrim 0.54.4` (GPL-3.0). |
| Output | One merged `WearableDistributor.esp` (OTFT + LVLI records written with Mutagen), plus `WearableDistributor_DISTR.ini` (SPID) **or** a SkyPatcher NPC INI, an optional SkyPatcher container INI for merchant stock, and a `WearableDistributor.patch.json` manifest. Writes are transactional, with per-folder backups. |
| Tests | A console "integration checks" program (assertion-based, no xUnit/NUnit) using synthetic fixtures, plus opt-in audits against a real install, plus a WPF `UiPreview` tool with layout and workflow checks. |
| Portability | Nearly all domain logic is in plain C# with Mutagen, but it is compiled into the WinExe. It depends on WPF through `App.WriteDiagnostic`, `Loc` and `ActivityHistory`, and assumes Windows paths in a few places (backslashes, `LOCALAPPDATA`, registry, `usvfs` module probe, drive enumeration). |
| Release state | Binary distribution is **on hold** because of GPL compliance (`docs/DEPENDENCY_REVIEW.json`: `approved_for_binary_distribution: false`). The repo still contains a committed **v0.4.11** binary in `app/`, which is stale relative to the 0.4.12 source. |

---

## 1. Tech stack, dependencies, build, packaging, tests

### 1.1 Projects

| Project | File | Notes |
|---|---|---|
| App | `src/WearableDistributor.csproj` | `WinExe`, `net10.0-windows`, `UseWPF`, `Version 0.4.12` (`:5-7`). `CETCompat=false` lets MO2 2.5.2/USVFS inject (`:8-10`). `AssemblyName SkyrimSPIDPatchGenerator` (`:11`). `EnableWindowsTargeting` (`:16`). Release builds use `DebugType none` (`:21`). Translations are both embedded and copied to the output (`:27-28`). Imports `tools/ReleaseLayout.targets` (`:31`). |
| Integration checks | `tests/WearableDistributor.IntegrationChecks.csproj` | `Exe`, `net10.0-windows`, `UseWPF`, project reference to `src`. No test framework package. |
| UI preview | `tools/UiPreview/WearableDistributor.UiPreview.csproj` | `Exe`, WPF, references `src`. Entry point `WearableDistributor.UiPreview.Program`. |

There is no `.sln`, no `Directory.Build.props`, no `global.json` and no CI config in the repo. `README.md:13` says to build with the .NET 10 SDK. `docs/RELEASE_VERIFICATION_0412.md` records SDK 10.0.401 and runtime 10.0.12.

### 1.2 Dependencies

- Direct: `Mutagen.Bethesda.Skyrim 0.54.4` (`src/WearableDistributor.csproj:24`).
- Transitive (31 packages, fully pinned with hashes, commits and license evidence in `docs/RESOLVED_DEPENDENCIES.json`, summarised in `THIRD_PARTY_NOTICES.md`):
  - Mutagen.Core/Kernel
  - Loqui, Noggog.CSharpExt, Reloaded.Memory, NexusMods.Paths
  - GameFinder.* (Common, RegistryUtils, StoreHandlers.GOG/Steam/Xbox, Wine), all **GPL-3.0**
  - DynamicData, System.Reactive, FluentResults, OneOf, StrongInject
  - K4os LZ4/xxHash, SharpZipLib, ini-parser (`INIFileParser.dll`), ValveKeyValue
  - System.IO.Abstractions/Testably, TransparentValueObjects
  - Microsoft.Extensions.*.Abstractions 9.0.4
- GameFinder ships transitively, but **the app never calls it**. Game discovery is hand-rolled (see 3.1).
- Licensing conflict: `LICENSE` is MIT, but the bundled binary links GPL-3.0 code. `THIRD_PARTY_NOTICES.md` (draft, "review draft") and `docs/DEPENDENCY_REVIEW.json` hold binary releases until corresponding-source delivery is sorted out. A Nexus "quarantine" of the v0.4.11 ZIP is mentioned in `THIRD_PARTY_NOTICES.md` and `DEPENDENCY_REVIEW.json`. `licenses/` contains GPL-3.0 text, package notices and upstream license evidence for each commit.

### 1.3 Build and packaging pipeline

- Dev build: `dotnet build src/WearableDistributor.csproj -c Release`. Output goes to `src/bin/Release/net10.0-windows/` (`README.md:13`, `README.md:106-110`).
- Release: `tools/Publish-Release.ps1` (PowerShell, Windows paths) runs these steps:
  1. **Refuses to run** unless `docs/DEPENDENCY_REVIEW.json.approved_for_binary_distribution == true` and the notice files exist (`:8-16`).
  2. Reads `<Version>` from the csproj (`:18-20`).
  3. Runs the integration checks unless `-SkipChecks` is passed (`:42-45`).
  4. Runs `dotnet publish -r win-x64 --self-contained false` with NuGet audit into `app/Runtime`, passing `ReleaseLayoutRoot=app` (`:46`).
  5. Copies docs, licenses and selected source extensions into a source bundle (`:48-67`).
  6. Zips the app (`SkyrimSPIDPatchGenerator-v<ver>-preview-win-x64-<ts>.zip`) and the source bundle, then re-reads every entry to verify them (`:68-85`).
  7. Writes SHA256 sums (`:86`). Nothing is uploaded.
- `tools/ReleaseLayout.targets` runs after Publish when `ReleaseLayoutRoot` is set. It uses the SDK `CreateAppHost` task to put a root `SkyrimSPIDPatchGenerator.exe` whose managed entry is `Runtime/SkyrimSPIDPatchGenerator.dll`, keeps `DisableCetCompat=true`, and deletes the duplicate exe in `Runtime/` (`:5-21`). It fails unless the publish is framework-dependent, non-single-file win-x64 (`:8-9`). Layout rationale is in `docs/APP_LAYOUT.md`.
- `app/` is a committed binary build with 80 tracked files: root EXE, `Runtime/` with all DLLs, `Documentation/`, `START-HERE.txt`. Its last commit is `3acde78` (v0.4.11), and `app/START-HERE.txt` says v0.4.11. The source is 0.4.12, so the committed binary is stale. It also amounts to a GPL binary in a public repo while binary distribution is formally on hold.
- `tools/UiPreview` (`tools/UiPreview/Program.cs`) has these modes:
  - `wizard` / `review` / `main` / `settings` with `--small`, `--check` and `--render <png>`: render windows with sample data, run minimum-size layout checks, and produce PNG docs screenshots (`:28-91`).
  - `workflow-checks`: runs `WorkflowChecks.cs` and `WardrobeUiChecks.cs` live WPF assertions.
  - `scan <Data> <plugins.txt> <report>`: a read-only scan audit against a real install (`:189-206`).
  - It isolates settings through `WEARABLE_DISTRIBUTOR_SETTINGS_DIR` and sets `WEARABLE_DISTRIBUTOR_NO_AUTOSCAN=1` (`:18-21`).

### 1.4 Test setup (`tests/`)

The test project is a console program (`tests/Program.cs`) with top-level statements and hand-written `Assert`/`Check` helpers. Run it with `dotnet run --project tests/WearableDistributor.IntegrationChecks.csproj -c Release`. Each run:

- Creates a unique `test-results/integration-<ts>-<id>/` folder and redirects `LOCALAPPDATA` and `WEARABLE_DISTRIBUTOR_SETTINGS_DIR` into it (`tests/Program.cs:11-14`). Backups and settings never touch the real profile.
- With no args, runs the full synthetic suite (`:29-114`). It exits with a failure if `CurrentRegressionChecks.Failed > 0` (`:112`).
- Accepts sub-commands through args (`:16-28`): `localization`, `language-ui[-preview]`, `variant-installed`, `mesh-audit`, `visibility` and `audit`.

The latest recorded result is 190 assertions, of which 65 are localization checks. The live WPF suite adds 128 more (`docs/RELEASE_VERIFICATION_0412.md`).

| File | Covers | Data |
|---|---|---|
| `Program.cs` (inline) | Generate, merge, repatch and variant naming; legacy migration; SkyPatcher output; `CheckRuleSemantics` (`:151`) for OR/AND audience semantics and chance; `CheckOutputSafety` (`:210`) for locks, rollback, backup and linked paths | Synthetic: in-memory `PluginPatchOptions`, fake plugin names, Mutagen read-back |
| `PackageChecks.cs` | ZIP export layout: ESP and INI at root, manifest included | Synthetic |
| `InventoryHealthChecks.cs` | `PatchHealthService` on merged output | Synthetic |
| `ScannerChecks.cs` | plugins.txt `*` semantics, dependency ordering, `WearableFilterService` reasons; calls `UniformedProtectionChecks` (`:11`) | Synthetic fixtures |
| `UniformedProtectionChecks.cs` | Guards and soldiers excluded from all audiences, including template variants | Synthetic profiles |
| `ScanReviewChecks.cs` | Real `WearableScanService.Scan` over **binary fixture plugins it writes itself**: implicit `.ccc` masters, leveled templates, occupation labels | Synthetic ESM/ESP written with Mutagen (no real Skyrim.esm) |
| `OutputReviewChecks.cs` | Removal down to an empty inventory, NextFormID=0 repair, section swap detection, backup restore | Synthetic |
| `OutfitSelectionChecks.cs` | Body-slot compatible set selection | Synthetic |
| `MeshSafetyChecks.cs` | Missing female meshes, `meshes\meshes` BodySlide misplacement, path normalisation | Synthetic temp files |
| `VariantChecks.cs` | Colour and torn variant planning (`OutfitVariantPlan`), presets summary | Synthetic |
| `WardrobeChecks.cs` | Weighted pools: schema 7, single shared rule owner, member removal and ownership transfer, invalid weights | Synthetic |
| `CurrentRegressionChecks.cs` | Assorted regressions: privacy-safe logs (`:199`), protected factions, and more | Synthetic |
| `LocalizationChecks.cs` | Catalog loading, culture routing, placeholder validation, byte-identical output across languages | Synthetic |
| `LanguageWindowChecks.cs` | Opt-in live WPF language switching (needs a desktop session) | Synthetic, WPF |
| `InstalledAudit.cs` | `audit <Data> <report>`: full scan, audience preparation and preset caching timing | **Real install** |
| `InstalledVisibilityAudit.cs` | `visibility <Data> <report>`: mesh visibility for suspect plugins | **Real install** |
| `InstalledVariantAudit.cs` | `variant-installed <Data> <report> <plugins…>` | **Real install** |
| `MeshRepairAudit.cs` | `mesh-audit <Data> <report>` | **Real install** |

Everything in the default run is synthetic and needs no game. The four "Installed*"/"MeshRepair" audits and `UiPreview scan` need a real Skyrim Data folder. All projects target `net10.0-windows` with `UseWPF`, so none of them **builds or runs on macOS or Linux** in their current form (`EnableWindowsTargeting` allows cross-compiling, but WPF will not run).

---

## 2. Architecture

### 2.1 Entry points and windows

- `src/App.xaml` merges `UiTheme.xaml` and sets `ShutdownMode=OnMainWindowClose`.
- `src/App.xaml.cs`:
  - Registers global exception handlers. The UI handler logs, shows an APP-1002 dialog and **does not** mark the exception handled (`:12-23`).
  - Registers AppDomain and TaskScheduler handlers (`:24-25`) and redirects WPF binding traces to `SupportLog` (`:26-28`).
  - `OnStartup`: `Loc.InitializeFromSettings()` → `StartupWindow` splash → `MainWindow` created at `ApplicationIdle`, and the splash closes on `ContentRendered` (`:31-51`).
  - `App.WriteDiagnostic` (`:59`) is a static facade over `SupportLog.Record`, and **domain services call it everywhere** (see 4.4).
- `src/StartupWindow.cs`: borderless 520×340 splash with `LoadingIcon`, stage text and elapsed timer.
- `src/MainWindow.xaml` (452 lines) and `MainWindow.xaml.cs` (982 lines): the sidebar has three nav "pages" built from RadioButtons: Outfits (library), My patch (inventory) and Settings (`MainWindow.xaml:75-90`). `MainWindow.Language.cs` handles live language switching by rebuilding the window and copying session state across (`:22`, `:117`, `:141`).
- Secondary windows (all code-built in C#, no XAML):

| Window | Purpose |
|---|---|
| `ScanLocationWindow` | Pick a discovered MO2, Vortex or game location |
| `PatchOptionsWindow` (849 lines) | FOMOD-style per-outfit wizard: parts, audiences, chance, sex, merchants, variants, pools |
| `WardrobePoolWindow` | Random outfit pools |
| `PatchReviewWindow` | Pre-write review with estimates, conflicts and slots |
| `ActivityHistoryWindow` | Activity history |
| `SupportReportWindow` | Error reports |
| `TextPromptWindow` | Simple text input |

### 2.2 Data flow

```
App → MainWindow.LoadPreferences (PreferencesService.Load ← %LOCALAPPDATA%\WearableDistributor\settings.json)
  → [auto-scan unless NO_AUTOSCAN / recovery mode]  MainWindow.xaml.cs:93-104
SCAN   ScanLocationDiscovery.Discover (Task.Run)  MainWindow.xaml.cs:207-212 → ScanLocationWindow
       WearableScanService.Scan(root, prefs, baseline, progress, ct)  MainWindow.xaml.cs:294-297
         ├ GameDataLocator / Vortex staging fallback / PatchFileDiscovery
         ├ load order: plugins.txt + Skyrim.ccc + implicit masters, or dependency-inferred
         ├ per-plugin Mutagen binary overlay → staged snapshot → commit (atomic per plugin)
         ├ NPC profiles (templates, leveled, placed/quest evidence), targets, vendors, containers
         └ armour → ArmorAddon worn model paths → SupportedGender + MeshAssetIndex evidence
       → WearableScanResult {Plugins, Npcs, Targets, LoadOrder, PatchFiles, DistributionRules, Diagnostics}
AUDIENCE  new AudiencePreparation(targets, npcs)  (Task.Run)  MainWindow.xaml.cs:572
         ├ NpcTargetingService (collections, groups, roles, races, Resolve → ResolvedNpcFormIds)
         ├ UniformedNpcPolicy (applied to population)
         └ DistributionPresetCatalog (pre-warmed for Any/Female/Male)
CONFIGURE PatchOptionsWindow(selected, …, preferences.DistributionSettings)  MainWindow.xaml.cs:610
         ├ OutfitPartPresets / OutfitPartSelection / OutfitPartsEditor
         ├ OutfitGenderPolicy / OutfitMeshPolicy (validation notices)
         ├ MerchantStockService (trader categories)
         └ WardrobePoolWindow  PatchOptionsWindow.cs:771
REVIEW   PatchReviewWindow(options, CountMatchingNpcs, overlaps…)  MainWindow.xaml.cs:656
GENERATE PatchGenerator.Generate(options, outputDir, framework, skipped, progress)  (Task.Run) MainWindow.xaml.cs:684
         ├ validate → PatchOutputTransaction.Acquire(lock) → EnsureNoInterruptedWrite
         ├ read previous manifest (PatchInventoryService.ReadManifest)
         ├ open/create WearableDistributor.esp (Mutagen SkyrimMod), stable EditorIDs → OTFT
         │    + OptionalPartLists / VariantPartLists (LVLI)
         ├ DistributionRuleCompiler.Compile → SPID/SkyPatcher lines; MergeIni with existing
         ├ WardrobePools.Rebuild; OptionalPartLists.Prune; MerchantStockService.Stage
         ├ write temp ESP/INI/manifest in <out>\.WearableDistributor-<guid>\; read back & validate
         └ PatchOutputTransaction.Commit (snapshot→backup, move, rollback on failure)
INVENTORY DetectedPatchReader.Read(PatchFileDiscovery.Find(...))  MainWindow.xaml.cs:755
         PatchHealthService.Inspect; PatchInventoryService.Remove/RestoreLastBackup/ExportReport (:895,:904,:914)
PACKAGE  PatchPackageService.Export(folder, zip)  MainWindow.xaml.cs:931
```

### 2.3 Module list (`src/*.cs`)

| File | Lines | Responsibility |
|---|---|---|
| `App.xaml.cs` | 68 | Startup sequence, global exception handlers, `WriteDiagnostic` facade |
| `StartupWindow.cs` | 39 | Splash window with progress stage and elapsed time |
| `MainWindow.xaml(.cs)` | 452 / 982 | Shell: library grid, scan orchestration, audience prep, configure/review/generate flow, inventory, settings, file dialogs, Steam/registry discovery |
| `MainWindow.Language.cs` | 218 | Live language switch: rebuilds the window, copies session, grid and scroll state |
| `ActivityHistory.cs` | 29 | In-memory activity log (1000 entries, never persisted), dispatcher-marshalled |
| `ActivityHistoryWindow.cs` | 53 | DataGrid view of activity |
| `AudiencePreparation.cs` | 36 | Builds the targeting service and warms all role, race and preset caches once per scan |
| `BuildInfo.cs` | 15 | Version label, settings root (env override), refuses experimental test output folders |
| `DetectedPatchReader.cs` | 134 | Reads generated ESP/INI/manifest triples found anywhere; recovers outfits from the ESP when the manifest is missing |
| `DistributionPresetCatalog.cs` | 54 | Quick audience presets (common groups, factions, unique, per-mod) resolved from the scan |
| `DistributionRuleCompiler.cs` | 150 | Validates audiences and compiles SPID `Outfit =` lines or SkyPatcher `filterByNpcs` lines; form ID parsing |
| `FactionAudienceCatalog.cs` | 34 | Hard-coded faction/guild → EditorID membership table (18 groups) |
| `GameDataLocator.cs` | 47 | Walks up from scan/profile/cwd/exe looking for `Skyrim.esm` or `ModOrganizer.ini gamePath` |
| `GeneratedDistributionIndex.cs` | 39 | Parses its own INI section headers (`; Plugin — N piece(s)` / `; Outfit:`) into an index |
| `LoadingIcon.cs` | 68 | Animated vector icon (Viewbox) |
| `Localization.cs` | 219 | `Loc`: JSON catalogs (embedded plus overlay), culture resolution, `Tr` markup extension, converters |
| `MerchantStockService.cs` | 97 | Classifies vendor containers; builds and compiles SkyPatcher `addOnceToContainers` rules |
| `Models.cs` | 279 | POCOs: `WearableRecord`, `PluginEntry`, `KeywordChoice`, `PluginPatchOptions`, `DistributionTargetRule`, `NpcTargetProfile`, `AppPreferences`, `PatchManifest(Entry)`, `SavedDistributionOptions`, … |
| `NpcTargetingService.cs` | 294 | Collections, group, role and race taxonomy, matching (OR within category, AND across categories), `Resolve` → explicit NPC FormIDs |
| `OptionalPartLists.cs` | 70 | LVLI-per-optional-part (ChanceNone = 100 − chance); pruning; validation |
| `OutfitGenderPolicy.cs` | 31 | Requires a matching sex when parts are single-sex; one hard-coded plugin exception |
| `OutfitMeshPolicy.cs` | 150 | `MeshAssetIndex` (loose files plus BSA directory listings) and missing-mesh diagnostics |
| `OutfitPartPresets.cs` | 86 | Part presets (Balanced, Light accessories, Essentials, Complete); lewd and wig detection by name regex |
| `OutfitPartSelection.cs` | 75 | Body-slot parsing and compatible-set heuristics |
| `OutfitPartsEditor.cs` | 132 | WPF part grid (required/optional/excluded, chance, colour) |
| `OutfitVariantPlan.cs` | 60 | Groups colour and torn variants into branches by normalised name plus exact slots |
| `PatchFileDiscovery.cs` | 34 | Bounded directory walk for generated ESP/INI/manifest files |
| `PatchGenerator.cs` | 554 | Core generate, merge and validate pipeline; stable EditorIDs; INI merge; output-set validation |
| `PatchHealthService.cs` | 106 | Per-entry health: missing files, records, sections, removed source parts |
| `PatchInventoryService.cs` | 214 | Manifest read and legacy import, entry removal, backup restore, JSON report export |
| `PatchOptionsWindow.cs` | 849 | Wizard UI and per-outfit page state |
| `PatchOutputTransaction.cs` | 276 | Lock file, managed-path allow-list, snapshot backups, commit, rollback, restore |
| `PatchPackageService.cs` | 78 | Exports generated files plus instructions to a mod-manager ZIP |
| `PatchReviewWindow.cs` | 175 | Review dialog with estimates, overlaps and slots |
| `PreferencesService.cs` | 100 | Load, normalize, atomic save with `.bak`; schema bump logic |
| `ScanLocationDiscovery.cs` | 147 | MO2 instance and profile discovery, USVFS detection, Vortex staging roots |
| `ScanLocationWindow.cs` | 33 | Location picker UI |
| `SupportLog.cs` | 225 | Privacy-safe JSONL diagnostics (event ids, exception kinds, no messages or paths); report builder |
| `SupportReportWindow.cs` | 55 | Save or copy error report; open logs folder |
| `TextPromptWindow.cs` | 30 | Modal text prompt |
| `UiTheme.cs` | 75 | Code-side theme helpers, dark title bar via DWM P/Invoke, scroll chaining |
| `UiTheme.xaml` | 90 | Global styles and colour brushes |
| `ValidationNotice.cs` | 45 | Inline warning and error card with expandable details |
| `VariantPartLists.cs` | 81 | Builds and validates the nested colour → garment LVLI tree |
| `WardrobePoolWindow.cs` | 134 | Pool editor UI |
| `WardrobePools.cs` | 185 | Weighted random-outfit pools: OTFT → choose-one LVLI → UseAll bundles; shared rule ownership |
| `WearableContentClassifier.cs` | 29 | Flags "mixed content" plugins (non-equipment records unrelated to the armour) |
| `WearableFilterService.cs` | 145 | Plugin exclusion heuristics (name terms, body mods, perk/magic overhauls), existing-distribution detection, INI operand extraction |
| `WearableScanService.cs` | 553 | The scanner (see 3.2) |

---

## 3. Domain behaviour

### 3.1 Finding the game, MO2 and Vortex

- `GameDataLocator.Find` (`src/GameDataLocator.cs:9-44`):
  - Uses the scan root, or `root\Data`, if it contains `Skyrim.esm`.
  - Otherwise walks **up to 6 parents** from the scan root, profile dir, cwd, process path and `AppContext.BaseDirectory`, collecting `X` and `X\Data`. It also parses any `ModOrganizer.ini` it finds for `gamePath=` (handles `@ByteArray(...)` and doubled backslashes, `:26-37`).
  - Falls back to the saved base path. The validity test is only `Directory.Exists && File.Exists(Skyrim.esm)` (`:46`).
- `MainWindow.TryFindDataFolder` (`src/MainWindow.xaml.cs:132-161`) is the standalone fallback. It checks:
  - Program Files (x86) and Program Files Steam paths
  - Hard-coded `C:\GOG Games\…` and **`H:\SteamLibrary\…`** (a developer-specific path, `:142`)
  - Registry `HKCU\Software\Valve\Steam\SteamPath` and `HKLM\SOFTWARE\(WOW6432Node\)Bethesda Softworks\Skyrim Special Edition\Installed Path` (`:147-149`)
  - Regex-parsed `libraryfolders.vdf` (`:153-156`)
  It does not cover Game Pass/Xbox, Epic or GOG through the registry, nor Linux/Proton prefixes. GameFinder could do this but is unused.
- `ScanLocationDiscovery.Discover` (`src/ScanLocationDiscovery.cs:28-100`):
  - Detects MO2 USVFS injection by enumerating process modules for `usvfs_x64.dll` or `usvfs_x86.dll` (`:16-26`).
  - Collects `ModOrganizer.ini` from the parents of several origins and from `%LOCALAPPDATA%\ModOrganizer\*` (max 100 instances, `:47-57`).
  - Parses `General/gameName` (must be "Skyrim Special Edition"), `gamePath`, `selected_profile`, `Settings/base_directory`, `profiles_directory` and `mod_directory`, with `%BASE_DIR%` expansion (`:59-90`, INI reader `:123-137`).
  - Reports how many plugins.txt entries are visible in Data (`:115-121`).
  - Finds Vortex staging by probing **every fixed drive** for `Vortex Mods\skyrimse`, `Vortex Mods\Skyrim Special Edition` and `Games\Vortex Mods\skyrimse` (`:102-113`). Vortex's own `state` and settings are not read.
- Scan-time fallback: when Data contains only official plugins and no profile is chosen, the scan silently switches to the Vortex staging folder (`src/WearableScanService.cs:60-74`). Staging includes disabled mods.

### 3.2 Reading plugins (Mutagen)

- **No Mutagen `LoadOrder`, `GameEnvironment` or `LinkCache` is used anywhere.** The scanner builds its own load order and its own override resolution.
  - Order sources: `ReadProfilePluginOrder` honours `*` markers in plugins.txt (`:439-447`). `ReadImplicitPluginOrder` reads `Skyrim.ccc` (`:449-461`). `OrderByDependencies` infers order from master lists (`:463-473`).
  - Official masters come first (`:34`, `:79-93`).
  - Master validity is checked recursively (`:110-115`).
- Each plugin is opened as `SkyrimMod.CreateFromBinaryOverlay(path, SkyrimRelease.SkyrimSE)`: first for headers (`:100`), then for records (`:144`). Records are staged per plugin and committed only if the whole plugin parses, giving "last plugin wins" by FormKey (`:199-235`). `SkyrimRelease.SkyrimSE` is hard-coded, so VR and GOG are not distinguished.
- Record types read:
  - `Npcs` (`:152`): factions with rank ≥ 0, keywords, packages, template flags (`:410-420`), sex, race and so on (`NpcSnapshot` `:535-553`)
  - `Races`, `Keywords`, `Factions` (vendor flag, merchant container, buy/sell list, `:163-168`), `Containers`, `FormLists`, `Classes`, `Packages`
  - `LeveledNpcs`, `Quests` (all form links, `:196-197`)
  - Placed NPCs and placed objects, via `EnumerateMajorRecords()` on **every** plugin including Skyrim.esm (`:176-195`); the generic records also feed the content classifier
  - `Armors` (ArmorAddons, template armour, playable flag, `BodyTemplate.FirstPersonFlags` as the slot string, `:200-214`)
  - `ArmorAddons` (male and female third-person world model paths and weight-slider flags, `:202-203`)
  - `Outfits` and `LeveledItems` (`:204-207`)
  - `Weapons` (only from plugins that also add armour, `:215-216`)
- Only playable, non-deleted ARMO records **defined by** the plugin (not overrides) become library pieces (`:210`). Official, CC and implicit content is excluded from the library (`:236`).
- Generated output: `PatchGenerator` opens the existing `WearableDistributor.esp` with `SkyrimMod.CreateFromBinary` (or creates a new one) and writes with `BeginWrite.ToPath(...).WithNoLoadOrder().NoNextFormIDProcessing()` (`src/PatchGenerator.cs:98-108`, `:230`). It forces NextFormID to at least 0x800 and above the existing max (`:101-108`).
- Light plugins are not handled explicitly. The output is **not ESL-flagged** (no `SmallMaster` or `Light` usage anywhere), so it takes a full load-order slot.

### 3.3 Reading existing INIs (SPID / SkyPatcher)

- Discovery during a scan: any `*.ini` whose filename contains `_DISTR`, or whose path contains `SkyPatcher` (`src/WearableFilterService.cs:98-100`). All non-comment lines are kept in `result.DistributionRules` (`src/WearableScanService.cs:116-119`).
- Grammar actually parsed (`src/WearableFilterService.cs:112-134`):
  - SPID: only `Outfit|Item = 0xID~Plugin.ext` **or** `Outfit|Item = EditorID`, and only the **first field** (the distributed form). Comments after `;` are stripped.
  - SkyPatcher: operands of `outfitDefault`, `outfitSleep`, `addToOutfits`, `addToLLs` and `addToContainers` in `Plugin.esp|hexID` form.
  - The result answers one question: "is this source plugin already distributed by another INI?" (`HasExistingDistribution`, `:102-107`; `WearableScanService.cs:255-259`).
- Gaps versus full SPID grammar:
  - Other record types are ignored: Spell, Perk, Item-only nuance, Shout, LevSpell, Package, Keyword, DeathItem, Faction, SleepOutfit, Skin.
  - Filter fields are not parsed: StringFilters with `+`, `-` and `*` wildcards; FormFilters; level ranges; traits; count/index; chance.
  - Newer forms are not handled: `Plugin.esp|0xID` FormIDs, `~`-less local IDs, and SPID 7 sections, `[...]` headers or `.ini` "distribution sets".
  - Variable spacing inside the FormID token and lowercase `0X` mostly work through case-insensitive regexes. Files in subfolders are read even though SPID only loads `Data\*_DISTR.ini`.
- Own-output parsing:
  - `GeneratedDistributionIndex` (`src/GeneratedDistributionIndex.cs:12-38`) relies on the app's own comment-header convention, `; <Plugin> — N piece(s)` followed by `; Outfit: <name>`. Hand edits that break those headers break merging and validation.
  - `PatchGenerator.MergeIni` (`src/PatchGenerator.cs:306-363`) replaces sections keyed by source plugin and outfit name, or by generated outfit FormID.
- MO2 `ModOrganizer.ini` is parsed by two separate ad-hoc readers (`GameDataLocator.cs:27-37`, `ScanLocationDiscovery.cs:123-137`).

### 3.4 NPC classification and audiences

- Population built by the scanner:
  - Each NPC base gets a `NpcTargetProfile` (`Models.cs:133-156`) with: adult, humanoid, unique, child; `UsesTemplateInventory`; template `Variants` resolved through direct and leveled templates, with missing, cyclic or unbounded branches excluded (`WearableScanService.cs:300-420`, `docs/ARCHITECTURE.md` "Scan snapshot"); encounter evidence from placed refs, leveled reachability and quest links; and occupation tags from package EditorIDs.
  - Diagnostics summarise counts (`:369-372`).
- `NpcTargetingService` (`src/NpcTargetingService.cs`):
  - Collections: "Skyrim + official DLC", "All installed NPCs", plus one per mod (`:8-9`, `:76`).
  - Groups come from a hard-coded keyword → word-alias table (`:34-47`, for example Bandits, Mages, Farmers, Merchants, Nobles, Elves). They are matched against tokenised EditorIDs of factions, classes and keywords. Negative evidence ("exclud…", "not") is respected (`:239`). Farm work also uses package evidence.
  - `BuildRule` (`:118`) and `Resolve` (`:165`) compute `ResolvedNpcFormIds` and `EstimatedNpcCount`. Matching: alternatives within a category are OR, categories are AND, separate audiences are OR (`Matches` `:174`). Caches are per scan (`:24-31`).
- `FactionAudienceCatalog` (`src/FactionAudienceCatalog.cs:8-28`): 18 named factions and guilds mapped to vanilla, DLC and CC faction EditorIDs. Membership is checked against resolved scan forms.
- `DistributionPresetCatalog` (`src/DistributionPresetCatalog.cs:13-53`): 23 common groups, the factions and "Unique NPCs", for each collection. Faction and bandit groups also get role sub-presets (up to 32). Labels carry counts and protection warnings. Cached by sex.
- `UniformedNpcPolicy` (`src/UniformedNpcPolicy.cs`): a camel-case and acronym-splitting word test over EditorIDs and names of NPCs, factions, classes, keywords and outfits.
  - Protected words include guard, soldier, legion, stormcloak, thalmor, penitus oculatus, dawnguard and vigilant, plus `CW` with `Imperial` or `Sons` (`:32-48`).
  - Protected NPCs (including any template variant) are excluded from **all** audiences, which `ApplyToPopulation` marks (`:8-21`).
  - Guards are a separate, narrower flag (`:23-31`).

### 3.5 Sex and mesh safety

- Sex detection (`src/WearableScanService.cs:284-301`):
  - A piece is `Both`, `Female` or `Male` depending on whether its resolved ArmorAddons have non-empty male and female worn model paths. One hard-coded exception covers Obi's Lunar Claw outfit (`OutfitGenderPolicy.cs:25-30`).
  - `OutfitGenderPolicy.RequiredGender` / `ValidationIssue` (`:8-22`) blocks mixed single-sex parts and forces NPC sex to match.
  - ⚠ **Likely bug:** in Skyrim an ARMA with an empty female model falls back to the male model. A male-path-only addon is therefore usually unisex, yet the app classifies it as "Male" and blocks distribution to female NPCs.
- Mesh presence (`src/OutfitMeshPolicy.cs`):
  - `MeshAssetIndex` checks loose files under the baseline Data root and the directory listings of **all top-level `*.bsa`** files, without checking whether a BSA is actually loaded (`:32-67`, `:69-83`).
  - It also checks `_0`/`_1` weight pairs (`:106-107`) and detects BodySlide `meshes\meshes` misplacement (`:85-94`, `:126-128`).
  - "Missing" is reported only when the scan root is real game Data (`WearableScanService.cs:270`). The index is built on baseline Data, so with MO2 the VFS view is used, while Vortex staging is reported as unknown.
  - Gaps: no first-person models, no race-specific `AdditionalRaces` ARMA logic, no NIF integrity checks.

### 3.6 Chance, weights and generated records

- **Overall chance:** one SPID `Outfit` line per outfit. All audiences are unioned into **one explicit list of NPC FormIDs** (not filters), so overlapping audiences give a single roll (`src/DistributionRuleCompiler.cs:64-81`).
  - Line format: `Outfit = 0xID~WearableDistributor.esp|NONE|<npc1>,<npc2>,…|NONE|F/-C|NONE|<chance>`. The traits are `-C` (not child) with an optional `F` or `M` (`:63`, `:80`).
  - Lines can be very long: up to 4 MB and 100k targets (`:10-13`, `:107`).
  - Explicit NPC lists mean that NPCs added by mods installed later are not covered until the user rescans and regenerates.
- **Legacy/API path (no resolved roster):** emits helper `Keyword = WD_Target_<hash>|…` and `WD_Audience_<hash>|a+b` lines, then `Outfit = …|WD_Audience_…|NONE|…|chance`. This implements OR/AND logic without multiplying rolls (`:83-106`).
- **SkyPatcher:** `filterByNpcs=Plugin|ID,…:outfitDefault=WearableDistributor.esp|ID` in chunks of 256 (`:69-75`). SkyPatcher NPC rules require 100% chance (`PatchGenerator.cs:55-56`).
- **Optional parts:** each optional piece becomes an LVLI `WD_TestOptional_<hash>` with `ChanceNone = 100 − chance` and one entry (`src/OptionalPartLists.cs:12-24`). The OTFT holds the LVLI instead of the ARMO (`PatchGenerator.cs:157-161`).
- **Matching variants:** `OutfitVariantPlan.Create` builds colour branches of garment families (`src/OutfitVariantPlan.cs:23-59`). `VariantPartLists.Build` writes the tree: a choose-one colour LVLI, a UseAll bundle per colour, and a choose-one LVLI per garment carrying the group chance (`src/VariantPartLists.cs:13-33`).
- **Weighted wardrobes:**
  - Structure: `SSPG_Wardrobe_<hash>` OTFT → `_ChooseOne` LVLI (not UseAll) → per-member UseAll bundle LVLIs (`src/WardrobePools.cs:73-115`).
  - **Weight is implemented by repeating the bundle entry `weight` times** (`:93`). Limits are 20 members × weight ≤ 10, keeping the list under Skyrim's 255-entry LVLI limit (`:16`, `:124`).
  - One shared SPID rule is emitted by the "owner" member, which is the lexicographically first EditorID (`:99-109`). Pools require SPID (`:37`).
- **Stable IDs:**
  - Outfit EditorID = `WD_<plugin≤48 or 24>_<sha8(plugin)>[_<outfitName≤24>]` (`PatchGenerator.cs:291-305`). Name collisions are rejected (`:49-50`).
  - FormIDs are reused by EditorID lookup, so repeated generation is idempotent for records. The manifest `GeneratedAtUtc` changes on every run.

### 3.7 Output

- Files (allow-listed in `PatchOutputTransaction.ManagedPaths`, `src/PatchOutputTransaction.cs:14-19`):
  - `WearableDistributor.esp` (Mutagen-written ESP)
  - `WearableDistributor_DISTR.ini` (SPID) **or** `SKSE/Plugins/SkyPatcher/npc/WearableDistributor/WearableDistributor.ini`
  - `WearableDistributor.patch.json` (manifest)
  - Optional SkyPatcher container INI (`MerchantStockService.RelativePath`)
  - The fixed names mean **only one output mod per load order**. An output folder cannot mix SPID and SkyPatcher (`PatchGenerator.cs:273-285`).
- Generation is incremental: the previous manifest, ESP and INI are merged, selected entries are replaced, others are retained, and stale records are removed (`PatchGenerator.cs:63-78`, `:196-221`).
- Validation before commit: the ESP is read back (`:370`), the INI is checked (`:387`) and the whole output set is checked (`:440`). Wardrobe, variant and optional graphs are validated too.
- Transactions (`src/PatchOutputTransaction.cs`):
  - An exclusive `.WearableDistributor.lock` with `DeleteOnClose` (`:40-55`).
  - A refusal if the last snapshot is still in state "Ready", which signals an interrupted write (`:64-69`).
  - Snapshot copies with SHA256 into `%LOCALAPPDATA%\WearableDistributor\Backups\<sha16(root)>\<ts>-<id>\backup.json` (`:56-62`, `:85-104`).
  - Staged files are moved with `File.Move(overwrite)`, with automatic rollback (`:112-140`).
  - Retention is the last 10 backups (`:144`). Restore is provided (`:149`).
  - Multi-file atomicity and power-loss safety are explicitly *not* guaranteed (`docs/ARCHITECTURE.md`).
- Packaging: `PatchPackageService.Export` validates the output set and zips only the generated files plus a README listing required plugins and engines (`src/PatchPackageService.cs:13-…`).

### 3.8 Settings, presets and schema versions

- Location: `%LOCALAPPDATA%\WearableDistributor\settings.json`, overridable through `WEARABLE_DISTRIBUTOR_SETTINGS_DIR` (`src/BuildInfo.cs:8-9`, `src/MainWindow.xaml.cs:29`).
- Model: `AppPreferences` (`src/Models.cs:165-186`):
  - Paths: Data, base Data, plugins.txt, output, backup output
  - Framework, default chance, language, accessories flag
  - Plugin sets: ignored, unhidden, included, disabled
  - Extra exclusions, `SmartFilterRevision`
  - `DistributionSettings` (per outfit key) and `DistributionPresets` (reusable), both `SavedDistributionOptions` (`:241-258`)
  - `PatchSearchFiles`
- `PreferencesService` (`src/PreferencesService.cs`):
  - `Load` deserializes and `Normalize`s (`:10-47`).
  - `Save` writes to a temp file with WriteThrough, copies the old file to `.bak`, then moves the temp into place (`:51-67`).
  - Corrupt settings put the app in a recovery mode that does not overwrite them (`MainWindow.xaml.cs:105-120`).
  - Import and export use the same format (`MainWindow.xaml.cs:940-962`).
- **Schema** is "computed", not migrated (`PreferencesService.cs:20-45`):
  - Files with schema > 7 are rejected.
  - Otherwise the version is recomputed from content: 2, then 3 (merchant), 4 (merchants-only), 5 or 6 (variants), 7 (wardrobes).
  - "Migrations" are normalisations. For example, `SmartFilterRevision < 2` clears `IncludedPlugins` (`:34-38`).
  - The manifest uses the same scheme in `PatchGenerator.cs:210-214` and `WardrobePools.cs:113`. `DetectedPatchReader` manages schemas 1-7 (`DetectedPatchReader.cs:93`).
  - ⚠ Bug: the line that assigns 5 or 6 **overwrites** the 3/4 assignments, which makes those lines dead code. This happens in both `PreferencesService.cs:42-44` and `PatchGenerator.cs:210-214`. Also, schema 7 detection in prefs ignores `DistributionPresets` (`:45`).
  - `PROJECT.md` still says "schema 4". It is outdated.
- Legacy import: `PatchInventoryService.ReadLegacy` (`:48`) rebuilds a manifest from the ESP and INI headers for pre-manifest outputs.

### 3.9 Localization

- `Loc` (`src/Localization.cs`):
  - Catalogs are JSON `{language, name, strings{english→translated}}`, embedded as resources and merged with overlays from the `Translations/` folder next to the exe (`:28`, `:59-104`). Placeholders `{0}` are validated (`:105-117`).
  - Lookup is **keyed by the English source string** (`T`, `:23-27`). XAML uses `{local:Tr Key=xaml.<hash>}` keys.
  - Language comes from the Windows UI culture or an explicit choice, with parent-culture fallback and a guard so Traditional Chinese never resolves to Simplified (`:9-22`).
- Catalogs: `src/Translations/en.json` has 661 strings, and `de`, `fr`, `es` and `zh-Hans` have 659 each. Contributor guide: `docs/TRANSLATING.md`.
- Domain exception messages, scan diagnostics and generated INI comments are **English-only**. Only UI call sites wrap them in `Loc.T/F`.

### 3.10 Logging and diagnostics

- `SupportLog` (`src/SupportLog.cs`):
  - Typed `DiagnosticEvent` codes (for example `RegistryDiscoveryFailed=1200`, `:16`). Entries record exception kind, reason and method token only, with no messages or paths.
  - JSONL files `support-<session>-<part>.jsonl` under `SettingsRoot\SupportLogs`, with at most 20 files and 2000 entries (`:37`, `:48-49`).
  - Report generation and saving (`:145`, `:224`), surfaced through `SupportReportWindow`.
- `ActivityHistory` is an in-memory user-visible log that is never persisted (`src/ActivityHistory.cs`).
- There is no `ILogger` or structured logging framework.

---

## 4. UI

### 4.1 Framework and patterns

- WPF only. `MainWindow` is XAML. All other windows and editors are **built imperatively in C#** (`new DataGrid`, `new StackPanel`, …), for example `PatchOptionsWindow.cs` (849 lines) and `WardrobePoolWindow.cs`.
- No MVVM framework, no commands, no view-models beyond small INotifyPropertyChanged POCOs: `WearableRecord` (`Models.cs:5`), `WardrobePoolWindow.Member` (`:13`), `PatchOptionsWindow.SelectableChoice` (`:840`) and `PageState` (`:817`). Logic lives in code-behind.
- Reusable bits:
  - `UiTheme.Caption`, `UiTheme.Button(primary)` and `UiTheme.Card` (`src/UiTheme.cs:34-50`)
  - `UiTheme.EnableScrollChaining`, which hands wheel input from nested grids to the page scroller (`:52-71`)
  - `ValidationNotice` (card plus expandable details), `LoadingIcon`, `OutfitPartsEditor`
  - `WrappingTextTemplateSelector` for wrapping button captions (`Localization.cs:127`)
  - `TrExtension` (`Localization.cs:120`)
- Workflow: sidebar radio nav → library DataGrid with batch checkboxes and a right-click "Configure this outfit" → wizard pages per outfit (sidebar of steps) → review → generate. Inventory ("My patch") offers repair, remove, restore and export.

### 4.2 Theme tokens (`src/UiTheme.xaml`)

| Token | Value |
|---|---|
| `AppBackgroundBrush` | `#111820` |
| `SurfaceBrush` | `#19232D` |
| `RaisedBrush` | `#202D39` |
| `BorderBrush` | `#314151` |
| `TextBrush` | `#EAF0F5` |
| `MutedBrush` | `#9EAFBF` |
| `AccentBrush` / `SuccessBrush` / `Accent` | `#5DD6B0` |
| `AccentDarkBrush` | `#173E37` (selected row) |
| `WarningBrush` | `#F0BF70` |
| Primary button text | `#10251E` |

- Dark-only: there is no light or high-contrast theme. The title bar is dark through `DwmSetWindowAttribute(…, 20, …)` (`UiTheme.cs:23-29`, `:73-74`).
- Font: Segoe UI 13 (`UiTheme.xaml:18`, `UiTheme.cs:18-19`). Sizes in use: captions 12, section header 17 SemiBold, page titles 20 and 25, sidebar sub-labels 9-11 (`MainWindow.xaml:70-119`).
- Spacing: there are no named tokens. The values are hard-coded in each style:

  | Element | Padding | Corner radius |
  |---|---|---|
  | Button | `13,9` (margin `0,0,6,0`) | 6 |
  | ComboBoxItem | `10,8` | |
  | ListBoxItem | `7,6` | |
  | DataGrid header / cell | `10,10` / `9,5` | |
  | TabItem | `14,10` | |
  | Card | 16 | 9 |

  (`UiTheme.xaml:24-69`, `UiTheme.cs:46-50`)
- Fully re-templated controls: Button, TextBox, ComboBox, CheckBox, ListBox(Item), GroupBox, Expander, DataGrid (header, cell, row), TabControl/TabItem, ProgressBar (pulsing indeterminate), ScrollBar, ToolTip.

### 4.3 Virtualization and accessibility

- The main library grid has `EnableRowVirtualization` and `EnableColumnVirtualization` set to true (`MainWindow.xaml:191`). The code-built DataGrids keep the WPF defaults, which virtualize, and most have fixed heights such as `Height = 150` (`PatchOptionsWindow.cs:318`) or are hosted in windows capped at `MaxHeight` = work area. Grids nested in outer `ScrollViewer`s (scroll chaining) risk losing virtualization if they are given unbounded height. Lists of large NPC targets use `ListBox MaxHeight=150` (`PatchOptionsWindow.cs:800`).
- Accessibility is **partial**:
  - About 20 `AutomationProperties.SetName` calls on key inputs (`OutfitPartsEditor.cs:56-86`, `PatchOptionsWindow.cs:194,347,349,632,796`, `WardrobePoolWindow.cs:39-61`, `ValidationNotice.cs:20,39`, `LoadingIcon.cs:53`). Only one appears in `MainWindow.xaml` (`:243`).
  - Keyboard focus is visible on buttons (2 px accent border, `UiTheme.xaml:35`).
  - Missing: access keys, `KeyBinding`s, explicit tab order, high-contrast support (hard-coded brushes ignore `SystemColors`), and live-region announcements for status text.
  - Some sidebar text is 9-10 px. Muted `#9EAFBF` on `#111820` is fine for contrast (about 8:1).

### 4.4 Windows-only API inventory

| Category | Location |
|---|---|
| WPF (`System.Windows.*`) | `App.xaml(.cs)`, `MainWindow*.cs/xaml`, all `*Window.cs`, `OutfitPartsEditor.cs`, `ValidationNotice.cs`, `LoadingIcon.cs`, `UiTheme.cs/xaml`, **plus non-UI files** `Localization.cs:6-9` (DataTemplate, IValueConverter, MarkupExtension) and `ActivityHistory.cs:2,16` (`Application.Current.Dispatcher`) |
| P/Invoke | `UiTheme.cs:73-74` `dwmapi.dll DwmSetWindowAttribute`; `WindowInteropHelper` `:26` |
| Registry (`Microsoft.Win32.Registry`) | `MainWindow.xaml.cs:10`, `:147-149` (Steam, Bethesda keys) |
| `Microsoft.Win32` dialogs | `OpenFolderDialog` `MainWindow.xaml.cs:167,180,187,645`; `OpenFileDialog` `:174,813,949`; `SaveFileDialog` `:912,923,940`, `SupportReportWindow.cs:34` |
| Shell and clipboard | `Process.Start(UseShellExecute)` `MainWindow.xaml.cs:842`, `SupportReportWindow.cs:47`; `Clipboard.SetText` `SupportReportWindow.cs:41` |
| Process module probe (MO2 USVFS DLL) | `ScanLocationDiscovery.cs:16-26` |
| Drive enumeration (`DriveInfo` fixed drives, backslash relative paths) | `ScanLocationDiscovery.cs:105-110` |
| `LOCALAPPDATA` / `SpecialFolder.LocalApplicationData` | `BuildInfo.cs:9`, `PatchOutputTransaction.cs:59-61`, `ScanLocationDiscovery.cs:47` (MO2 instances) |
| Program Files / hard-coded drive paths | `MainWindow.xaml.cs:139-142` (`C:\GOG Games`, `H:\SteamLibrary`) |
| Backslash path assumptions | `OutfitMeshPolicy.cs:26-29,90,127,139` (mesh keys are `meshes\…`, and `Path.Combine(root, "meshes\\x")` breaks on Unix); `WearableFilterService.cs:110` (`\WearableDistributor\`); `GameDataLocator.cs:33`, `ScanLocationDiscovery.cs:134` (INI unescaping) |
| Case-insensitive filesystem assumption | Pervasive `OrdinalIgnoreCase` path and plugin comparison. `PatchOutputTransaction.cs:35` checks path containment case-insensitively. Plugin lookup by name assumes a case-insensitive filesystem. |
| CETCompat build property | `src/WearableDistributor.csproj:8-10`, `tools/ReleaseLayout.targets:10,19` |
| `System.Drawing` | **None** (icons go through WPF `BitmapFrame`) |
| PowerShell, win-x64 publish | `tools/Publish-Release.ps1` |

### 4.5 Portability assessment (toward a `net10.0` Core library)

**Could move almost unchanged once the `App.WriteDiagnostic` calls are replaced with an injected `ILogger` or static sink.** That call appears 50+ times across `WearableScanService`, `PatchGenerator`, `PatchOutputTransaction`, `PatchHealthService`, `PatchInventoryService`, `DetectedPatchReader`, `ScanLocationDiscovery`, `GameDataLocator`, `PatchFileDiscovery` and `OutfitMeshPolicy`.

- Models: `Models.cs`. Uses only `INotifyPropertyChanged`, which is fine.
- Scanner and logic: `WearableScanService`, `WearableFilterService`, `WearableContentClassifier`, `NpcTargetingService`, `AudiencePreparation`, `DistributionPresetCatalog`, `FactionAudienceCatalog`, `UniformedNpcPolicy`.
- Outfit logic: `OutfitGenderPolicy`, `OutfitPartPresets`, `OutfitPartSelection`, `OutfitVariantPlan`.
- Record and rule builders: `DistributionRuleCompiler`, `OptionalPartLists`, `VariantPartLists`, `WardrobePools`, `MerchantStockService`, `GeneratedDistributionIndex`.
- Output pipeline: `PatchGenerator`, `PatchInventoryService`, `PatchHealthService`, `PatchPackageService`, `PatchOutputTransaction`, `PreferencesService`, `DetectedPatchReader`, `PatchFileDiscovery`.
- Logging: `SupportLog`, `BuildInfo`.

**Needs small fixes for Unix:**

- `OutfitMeshPolicy` (backslash keys; use `/` internally and a case-insensitive lookup)
- `WearableFilterService.IsOwnDistribution`
- `ScanLocationDiscovery`: the USVFS probe, drive scan and `LOCALAPPDATA` lookup need a platform abstraction, plus Proton prefix support
- `GameDataLocator` (fine, but Linux paths need case-insensitive lookup of `Skyrim.esm` and `Data`)
- `BuildInfo` and `PatchOutputTransaction` backup root (use an `ApplicationData` equivalent)
- Every place that relies on case-insensitive filesystem lookup of plugins under Proton or ext4
- `Localization`: split into a pure core string catalog plus a WPF `TrExtension`, `ChoiceConverter` and template part
- `ActivityHistory`: remove the dispatcher dependency

**UI-only or Windows-bound:** `App`, `MainWindow*`, every `*Window.cs`, `OutfitPartsEditor`, `ValidationNotice`, `LoadingIcon`, `UiTheme.*`, plus `MainWindow.TryFindDataFolder`, which mixes registry discovery into UI code-behind and should move into a platform service. Some domain logic also lives inside `MainWindow.xaml.cs`: overlap counting (`:714-741`), library filtering and refresh (`:438-502`), and scan orchestration. That logic would need extracting.

Mutagen and its transitive dependencies are cross-platform `net` libraries. GameFinder also supports Wine and Proton. No dependency blocks a Core library.

---

## 5. State and quality

### 5.1 Git

- Branch `main` tracks `origin/main` (`https://github.com/waitWTF/Skyrim-SPID-Patch-generator`). There are 25 commits. HEAD is `1fc0f7d`, "Add tested live language switching and five interface translations" (2026-10-26).
- Previous commits: `f5f4a1a` (README download prominence), `3acde78` (v0.4.11 weighted wardrobes), `a813d11` (v0.4.10 variants and mesh safety), `6fd3901` (merchants-only and activity history).
- Working tree: only `docs/research/` is untracked. Nothing else is modified.
- `app/` (80 files, about 30 MB) is a **committed v0.4.11 binary build**, stale against the 0.4.12 source. It amounts to a GPL binary in the repo while `DEPENDENCY_REVIEW.json` holds binary distribution.

### 5.2 Documented limitations

Sources: `README.md:99-104`, `PROJECT.md`, `RELEASE_NOTES.md`, `docs/REVIEW-0.4.*.md`, `docs/TESTING.md`.

- Windows x64, .NET 10 Desktop Runtime and SSE/AE only. A "development preview".
- Static analysis only. NPC counts are estimates. There is no proof of encounters, spawns, quest or script interactions, or competing distributors. SPID FormID filters can also hit template descendants.
- Merchant stock and many optional, variant and wardrobe combinations have **not been verified in-game**. Most releases are "build/package verification only".
- MO2 needs the app launched through MO2 to see the VFS. A standalone scan cannot reproduce virtual load order, and profile command-line overrides are not detected. Vortex staging includes disabled mods.
- Mesh checks do not verify NIF contents, skeleton or body compatibility, or archive activation.
- No daily outfit rotation. Pools need SPID 7.2+. SkyPatcher has no chance support.
- Only one generator output mod should be enabled, because the ESP name is fixed.
- Translations are AI-assisted and need community review. Some technical text stays English.
- Binary releases are on hold pending GPL corresponding-source compliance and Nexus clearance (`docs/DEPENDENCY_REVIEW.json`).

### 5.3 TODOs

There are no `TODO`, `FIXME` or `HACK` markers in the code. Grep hits are translation strings such as "Todos".

### 5.4 Fragile spots and probable bugs

1. **Operator precedence bug.** `DetectedPatchReader.cs:120` reads `checkedExplanation + " " + pluginIssue ?? (…)`. Because `+` binds tighter than `??`, the right-hand side (incomplete-metadata, present and rule notes) is never shown.
2. **Schema assignment overwrites.** `PreferencesService.cs:42-44` and `PatchGenerator.cs:210-214` both assign 3 and 4 and then unconditionally assign 5 or 6, so the merchant (3) and merchants-only (4) bumps are dead code. Prefs schema 7 ignores `DistributionPresets` (`:45`).
3. **Sex inference.** An ARMA with only a male model is classified "Male-only" (`WearableScanService.cs:291-293`), but Skyrim falls back to the male mesh for females. Unisex mods may be blocked for female NPCs.
4. **Hard-coded developer path.** `H:\SteamLibrary\…` in `MainWindow.xaml.cs:142`.
5. **Unused game discovery.** Hand-rolled Steam, registry and Vortex discovery while GameFinder is already bundled. Game Pass, Epic and GOG through the registry, and Proton, are missing. Vortex is discovered by brute-force probing every fixed drive (`ScanLocationDiscovery.cs:105`).
6. **INI format coupling.** Merging, validation and health depend on the app's own comment-header format (`GeneratedDistributionIndex.cs:30-38`). User edits to headers or em-dashes break sections. The existing-INI parser covers only the first operand of `Outfit` and `Item` lines (see 3.3).
7. **Explicit NPC FormID lists.** Generated SPID lines list every NPC FormID, can reach megabytes, and go stale as the modlist changes. They need a rescan and regenerate. Retained, unselected entries keep old rosters (`REVIEW-0.4.3.md`).
8. **Output ESP not ESL-flagged** and uses a fixed name, so it takes one full plugin slot and allows one output per load order.
9. **Scan cost.** `EnumerateMajorRecords()` runs over every plugin including Skyrim.esm (`WearableScanService.cs:176`). Each plugin is opened twice, once for headers and once for records. There is no persistent cache, so every launch rescans unless `NO_AUTOSCAN` is set. The recorded audit took about 22 s for 948 plugins (`REVIEW-0.4.0.md`).
10. **Domain-to-WPF coupling.** Domain services call `App.WriteDiagnostic` (static WPF `App`), and `Loc` lives in a WPF-dependent file. Tests therefore must target `net10.0-windows` with `UseWPF`.
11. **Unhandled UI exceptions** are deliberately left unhandled after the dialog (`App.xaml.cs:22`), which crashes the app. This is safe but blunt.
12. **Naming quirks.** Optional-part LVLIs use the prefix `WD_TestOptional_` (`OptionalPartLists.cs:10`). `UniformedNpcPolicy.cs:19` contains a redundant `x |= x || …`. Tokenised regex runs per call in several hot paths (`UniformedNpcPolicy.HasGuardIdentity` allocates an array each time).
13. **Brittle heuristics.** Exclusion uses a long plugin-name term list (`WearableFilterService.cs:33-47`): terms like "quest", "follower" and "framework" can hide legitimate outfit mods unless the title matches the outfit regex. Lewd and wig detection is by name regex (`OutfitPartPresets.cs:9-12`). Faction lists are hard-coded EditorIDs.
14. **Large code-behind.** `PatchOptionsWindow.cs` (849 lines) and `MainWindow.xaml.cs` (982 lines) hold most UI behaviour, with no view-models. They are hard to test outside the live WPF harness.
15. **Stale docs.** `PROJECT.md` still says "Current update: 0.4.8" and "schema 4". `docs/ARCHITECTURE.md` is current through 0.4.11.
