# Changelog

All notable changes to this project are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/). Nightly test builds carry the date: `0.5.0-nightly.<yyyymmdd>`.

## [Unreleased] – 0.5.0-nightly

### Nightly 0.5.0-nightly.20261130 (2026-11-30)

First public nightly of the new cross-platform app. Download it from the [nightly release on GitHub](https://github.com/waitWTF/Skyrim-SPID-Patch-generator/releases/tag/nightly) or from the Nexus Mods page (second main file). The 0.4.11 Windows app stays available as the first main file on Nexus.

- **All five languages are complete in the new app.** About 1,200 texts of the new app (pages, the rule wizard, safety warnings, group names and the "why is this person in this group" reasons) were shown in English even when German, French, Spanish or Simplified Chinese was chosen. They are now translated, and a test fails if a page text or group name is missing from any language. The translations were made with AI help and community corrections are welcome ([docs/TRANSLATING.md](docs/TRANSLATING.md)).
- **"Mod manager profile"** replaces "Mod Organizer 2 profile" on the Builds page, in every language and in the docs. Profiles are still read from Mod Organizer 2, as before.
- "…but not children or followers" lists now use the chosen language's word for "or".
- **Packaged like a normal mod.** `SkyrimSPIDPatchGenerator-<version>-ModManager.zip` installs with MO2 ("Install a new mod from an archive"), Vortex, Nexus "Mod Manager Download" or a manual unzip; a small FOMOD puts the app in `Tools/SkyrimSPIDPatchGenerator/`, like BodySlide. A plain `…-win-x64.zip` and a Linux tarball are also offered. Add `SkyrimSPIDPatchGenerator.Desktop.exe` as a tool/executable in your mod manager and start it from there. Built by `tools/package-mod.sh`.
- The app is self-contained (no .NET install needed) and not packed into one compressed file, which avoids a common antivirus false alarm. The `.exe` now carries file details (company, description, copyright).
- Licence: the source code stays MIT. The downloads include Mutagen and GameFinder, which are GPL-3.0, so the downloadable app as a whole is distributed under GPL-3.0 terms, with full source on GitHub (see README → Licence).

**Not in the new app yet** (use the 0.4.x Windows app for these): the armour-piece outfit builder, trader/merchant stock, SkyPatcher output, NPC group presets, the outfit library tools, per-folder overrides, the history and error-report pages, and patch management for patches made outside a build.

"Novice-first, cross-platform." The plan is in [docs/PLAN.md](docs/PLAN.md), the research behind it in [docs/research/](docs/research/README.md). Nothing in this release has been tested in a running game yet (see Known issues).

### Added
- **Cross-platform desktop app** (Avalonia 12, `src/Desktop`) for Windows, macOS and Linux, keeping the existing dark theme as named tokens (colours, spacing, type ramp, 100/125/150 % text size).
  - First-run onboarding: "Where is your game?" with plain-language cards for every setup found, a demo choice and "Choose a folder myself"; loading, progress and "mods we couldn't read" states.
  - **People** page: group tree with counts, virtualised list (50k rows), "No rule yet" / "Dressed by a rule" tabs, a detail panel with what someone wears now, which rules dress them and the most likely result, and one-click confirmation of suggested groups for uncategorised NPCs.
  - **Outfits** page: outfits per mod, "fits men / women / both" badges in words, "Not given out yet" / "Given out" tabs and safety warnings per outfit. Tick several outfits (or "Select all visible") and give only those to people.
  - **Rule wizard** (Who? → Always gets → Sometimes gets → Check & save), **Rules** and **Builds** pages, the repatch question for hand-edited files, and an expert view.
  - **Undo a save**: "Undo this save" after saving and "Undo the last save" on Builds put the folder's previous files back from the backup.
  - Builds page: "Include the 'refresh outfits' tool" per build (`--reset-tool` in the CLI); Check & save says when its scripts still need compiling on Windows.
  - A build moved from 0.4.x ("My existing patch") can be saved from the new app and the CLI with its earlier file names, or moved into a new build with one click.
  - Shared UI pieces (Card, NoticeCard, EmptyState, LoadingIcon, in-window dialog, ShareBar, ShareSliderList with linked share sliders, CategoryTree) and a headless `--smoke-test` / `--screenshots` mode.
- **Cross-platform Core library** (`src/Core`, net10.0) holding all domain logic, with per-OS settings and backup folders and a case-insensitive file resolver.
- **Discovery** of Mod Organizer 2 (portable and global instances, profiles, `CurrentInstance`), Vortex (`vortex.deployment.json`), Steam, GOG and Epic, and Wine prefixes (CrossOver, Whisky, Proton, Lutris, Bottles, NaK) with Windows → host path translation.
  - A virtual Data view built from MO2 mod priorities and overwrite, so the app no longer has to be started through MO2.
  - A map from every plugin and `_DISTR.ini` to the mod that provides it.
  - A load-order fingerprint and scan cache; "Your mods changed since the last save".
- **SPID engine** (`src/Core/Spid`): a full-grammar `_DISTR.ini` parser and canonical writer, a filter evaluator, a first-wins resolution simulator (case-sensitive file order, SPID 7.3 / 7.2 / 6.x, AtoZ or ZtoA), conditional and independent chance math, and optimizer findings for unreachable, duplicate and risky lines. Method documented in [docs/SPID_METHOD.md](docs/SPID_METHOD.md).
- **NPC database and taxonomy**: every NPC with template-resolved traits, source mod, default outfit and flags; a two-level category tree; a two-stage classifier with confidence; "Uncategorised (from *Mod*)" with suggestions; saved user corrections.
- **Safety validators** with plain messages and auto-fixes: female-only models on men, race coverage (including the armour-race chain), slot conflicts, empty or bodiless outfits, NPCs without a default outfit, missing meshes in loaded archives, broken references, too-broad targets (children, followers, essential).
- **Rules (assignments) and builds** (settings schema 8): "Always gets", "Sometimes gets – pick one at random" with shares and "keep normal clothes", "Extras, each on its own chance", stability options (same per character with `!`, re-roll each launch, lock into save with `FinalOutfit`).
  - The compiler prefers exact filters over NPC lists and writes a plain comment above every line.
  - Builds become MO2-ready folders (`SSPG_<priority>_<Slug>_DISTR.ini`, an ESL-flagged `.esp` only when needed, `manifest.json` v8 with per-file SHA-256).
  - Repatch with a people-first diff, hand-edit detection (keep / overwrite / merge) and a backup before every write. Repatching identical inputs gives byte-identical files.
  - Builds can be exported and imported as `.sspgbuild.json`.
- **Migration** of settings schema 1–7 and 0.4.x outputs into a build called "My existing patch", keeping the legacy file names and backing up `settings.json` first.
- **Demo game**: a deterministic, fully synthetic MO2-like load order (258 NPCs, three outfit mods with deliberately broken cases, two third-party `_DISTR.ini` files) and an example build (Farmers & Hunters always; bandit archers 40 / 35 / keep 25).
- **Inventory reset tool** (optional, `papyrus/`): an outfit reset quest, the "Refresh outfits nearby" lesser power and a post-run report, the ESL records that drive them, and a hash manifest that detects a stale `.pex`.
- **Command line `sspg`**: `version`, `discover`, `scan`, `demo`, `demo-build`, `check`, `simulate` (from an actors file, or from a scan with `--demo` / `--setup` / `--data` and `--who`), `generate`.
- **Tests**: xUnit suites `tests/Core.Tests` and `tests/Desktop.Tests` (Avalonia.Headless) that run on macOS, Linux and Windows; the 190 historical integration checks were ported onto Core.
- **Packaging and docs**: `tools/publish.sh` builds self-contained test builds (macOS `.app`, Windows zip, Linux tarball) with `SHA256SUMS.txt`; a prepared CI workflow; `AGENTS.md`, `TESTING.md` with an in-game checklist, and this changelog.

### Changed
- The WPF app moved to `src/Wpf/`, now uses Core, and is frozen. It stays buildable until the new desktop app can do everything it does.
- Version is `0.5.0-nightly` in `Directory.Build.props`, the WPF project and `VERSION.txt`. `Publish-Release.ps1` accepts the pre-release suffix.
- Mesh paths use forward slashes internally. Settings live in `~/Library/Application Support/WearableDistributor` on macOS and `~/.local/share/WearableDistributor` on Linux; Windows is unchanged.
- The settings and manifest schema is the highest feature in use, with a floor of 5.
- The README is rewritten for newcomers; the 0.4.x material is kept under "Advanced / legacy Windows app".

### Fixed
- Men-only ArmorAddons were treated as "men only" and blocked for women. The engine uses the male model for both sexes; the real invisible case is a **female-only** model on men.
- The missing-mesh check counted every BSA in the folder; it now counts only archives the game actually loads.
- The detected-patch evidence text never showed its fallback (`+` bound tighter than `??`).
- The settings and manifest schema for schema 3 and 4 features was overwritten by a lower value.
- macOS system links (`/var`, `/tmp`, `/etc`) above an output folder were rejected as unsafe.
- SPID lines no longer list every NPC by FormID where an exact filter exists, which made files megabytes large and stale after mod changes.
- The hard-coded `H:\SteamLibrary` path is gone.
- A build can no longer be saved into the game's Data folder, the game folder, another mod's folder or MO2's overwrite folder; the app explains why and suggests the build's own folder.
- Check & save could show "The check could not finish" with an empty summary when the People page and a check used the shared game data at the same time.
- The repatch preview for "Keep their extra lines and add mine" showed their lines as removed.
- Enter typed in a text box could save files; it no longer does (Ctrl+Enter still saves).
- Lines in two files that give the same outfit under different names were counted as two outcomes, so "most likely" could be wrong.
- Temporary plan folders (`sspg-stage-*`) were left behind; they are now removed when the editor closes and swept at start-up.
- Text was cut off or overlapped at 100 % and 150 % on People and Outfits.

### Known issues
- **Not tested in game.** All results come from synthetic fixtures and the demo. See the checklist in [TESTING.md](TESTING.md).
- Windows and Linux builds are cross-built on macOS and have not been launched on those systems.
- The reset tool's `.pex` scripts must be compiled on Windows with the Creation Kit; nightly builds may ship only the `.psc` sources.
- Whether the engine re-rolls an outfit's leveled list on NPC reset ("may change over time" pools) is unverified.
- The macOS app is ad-hoc signed and not notarised, so Gatekeeper blocks the first start.
- **Not tested in game yet** (see above), and the features listed under "Not in the new app yet" still need the 0.4.x Windows app.

## [0.4.x] – 2026-10 (Windows-only WPF previews)

0.4.0 – 0.4.12 were Windows-only WPF previews: outfit-first workflow, NPC groups and presets, MO2 startup fix, smart folder discovery, merchant stock through SkyPatcher, error reports and repatching, worn-mesh checks (0.4.9), matching colours and garment alternatives (0.4.10), random outfit pools (0.4.11) and five interface languages (0.4.12). Details per version are in [RELEASE_NOTES.md](RELEASE_NOTES.md).

[Unreleased]: https://github.com/waitWTF/Skyrim-SPID-Patch-generator/compare/main...nightly
