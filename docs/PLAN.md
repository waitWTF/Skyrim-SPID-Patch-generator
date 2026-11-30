# PLAN – v0.5.0 "Novice-first, cross-platform"

Status: **draft for approval** (Phase 2). Nothing is implemented until the owner says "go".
Inputs: `docs/research/00–07`, `docs/GAP_ANALYSIS.md`.

---

## 0. Decisions needed from you before "go"

| # | Question | My recommendation |
|---|---|---|
| D1 | **UI framework.** WPF only runs on Windows. | **Avalonia 12** for all three OSes from one codebase. WPF stays compilable but frozen until Avalonia reaches parity, then it is deleted (07 §1). |
| D2 | **Install the .NET 10 SDK on this Mac.** Needed to build or test anything here. | Official Arm64 `.pkg` (SDK 10.0.4xx) **or** `brew install --cask dotnet-sdk@10`, *not* `dotnet-sdk`, which now installs .NET 11. Pinned by `global.json`. I'll ask before running it. |
| D3 | **Licence.** The app is MIT, but Mutagen and GameFinder are GPL-3.0, so binary releases are on hold. | Relicense the app as **GPL-3.0**. Until you decide, test builds are local-only and never distributed. |
| D4 | **"Pick one at random" semantics.** | Default: **stays the same per character** (SPID conditional lines with `!`, SPID ≥ 7.3). Alternative: "may change over time" (the existing random-pick-list pools). Both stay available (§4.3). |
| D5 | **`app/`**: a stale committed v0.4.11 GPL binary in the repo. | I leave it untouched and suggest removing it in a separate commit only if you say so. |

---

## 1. Goals and acceptance test

**Novice persona test** (used for every feature and in Phase 4): *"Someone who has never modded says 'give farmers and hunters these outfits, and bandit archers sometimes get this one', and succeeds without reading docs, without seeing FormID, EditorID, OTFT, keyword, faction, LVLN or `_DISTR.ini`, and without ending up with naked or invisible NPCs."*

**Mac test goal**: on this Mac, with no Skyrim installed:
1. `dotnet test` runs the full Core test suite (synthetic fixtures).
2. The desktop app launches as a `.app`, opens the **Demo game** (a synthetic load order generated at first run), and every screen and the whole wizard can be walked through, including writing output to a folder.
3. Optional: point it at a CrossOver bottle or a copied Data folder or MO2 instance.
4. Windows (`win-x64`) and Linux (`linux-x64`, AppImage) builds are **cross-published from the Mac** into `dist/` but are untested until run on those OSes.

---

## 2. Architecture (target)

```
SkyrimSpidPatchGenerator.sln
├─ src/Core/                net10.0 class library: ALL domain logic, no UI, no OS-specific APIs
│   ├─ Platform/            IPlatformPaths, IFileSystem (case-insensitive resolve), ILog sink
│   ├─ Discovery/           MO2 (instances, profiles, VFS), Vortex (deployment.json), Steam/GOG/Epic,
│   │                       Wine/CrossOver/Whisky/Proton prefixes, Windows→host path translation
│   ├─ Plugins/             Mutagen load, NPC DB, outfit chain, change fingerprint, scan cache
│   ├─ Taxonomy/            category tree, evidence scoring, confidence, user corrections
│   ├─ Spid/                grammar (parse + canonical write), filter evaluator, resolution simulator
│   ├─ Assignments/         model, compiler (lines/records), chance math, optimizer
│   ├─ Safety/              validators + auto-fixes (sex, race, slots, empty outfit, no default outfit…)
│   ├─ Builds/              build/profile store, manifest v8, repatch diff, hand-edit detection
│   ├─ Output/              existing PatchGenerator / Transaction / Inventory / Health / Package (moved)
│   ├─ Localization/        string catalogs (pure). UI markup extension lives in Desktop.
│   └─ Demo/                synthetic demo-game generator (also used by tests)
├─ src/Desktop/             Avalonia 12 app (MVVM, CommunityToolkit.Mvvm), theme ported from UiTheme.xaml
├─ src/Cli/                 headless: scan | simulate | check | generate | demo  (macOS test path, CI)
├─ src/Wpf/                 (moved from src/) frozen; references Core; deleted after parity (D1)
├─ papyrus/                 SSPG_OutfitReset*.psc (+ .pex once compiled on Windows) + hash manifest
├─ tests/Core.Tests/        xUnit, net10.0, runs on macOS/Linux/Windows
├─ tests/Desktop.Tests/     Avalonia.Headless UI tests (wizard flows, empty states)
├─ tests/IntegrationChecks/ existing 190 assertions, ported to call Core (kept as a regression net)
└─ tools/                   publish scripts: publish.sh (mac/linux), Publish-Release.ps1 (kept)
```

Rules: Core never references Avalonia or WPF. All paths go through `IFileSystem.Resolve` (case-insensitive, `/` internally). Logging goes through `ILog` (replacing the 50+ `App.WriteDiagnostic` calls). The internal namespace `WearableDistributor` is kept for compatibility.

---

## 3. Data model

### 3.1 New entities (settings schema 8)

```text
Build                       // a playthrough set-up = one output mod folder
  id, name, slug            // "My Build" → slug "MyBuild"
  outputFolder              // chosen by folder picker; default "<MO2 mods>/SPID Outfits - My Build"
  mo2ProfileLink?           // optional instance + profile name
  priority (int)            // lower number = applied first (SPID first-wins → file name prefix)
  spidTarget                // { version: "7.3"|"7.2"|"6.x", crossFileOrder: AtoZ|ZtoA }  (01 §5, configurable)
  assignments[]             // ordered
  lastPatch                 // manifest pointer + load-order fingerprint at write time

Assignment
  id, name (auto: "Farmers & Hunters – everyday"), enabled, order
  who:     TargetSpec
  always:  OutfitRef?                         // "Always gets" (100 %)
  sometimes: {
     mode: PickOne                            // outfits: exactly one of N or "keep normal clothes"
     entries: [{ outfit: OutfitRef, share: 0..100, locked }]
     keepOriginalShare: 0..100                // shares + keep = 100
     stability: StablePerCharacter | ReRollEachLaunch | LockIntoSave | MayChangeOverTime
  }
  extras: [{ item: ItemRef, chance }]        // "Each on its own chance" → independent Item lines
  sleep?: OutfitRef                           // SleepOutfit (advanced)
  ignoredWarnings[]

TargetSpec
  categories[]   (category ids, tri-state tree selections)
  uniqueNpcs[]   (NpcKey = plugin + local id)
  sex: Any|Men|Women
  level: Any|Weak(1–15)|Medium(16–35)|Strong(36+)|Custom(min,max)
  exclude: { children: true, followers: true, essential: true, uniqueNamed: false, custom[] }

OutfitRef  = { plugin, localId }  (+ display name cache)
NpcKey     = { plugin, localId }
CategoryCorrection = { npc: NpcKey, category, setByUser: true }  // persisted per user
```

### 3.2 Manifest v8 (per build output folder: `<slug>.manifest.json`)
`appVersion`, `schema: 8`, `buildId`, `generatedAt` (informational only, excluded from idempotency), `loadOrderFingerprint`, and for **each written file** `{ path, sha256, sizeBytes }`, plus `assignments[] → { id, hash of compiled lines, lineRange }`. A repatch is a no-op when the inputs hash identically, so it produces byte-identical files.

### 3.3 Output naming per build (MO2-ready folder)
```
SPID Outfits - My Build/
  SSPG_10_MyBuild.esp            ESL-flagged, only when records are needed (pick lists, reset quest)
  SSPG_10_MyBuild_DISTR.ini      "10" = priority; files sort by case-sensitive ASCII, so priority = prefix
  SSPG_10_MyBuild.manifest.json
  Scripts/SSPG_OutfitReset*.pex  only if the reset tool is enabled
```
The **legacy** output (`WearableDistributor.esp`, `WearableDistributor_DISTR.ini`, `.patch.json`) keeps its exact names when migrated (see §5). A legacy output never gets renamed.

---

## 4. How assignments become SPID (the method; documented in `docs/SPID_METHOD.md`)

Facts (01 §2–3): SPID ≥ 7.2 checks Outfit lines **file by file (case-sensitive ASCII order), line by line**. The **first** line whose chance roll succeeds **and** whose filters match **and** whose outfit the actor can wear wins. Chance is rolled before filters. A plain chance re-rolls each game launch, `!` makes it stable per actor and character (≥ 7.3), and `FinalOutfit` locks it into the save (≥ 7.2). Actors without a default outfit never get one.

### 4.1 "Always gets"
One `Outfit` line at 100 %, placed **after** this assignment's "sometimes" lines, so it acts as the fallback.

### 4.2 "Pick one at random" (default strategy: conditional lines)
For shares p₁…pₙ (and keep = 1 − Σp), consecutive lines with identical filters get chances
`c_k = p_k / (1 − Σ_{j<k} p_j)`. Example A 40 / B 35 / keep 25 → `A|…|40`, `B|…|58.3333`. Rounded to 4 decimals. The effective percentages are recomputed from the rounded values and shown back to the user.
- Stability "same per character" appends `!` (needs SPID ≥ 7.3). "Lock into save" uses `FinalOutfit`. Lower SPID versions hide the options they can't support.
- **Race fall-through skew** (an outfit the actor can't wear passes to the next line): avoided by the safety step, which splits the assignment by race coverage before compiling (§7).

### 4.3 Alternative strategy: "may change over time" (existing random-pick-list pools)
The existing `WardrobePools` (OTFT → choose-one LVLI → bundles, weight = repeated tickets) is kept as-is for existing users and offered as an Advanced option. Whether the engine re-rolls an outfit's leveled list on NPC reset is **unverified**, so it goes on the in-game checklist (TESTING.md).

### 4.4 "Extras, each on its own chance"
Independent `Item` lines. Each rolls separately, which is correct for items because they don't compete. The UI shows one bar per item and "about 9 of 100 get both".

### 4.5 Targets → filters, not NPC lists
The compiler prefers **filters** (faction, class, keyword, race; `+` and `-`; traits `-C`, `M`/`F`, level) that the simulator proves equal to the resolved NPC set for the current load order. Explicit NPC lists are used only for hand-picked unique NPCs or where no exact filter exists. This fixes the multi-MB lines and stale rosters (GAP §4). Every line gets a human comment *above* it (whole-line `;`, never inline).

### 4.6 Cross-assignment and cross-mod order
The simulator runs the user's **entire** `_DISTR.ini` set (other mods included) in SPID order, so the effective result ("will most likely wear X") is real. Priority between builds is the file prefix. Conflicts with other mods are shown with one-click resolutions.

---

## 5. Migration (no existing preset or output may break)

| From | To | How |
|---|---|---|
| settings.json schema ≤ 7 (`DistributionSettings` keyed per outfit, `DistributionPresets`) | schema 8 | On first launch: back up to `settings.v7.bak.json`, then convert each saved outfit configuration into an **Assignment** (audiences → TargetSpec, chance → "sometimes" with keep = 100 − chance, sex → TargetSpec.sex, parts and variants carried unchanged). Each wardrobe pool becomes one PickOne assignment with strategy "may change over time" (§4.3), keeping its exact records. Everything goes into a build named "My existing patch" pointing at the existing output folder with **legacy file names**. Tested on fixtures for every schema 1–7. |
| Manifest schema ≤ 7 | read-only import → v8 written on next save | `DetectedPatchReader` stays the reader. The v8 writer adds hashes. |
| Settings location `%LOCALAPPDATA%\WearableDistributor` | per-OS app-data folder; Windows path unchanged | macOS: `~/Library/Application Support/SkyrimSPIDPatchGenerator`; Linux: `$XDG_CONFIG_HOME/…` |
| Unknown future schema (> 8) | refuse to save, read-only mode | Same as today's behaviour for > 7. |

---

## 6. Discovery and NPC database (Feature 1)

- **Probe order and scoring** (03 §6): MO2 portable/global instances (including the `CurrentInstance` key, also read from a Wine `user.reg`), Vortex (`vortex.deployment.json`), Steam/GOG/Epic, then Wine prefixes: CrossOver `~/Library/Application Support/CrossOver/Bottles/*`, Whisky, Proton `compatdata/489830/pfx`, Lutris, Bottles, NaK. Each candidate shows a plain-language card ("Mod Organizer 2 · profile *Main* · 412 mods"). A manual folder override is always available.
- **Virtual Data without launching through MO2**: layer real Data, then enabled mods from lowest to highest priority, then overwrite. The winner is chosen per case-folded path. Every plugin and `_DISTR.ini` is mapped to its providing mod, and overridden providers are kept for Details.
- **Scan cache** keyed by the load-order fingerprint (profile files + `Skyrim.ccc` + size and mtime per winning plugin and INI). A changed fingerprint shows "Your mods changed since the last save – [Check & update]".
- **NPC DB**: every NPC_ base (vanilla, DLC, CC, mods) with source mod, template-resolved traits, default outfit, factions, class, keywords, race, sex, level info, flags (unique, essential, protected, child), follower evidence, and categories with confidence.
- **Taxonomy** (04): two-level tree with 92 leaves. Race, hold, side (Imperial/Stormcloak), follower, spouse and named character are **tags**, not competing categories, so a guard can also be a Nord. Scoring has **two stages**: group first, then role. Single-stage scoring rates a vanilla bandit archer only 0.70, while two-stage rates it 0.94. Evidence is weighted (factions > class > keywords > leveled-list template > EditorID tokens > outfit name) and inherited through templates, with each template flag followed separately. Guards per hold = `IsGuardFaction` + that hold's crime faction. Vanilla has no "bandit boss" class (only Dragonborn), so Bosses are detected from leveled-list and EditorID evidence. Confidence ≥ 0.75 is assigned automatically. 0.4–0.75 goes to "Uncategorized (from *Mod*)" with "Suggested: *Hunters* [✓ Yes] [Change]". Corrections are stored per NpcKey and win over the classifier. Guards and soldiers become **targetable categories** but stay excluded from broad groups by default (`UniformedNpcPolicy` kept as the default exclusion).

## 7. Safety (Feature 6)

Validators (02 §3), each with a plain message, a click-through to the affected NPCs or pieces, and an auto-fix:

| Check | Severity | Auto-fix |
|---|---|---|
| ARMA has a **female** model only → men invisible | Blocking for men in the target | "Leave men out" / split by sex |
| ARMA has a male model only → women use the male mesh | FYI (clipping, not invisible). **Fixes the inverted bug.** | none needed |
| Actor race not covered (RNAM + additional races + armour-race chain) | Should fix | Exclude those races (adds race filter) / split |
| Two pieces share a slot in one outfit | Should fix | Keep one (suggest by coverage) |
| Outfit leaves the body slot (32) empty or is empty | Should fix | Add body piece / pick another |
| Target NPC has no default outfit → SPID can't apply | FYI | Leave out (count shown) |
| Target NPC carries outfit pieces in inventory / Use Inventory template | Should fix | Explain; leave out |
| Missing mesh (loose or BSA **that is actually loaded**) | Should fix | Pick another outfit |
| Broken reference / missing master | Blocking | — |
| Too-broad target hits children, followers or essential NPCs | Should fix | Add the exclusion |
| Overlap with another assignment or another mod's line | FYI with resolution buttons | Keep A / Keep B / Mix randomly |

Only **Blocking** disables Save. Every warning can be ignored per assignment, and the number ignored stays visible (05 #13–14).

**Inventory reset tool** (02 §4): optional per build. It adds a tiny quest and spell (in the build's ESL) and `SSPG_OutfitReset*.psc`, with these rules:
- Remove only armour that came from a known outfit plugin or the NPC's base inventory.
- Set an empty outfit, then the target outfit.
- Skip the player, followers, quest-alias actors, summons, the dead, children, and essential or protected NPCs unless opted in.
- Apply to unloaded NPCs on their next load (PO3 cell-loaded event, with a SPID-distributed ability as fallback).
- Write a log.
- Produce a post-run report of NPCs with an empty torso (`GetWornForm(0x4)`), cross-checked against a FormList of known race-invalid combinations shipped by the app.

Triggers: a lesser power the player can cast, the console (`startquest`), and an optional MCM (only if SkyUI is present). Requires SKSE and PO3 Papyrus Extender, which are checked and named in plain words. **`.pex` compiling needs Windows** (CK PapyrusCompiler). On the Mac I ship the `.psc`, try `russo-2025/papyrus-compiler` as a CI syntax check, and mark the `.pex` "to be compiled on Windows" with a hash manifest so a stale `.pex` is detected.

## 8. Optimizer (Feature 4)
Uses the simulator to find:
- lines that never apply (shadowed by an earlier 100 % line)
- duplicate or redundant lines
- chances that can't apply (an earlier line covers everyone)
- overlaps between assignments or with other mods
- targets that accidentally hit children, followers or essential NPCs
- explicit NPC lists that can be replaced by an exact filter

Each finding has a plain sentence and a [Fix] button (applied to the assignment, undoable).

## 9. Repatch and overwrite (Feature 5)
- Generate into staging → compare with the manifest hashes → **diff preview** with people first ("+38 people get new clothes, 4 change, 2 go back to normal"), the file diff on request.
- If a file's hash ≠ manifest (hand-edited): **Keep yours / Overwrite / Merge** (merge = keep foreign lines verbatim above our managed block). There is **always a backup first** (the existing `PatchOutputTransaction`).
- Idempotent: same inputs give byte-identical files (no timestamps in the INI or ESP; the manifest timestamp is excluded from the comparison).
- Builds can be switched, cloned, renamed, exported or imported as `.sspgbuild.json`, and linked to a mod manager profile.

---

## 10. UI (Feature 2, 3, 7) – pattern checklist and wireframes

### 10.1 Pattern checklist (ui-consistency, read 2026-11-24)

Pages in the new shell against the **app shell page** kind (sidebar nav + header + content area + status/action bar), from `src/MainWindow.xaml` (only XAML page; chosen as the reference because every other window is code-built and launched from it, level 7). Members: MainWindow's 3 nav pages (Outfits, My patch, Settings) + 7 code-built windows = 10 of 10 candidates. The bound is `src/`. Theme: `src/UiTheme.xaml` + `src/UiTheme.cs`. No `DESIGN.md`.

- [ ] window background and text: `AppBackgroundBrush` `#111820` / `TextBrush` `#EAF0F5`, set through `UiTheme.Apply` / the Window style. Theme entry, 9 of 9 windows (`UiTheme\.Apply`).
- [ ] sidebar nav: a radio group styled `SidebarChoice` (checked = `AccentDarkBrush` + accent text, focus = accent border), 210 px fixed column. Level 3 reference; the only nav in the app. New items: People, Outfits, Assignments, Builds, Settings.
- [ ] page title: 20 SemiBold, then a muted helper line below it. 3 of 3 nav pages (`FontSize="20"`).
- [ ] section heading inside a card: `SectionHeaderStyle` (17 SemiBold). 6 of 6 cards in MainWindow (`SectionHeaderStyle`).
- [ ] helper and caption text: `UiTheme.Caption` / `CaptionStyle` (muted, 12, wraps). Shared piece, 43 uses in 7 files.
- [ ] cards: **two values in the family**. `CardStyle` (radius 10, padding 18) is used 6 times in MainWindow. `UiTheme.Card` (radius 9, padding 16) is used 2 times in PatchReviewWindow. **Proposal**: one `Card` token pair; I propose 10/18 because it has the majority (6 vs 2, level 6).
- [ ] buttons: implicit Button style (`RaisedBrush`, radius 6, accent border on hover and focus). The primary action uses `PrimaryButtonStyle` (accent fill). One primary per page, bottom right, in the action bar (the reference's Generate button). Shared piece: `UiTheme.Button` is used 36 times in 7 files.
- [ ] secondary row actions: `QuietAction` (padding 10,6, 12 px). Reference only (level 3).
- [ ] warnings: `ValidationNotice` (card + warning heading + bullet list + expander "details"). Shared piece (1 use). Extended for severity tiers and fix buttons instead of a new component.
- [ ] long lists: `DataGrid` with row virtualization, 36 px rows. Theme style, 1 of 1 big list. In Avalonia this becomes `TableView` or `ListBox` with virtualization (07 §1).
- [ ] busy and loading: the project's `LoadingIcon` + thin `ProgressBar` in the status bar. Shared piece, 3 files. Not a library spinner.
- [ ] errors and confirmations: today `MessageBox.Show` is used 30 times in 4 files. **Proposal**: replace with an in-window dialog in the theme, because Avalonia has no native MessageBox and macOS native alerts would break the theme. This is a new shared piece, and I'm asking via this plan.
- [ ] empty states: centred title 20 SemiBold + muted text + one button (the reference's library empty state). Level 3.
- [ ] spacing: **no base**. Margins in use are 3–26 with no common unit. **Proposal**: named spacing tokens 4/8/12/16/24 for new pages; ported pages keep their values. Not applied to existing pages without your OK.
- [ ] all user text goes through `Loc.T`/`Tr` (497 uses in 16 files). New strings are written in the family's tone (short, plain, sentence case) and listed as new copy for translation.
- [ ] not copied from MainWindow: its hard-coded `#305E53` checked-border literal, its 9–10 px sidebar sub-labels (too small; new pages use ≥ 11), and `MessageBox` usage.

### 10.2 Shell

```
┌──────────────┬──────────────────────────────────────────────────────────────────────┐
│ ◆ SKYRIM SPID│ Build: [ My Build ▾ ]  ·  Mod Organizer 2 · profile Main     [Scan] │
│ PATCH GEN    ├──────────────────────────────────────────────────────────────────────┤
│              │                                                                      │
│ ▸ People     │                     ( page content )                                 │
│   Outfits    │                                                                      │
│   Rules      │                                                                      │
│   Builds     │                                                                      │
│   Settings   │                                                                      │
│              │                                                                      │
│ ┌──────────┐ ├──────────────────────────────────────────────────────────────────────┤
│ │3 rules · │ │ ◌ Ready. 214 people get new clothes in this build.  [Check & save ▸] │
│ │214 people│ │                                                                      │
│ └──────────┘ │                                                                      │
└──────────────┴──────────────────────────────────────────────────────────────────────┘
```
"Rules" is the novice word for assignments (05 glossary). "Check & save" is the single primary action.

### 10.3 First launch / onboarding
```
┌───────────────────────────────────────────────────────────────┐
│  Dress up Skyrim in three steps                               │
│  1 Choose who   2 Choose what they wear   3 Check and save    │
│                                                               │
│  Where is your game?                                          │
│  ┌──────────────────────────────────────────────────────────┐ │
│  │ ● Mod Organizer 2 · "Main" profile · 412 mods  (found)   │ │
│  │ ○ Vortex · Skyrim Special Edition              (found)   │ │
│  │ ○ CrossOver bottle "Skyrim"                    (found)   │ │
│  │ ○ Try the demo – no game needed                          │ │
│  │ ○ Choose a folder myself…                                │ │
│  └──────────────────────────────────────────────────────────┘ │
│  Nothing in your game or mods is changed by scanning.         │
│                                       [ Scan my mods ▸ ]      │
└───────────────────────────────────────────────────────────────┘
Loading: "Reading your mods… 312 of 948  ▓▓▓▓▓▓░░░  (you can keep using the app)"
Error:   "We couldn't read 2 mods. They were skipped. [Show which] [Try again]"
```

### 10.4 People view (NPCs)
```
┌ People ───────────────────────────────────────────────────────────────────────────────┐
│ [🔎 Search people…            ]  [Named character… ▾]  Show: [Everyone ▾] [Women/Men ▾] │
├────────────────────┬──────────────────────────────────────────┬────────────────────────┤
│ Groups        count│ [ No outfit rule yet (1,204) | Already    │ Farmers (38)           │
│ ▾ ☐ Townsfolk  612 │   dressed by a rule (342) ]               │ Wear now:              │
│    ☑ Farmers    38 │ ☐ Name          Group     From mod  ⚠    │  Farm Clothes (normal) │
│    ☐ Hunters    21 │ ☐ Hilde         Farmers   Skyrim         │ Rules that dress them: │
│    ☐ Miners     19 │ ☐ Lars          Farmers   Skyrim         │  • none yet            │
│    ☐ Merchants  44 │ ☐ Sven          Farmers   Skyrim     ⚠   │ Most likely result:    │
│ ▸ ☐ Guards     310 │ ☐ Ysolda        Merchants Skyrim         │  keep normal clothes   │
│ ▾ ☐ Bandits    480 │ …  (virtualized, 50k rows ok)            │ ⚠ 3 have no everyday   │
│    ☐ Archers   120 │                                          │   outfit – rules can't │
│    ☐ Mages      64 │                                          │   change them. [Why?]  │
│    ☐ Warriors  270 │                                          │ ▸ Technical details    │
│    ☐ Bosses     26 │                                          │                        │
│ ▸ Uncategorized    │                                          │                        │
│   (from 7 mods) 23 │                                          │ [ Give these people    │
│                    │  2 selected                              │   an outfit… ▸ ]       │
└────────────────────┴──────────────────────────────────────────┴────────────────────────┘
Uncategorized row: "Brynjolf's Apprentice · from MyMod.esp · Suggested: Thieves [✓ Yes] [Change]"
Empty: "Pick a group on the left, like Farmers or Bandits, to see who's in it and what they wear."
```

### 10.5 Outfits view
```
┌ Outfits ──────────────────────────────────────────────────────────────────────────────┐
│ [🔎 Search outfits…      ]  Fits: [Anyone ▾]                                          │
├───────────────────────┬──────────────────────────────────────────┬─────────────────────┤
│ Outfit mods           │ [ Not given out yet (57) | Given out (9) ]│ Ranger Gear         │
│ ▾ Ranger Outfits  12  │ ┌────┐ Ranger Gear        ♂♀   ⚠          │ Fits: men + women   │
│ ▸ Farm Clothes HD  5  │ │ ▢  │ from Ranger Outfits                │ Who gets it:        │
│ ▸ Mage Robes      40  │ └────┘                                    │  Hunters · 30 of 100│
│                       │ ┌────┐ Ranger Hood        ♂ only          │  (rule "Hunters")   │
│                       │ │ ▢  │ from Ranger Outfits                │ ⚠ Khajiit and Argon-│
│                       │ └────┘                                    │   ians: no model →  │
│                       │                                          │   invisible. [Fix]  │
│                       │  ▢ = picture placeholder                  │ [ Give this outfit  │
│                       │                                          │   to people… ▸ ]    │
└───────────────────────┴──────────────────────────────────────────┴─────────────────────┘
Badges: ♂♀ = works for both · ♂ only / ♀ only · always with a word, never colour alone.
```

### 10.6 Distribution wizard (vertical steps that collapse into summaries, 05 #5)
```
┌ New rule ───────────────────────────────────────────────────── [Switch to expert view] ┐
│ ✓ 1 Who?           Farmers, Hunters · but not children or followers · 59 people  [Edit]│
│ ● 2 Always gets                                                                         │
│   Everyone in this rule will wear:                                                      │
│   [ + Choose an outfit ]   ( optional – leave empty for "sometimes" only )              │
│ ○ 3 Sometimes gets                                                                      │
│ ○ 4 Check & save                                                                        │
│                                                              [Back]  [Next: Sometimes ▸]│
└─────────────────────────────────────────────────────────────────────────────────────────┘

Step 1 – Who?
│ Who should get new clothes?                                                             │
│ ☑ Farmers (38)   ☑ Hunters (21)   [ + More groups… ]   [ + A named character… ]        │
│ Only:  [Anyone ▾ Men / Women]   Strength: [Any ▾ weak / medium / strong]               │
│ …but not:  ☑ children  ☑ my followers  ☑ essential characters   [+ someone else]       │
│ ► This affects 59 people · e.g. Hilde, Lars, Sven, Aela…   [See who]                    │

Step 3 – Sometimes gets   (mode: (•) Pick one at random   ( ) Extras, each on its own chance)
│ Out of 100 bandit archers…                                                              │
│ ████████████████ 40 ░░░░░░░░░░░░░ 35 ▒▒▒▒▒▒▒▒ 25                                        │
│  Hide Armor        Fur Armor          Keep normal clothes                               │
│  ■ Hide Armor        [────●──────] [40] 🔒                                               │
│  ■ Fur Armor         [───●───────] [35]                                                 │
│  □ Keep normal clothes             [25]                                                 │
│  [+ Add outfit]   Presets: [Even split] [Mostly first] [Rare extra 10%]                 │
│  Each person keeps their pick: (•) for this character  ( ) re-roll every game start     │
│  [Roll a random camp] → 🧍A 🧍B 🧍A 🧍keep 🧍A 🧍B …                                      │

Step 4 – Check & save
│ In plain words:                                                                         │
│  "Farmers and hunters (59 people, not children or followers) always wear Farm Clothes.  │
│   Bandit archers: 40 of 100 wear Hide Armor, 35 Fur Armor, 25 keep their own."         │
│ Safety check:   ⛔ Must fix (0)   ⚠ Should fix (1)   ℹ Good to know (2)   Ignored (0)  │
│  ⚠ 3 female farmers would be invisible in "Ranger Hood" (no model for women).           │
│     [Leave women out of this rule]  [Pick another outfit for women]  [Why?]            │
│ Saves to: SPID Outfits - My Build   [Change folder…]                                    │
│ What changes:  +59 people get new clothes · 0 change · 0 go back   [Show file changes]  │
│                                                          [Back]  [ Save to my build ✓ ] │
```
Expert view = one page with the same four sections expanded side by side, plus raw rule preview (Advanced).

### 10.7 Rules (assignments) list
```
┌ Rules in "My Build" ───────────────────────────────────────────── [+ New rule] ┐
│ ⠿ ☑ Farmers & Hunters – everyday     59 people   always Farm Clothes      ⋯   │
│ ⠿ ☑ Bandit archers                  120 people   40% Hide · 35% Fur       ⋯   │
│ ⠿ ☐ Mages – robes (off)              64 people   always Mage Robes        ⋯   │
│ ⋯ = Edit · Duplicate · Turn off · Delete (undo toast: "Rule deleted · Undo")   │
│ ℹ 1 suggestion: "Bandit archers" never reaches 4 bosses (another rule wins).   │
│   [Show]  [Fix]                                                                │
└───────────────────────────────────────────────────────────────────────────────┘
Drag ⠿ to reorder (keyboard: Alt+↑/↓). Order = who wins when rules overlap; stated in words.
```

### 10.8 Builds
```
┌ Builds ─────────────────────────────────────────────────────── [+ New build] ┐
│ ● My Build        Saves to …/mods/SPID Outfits - My Build   Profile Main     │
│   3 rules · last saved 2 days ago · ⚠ your mods changed since → [Update]     │
│ ○ Survival run    Saves to …/mods/SPID Outfits - Survival   (no profile)     │
│ [Switch] [Duplicate] [Rename] [Export…] [Import…] [Delete]                   │
│ When two builds dress the same people: [My Build ▾] wins.                    │
└──────────────────────────────────────────────────────────────────────────────┘
```

### 10.9 Repatch with hand-edited file
```
┌ Your distribution file was changed outside the app ────────────────────────┐
│ Someone edited "SPID Outfits - My Build" after the last save.              │
│ ( ) Keep their version – don't save   (•) Keep their extra lines and add   │
│ mine  ( ) Replace with mine                                                │
│ A backup is always made first.     [Show the differences]  [Continue]     │
└────────────────────────────────────────────────────────────────────────────┘
```

### 10.10 States checklist per screen
Every screen above defines: first-run, loading (progress + cancel), empty (one sentence + one button), error (what happened + what to do + "Error reports"), huge list (virtualized, search-as-you-type debounced), keyboard (tab order, arrow keys in trees and lists, Enter = primary, Esc = back), and text scaling (all sizes from tokens; tested at 150 %).

---

## 11. Workstreams and order of work

| WS | Scope | Depends on | Parallel? |
|---|---|---|---|
| **WS0 Foundation** | branch `feature/novice-crossplatform`; `.sln`, `global.json`, `Directory.Build.props`; extract **Core** (move domain files, `ILog`, `IFileSystem`, path fixes, Localization split); xUnit `Core.Tests`; port the existing 190 checks onto Core; CLI skeleton; verify Mutagen runs on osx-arm64 | D2 | first, alone |
| **WS1 Discovery** | MO2/Vortex/Steam/Wine/Proton discovery, virtual Data + INI→mod map, fingerprint, scan cache | WS0 | ✓ |
| **WS2 SPID engine** | parser (full grammar, 01 §6 EBNF), canonical writer, filter evaluator, resolution simulator, chance math | WS0 | ✓ |
| **WS3 NPC DB & taxonomy** | NPC DB, category tree, classifier + confidence, corrections store, demo-game generator | WS0 | ✓ |
| **WS4 Safety** | validators + auto-fixes, sex-inversion fix, race chain, loaded-BSA check, known bugs 1–6 | WS0, (WS3 for targets) | ✓ |
| **WS5 Assignments & builds** | model, schema-8 migration, compiler (§4), optimizer, builds, manifest v8, diff/repatch/hand-edit | WS2, WS3, WS4 | after |
| **WS6 Desktop UI** | Avalonia shell + theme port first (can start after WS0), then views, wizard, expert editor, states, a11y | WS0 → WS5 | shell ✓ |
| **WS7 Reset script** | Papyrus sources, ESL quest/spell records, hash manifest, compile on Windows later | WS5 | ✓ |
| **WS8 Docs & build** | README (novice quick start), CHANGELOG (Keep a Changelog), version 0.5.0, `SPID_METHOD.md`, `AGENTS.md` (for future AI or human contributors), `dist/testbuild-0.5.0/` (.app + zip, win-x64 zip, linux AppImage), `TESTING.md` | all | last |
| **Phase 4** | fresh verifier agent: PLAN + prompt review, tests, build, novice walkthrough in the demo; fix → repeat | WS8 | — |

Commits: small conventional commits per workstream (`feat(core): …`, `fix(safety): …`). Local branch only: **no push, no PR, no tags**.

## 12. Tests

- **SPID parser**: 24+ real-world lines from 01 §6.2 (spaces, `NONE`, trailing pipes, whole-line comments, a `;` inside a value, `~` IDs, ESL 3-digit IDs, `-F`, `+` chains, `*` wildcards, `!` chance, `FinalOutfit`, `[Section]` ignore), round-trip parse → write = canonical.
- **Chance math**: property tests that the conditional chances reproduce the target shares within 0.01 %, an n-outfit sweep, and rounding; a simulation of 100k actors with a fixed seed.
- **Simulator**: first-wins, ASCII file order (case-sensitive), version switch (ZtoA), race fall-through.
- **Taxonomy**: fixture NPCs (vanilla-like bandit archer, farmer, modded follower) → expected category + confidence bands; corrections override.
- **Safety**: female-only ARMA on men = blocking; male-only on women = FYI; race chain; slot conflict; no default outfit.
- **Discovery**: fake MO2 instance (portable + global), modlist priorities, `.mohidden`, overwrite; Vortex manifest; CrossOver bottle with `C:\` and `Z:\` translation; case-insensitive resolve.
- **Manifest/repatch**: idempotency (byte-identical), hand-edit detection, merge keeps foreign lines, backup exists before every write, schema 1–7 → 8 migration fixtures.
- **UI (headless)**: wizard happy path, zero-match message, blocking disables Save, undo delete.

## 13. Risks

| Risk | Mitigation |
|---|---|
| Mutagen on osx-arm64 is unproven | WS0 checks it first. If it fails, the fallback is Linux under Docker for tests, and the UI shows demo data only. |
| Avalonia port effort larger than estimated | Shell + theme first. WPF stays buildable until parity. |
| SPID behaviour differs by version (first-wins vs last-wins across files) | `spidTarget` setting, with a default of 7.3; version-gated features hidden; documented. |
| Outfit LVLI re-roll behaviour unverified | Not the default strategy; on the in-game checklist. |
| Filter-equivalence compiler misses edge cases | The simulator must prove equality before a filter is used. Otherwise it falls back to an explicit list, with a warning about staleness. |
| `.pex` can't be compiled on the Mac | Ship `.psc` + Windows compile step + hash check. The reset tool is marked "needs Windows build" in the Mac test build. |
| GPL/MIT conflict | D3; no distribution of test builds. |
| Scope is very large for one pass | Order above. Each WS is mergeable on its own, and Phase 4 gates done-ness. |
| No in-game testing possible from the Mac | `TESTING.md` in-game checklist for the Windows/Proton machine. |
