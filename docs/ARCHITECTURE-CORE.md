# Core library layout (v0.5.0 foundation, WS0)

Since WS0 the domain logic lives in a cross-platform `net10.0` library. The WPF app is one front end of several.
The C# namespace stays `WearableDistributor` everywhere for compatibility. Generated file names and formats did not change.

## Projects (`SkyrimSpidPatchGenerator.sln`)

| Project | Path | Target | Purpose |
|---|---|---|---|
| `WearableDistributor.Core` | `src/Core/` | `net10.0` | All domain logic. Mutagen 0.54.4. No WPF, no Windows-only API at compile time. |
| `WearableDistributor` (assembly `SkyrimSPIDPatchGenerator`) | `src/Wpf/` | `net10.0-windows` | The existing WPF app: windows, theme, markup extensions. Builds anywhere with `EnableWindowsTargeting`, runs on Windows only. |
| `sspg` | `src/Cli/` | `net10.0` | Headless CLI: `version`, `scan --data <Data> [--plugins <plugins.txt>] [--json <file>]`; `discover`, `check`, `simulate`, `demo`, `demo-build --demo <dir> --out <file>` and `generate (--setup|--data|--demo) --build <file.sspgbuild.json> --out <dir> [--dry-run]`. |
| `WearableDistributor.Core.Tests` | `tests/Core.Tests/` | `net10.0` | xUnit v3. Runs on macOS, Linux and Windows with `dotnet test`. |
| `WearableDistributor.IntegrationChecks` | `tests/IntegrationChecks/` | `net10.0-windows` | The historical console runner. It links `tests/Core.Tests/Checks` and `Audits` and adds the live WPF language checks. |
| `WearableDistributor.UiPreview` | `tools/UiPreview/` | `net10.0-windows` | WPF render and layout checks. |

Shared build settings: `global.json` (SDK 10.0.404, `rollForward: latestFeature`), `Directory.Build.props` (Nullable, ImplicitUsings, LangVersion latest, Version `0.5.0-dev`) and `Directory.Packages.props` (central package versions). The WPF project still pins `<Version>0.4.12</Version>`, because `tools/Publish-Release.ps1` reads it.

## Core folders

| Folder | Contents |
|---|---|
| `Models.cs` | Shared data model (`PluginEntry`, `WearableRecord`, `PluginPatchOptions`, `AppPreferences`, `PatchManifest`…) |
| `Scanning/` | `WearableScanService`, `WearableFilterService`, `WearableContentClassifier`, `NpcTargetingService`, `AudiencePreparation`, preset and faction catalogs, `UniformedNpcPolicy` |
| `Outfits/` | Sex, mesh, part-preset, part-selection and variant policies |
| `Output/` | `PatchGenerator`, rule compiler, LVLI builders, wardrobes, merchants, inventory, health, package, transaction, `DetectedPatchReader`, `PatchFileDiscovery` |
| `Settings/` | `PreferencesService`, `SchemaVersions` (settings and manifest schema are the highest feature in use, with a floor of 5) |
| `Discovery/` | `GameDataLocator`, `GameInstallLocator` (Steam, GOG and registry; replaces `MainWindow.TryFindDataFolder`), `ScanLocationDiscovery` (MO2/Vortex) |
| `Diagnostics/` | `SupportLog` (privacy-safe JSONL), `Diagnostics.Write` facade, `ActivityHistory` (events), `BuildInfo` |
| `Localization/` | `Loc` (pure catalog: `T`, `F`, cultures, overlays). Catalog JSON lives in `src/Core/Translations/`. Core embeds the catalogs and copies them beside every app as editable overlays. |
| `Platform/` | `PlatformPaths`, `IPlatformProbe`, `IFileSystem` |

Internals stay `internal`. Core grants `InternalsVisibleTo` to the WPF app, the CLI, UiPreview and both test projects.

## Platform abstractions

- **`PlatformPaths`**: per-user folders.
  - `SettingsRoot`: holds `settings.json` and `SupportLogs/`.
  - `BackupsRoot`: holds `Backups/<sha16(output root)>/<timestamp-id>/`.
  - Windows is unchanged: `%LOCALAPPDATA%\WearableDistributor`.
  - macOS: `~/Library/Application Support/WearableDistributor`.
  - Linux: `$XDG_DATA_HOME/WearableDistributor`, or `~/.local/share/WearableDistributor` when that is not set.
  - Overrides: `WEARABLE_DISTRIBUTOR_SETTINGS_DIR` redirects settings. A fully qualified `LOCALAPPDATA` redirects backups on every OS, and redirects the whole data root off Windows. Tests use both.
- **`IPlatformProbe`** (`PlatformProbe.Current`, replaceable): registry string reads, the loaded-module probe (MO2 usvfs), and fixed-drive roots.
  - `WindowsPlatformProbe` is guarded by `OperatingSystem.IsWindows()`.
  - `UnixPlatformProbe` returns nothing.
  - Wine, Proton and CrossOver probes belong to WS1.
- **`IFileSystem`** (`FileSystem.Current`): `ResolveCaseInsensitive(root, relative)` accepts `/` or `\` and matches each segment case-insensitively.
  - It tries the exact path first, so case-insensitive volumes pay nothing extra.
  - It is used for `Skyrim.esm` and `Data` detection, official and `.ccc` plugin lookups, and loose mesh lookups.
  - Mesh keys are `meshes/...` with forward slashes internally. `MeshAssetIndex.Display` turns them back into `\` for user-facing text, which stays unchanged.
  - There is no listing cache yet. On ext4, each miss enumerates one directory (WS1 can add a cached resolver).
- **Logging**: Core calls `Diagnostics.Write(DiagnosticEvent, Exception?, DiagnosticLevel)`, which forwards to `SupportLog`. The WPF `App.WriteDiagnostic` forwards to the same place.
- **UI coupling removed**:
  - `ActivityHistory` raises `Added` and `Cleared` on the caller's thread and exposes `Snapshot()`. The WPF `ActivityHistoryView` marshals these events to the dispatcher.
  - `LocUi` (converter, choice template), `TrExtension` and `WrappingTextTemplateSelector` live in `src/Wpf/LocalizationUi.cs`.
- **Output guard**: the symlink/junction check above the output folder ignores the macOS OS links `/var`, `/tmp` and `/etc`, which point into `/private`. Every other link is still rejected.

## Tests

```sh
dotnet build SkyrimSpidPatchGenerator.sln
dotnet test tests/Core.Tests
```

- `IntegrationCheckTests` runs each former console check group as one test, in its own temp folder under `$TMPDIR/sspg-core-tests/`.
- `RealInstallAuditTests` is skipped unless `SSPG_REAL_DATA` points to a Skyrim SE `Data` folder. The variant audit also needs `SSPG_REAL_VARIANT_PLUGINS=a.esp;b.esp`.
- Tests run serially, because settings, backups and `Loc` are process-wide.
