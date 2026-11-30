# AGENTS.md – for human and AI contributors

Read this before changing anything. It says how the repository is laid out, how to build and test it on each OS, and which rules every change must follow. Users read [README.md](README.md); testers read [TESTING.md](TESTING.md).

## 1. What the app is

A desktop app that turns "who wears what" into a small Skyrim SE/AE mod for **SPID** (Spell Perk Item Distributor). The target user has never modded. They must succeed without seeing FormID, EditorID, OTFT, keyword, faction, LVLN or `_DISTR.ini`, and without ending up with naked or invisible NPCs (the novice persona test, [docs/PLAN.md](docs/PLAN.md) §1).

## 2. Layout and architecture

```
SkyrimSpidPatchGenerator.sln
├─ src/Core/        net10.0 library: ALL domain logic. No UI, no OS-only API at compile time.
│   ├─ Platform/    PlatformPaths (per-OS folders), IPlatformProbe, IFileSystem (case-insensitive resolve)
│   ├─ Discovery/   MO2, Vortex, Steam/GOG/Epic, Wine/CrossOver/Whisky/Proton, virtual Data, fingerprint, cache
│   ├─ Scanning/    plugin, outfit and NPC scan (Mutagen), read through a VirtualDataView
│   ├─ Npcs/ Taxonomy/   NPC database, category tree, two-stage classifier, corrections
│   ├─ Spid/        _DISTR.ini parser + canonical writer, filter evaluator, simulator, chance math, optimizer
│   ├─ Safety/      validators and auto-fixes (sex, race chain, slots, meshes, default outfit…)
│   ├─ Assignments/ schema-8 rules, target resolver, filter synthesizer, compiler
│   ├─ Builds/      build store, manifest v8, BuildGenerator (plan/apply, diff, hand-edit merge), demo build
│   ├─ Migration/   settings schema 1–7 → 8
│   ├─ Output/      0.4.x PatchGenerator, transactions and backups, health, package (legacy path)
│   ├─ ResetTool/   ESL records for the Papyrus reset tool, .pex hash check
│   ├─ Session/     GameSession facade the UI talks to
│   ├─ Demo/        synthetic demo-game generator (also used by tests)
│   ├─ Localization/ + Translations/   Loc catalogs (en, de, fr, es, zh-Hans), keyed by English text
│   └─ Diagnostics/ Settings/ Outfits/ Models.cs
├─ src/Desktop/     Avalonia 12 app (MVVM, CommunityToolkit.Mvvm). UI rules: src/Desktop/README.md
├─ src/Cli/         sspg: version, discover, scan, demo, demo-build, check, simulate, generate
├─ src/Wpf/         0.4.x Windows app, FROZEN (bug fixes only), deleted after the desktop app reaches parity
├─ papyrus/         reset-tool .psc sources, our own stubs, hashes.json, compile scripts
├─ tests/Core.Tests/        xUnit v3, any OS
├─ tests/Desktop.Tests/     Avalonia.Headless UI tests, any OS
├─ tests/IntegrationChecks/ historical WPF console runner (Windows)
├─ tools/           publish.sh (test builds), Publish-Release.ps1 (WPF release, on hold), UiPreview (WPF)
├─ docs/            plan, research, method and architecture docs, screenshots
└─ app/             a stale committed 0.4.11 binary. Do not modify or delete it without the owner's OK.
```

Dependency direction: `Desktop`, `Cli`, `Wpf` → `Core`. **Core never references Avalonia or WPF.** The C# namespace stays `WearableDistributor` and the legacy output names (`WearableDistributor.esp`, `WearableDistributor_DISTR.ini`) stay unchanged for compatibility.

Key documents:
- [docs/ARCHITECTURE-CORE.md](docs/ARCHITECTURE-CORE.md) – projects, Core folders, platform abstractions.
- [docs/SPID_METHOD.md](docs/SPID_METHOD.md) – how rules become SPID lines.
- [src/Desktop/README.md](src/Desktop/README.md) – page rules, tokens, shared UI pieces, virtual lists.
- [papyrus/README.md](papyrus/README.md) – reset tool, requirements, compiling.

## 3. Build and test

Install the **.NET 10 SDK 10.0.4xx** (pinned by `global.json`, `rollForward: latestFeature`).

| OS | SDK | Notes |
|---|---|---|
| macOS (arm64) | official `.pkg`, or `brew install --cask dotnet-sdk@10` (**not** `dotnet-sdk`, which is .NET 11), or `dotnet-install.sh --channel 10.0` into `~/.dotnet` | then `export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1` |
| Windows | `winget install Microsoft.DotNet.SDK.10` | also runs the WPF app, `IntegrationChecks` and the Papyrus compile |
| Linux | `dotnet-install.sh --channel 10.0` or the distro package for 10.0 | same commands as macOS |

```sh
dotnet build SkyrimSpidPatchGenerator.sln
dotnet test SkyrimSpidPatchGenerator.sln              # Core.Tests + Desktop.Tests
dotnet test tests/Core.Tests --filter "FullyQualifiedName~Spid"   # one area
dotnet run --project src/Desktop                       # open the app
dotnet run --project src/Desktop -- --smoke-test       # headless: prints smoke-ok
dotnet run --project src/Desktop -- --screenshots docs/images/desktop [--lang de]
dotnet run --project src/Cli -- help
tools/publish.sh                                       # test builds into dist/testbuild-<version>/ (macOS/Linux)
```

Windows only:
```powershell
dotnet run --project tests/IntegrationChecks/WearableDistributor.IntegrationChecks.csproj -c Release
.\papyrus\compile-release.ps1 -SkyrimDir ... -SkseSourceDir ... -Po3SourceDir ...
```

Real-install audits are skipped unless `SSPG_REAL_DATA` points at a Skyrim SE `Data` folder (read-only). Tests run serially, because settings, backups and `Loc` are process-wide; they redirect settings with `WEARABLE_DISTRIBUTOR_SETTINGS_DIR` and backups with `LOCALAPPDATA`.

## 4. Rules

1. **No Bethesda data in the repository.** No game plugins, strings, meshes, textures, vanilla/CK/SKSE/PO3 `.psc` files or `TESV_Papyrus_Flags.flg`. Tests use synthetic plugins written with Mutagen and the demo game. Never commit personal logs, settings, scans, saves or mod assets.
2. **Game and mod folders are read-only.** Scanning never writes. The only writes go to the build's own output folder, the app's settings folder and its backups.
3. **Backup before every write** to an output folder (`PatchOutputTransaction` / `BuildGenerator`). Same inputs must give byte-identical files (no timestamps in INI or ESP). Never overwrite a hand-edited file without asking (keep / overwrite / merge).
4. **Novice wording.** User-facing text says "people", "outfit", "rule", "build", "safety check" – never FormID, EditorID, OTFT, LVLI, keyword, faction or `_DISTR.ini` outside "Technical details" or Advanced views. Short, plain, sentence case. Every warning says what happens in the game and offers a fix.
5. **All user text through `Loc.T` / `Loc.F`** (C#) or `{l:Tr 'English text'}` (XAML). Catalogs are keyed by the English text; add new strings to `src/Core/Translations/*.json` or list them for translation ([docs/TRANSLATING.md](docs/TRANSLATING.md)). Plugin names, rule syntax and generated files are never translated.
6. **Use the shared UI components** (Card, NoticeCard, EmptyState, LoadingIcon, IAppDialog, ShareBar, ShareSliderList, CategoryTree) and the theme tokens. No literal colours or sizes, no `MessageBox`, nothing smaller than 11 px, `AutomationProperties.Name` on every interactive control, one primary button per page. Every screen has first-run, loading, empty, error, huge-list, keyboard and 150 % text states (PLAN §10.10).
7. **Core stays portable.** Paths go through `IFileSystem` / `PlatformPaths`, logging through `Diagnostics.Write`. No `Environment.SpecialFolder.LocalApplicationData` assumptions, no backslash keys, no drive letters.
8. **Tests with every change.** New logic gets xUnit tests in `tests/Core.Tests/<Area>/`; UI behaviour gets a headless test in `tests/Desktop.Tests/`.
9. **Conventional commits**, small and one topic each: `feat(spid): …`, `fix(safety): …`, `docs: …`, `build: …`, `test(builds): …`. AI-assisted commits end with a `Co-Authored-By:` line.
10. **Never push, tag, open pull requests or upload anything without the owner's explicit OK.** Local commits only. Do not change `LICENSE` (the licence question is open, see README).
11. The WPF app is frozen: fix serious bugs only, don't add features.

## 5. Research and plan

- [docs/PLAN.md](docs/PLAN.md) – the approved 0.5.0 plan: decisions D1–D5, data model, SPID method, migration, safety, UI wireframes, workstreams WS0–WS8.
- [docs/GAP_ANALYSIS.md](docs/GAP_ANALYSIS.md) – what 0.4.12 had and lacked.
- [docs/research/](docs/research/README.md) – 00 codebase map, 01 SPID, 02 visibility (invisible/naked causes), 03 mod managers, 04 NPC taxonomy, 05 UX patterns, 07 stack and platforms. Items marked *unverified* need checking in game ([TESTING.md](TESTING.md) §3.7).
- [HANDOFF.md](HANDOFF.md) – how to continue on the Windows machine.
- [CHANGELOG.md](CHANGELOG.md) – keep the `[Unreleased]` section current with every user-visible change.

## 6. The demo game

The demo is a deterministic, fully synthetic MO2-like setup (`src/Core/Demo/DemoGameGenerator.cs`): masters that mimic vanilla by EditorID only, 258 NPCs across the taxonomy, three outfit mods with deliberately broken cases (a women-only outfit, missing race models, …) and two third-party `_DISTR.ini` files. It contains no game data and is safe to commit fixtures from.

- **In the app:** choose "Try the demo – no game needed" on the first screen. It is generated into `<app data>/WearableDistributor/DemoGame`.
- **From the CLI:**
  ```sh
  sspg demo --out /tmp/sspg-demo                         # create, scan and classify
  sspg demo-build --demo /tmp/sspg-demo --out /tmp/demo.sspgbuild.json   # example build
  sspg generate --demo /tmp/sspg-demo --build /tmp/demo.sspgbuild.json --out /tmp/demo-out --dry-run
  sspg check --distr /tmp/demo-out
  sspg simulate --demo /tmp/sspg-demo --distr /tmp/demo-out --who archer   # who wears what, from the scan
  ```
- **In tests:** `DemoGameGenerator.Create(dir)` returns a `DemoGame` with the expected category per NPC (`Expected`), the plugin → mod map and the DISTR files. `DemoBuildFactory.Create(environment)` gives the example build (Farmers & Hunters always wear the Ranger outfit; bandit archers 40 Scrap Plate / 35 Patched Leathers / 25 keep).
- When you add a feature, add the case to the demo if a novice should be able to see it there.
