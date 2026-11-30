# Independent review: `feature/novice-crossplatform` (HEAD e4b4162)

Reviewer had no part in building this. Everything below comes from the repository, from commands run on macOS arm64 (no Skyrim installed) and from the rendered screenshots. No source files were modified. Scratch artefacts are in this folder (`run1.txt`, `test1/2.full.txt`, `hash-*.txt`, `mtime-*.txt`, `shots/`, `out/`, `out3/`, `actors.json`, `sim.json`).

## 0. Summary

- **Build:** clean, 0 errors / 0 warnings, both runs (the first, German-locale run showed 2 CS0618 obsolete warnings from `SmokeTest.cs:52`).
- **Tests:** Core.Tests 381 passed / 4 skipped (the real-install audits) / 0 failed, in every run. Desktop.Tests 49/49 in runs 1, 3, 5 and 6, but **failed 1/49 in runs 2 and 4**: `WizardTests.Novice_path_from_onboarding_to_a_saved_rule` (flaky, about 1 run in 3).
- **CLI end to end on the demo:** works. 40/35/25 simulates to exactly 40 / 35 / 25. A second `generate` is a byte-identical no-op. A backup snapshot is written before every write, and a hand-edited file is saved byte-exact in the backup. The demo game and mod folders are unchanged (all 109 SHA-256 hashes and every mtime match).
- **Novice walkthrough (headless):** "all farmers get an outfit" and "bandit archers sometimes wear X" are both reachable without docs, and Check & save explains what will happen before anything is written. Jargon stays inside Technical details, with two exceptions: the repatch diff and the rename notes. Main weaknesses are truncation at 100 % and 150 %, and features that exist in Core but have no UI (reset tool, saving a migrated legacy build).
- **No P0 found.**

## 1. Build and tests (verbatim)

```
run 1  0 Error(s) 0 Warning(s)
       Passed!  - Failed: 0, Passed:  49, Skipped: 0, Total:  49 - WearableDistributor.Desktop.Tests.dll (net10.0)
       Passed!  - Failed: 0, Passed: 381, Skipped: 4, Total: 385 - WearableDistributor.Core.Tests.dll (net10.0)
run 2  0 Error(s) 0 Warning(s)
       Failed WearableDistributor.Desktop.Tests.WizardTests.Novice_path_from_onboarding_to_a_saved_rule [644 ms]
         Assert.Contains() Failure: Sub-string not found
         String:    ""
         Not found: "always wear Demo Ranger Huntress Outfit"
         at WizardTests.Novice_path_from_onboarding_to_a_saved_rule() in tests/Desktop.Tests/WizardTests.cs:line 109
       Failed!  - Failed: 1, Passed:  48, Skipped: 0, Total:  49 - Desktop.Tests
       Passed!  - Failed: 0, Passed: 381, Skipped: 4, Total: 385 - Core.Tests
extra  Desktop.Tests x4 (--no-build): pass, FAIL (same test, 633 ms, same message), pass, pass
```

Skipped: `RealInstallAuditTests.{InstalledVariantAuditRuns, InstalledVisibilityAuditRuns, MeshRepairAuditRuns, InstalledScanAudit}` (need `SSPG_REAL_DATA`, by design).

Smoke test: `dotnet run --project src/Desktop -- --smoke-test` printed `rendered 25 views` / `smoke-ok` and exited 0. `--screenshots <scratch>/shots` re-rendered all 25 PNGs, and each one was inspected.

## 2. CLI end to end

| Step | Result |
|---|---|
| `demo --out demo` | 258 NPCs, 245 auto / 10 suggested / 3 uncategorized, 255/257 match expectations |
| `demo-build` | Farmers & Hunters always Ranger Outfit; Bandit Archers 40 / 35 / keep 25 |
| `generate --dry-run` | plain summary, safety check, people diff "+24 people…", unified diff; nothing written (`out/` did not exist afterwards) |
| `generate` (real) | `!SSPG_10_DemoBuild_DISTR.ini` and `!SSPG_10_DemoBuild.manifest.json` written; "A backup … was made first" |
| `generate` again | "Everything is already up to date. No files were changed." Hashes identical (`out-hash1.txt` = `out-hash2.txt`) |
| `check --distr out` | 0 errors, 0 warnings, 0 suggestions |
| `simulate` (hand-written `actors.json`) | archer m/f: 40 % Scrap Plate, 35 % Patched Leathers, 25 % keeps original; child: 100 % original. Run together with `DemoBanditArmors_DISTR.ini`: 40 / 35 / 6.25 / 18.75, which is correct first-wins fall-through |
| Hand edit, then `generate` (merge) | the user's lines are kept above the managed marker; the backup `0.bin` is byte-equal to the hand-edited file |
| Demo folder integrity | `hash-before.txt` = `hash-after.txt` (109 files); `mtime-before` = `mtime-after` |

Backups go to `~/Library/Application Support/WearableDistributor/Backups/<hash>/` (outside the output folder, as AGENTS.md says). The CLI has no isolation flag, so this review's runs left 3 snapshots in the real user profile.

## 3. Findings

### P0
None. Nothing crashed, no data was lost, and nothing was written to game or mod folders unless the user pointed the output there (see P1-1).

### P1

**P1-1 – Nothing stops the output folder from being the game's Data folder, another mod's folder or MO2 overwrite.**
- Evidence: `PatchOutputTransaction.NormalizeRoot` (`src/Core/Output/PatchOutputTransaction.cs:21-26`) only calls `BuildInfo.CheckOutput` (`src/Core/Diagnostics/BuildInfo.cs:12-16`), which rejects nothing except an old test-patch marker. The desktop folder pickers accept any folder (`src/Desktop/ViewModels/BuildsViewModel.cs:200-205`, `src/Desktop/Rules/RuleEditorViewModel.cs:813-816`).
- Repro (on a copy of the demo): `sspg generate --demo demo2 --build build.sspgbuild.json --out "demo2/Game/Data"`, and the same with `--out "demo2/mods/Demo Bandit Armors"`. Both print "Saved 2 file(s)…" and write `!SSPG_10_DemoBuild_DISTR.ini` and the manifest into the game Data folder and into a third-party mod folder.
- README actively encourages it: `README.md:118` says "Saving into the game's `Data` folder works too".
- This breaks the brief's constraint ("game folder, mod folders and MO2 overwrite are read-only; write only to the chosen output folder(s)") and AGENTS.md rule 2.
- Fix: in `Plan`/`Acquire` and the pickers, refuse (or at least require an explicit "I understand" confirmation for):
  - the setup's `GameDataPath` and `GameRoot`;
  - any `mods/<x>` folder that is not a build's own folder;
  - MO2 `overwrite`.
  Also drop the README sentence.

**P1-2 – A migrated "My existing patch" build cannot be saved by the new app (desktop or CLI).**
- Evidence: `RuleEditorViewModel.cs:652` sets the error "Save it once with the earlier patch writer, or copy its rules into a new build". `src/Cli/Program.cs:293` says "this build keeps the earlier file names; save it from the app". `BuildGenerator.Plan` throws for legacy builds (`src/Core/Builds/BuildGenerator.cs:78`).
- `LegacyBuildGenerator` (`src/Core/Builds/LegacyBuildGenerator.cs`) is referenced only by tests: `grep -rl LegacyBuildGenerator src` returns only Core.
- Effect: an upgrading user sees their rules but can't re-save or repatch them on macOS or Linux at all, and on Windows only through the frozen WPF app. "The earlier patch writer" means nothing to a novice.
- Migration itself is correct: the legacy names are kept (`BuildFileNames.For`, `src/Core/Builds/BuildModel.cs:87-88`) and `settings.v7.bak.json` is written (`SettingsMigration.cs:40-41`).
- Fix: wire `LegacyBuildGenerator` into the Check & save path for `IsLegacy` builds. Failing that, offer a one-click "Move these rules into a new build" with plain wording.

**P1-3 – The inventory reset tool can't be turned on.**
- Evidence: `Build.IncludeResetTool` (`src/Core/Builds/BuildModel.cs:40`) is never set by `src/Desktop` or `src/Cli` (grep finds no hits). The only way is hand-editing a `.sspgbuild.json`.
- `README.md:103` says "(turned on per build)", which is false for this UI.
- No `.pex` ships (expected on a Mac and documented).
- Fix: add a "Refresh outfits of people I've already met (needs Papyrus Extender)" toggle on the Builds page, with the Windows-compile note shown beside it.

**P1-4 – The Outfits view has no multi-select.**
- The brief §2 says "Both support multi-select and an 'Assign…' button".
- `src/Desktop/Views/OutfitsView.axaml:56` (`CardList`) is single-select. `OutfitsViewModel.cs:112` sends either the single selected card or, with nothing selected, **every visible outfit**. That last case surprises users: clicking "Give this outfit to people…" with nothing picked pre-fills the wizard with all 5–8 outfits.
- Fix: set `SelectionMode="Multiple"`, bind the selected items, and disable the button with a hint when nothing is selected.

### P2

**P2-1 – Flaky headless test of the novice path.**
- `tests/Desktop.Tests/WizardTests.cs:109` failed in 2 of 6 runs (see §1).
- `Settle()` (lines 52-62) returns as soon as `!IsChecking && (PlainSummary.Length > 0 || CheckError != null)`. The failure has `PlainSummary == ""` after about 640 ms, so the check most likely ended with a `CheckError`, or a superseded check returned early (`RuleEditorViewModel.cs:623/628`) without ever filling the summary.
- This may be a real UI race: Check & save can show an empty "In plain words".
- Fix:
  - log `CheckError` in the assertion message;
  - make `CheckNowAsync` always leave a filled result for the latest version;
  - assert `CheckError` is null in the test.

**P2-2 – The repatch diff contradicts the chosen option.**
- `RepatchViewModel.cs:34` shows `file.UnifiedDiff`, which is computed in `BuildGenerator.Plan` (`BuildGenerator.cs:166`) against the *un-merged* planned file. The merge only happens later, in `Apply` (lines 232-233).
- Result: the default "Keep their extra lines and add mine" displays `-; added by hand` (screenshot `shots/repatch.png`; CLI dry-run on `out3` shows `-; my own line` / `-Item = …`), yet after saving the lines are kept.
- Fix: compute the diff per choice (merge, overwrite, keep) and refresh it when the radio button changes.

**P2-3 – Enter in any text box triggers the page's primary action, including Save.**
- `MainWindow.axaml.cs:80-84` handles Enter at window level whenever it isn't already handled. `RuleEditorViewModel.PrimaryAsync` (lines 135-139) calls `SaveAsync()` on step 4 and **always in expert view**.
- Pressing Enter in "Name of this rule", "+ A named character…" or a share box writes files without the user pressing "Save to my build".
- Fix: ignore Enter when `e.Source` is a `TextBox`/`AutoCompleteBox`/`NumericUpDown`, or require focus on the primary button.

**P2-4 – A save can't be undone in the new app, and the recovery message points nowhere.**
- `BuildGenerator.RestoreLastBackup` exists (`BuildGenerator.cs:278`) but nothing in `src/Desktop` calls it.
- `PatchOutputTransaction.EnsureNoInterruptedWrite` (`PatchOutputTransaction.cs:66-70`) tells the user to "Use Restore last backup in Patch Overview", a WPF screen that doesn't exist on macOS or Linux. After an interrupted write, that folder can't be saved again from the desktop app.
- The brief requires "Every action undoable".
- Fix: add "Undo last save (restore backup)" on Builds and in the post-save message, and reword the error.

**P2-5 – Truncated or overlapping text at 100 % and 150 %.**
- People rows use `ColumnDefinitions="1.4*,2.2*,1.2*,24"` with the inline "✓ Yes"/"Change" buttons inside the Group column (`PeopleView.axaml:66-75`).
  - At 100 % the group reads "Bandit …", "Mercha…", "Modde…" (`shots/05-page-people.png`).
  - At 150 % it is just "…" (`shots/14-page-people-150pct.png`).
- Tree labels are cut: "Merchants & Sh…", "Innkeepers & Ta…", "Uncateg…". The sub-tabs wrap onto two rows at 150 %.
- The "Good to know" title is squeezed into a narrow column in the 300 px detail panel (`shots/10-status-busy.png`). Outfit names are cut ("Demo Noble Layered O…").
- TESTING.md 2.12 expects "nothing overlaps or is cut off".
- Fix:
  - move the suggestion buttons to a second line or the detail panel;
  - give the tree a min width or tooltips;
  - let the detail panel grow with `FontScale`;
  - add tooltips with the full text.

**P2-6 – Docs that are now false.**
- `README.md:21` still says the wizard is "still being built" (it exists; screenshots `wizard-*.png`). `README.md:201`, `CHANGELOG.md:54` and `TESTING.md:67,89` call the wizard, Rules and Builds unfinished or missing.
- File names: README:72, TESTING:43, 62, 87 and 95 show `SSPG_10_<x>_DISTR.ini`. New builds actually write `!SSPG_10_<x>_DISTR.ini`, because "My rules win over other mods" is on by default (seen in the CLI output and the generated files).
- `README.md:112` advises "Give your build a lower priority number" to beat another mod. Under the default `!` prefix, priority only orders your own builds, and the "My rules win…" switch is the real control.
- `TESTING.md:64` says the language "changes without a restart", but Settings says "used the next time the app starts".
- `TESTING.md:110`: the fix button is labelled "Only women" in the wizard, not "Leave men out of this rule".
- "About 300 people/NPCs" (README:62, AGENTS:102, CHANGELOG:29): the demo has 258.
- Fix: update the wording and the file names.

### P3

- **P3-1 – The same safety finding is printed twice.** "Bandit archers - mixed gear: 2 people copy their clothes from another character…" appears twice in `generate` output, once per outfit, but the text doesn't name the outfit. Fix: name the outfit or de-duplicate.
- **P3-2 – Double full stop.** `Changes: Nobody's clothes change..` comes from `src/Cli/Program.cs:309` appending "." to a text that already ends in one.
- **P3-3 – Plain summary and Who summary disagree.** The plain summary omits the essential-characters exclusion: `AssignmentCompiler.WhoText` lists only children, followers and named characters, while the Who step summary says "…or essential characters" (`shots/wizard-check.png`).
- **P3-4 – Two smoke-test screenshots don't show what they're named for.**
  - `11-dialog.png` (also the committed `docs/images/desktop/11-dialog.png`) shows Check & save in "Checking…", not a dialog (`SmokeTest.cs:167-169`).
  - `13-page-settings-150pct.png` shows the Text size picker at "100 %" while the page is at 150 % (`FontScale.Apply` bypasses the setting).
- **P3-5 – Temp staging folders leak.** `BuildGenerator.Plan` creates `$TMPDIR/sspg-stage-*` (`BuildGenerator.cs:194-201`). Each smoke-test run leaves 3 more, and there were 338 on this machine. Fix: discard the plan when the editor closes.
- **P3-6 – The simulator lists the same outfit twice.** When two lines give one outfit, it appears as two separate outcomes ("35 % Patched Leathers … 6.25 % Patched Leathers"). Fix: merge outcomes per outfit.
- **P3-7 – `simulate` can't run on the demo without a hand-written file.** It needs a hand-written `actors.json`, and nothing exports one from the demo or a scan. Fix: add `sspg demo --actors <file>` or `scan --actors`.
- **P3-8 – A fix label promises outfits that don't exist.** "Give this outfit to women only; men get the rule's other outfits" is offered when the rule has no other outfits (`shots/wizard-check.png`). Fix: hide the label or reword it in that case.
- **P3-9 – Two "Check" buttons.** "Check my game" (rescan) and "Check & save" sit side by side and are easy to confuse. Suggest "Re-read my mods".
- **P3-10 – Jargon in the CLI and in rename notes.** The CLI overlap messages say "NPC(s)", "SPID" and "…_DISTR.ini line 7". That is acceptable for an advanced tool, but the rename notes in the desktop (`RuleEditorViewModel.cs:889,897`, `BuildGenerator.cs:111-119`) show raw `.ini`/`.esp` names and "plugin" outside any Details section.

## 4. Requirements traceability

Legend: ✅ done and verified · 🟡 partial · ❌ missing · ❓ can't verify here.

### North star / UX principles
| Item | Status | Evidence |
|---|---|---|
| No jargon in default UI | 🟡 | Desktop strings put FormID/EditorID/Plugin only in Technical details (`PeopleViewModel.cs:357-360`, `OutfitsViewModel.cs:182`). Leaks: repatch diff (hidden behind a button), rename notes (P3-10). "SPID" is explained in Settings (`Pages.cs:64`) |
| Plain words (Who should get it / Always / Sometimes / Where to save) | ✅ | `shots/wizard-*.png` |
| Helper text, tooltips, defaults, empty states | ✅ | `07-page-rules.png` empty state; People and Outfits empty right panels say what to do |
| Wizard plus expert editor | ✅ | `RuleEditorView.axaml:51` ExpertToggle |
| Every action undoable | 🟡 | Rule edits have undo/redo (`BuildWorkspace.cs:189-197`, Ctrl+Z); a save can't be undone (P2-4) |
| Nothing written without preview and confirmation | 🟡 | Check & save previews; Enter can save from a text box (P2-3) |
| Testable on macOS | ✅ | build, tests, CLI, smoke test all ran here |

### Feature 1 – discovery and NPC DB
| Item | Status | Evidence |
|---|---|---|
| Detect MO2 / Vortex / plain / manual | ✅ (tests) ❓ (real) | `src/Core/Discovery/*`, `tests/Core.Tests/Discovery/DiscoveryTests.cs`; onboarding "Choose a folder myself" |
| Parse all plugins into an NPC DB tagged with source mod | ✅ | `NpcDatabase.cs`; People "From mod" column |
| Human categories and subcategories | ✅ | CLI classification 255/257; tree in People |
| Uncategorized (from Mod) with one-click suggestion; corrections saved | ✅ | `people-uncategorized.png`; test `Confirming_an_uncategorized_suggestion_takes_one_click_and_persists` |
| Every _DISTR.ini parsed with real grammar, mapped to mod, targets, chance, line | ✅ | `SpidParser.cs`, People "Rules that dress them … from Demo Ranger Outfits" (`people-detail.png`) |
| Outfit full chain (Details only) | ✅ | `OutfitChainResolver.cs`, "Show details" |

### Feature 2 – selection screens
| Item | Status | Evidence |
|---|---|---|
| A) Category tree with counts | ✅ | `05-page-people.png` |
| A) "No SPID outfit yet" / "Already has" sub-tabs | ✅ | "No outfit rule yet (217) / Already dressed by a rule (40)" |
| A) Unique NPC picker, searchable, labelled by source | ✅ | `PeopleView.axaml:18` AutoCompleteBox; `PeopleViewModel.cs:162` "· from {mod}" |
| A) Sidebar: current outfit, SPID outfits with chance and mod, effective result, warnings | ✅ | `people-detail.png` |
| B) Outfit mods, then outfits, thumbnail placeholder, ♂/♀/both badge | ✅ | `06-page-outfits.png` (men-only is correctly shown as "men and women") |
| B) "Not distributed yet" / "Already distributed" | ✅ | "Not given out yet (5) / Given out (3)" |
| B) Sidebar: who gets it, chance, source, warnings | ✅ | `outfit-detail-warning.png` |
| Multi-select in both, plus Assign… pre-filling the wizard | 🟡 | People ✅ (`SelectionMode="Multiple"`, test `Give_these_people_an_outfit_raises_AssignRequested`); Outfits ❌ (P1-4) |
| Search and filters in both | ✅ | test `Search_and_filters_narrow_the_list_after_the_debounce` |

### Feature 3 – wizard
| Item | Status | Evidence |
|---|---|---|
| Who: categories, subcategories, named NPCs | ✅ | `wizard-who.png` |
| Plain filters: sex, level, exclude children, followers, essential | ✅ | same |
| Live count and "see who" | ✅ | "This affects 24 people · e.g. …", See who list |
| Always gets | ✅ | `wizard-check.png` |
| Sometimes Mode A, weighted to 100 % plus keep | ✅ | `wizard-sometimes.png`; `ShareRebalancer` tests |
| Sometimes Mode B, independent | ✅ | "Extras, each on its own chance" → Item lines (`AssignmentCompiler.cs` Extras) |
| Live preview bar "Out of 100 …" | ✅ | `wizard-sometimes.png` |
| SPID multi-line resolution verified, equivalent generated, documented | ✅ (math) ❓ (in game) | `ChanceMath.cs:49-70`, `docs/SPID_METHOD.md §3`, CLI simulate 40/35/25 exact |
| Check & save: summary, safety, folder, confirm | ✅ | `wizard-check.png` |
| Rules reorder, toggle, duplicate, delete | ✅ | `rules.png`, Alt+↑/↓ (`RulesView.axaml.cs:31`), undo toast test |

### Feature 4 – optimization
| Item | Status | Evidence |
|---|---|---|
| Redundant, shadowed and overlapping lines; chances that can never apply | ✅ | `SpidOptimizer.cs`, `sspg check`; "2 suggestions [Show][Fix]" on Rules |
| Too-broad targets (children, followers, essential) with one-click fix | ✅ | `AutoFixKind.ExcludeTargets` |
| Plain explanations and one-click fixes | ✅ | overlap choices "Use my rule / Let Demo Ranger Outfits dress them" |
| Minimal readable INI with human comments | ✅ | generated `out/!SSPG_10_DemoBuild_DISTR.ini` |

### Feature 5 – patch, repatch and builds
| Item | Status | Evidence |
|---|---|---|
| Idempotent with manifest (hashes, assignments, version) | ✅ | second generate is a no-op; manifest v8 |
| Diff preview on repatch | 🟡 | exists, but shows the wrong diff for merge (P2-2) |
| Keep / overwrite / merge, backup first | ✅ | CLI `out3` test; `repatch.png`; backup `0.bin` byte-equal |
| Detect load-order change, offer repatch | ✅ | "Check & update" banner (`MainWindowViewModel.cs:137`), test `Changed_mods_show_the_banner…` |
| Explicit priority between builds | ✅ | Builds "When two builds dress the same people: [My Build] wins" |
| Builds: name, folder picker, own rules and manifest, MO2 profile link, switch, clone, rename, export, import | ✅ | `builds.png`; test `Builds_can_be_duplicated_renamed_switched_and_deleted` |
| MO2 folder "SPID Outfits - <Build>" | ✅ | `BuildWorkspace.cs:87-90` |

### Feature 6 – safety and reset
| Item | Status | Evidence |
|---|---|---|
| Wrong-sex model, plain message, auto-fix | ✅ | `SafetyValidator.cs:270-301` (female-only blocks men; male-only is FYI); "12 men would be invisible… [Only women]" |
| Race-incompatible model | ✅ | `ExcludeRaces` / `SplitByRace` fixes |
| Slot conflicts, competing outfits, broken references, missing masters | ✅ | `SafetyValidator.cs:120-140`, overlap items |
| Reset script: set outfit, remove only previously distributed items | ✅ (source) | `SSPG_OutfitResetQuest.psc:1-16` |
| Never quest, player-given or follower gear unless opted in | 🟡 | quest items and followers ✅; "player-given" is only implied by plugin filtering ❓ |
| Skip player, essential and protected | ✅ | `.psc:226,252` |
| Unloaded NPCs on next load | ✅ (source) ❓ | PO3 cell-load event |
| Log, post-run empty-body report | ✅ (source) | `SSPG_OutfitReport.psc:64-124` |
| Ship .psc + .pex (+ESL if needed) | 🟡 | .psc ✅, ESL records ✅, .pex ❌ (Windows only, documented); **no UI toggle** (P1-3) |

### Feature 7 – UI states and accessibility
| Item | Status | Evidence |
|---|---|---|
| Existing theme followed | ✅ | tokens copied from the WPF theme (`AppTheme.axaml:12-17`) |
| Onboarding, loading with progress, empty, error | ✅ | `01–04`, `10-status-busy.png`, Rules empty state |
| Huge lists virtualised | ✅ | `virtual-list` class, 50k-row gallery |
| Keyboard access | ✅ / 🟡 | tests `Keyboard_reaches_every_control…`, `Wizard_can_be_finished_with_the_keyboard_only`; Enter-to-save hazard (P2-3) |
| Readable contrast | ✅ | Muted #9EAFBF on #19232D ≈ 7:1; text #EAF0F5 |
| Scalable text | 🟡 | 100/125/150 % works, but truncation (P2-5) |

### Feature 8 – tests, docs and test build
| Item | Status | Evidence |
|---|---|---|
| Tests: parser, categorisation, chance math, validation, manifest/repatch | ✅ | `tests/Core.Tests/{Spid,Taxonomy,Safety,Builds,Migration}` |
| README novice quick start, builds, safety, reset, FAQ, advanced | 🟡 | all present; stale or false parts (P2-6, P1-3) |
| CHANGELOG (Keep a Changelog), semver bump | ✅ | `CHANGELOG.md`, `VERSION.txt`=0.5.0-nightly |
| `dist/testbuild-<version>/` + TESTING.md | ❌ / ✅ | no `dist/` on disk (`tools/publish.sh` exists, not run in this review); TESTING.md ✅ |

### Constraints
| Item | Status | Evidence |
|---|---|---|
| Game, mod and overwrite folders read-only | 🟡 | scanning verified read-only (hashes and mtimes unchanged); output can target them (P1-1) |
| Don't break presets; migrate | 🟡 | migration ✅ with legacy names and backup; migrated build can't be saved (P1-2) |
| SPID uncertainty configurable | ✅ | `SpidOptions`, Settings version picker, `--spid`/`--order` |

### PLAN §11 workstreams
| WS | Status | Note |
|---|---|---|
| WS0 Foundation | ✅ | sln, global.json, Core, xUnit, CLI, osx-arm64 Mutagen works |
| WS1 Discovery | ✅ tests / ❓ real setups | |
| WS2 SPID engine | ✅ | parser, writer, simulator, chance math |
| WS3 NPC DB and taxonomy | ✅ | |
| WS4 Safety | ✅ | |
| WS5 Assignments and builds | 🟡 | legacy save path not wired (P1-2) |
| WS6 Desktop UI | 🟡 | Outfits multi-select (P1-4), reset toggle (P1-3), truncation (P2-5) |
| WS7 Reset script | 🟡 | .psc and records; .pex pending; no toggle |
| WS8 Docs and build | 🟡 | docs stale (P2-6); no dist test build present |
| Phase 4 | ❓ | this review |

## 5. Correctness spot checks

- **Canonical SPID lines:**
  - `SpidWriter.Write` (`src/Core/Spid/SpidWriter.cs:24-43`) writes exact-case keys, `0xLOCALID~Plugin` without leading zeros, `NONE` for empty middle sections, trailing defaults dropped, a fixed trait order, and comments only on their own lines.
  - Generated lines match this, e.g. `Outfit = 0x808~DemoBanditArmors.esp|NONE|0x9D8~Skyrim.esm|NONE|-C/-T|NONE|40!`.
  - `sspg check` reports no syntax notes. ✅
- **Conditional chances:**
  - `ChanceMath.Plan` computes `c_k = p_k/(100−Σp_{j<k})`, rounded to 4 decimals, with the last line set to 100 when keep = 0 (`ChanceMath.cs:49-70`).
  - 40/35/25 gives `40!` / `58.3333!`, and the simulator returns 40 / 35 / 25.
  - When a split fix removes an outfit for one segment, shares are rescaled across the allowed outfits and keep is held constant (`AssignmentCompiler.cs:170-174`). ✅
- **First-wins and file order vs `docs/SPID_METHOD.md`:**
  - Consistent. The simulator orders files case-sensitively A→Z for 7.2+, the build's `!` prefix makes it sort first, and "Always" is emitted after "Sometimes" in the same file.
  - With another mod present, its line receives exactly the 25 % fall-through.
  - The `!` stable-roll semantics remain ❓ in game (TESTING §3.7).
- **Writes outside the output folder:**
  - backups in app data (by design, documented);
  - temp staging folders (`$TMPDIR/sspg-stage-*`, `sspg-esp-*`, `sspg-read-*`), which leak (P3-5);
  - inside the output folder: a lock file and a `.WearableDistributor-<guid>` staging folder, both cleaned up;
  - `ManagedPath` rejects path escapes and symlinks.
  - Nothing is written into the game or mod folders unless the user picks them as output (P1-1).
- **Backup before every write:** yes. `PatchOutputTransaction.Commit` snapshots every destination before moving files and rolls back on failure (`PatchOutputTransaction.cs:72-140`). ✅
- **Migration keeps legacy names:** yes. `BuildFileNames.For` returns `WearableDistributor.esp`, `WearableDistributor_DISTR.ini` and `.patch.json` for `IsLegacy` (`BuildModel.cs:87-88`), and schema 1–7 fixtures are tested (`SettingsMigrationTests.cs:50`). ✅ (but see P1-2)
- **Sex rule:**
  - Correct. A female-only model on men is **Blocking** with a `LimitToSex(Female)` fix. A male-only model on women is **FYI** ("the engine shows MOD2 on women") (`SafetyValidator.cs:277-301`).
  - The Outfits badge shows male-only as "men and women" (`OutfitsViewModel.cs:32`). ✅

## 6. Safety and hygiene

- No Bethesda data:
  - The only tracked binaries outside `app/` are none.
  - `papyrus/stubs/*.psc` are self-written stubs, labelled "STUB, NOT THE OFFICIAL SOURCE" (182 lines in total).
  - The demo is synthetic.
- `app/` holds 80 committed files of a stale 0.4.11 build, including GPL DLLs (Mutagen, GameFinder…). This is known (PLAN D5) but is effectively redistribution of GPL binaries next to an MIT LICENSE. Recommend the owner decides soon.
- No secrets, tokens or personal paths. The `/Users/…` and `C:\Users\…` hits are test fixtures (`PlatformTests.cs:8,20`, `CurrentRegressionChecks.cs:199`) and research docs. The GitHub owner name appears only in the LICENSE and repository URLs.
- `.gitignore` covers `**/bin/`, `**/obj/`, `dist/`, `test-results/`. ✅
- Licence is stated honestly in `README.md:203-205`, `THIRD_PARTY_NOTICES.md:5-7`, `START-HERE.txt:37`, `PROJECT.md` and the CHANGELOG known issues: MIT app code, GPL-3.0 dependencies, binary distribution on hold. ✅

## 7. Docs vs code

| Doc | Verdict |
|---|---|
| README | Mostly accurate. False or stale: L21 (wizard placeholder), L72 (file names lack `!`), L103 (reset tool "turned on per build"), L112 (priority advice), L118 (Data folder endorsed), L201 (wizard, Rules and Builds unfinished), L62 (≈300 people; actual 258) |
| CHANGELOG | L54 "wizard … still being finished" is stale; L29 ≈300 NPCs. The rest matches the code |
| TESTING | File names in L43/62/87/95 lack `!`; L64 language restart; L67/89 "no wizard"; L110 fix label. The CLI recipe itself works |
| AGENTS | Accurate. Rule 2 ("only writes go to the build's own output folder") is not enforced in code (P1-1). "About 300 NPCs" |
| PROJECT | Accurate |
| START-HERE | Accurate for the intended package; there is no `dist/` package to check it against |
| src/Desktop/README | Accurate; the `--screenshots` flag works |
