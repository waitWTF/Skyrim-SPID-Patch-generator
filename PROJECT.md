# Skyrim SPID Patch Generator – project overview

## Current version: 0.5.0-nightly

"Novice-first, cross-platform": a new Avalonia desktop app for Windows, macOS and Linux on top of a portable Core library, rules ("who always / sometimes wears what") compiled to SPID lines, builds as MO2-ready mod folders, safety checks against naked or invisible NPCs, and an optional in-game reset tool. Settings and manifests use **schema 8**; schema 1–7 files are migrated with a backup. Nightly test build: automated tests and the demo only, **not tested in game**.

- Users: [README.md](README.md)
- Contributors (human and AI): [AGENTS.md](AGENTS.md)
- Plan and decisions: [docs/PLAN.md](docs/PLAN.md), research in [docs/research/](docs/research/README.md), gaps in [docs/GAP_ANALYSIS.md](docs/GAP_ANALYSIS.md)
- Testing: [TESTING.md](TESTING.md)
- Changes: [CHANGELOG.md](CHANGELOG.md) (0.4.x history in [RELEASE_NOTES.md](RELEASE_NOTES.md))

## Purpose

Let someone who has never modded say "farmers and hunters get these outfits, and bandit archers sometimes get this one" and get a working SPID mod, without seeing FormIDs, keywords or `_DISTR.ini`, and without naked or invisible NPCs.

## Source map

- `src/Core/` – all domain logic (net10.0): discovery, scanning, NPC database and taxonomy, SPID engine, safety, rules and builds, migration, reset-tool records, legacy 0.4.x output. See [docs/ARCHITECTURE-CORE.md](docs/ARCHITECTURE-CORE.md).
- `src/Desktop/` – the cross-platform Avalonia app. See [src/Desktop/README.md](src/Desktop/README.md).
- `src/Cli/` – `sspg`, the headless command line.
- `src/Wpf/` – the 0.4.x Windows app, frozen until the desktop app reaches parity.
- `papyrus/` – reset-tool Papyrus sources and hash manifest. See [papyrus/README.md](papyrus/README.md).
- `tests/` – xUnit `Core.Tests` and `Desktop.Tests` (any OS), and the historical WPF `IntegrationChecks`.
- `tools/` – `publish.sh` (test builds for all three OSes), `Publish-Release.ps1` (WPF release, on hold), `UiPreview`.
- `docs/` – plan, research, method, architecture, screenshots, older review and verification notes.
- `app/` – a stale committed 0.4.11 Windows build. Left untouched until the owner decides (PLAN D5).

## Design priorities

Plain words first; safe by default (only "Must fix" blocks saving, everything else is explained and fixable); read-only scanning; a backup before every write; byte-identical repatching; filters instead of NPC lists; one output folder per build; existing 0.4.x outputs keep their file names.

## Open decisions for the owner

- **Licence.** `LICENSE` is MIT, but Mutagen and GameFinder are GPL-3.0. Binary releases stay on hold (`docs/DEPENDENCY_REVIEW.json`) until this is decided; relicensing as GPL-3.0 is the recommendation (PLAN D3). Test builds are local-only.
- **`app/`** – remove the stale 0.4.11 binary or keep it (PLAN D5).
- When to drop the WPF app.

## Contributing

Issues, improvements and forks are welcome at https://github.com/waitWTF/Skyrim-SPID-Patch-generator. Read [AGENTS.md](AGENTS.md) first. The project is developed with substantial AI assistance. Do not commit personal logs, settings, raw mod scans, private conversation exports, credentials or any game or third-party mod assets.

## History (0.4.x)

0.4.2 MO2 startup fix (CETCompat), 0.4.3 uniformed NPC protection, 0.4.4 smart folder discovery, 0.4.5 smart scan and presets, 0.4.6 error reports and repatching, 0.4.7 release layout, 0.4.8 merchants-only and activity history, 0.4.9 worn-mesh checks, 0.4.10 matching variants, 0.4.11 random outfit pools, 0.4.12 interface languages. Details: [RELEASE_NOTES.md](RELEASE_NOTES.md) and the `docs/REVIEW-*` / `docs/RELEASE_VERIFICATION_*` files.
