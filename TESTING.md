# Testing 0.5.0-nightly

Three parts:
1. [Automated tests](#1-automated-tests) – any OS, a few minutes.
2. [Desktop walkthrough on the demo](#2-desktop-walkthrough-on-the-demo-novice-script) – any OS, no game needed, about 20 minutes.
3. [In-game checklist](#3-in-game-checklist-windows-or-proton) – Windows or Linux/Proton with Skyrim SE/AE, about 1–2 hours.

Please write down for every step: **OK**, or what you expected and what happened (a screenshot helps). Report against the version shown by `sspg version` or in the app's Settings page.

The older WPF checks (0.4.x) are in [docs/TESTING.md](docs/TESTING.md).

---

## 1. Automated tests

Needs the .NET 10 SDK (see [AGENTS.md](AGENTS.md) §3).

```sh
dotnet build SkyrimSpidPatchGenerator.sln
dotnet test SkyrimSpidPatchGenerator.sln                 # Core.Tests + Desktop.Tests
dotnet run --project src/Desktop -- --smoke-test         # must print smoke-ok and exit 0
```

Expected: no failed tests. Tests named `RealInstallAudit*` are skipped unless `SSPG_REAL_DATA` points at a Skyrim SE `Data` folder (they only read it).

Optional, read-only, against a real install:
```sh
SSPG_REAL_DATA="/path/to/Skyrim Special Edition/Data" dotnet test tests/Core.Tests --filter "FullyQualifiedName~RealInstall"
```

Windows only (legacy app):
```powershell
dotnet run --project tests/IntegrationChecks/WearableDistributor.IntegrationChecks.csproj -c Release
```

CLI end-to-end on the demo (any OS; in a test build use the bundled `sspg` / `sspg.exe` instead of `dotnet run --project src/Cli --`):
```sh
sspg demo --out /tmp/sspg-demo
sspg demo-build --demo /tmp/sspg-demo --out /tmp/demo.sspgbuild.json
sspg generate --demo /tmp/sspg-demo --build /tmp/demo.sspgbuild.json --out /tmp/demo-out
sspg check --distr /tmp/demo-out
```
Expected: `generate` prints the rules in plain words ("Bandit Archers (8 people …): 40 of 100 wear Scrap Plate, 35 of 100 wear Patched Leathers, 25 of 100 keep their own clothes") and writes `!SSPG_10_DemoBuild_DISTR.ini` with lines ending in `40!` and `58.3333!`. Running `generate` a second time reports no changes.

---

## 2. Desktop walkthrough on the demo (novice script)

Pretend you have never modded. Don't read the docs first. Note every word you don't understand – that is a bug too.

| # | Do | Expect |
|---|---|---|
| 2.1 | Start the app (macOS: see README → Install for the Gatekeeper step). | The first screen asks "Where is your game?" and lists what it found plus **Try the demo – no game needed** and **Choose a folder myself…**. It says scanning changes nothing. |
| 2.2 | Choose **Try the demo** and continue. | A progress bar "Reading your mods… n of m", then the main window. The header says "Demo game · no Skyrim needed". |
| 2.3 | **People** → click **Townsfolk → Farmers**. | A list of farmers with their source mod. The right panel says what they wear now and which rules dress them. |
| 2.4 | Click the tab **Dressed by a rule**, pick a person. | The panel names the other mod's rule and the most likely result. |
| 2.5 | Open **Uncategorized (from Demo Followers and Folk)**, pick a person with a suggestion, click **Yes**. | The person moves to the suggested group; the count changes. Restart the app: the correction is kept. |
| 2.6 | **Outfits** → find a women-only outfit. | The badge says it fits women only, in words, and a warning explains men would be invisible. |
| 2.7 | Create a rule: Farmers + Hunters **always** get *Ranger Outfit*. | "This affects 24 people" (or close), with names. No jargon (FormID, keyword, faction, `_DISTR.ini`). |
| 2.8 | Create a rule: **Bandits → Archers**, **sometimes**: Scrap Plate 40, Patched Leathers 35, keep 25. Drag one slider. | The other shares move so the total stays 100; the bar shows "Out of 100 bandit archers…". |
| 2.9 | **Check & save**. | A plain summary of both rules; a safety check with counts per level; a fix button for the race warning. Saving is blocked only by "Must fix". |
| 2.10 | Save to a new empty folder. | The folder contains `!SSPG_10_<Build>_DISTR.ini` and a manifest (the `!` comes from **My rules win over other mods’ outfit rules**, on by default). Save again with no change: "nothing changed". |
| 2.11 | Open the INI in a text editor, add a line at the end, save the rule again in the app. | The app says the file was changed outside the app and offers keep / merge / replace. A backup exists. |
| 2.12 | **Settings** → text size 150 %, then language **Deutsch**. | Everything stays readable, nothing overlaps or is cut off; Settings says the language is used the next time the app starts; after a restart everything is in German. |
| 2.13 | Use the keyboard only: Tab, arrows in the group tree, Enter, Esc. | Every control is reachable; Enter runs the page's main button; Esc goes back. |

Steps 2.7–2.11 use the rule wizard and the Rules/Builds pages. The CLI end-to-end from §1 is a quick cross-check.

---

## 3. In-game checklist (Windows or Proton)

### 3.1 Setup
- [ ] Skyrim SE/AE, **SKSE64** matching the game version, **Address Library for SKSE Plugins**, **SPID 7.3.x** (note the exact version), and for 3.6 **powerofthree's Papyrus Extender**.
- [ ] One outfit mod with outfits for men and women, and ideally one with a **women-only** outfit (many CBBE-only armours have no male model).
- [ ] Mod Organizer 2 (preferred) or Vortex. Note which, and the profile name.
- [ ] Papyrus logging on for 3.6: `Skyrim.ini` → `[Papyrus]` → `bEnableLogging=1`, `bEnableTrace=1`.
- [ ] Make a **new save** (or a backup of your saves). Note the game version from the main menu.
- [ ] Start the app (Windows zip, or the Linux tarball for Proton). Write down which setups it found and whether the mod manager profile and mod count are right.

### 3.2 Create the build
Build "Test Build", saved to `<MO2>/mods/SPID Outfits - Test Build` (Vortex: a folder you then install as a mod).

- [ ] Rule 1 **"Farmers & Hunters – everyday"**: Townsfolk → Farmers and Hunters, **always** wear outfit A (from your outfit mod).
- [ ] Rule 2 **"Bandit archers"**: Bandits → Archers, **sometimes**: outfit B **40**, outfit C **35**, keep normal clothes **25**, "each person keeps their pick" (stable).
- [ ] Check & save. Write down the people counts and every warning.
- [ ] Open `!SSPG_10_TestBuild_DISTR.ini`: rule 2 has two lines ending in `40!` and `58.3333!`, there is a comment above each line, no inline comments, no huge NPC lists.

*Prefer the command line?* `sspg demo-build` writes an example file; copy it, change `Name`/`Slug`, and replace each outfit's `Plugin` and `LocalId` (decimal, without the load-order byte) with outfits from your mod. Then `sspg generate --setup best --build test.sspgbuild.json --out "<MO2>/mods/SPID Outfits - Test Build"` (add `--dry-run` first). `sspg discover` lists the setup numbers.

- [ ] Enable the new mod (MO2: left pane; refresh first) and, if there is one, its `.esp` (right pane). Start the game **through MO2 / with SKSE**.

### 3.3 SPID log
Open `Documents/My Games/Skyrim Special Edition/SKSE/po3_SpellPerkItemDistributor.log` (Proton: inside `compatdata/489830/pfx/drive_c/users/steamuser/Documents/…`).
- [ ] Our `!SSPG_10_TestBuild_DISTR.ini` is listed (first, because of the `!`).
- [ ] No errors or "invalid" / "not found" lines for our entries.
- [ ] The outfit entries show a non-zero number of NPCs (rule 1 roughly the app's count; rule 2 roughly 40 % and 35 % × 65 % of the archers).
- [ ] Paste the lines for our file into the report.

### 3.4 Check in the game
Use a **new character** or NPCs you haven't met (already loaded NPCs keep their clothes, see 3.6).
- [ ] **Bandit camp:** `coc` to a bandit location you haven't visited, for example Embershard Mine near Riverwood. If you don't know the cell's ID, look it up with `help embershard 4` (the `CELL` line), then `coc <ID>`. Use `tgm` if needed. Look at 10+ bandit archers: about 4 in 10 wear B, 3–4 in 10 wear C, the rest their own armour. Nobody is naked or has invisible parts.
- [ ] Save, quit to desktop, reload, revisit: each archer keeps the **same** pick (the `!` stability).
- [ ] **Whiterun:** `coc Whiterun`, then walk out of the gate to the farms below the city (Pelagia Farm, Chillfurrow Farm, Battle-Born Farm). Farmers wear A. Children, followers and guards are unchanged.
- [ ] Click an NPC in the console and note which mod changed them, if you use a mod like *More Informative Console*.
- [ ] Any NPC naked, invisible, or in mixed clothes? Note name, race, sex and location.

### 3.5 Female-only warning case
- [ ] In the app, give a women-only outfit to a group with men and women (e.g. Farmers). The safety check shows **Must fix**: men would be invisible, and saving is blocked.
- [ ] Click **Only women** (the offered fix) and save. The INI line now has the women-only trait (`F`).
- [ ] In game: female farmers wear the outfit, **male farmers are unchanged and visible**.
- [ ] Optional: give a men-only outfit to women. The app shows it as "Good to know" only; in game the women wear the male model (clipping is OK, invisibility is a bug).

### 3.6 Inventory reset tool (needs the compiled `.pex`)
Only possible when the build contains `Scripts/SSPG_OutfitReset*.pex` (compiled on Windows, see [papyrus/README.md](papyrus/README.md)). If the app says the tool is unavailable, note that and skip.
- [ ] Turn on the reset tool for the build and save. The output contains the ESL and `Scripts/*.pex`.
- [ ] Load a save where you have already met the farmers (they still wear old clothes).
- [ ] Cast the lesser power **Refresh outfits nearby**. Nearby farmers change to A; nobody ends up naked; the player, followers and quest NPCs are untouched; quest items are kept.
- [ ] Console alternative: `stopquest SSPG_OutfitResetQuest` then `startquest SSPG_OutfitResetQuest`.
- [ ] `Documents/My Games/Skyrim Special Edition/Logs/Script/User/SSPG_OutfitReset.0.log` exists; paste the `REPORT` lines.
- [ ] `resetinventory` on one selected NPC keeps the SPID outfit.

### 3.7 Open questions from the research – please verify
| # | Question | How to check |
|---|---|---|
| Q1 | Does the engine **re-roll an outfit's leveled list** when an NPC resets (legacy "random outfit pools" / "may change over time")? | Build a 0.4.11-style pool, note an NPC's pick, wait 10+ in-game days away from the cell (or `resetinventory`), come back. Same or new pick? |
| Q2 | **Cross-file order for SPID 6.x / 7.1** (ZtoA, the later file wins) vs. 7.2+ (AtoZ, the first file wins). | Two builds with priority 10 and 20 dressing the same NPCs with different outfits. On 7.3 the `10` build must win. If you have SPID 6.x, test with `--spid 6.x` and note which wins. |
| Q3 | Does `!` (stable per character) survive a new character with the same NPCs, and does `FinalOutfit` stay after uninstalling the build? | Start a second character; and remove a `FinalOutfit` build mid-save. |
| Q4 | NPCs with the **"Use Inventory" template flag** (leveled bandits): does a default-outfit filter still match? | Check the SPID log counts for rule 2 against the app's count. |
| Q5 | Women with a **men-only ArmorAddon**: male model on the female body, never invisible? | Step 3.5 optional check. |
| Q6 | Two pieces that share a slot in one outfit: which one is worn? | Only if the app shows this warning for one of your outfits. |
| Q7 | Minimum SKSE / AE build that runs SPID 7.3 with our file. | Note your exact game, SKSE and SPID versions in the report. |
| Q8 | MO2 without launching the app through MO2: are the people counts the same as when started through MO2? | Compare the counts in 3.2 both ways. |

### 3.8 Clean up
- [ ] Disable the test mod, or restore your save backup. Note whether anything was left behind (`FinalOutfit` lines lock outfits into the save by design).
