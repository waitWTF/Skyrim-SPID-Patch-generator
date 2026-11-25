# Handoff: continuing v0.5.0 on the Windows machine (2026-11-25)

## Where things stand
- Approved plan: `docs/PLAN.md` (owner said "Go, as recommended" for D1–D5: Avalonia, .NET 10 SDK, GPL-3.0 relicensing recommended but **not yet done**, stable "pick one", leave `app/` alone).
- Research: `docs/research/` (index in its README). Gap analysis: `docs/GAP_ANALYSIS.md`.
- **Hard rule from the owner: no push, no PR, no tags, no uploads.** Local commits only.

### Branches
| Branch | State |
|---|---|
| `feature/novice-crossplatform` | **WS0 done and verified**: Core library (`src/Core`, net10.0), WPF moved to `src/Wpf`, CLI `src/Cli` (`sspg`), xUnit `tests/Core.Tests` (45 pass, 4 skipped real-install audits), bugs (a) (b) (c) fixed. See `docs/ARCHITECTURE-CORE.md`. |
| `wip/ws1-discovery` | Unfinished. Platform/probe changes plus MO2, Vortex, Steam, Wine-prefix parsers. Not built or tested. |
| `wip/ws2-spid-engine` | Unfinished. `src/Core/Spid/` (parser in progress, writer next). Not built or tested. |
| `wip/ws3-npc-taxonomy-demo` | Barely started. `src/Core/Npcs/`. |
| `wip/ws4-safety` | Furthest along: 2 real commits (outfit chain resolver, loaded-BSA fix) + WIP validator, auto-fix planner and ignore list. |
| `wip/ws7-reset-script` | Unfinished. `papyrus/` sources. |
| `wip/ws6a-desktop-shell` | Unfinished. `src/Desktop/` + `tests/Desktop.Tests/` (Avalonia shell, rebalancer). |

Every `wip/*` branch starts at `feature/novice-crossplatform` (85b5698). The last commit on each is a `wip(...)` snapshot. Each WS stays inside its own folders, so merging should only conflict in `SkyrimSpidPatchGenerator.sln` and `Directory.Packages.props`.

## Next steps (in order)
1. Finish each WS from its brief (below), on its `wip/*` branch: build, test, then replace the `wip` commit with proper commits.
2. Merge all into `feature/novice-crossplatform`.
3. WS5: assignments, compiler, builds, schema-8 migration, manifest v8, diff/repatch (PLAN §3–5, §8–9).
4. WS6b: real pages (People, Outfits, wizard, Rules, Builds) on the shell.
5. WS8: README, CHANGELOG, version 0.5.0, `AGENTS.md`, `dist/testbuild-0.5.0/` (win-x64, osx-arm64, linux-x64), `TESTING.md`.
6. Phase 4: independent verification agent.
7. On Windows only: compile the Papyrus `.pex` with the Creation Kit compiler, and run the WPF integration checks and an in-game test.

## Workstream briefs (short form; full detail in PLAN.md)
- **WS1 Discovery** (`src/Core/Discovery`, `src/Core/Platform`): candidates with plain labels and scores. Covers MO2 portable/global, the `CurrentInstance` registry value (including a Wine `user.reg`), Vortex `vortex.deployment.json`, Steam/GOG/Epic, CrossOver/Whisky/Proton/Lutris/Bottles/NaK prefixes, and Windows→host path translation. Also: virtual Data from `modlist.txt` priorities + overwrite, a `*_DISTR.ini` → mod map, a load-order fingerprint + scan cache, a cached case-insensitive resolver, and `sspg discover`. Spec: `docs/research/03-mod-managers.md`.
- **WS2 SPID engine** (`src/Core/Spid`):
  - Full-grammar parser and canonical writer (round-trip), `ISpidActor` filter evaluator, and a first-wins simulator using ASCII file order with a version switch.
  - `ChanceMath` (c_k = p_k/(1−Σp_j)), optimizer findings, `sspg simulate` / `check`, and `docs/SPID_METHOD.md`.
  - Spec: `docs/research/01-spid.md`.
- **WS3 NPC DB / taxonomy / demo** (`src/Core/Npcs`, `Taxonomy`, `Demo`):
  - `NpcDatabase`, a 92-leaf tree, the two-stage classifier with confidence, and corrections.
  - **`DemoGameGenerator`**: a synthetic MO2-like load order with ~300 NPCs, broken outfits for the safety checks, and 2 third-party DISTR files. Also `sspg demo`.
  - Spec: `docs/research/04-npc-taxonomy.md`.
- **WS4 Safety** (`src/Core/Safety`): the validators in PLAN §7, with plain messages (no jargon), auto-fix descriptors and an ignore list. Spec: `docs/research/02-visibility.md`.
- **WS7 Reset script** (`papyrus/`, `src/Core/ResetTool`): Papyrus sources with your own header stubs (never commit Bethesda/CK sources), the Mutagen record builder for the quest, spell and FormLists, and a hash check of `.pex` against `.psc`. **Compile the `.pex` on Windows** with the CK `PapyrusCompiler.exe`.
- **WS6a Desktop shell** (`src/Desktop`): Avalonia 12 (no TreeDataGrid), a port of the existing theme, tokens, a `Tr` markup extension over `Loc`, the shell, and shared components (Card, NoticeCard, EmptyState, LoadingIcon, AppDialog, ShareBar, ShareSliderList + `ShareRebalancer`, CategoryTree), onboarding, headless tests, and a `--smoke-test` flag.

## Windows setup
```powershell
winget install Microsoft.DotNet.SDK.10
git clone <path-to>\sspg-handoff.bundle "Skyrim SPID patch generator"
cd "Skyrim SPID patch generator"
git checkout feature/novice-crossplatform
# create local branches for the wip work:
foreach ($b in "ws1-discovery","ws2-spid-engine","ws3-npc-taxonomy-demo","ws4-safety","ws6a-desktop-shell","ws7-reset-script") { git branch "wip/$b" "origin/wip/$b" }
git remote remove origin   # the bundle is not a real remote
dotnet test SkyrimSpidPatchGenerator.sln
```
Then open Claude Code in that folder and say: *"Read HANDOFF.md (and the conversation in conversation-export.zip if needed), then continue with the next steps."*
