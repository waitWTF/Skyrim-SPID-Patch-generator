# Phase 1 – Gap analysis

Compares the research in `docs/research/` against the existing app (v0.4.12, commit `1fc0f7d`).
Legend: ✅ exists and is sound · 🟡 exists but partial or fragile · ❌ missing · 🐞 bug.
"Map §x" refers to `docs/research/00-codebase-map.md`.

---

## 0. Platform (new requirement: test on macOS now, Linux and Windows later)

| Item | State | Notes |
|---|---|---|
| Runs on macOS | ❌ | WPF on `net10.0-windows`. All three projects (app, tests, UiPreview) are WPF-only (Map §1.1). |
| Domain logic is portable | 🟡 | About 4.4k lines are plain C# + Mutagen, but they are compiled into the WinExe and call the static WPF `App.WriteDiagnostic` 50+ times. `Loc` and `ActivityHistory` depend on WPF (Map §4.4–4.5). |
| Mutagen on osx-arm64 | 🟡 | It targets net9 and net10 with no Windows-only dependencies and runs Linux CI, but macOS is unproven. It must be verified first (07 §2). |
| Paths | 🐞 | Backslash mesh keys, `LOCALAPPDATA`, registry, drive probing, the `H:\SteamLibrary` dev path, and case-insensitive-filesystem assumptions (Map §4.4, §5.4 #4). |
| Wine/Proton discovery | ❌ | There is no CrossOver, Whisky, Proton, Lutris or NaK path probing and no Windows→host path translation (03 §5). |
| Tests run headless on any OS | ❌ | The test console needs WPF. There is no test framework and no CI config. |
| Packaging for mac/Linux | ❌ | Only `Publish-Release.ps1` (win-x64, PowerShell). |
| .NET SDK on this Mac | ❌ | Not installed. Needs SDK 10.0.4xx (arm64), **not** `brew install dotnet-sdk`, which now installs 11 (07 §1). |

## 1. Auto-discovery and friendly NPC database

| Item | State | Notes |
|---|---|---|
| MO2 instance/profile discovery | 🟡 | Reads `ModOrganizer.ini` and `%LOCALAPPDATA%\ModOrganizer\*`. It doesn't read the `CurrentInstance` registry value or Wine `user.reg` (03 §1). |
| MO2 virtual Data (standalone, not launched through MO2) | ❌ | It needs MO2's virtual filesystem (USVFS) injection or a real Data folder. `modlist.txt` priority, overwrite, `.mohidden` and `meta.ini` are not used to compute the winning file per path (03 §1.4, §6). This also blocks the "which mod provides this `_DISTR.ini`" mapping. |
| Vortex | 🟡 | Brute-force drive probe for staging, and staging includes **disabled** mods. `vortex.deployment.json` is not read (03 §2). |
| Plain Data / Steam / GOG / Epic / MS Store | 🟡 | Hand-rolled. No Epic, Game Pass or Proton, and no MS Store "SKSE unsupported" warning. GameFinder is bundled but unused (Map §3.1). |
| Load order | ✅/🟡 | plugins.txt + Skyrim.ccc + implicit masters are correct. The ESL light-plugin flag and header 1.71 IDs are not considered (03 §4). |
| Change detection → repatch prompt | ❌ | No fingerprint of the mod list or plugins. Every launch does a full rescan with no cache (Map §5.4 #9). |
| NPC database (all NPCs, source mod) | 🟡 | `NpcTargetProfile` exists per base NPC, with template resolution and encounter evidence. It isn't a browsable database: there's no persistent cache, no per-NPC detail and no names-first search. |
| Human categories | 🟡 | A keyword alias table (≈23 groups) plus 18 hard-coded factions. No 2-level tree, no per-hold guards (guards are *excluded*, not targetable), no bandit sub-roles in a tree, no confidence score (04). |
| "Uncategorized (from <Mod>)" + one-click confirm, saved corrections | ❌ | |
| Parse every `_DISTR.ini` with the real grammar | ❌ | Only the first operand of `Outfit`/`Item` is read. Filters, traits, level, chance, the other types, `FinalOutfit`, the `!` chance suffix, and file/line order are all missing (Map §3.3, 01 §6). |
| Resolve INI line → target NPCs, chance, source mod | ❌ | Needs the full parser, a filter evaluator and the virtual-Data mod map. |
| Outfit chain (OTFT → LVLI → ARMO → ARMA → mesh) with source mods | 🟡 | Resolved internally for sex and mesh checks, but never shown and not attributed to mods. |

## 2. Selection screens

| Item | State | Notes |
|---|---|---|
| NPCs view (category tree → list → detail sidebar) | ❌ | The app is outfit-first (library grid → per-outfit wizard). There is no actor-based view. |
| "No SPID outfit yet" / "Already has SPID outfits" tabs | ❌ | Needs the INI parser and filter evaluator from §1. |
| Unique NPC picker | 🟡 | A "Unique NPCs" group with individual selection exists inside the wizard. It isn't a searchable picker labelled by source. |
| Effective result ("will most likely wear X") | ❌ | Needs an SPID resolution simulator (first-wins, file ASCII order, version setting) (01 §2–3). |
| Outfits view (mod → outfits, ♂/♀ badges, distributed or not) | 🟡 | The library grid lists plugins/outfits with sex info and a hide-already-patched filter. There are no Not distributed / Already distributed tabs or "who gets this" sidebar, and the sex badges are wrong because of 🐞 #3 below. |
| Multi-select → "Assign…" | ✅/🟡 | Batch-check → "Configure checked" exists. |
| Large lists virtualized | 🟡 | Main grid yes. Nested grids in ScrollViewers risk losing virtualization (Map §4.3). |

## 3. Distribution wizard

| Item | State | Notes |
|---|---|---|
| Step flow | 🟡 | FOMOD-style per-**outfit** wizard (parts, audiences, chance, sex, merchants, variants, pools). The prompt asks for a per-**assignment** flow: Who → Always → Sometimes → Check. |
| Who: categories, unique NPCs, plain filters, live count, "see who" | 🟡 | Audiences with live estimates and OR/AND logic exist. Level bands ("weak/medium/strong"), follower and essential exclusion, and a proper "see who" list are missing. |
| Always gets | 🟡 | 100% chance outfit = always. Not modelled as its own concept. |
| Sometimes: "Pick one of these" (weights + keep original) | 🟡 | Wardrobe pools exist and are technically sound: a generated LVLI where each outfit is repeated as many times as its weight, so it is version-independent. Limits: weights ≤10, 20 members, shared overall chance, no explicit "keep original" share, and no preview bar. |
| Sometimes: "Independent chances" | 🟡 | One SPID line per outfit at its chance. But under SPID 7.2+ first-wins, independent outfit lines are **not independent**. Later lines only get `(1−c1)·c2`. That isn't explained or compensated (01 §3.2). |
| Conditional-chance compilation `c_k = p_k/(1−Σp_j)` | ❌ | Not implemented. Needed as the no-ESP-record alternative to LVLI pools (01 §3.3). |
| Persistence mode (re-roll / stable `!` / `FinalOutfit`) | ❌ | Configurable per SPID version (01 §2.2, §5). |
| Live preview bar "out of 100…" | ❌ | (05 §5) |
| Check & save summary in plain language | 🟡 | `PatchReviewWindow` shows estimates, overlaps and slots. Its wording is technical. |
| Expert single-page editor | ❌ | |
| Assignments as reorderable, toggleable, duplicable entities | ❌ | Settings are keyed **per outfit** (`DistributionSettings[outfitKey]`), not per assignment. This is the main data-model change. |

## 4. Distribution target optimization

| Item | State | Notes |
|---|---|---|
| Redundant, shadowed or unreachable lines | ❌ | Needs the simulator. |
| Overlapping targets | 🟡 | Overlap counts exist in `MainWindow.xaml.cs:714-741` (UI code-behind). |
| Too-broad targets (children, followers, essential) | 🟡 | `-C` always added. Uniformed NPCs are excluded. Followers and essential NPCs aren't flagged. |
| Minimal, readable INI with human comments | 🐞 | Lines list **every NPC FormID** explicitly. They can reach megabytes and go stale when the mod list changes (Map §3.6, §5.4 #7). |
| Canonical SPID output | 🟡 | `0xID~Plugin` form is good. Verify that local IDs are stripped of the load-order byte and that there are no spaces or inline comments (01 Implications). |

## 5. Patch / repatch / builds

| Item | State | Notes |
|---|---|---|
| Idempotent generation with stable IDs | ✅ | EditorID-based FormID reuse. |
| Manifest | 🟡 | Exists (schema ≤7). No per-file hashes of what was written, no app-version field, and `GeneratedAtUtc` changes on every run. |
| Hand-edit detection, keep/overwrite/merge | ❌ | Merging relies on the app's own comment headers. Hand edits to those headers break it silently (Map §5.4 #6). |
| Diff preview before repatch | ❌ | |
| Backups before write, rollback | ✅ | `PatchOutputTransaction`: lock, SHA-256 snapshots, last 10 backups, restore. |
| Detect mod-list changes → offer repatch | ❌ | |
| Builds/profiles (name, folder, own assignments, MO2 profile link, clone/rename/export/import) | ❌ | One settings file and **one fixed output name** (`WearableDistributor.esp`), so only one output per load order (Map §3.7). |
| Priority between builds | ❌ | SPID first-wins with ASCII file order makes file naming the priority mechanism (01 Implications). |
| Output ready as an MO2 mod folder | 🟡 | ZIP export exists, and the output folder can be an MO2 mod folder. |
| ESL-flagged output | ❌ | Not flagged, so it uses a full plugin slot. |

## 6. Safety

| Item | State | Notes |
|---|---|---|
| Wrong-gender detection | 🐞 | Inverted for the common case. A male-model-only ARMA is labelled "Male" and blocked for women, but the engine uses the male model for both sexes (02 §2, Map §5.4 #3). The real invisible case is **female-only** ARMA on male NPCs. |
| Race coverage (RNAM, additional races, armour-race chain) | ❌ | Not checked. This is the main cause of invisible body parts for vampires, beast, child and custom races (02 §2). |
| Slot conflicts within an outfit | 🟡 | `OutfitPartSelection` picks compatible sets heuristically. There's no explicit conflict warning. |
| Competing outfits/items → unequip-everything | ❌ | |
| Missing meshes | 🟡 | Loose files plus *all* top-level BSAs, loaded or not. Paths are backslash-only (Map §3.5). |
| Broken references, missing masters | ✅/🟡 | Master validity is checked at scan. Outfit references are validated on read-back. |
| NPCs without a default outfit (SPID can't apply) | ❌ | (01 §2.3) |
| Click-through from warning to cause | ❌ | `ValidationNotice` has expandable details but no navigation. |
| Inventory reset script (.psc/.pex, MCM/spell trigger, log, report) | ❌ | Not present at all (02 §4). |

## 7. UI

| Item | State | Notes |
|---|---|---|
| Existing design language | ✅ | Dark theme with fixed colours (`#111820` / `#5DD6B0`), cards and validation notices. The port keeps it (as Avalonia styles) instead of inventing a new one. |
| Spacing and type tokens | 🟡 | Hard-coded per style. The port should extract them into named resources. |
| Onboarding, loading, empty and error states | 🟡 | Splash and scan progress exist. There is no first-run guide, and empty states are thin. |
| Novice wording (no FormID, keyword, faction…) | 🟡 | Much better than typical tools, but the wizard still shows plugin names and record terms (05 §4 glossary). |
| Keyboard and accessibility | 🟡 | About 20 automation names, no access keys or shortcuts, no high contrast, 9–10 px text in places. |
| Undo | ❌ | Only backup restore after writing. No in-app undo while editing. |
| Localization (5 languages) | ✅ | It must survive the port (keyed by English source strings). |

## 8. Tests, docs, build

| Item | State | Notes |
|---|---|---|
| Synthetic test suite | ✅/🟡 | 190 assertions, hand-rolled. No test framework. WPF-bound. |
| SPID INI parser tests (real-world edge cases) | ❌ | |
| Categorization, chance math and validation tests | 🟡 | Some (rule semantics, wardrobe, mesh). |
| README novice quick start | 🟡 | A detailed README exists, written for Windows only. |
| CHANGELOG (Keep a Changelog) | ❌ | `RELEASE_NOTES.md` exists in a different format. |
| Local test build | ❌ | For macOS, see §0. |

## Known bugs to fix along the way

1. `DetectedPatchReader.cs:120`: `+` binds tighter than `??`, so the fallback explanation never shows.
2. `PreferencesService.cs:42-44` and `PatchGenerator.cs:210-214`: the schema 3/4 assignments are overwritten.
3. `WearableScanService.cs:291-293`: ARMAs with only a male model are classified "Male-only", which is inverted (see §6).
4. `MainWindow.xaml.cs:142`: hard-coded `H:\SteamLibrary`.
5. `OutfitMeshPolicy`: backslash keys break on Unix. The BSA check ignores whether the archive is loaded.
6. Explicit NPC FormID rosters in SPID lines (size and staleness).

## Cross-cutting issue: licence

`LICENSE` is MIT, but the app links Mutagen and GameFinder (GPL-3.0). Binary distribution is on hold for that reason (`docs/DEPENDENCY_REVIEW.json`), yet `app/` still contains a committed v0.4.11 GPL binary. This isn't a coding gap, but it affects any test build we produce. **The owner has to decide** (e.g. relicense the app as GPL-3.0). PLAN.md treats local test builds as private and never distributed.
