# Outfit reset tool (Papyrus)

An optional in-game helper that the app can add to a build. It refreshes NPCs
whose outfits did not update after a SPID patch, for example NPCs who are still
in their old clothes, wear a mix of old and new clothes, or are naked. See
`docs/PLAN.md` §7 and `docs/research/02-visibility.md` §4.

## What it does

For each NPC in the loaded area (when the quest starts, whenever a cell finishes
loading, and when the player casts the power), the tool works in this order:

1. **Skips** the player, followers, actors used by a quest alias, summoned or
   commanded actors, the dead, children, disabled or unloaded actors, mounted
   actors, and (by default) essential or protected NPCs. Actors that have
   already been processed are skipped too, unless the pass was forced by the
   lesser power.
2. **Removes only managed armour**, meaning armour whose form comes from one
   of the outfit plugins the build distributes, or that is listed in
   `SSPG_ManagedArmor`. Quest items are never touched (`abNoQuestItem = True`),
   and `RemoveAllItems` is never used.
3. Calls `SetOutfit(SSPG_EmptyOutfit)` and then `SetOutfit(<the NPC's own
   outfit>)`. The second call targets the outfit defined in the plugins. SPID
   treats that as "resume distribution" and re-applies its distributed outfit.
4. Adds the actor to `SSPG_ProcessedActors`, so the reset runs only once per
   actor.
5. Writes everything to the user log, then runs a **report**. The report lists
   NPCs with nothing in the body slot (32), NPCs wearing armour that has no
   model for their sex, and NPCs wearing armour on a race the app knows to be
   invalid (`SSPG_RaceInvalidArmor`). Hands and feet are reported for
   information.

`DryRun = True` only logs what would happen.

## Files

| Path | Purpose |
|---|---|
| `source/SSPG_OutfitResetQuest.psc` | Quest script: config properties, passes, cell-load event |
| `source/SSPG_OutfitResetSpell.psc` | Magic effect script of the "Refresh outfits nearby" lesser power |
| `source/SSPG_OutfitReport.psc` | Global functions: post-run report and log helpers |
| `stubs/*.psc` | **Our own declaration-only stubs, not the official sources.** Used only for the syntax check |
| `hashes.json` | SHA-256 of each `.psc` and, after a Windows compile, of each release `.pex` |
| `pex/` | Release `.pex` files (created on Windows by `compile-release.ps1`) |
| `build/` | Syntax-check output from `check-syntax.sh` (git-ignored, never shipped) |

## Requirements in the game

- **SKSE64** (matching the game version)
- **Address Library for SKSE Plugins** (needed by PO3 Papyrus Extender)
- **powerofthree's Papyrus Extender** (`GetActorsByProcessingLevel`,
  `GetPlayerFollowers`, `GetRefAliases`, `AddItemsOfTypeToArray`,
  `GetFormModName`, `OnCellFullyLoaded`, ...)
- **Spell Perk Item Distributor (SPID)**, which distributes the outfits
- Optional: **powerofthree's Tweaks** with "Load EditorIDs", for readable
  editor IDs in the log

The log is written to
`Documents/My Games/Skyrim Special Edition/Logs/Script/User/SSPG_OutfitReset.0.log`.
Papyrus logging must be on (`Skyrim.ini` → `[Papyrus]` → `bEnableLogging=1`,
`bEnableTrace=1`). Report lines start with `REPORT`.

## Records the app adds to the build's ESL

`WearableDistributor.ResetTool.ResetToolRecords.AddTo(mod, options)` creates or
updates these records. Every EditorID starts with `SSPG_`.

| EditorID | Type | Notes |
|---|---|---|
| `SSPG_OutfitResetQuest` | QUST | Start Game Enabled; VMAD script `SSPG_OutfitResetQuest` with all properties filled |
| `SSPG_RefreshOutfitsPower` | SPEL | Lesser power, fire and forget, self, VoiceEquip slot. Given to the player when the quest starts |
| `SSPG_RefreshOutfitsEffect` | MGEF | Script archetype; VMAD script `SSPG_OutfitResetSpell` (`ResetQuest` → the quest) |
| `SSPG_EmptyOutfit` | OTFT | No items |
| `SSPG_ManagedOutfits` | FLST | Outfits of the build |
| `SSPG_ManagedArmor` | FLST | Armour reachable from those outfits |
| `SSPG_ProcessedActors` | FLST | Empty; filled at runtime |
| `SSPG_RaceInvalidArmor` | FLST | Holds `SSPG_RaceInvalid_0001` and so on. Each entry is a FLST: the armour first, then the races it has no model for |

The quest also points at `CurrentFollowerFaction` (Skyrim.esm `0x05C84E`), and
the spell points at `VoiceEquip` (Skyrim.esm `0x025BEE`). The compiled `.pex`
files must be shipped next to the ESL in `Data/Scripts/`.

## In-game use

- **Lesser power:** cast "Refresh outfits nearby". This forces a pass over every
  loaded NPC, including those already processed.
- **Console, restart the quest** (runs a pass and re-registers the cell event):
  ```
  stopquest SSPG_OutfitResetQuest
  startquest SSPG_OutfitResetQuest
  ```
- **Console, cast the power:** look up its form ID with
  `help "Refresh outfits nearby" 4`, then run `player.cast <FormID> player`.
  If the player lacks the power, use `player.addspell <FormID>`.
- **A single NPC:** select the NPC in the console and run `resetinventory`.
  SPID keeps its distributed outfit on that path.

## Compiling

### Release `.pex` (Windows, Creation Kit)

The `.pex` files that ship must be compiled with Bethesda's
`PapyrusCompiler.exe` from the Creation Kit:

1. Install the Creation Kit from Steam and extract `Data/Scripts.zip`. On SE/AE
   the vanilla sources end up in `Data/Source/Scripts`, including
   `TESV_Papyrus_Flags.flg`.
2. Get the `.psc` sources of SKSE64 (inside the SKSE archive) and of PO3
   Papyrus Extender (from its release archive).
3. Run:
   ```powershell
   .\papyrus\compile-release.ps1 -SkyrimDir "C:\...\Skyrim Special Edition" `
       -SkseSourceDir "C:\...\skse64\Scripts\Source" -Po3SourceDir "C:\...\PO3\Source\Scripts"
   ```
   This is equivalent to:
   ```
   "<Skyrim>\Papyrus Compiler\PapyrusCompiler.exe" papyrus\source -all -optimize
       -f="<Skyrim>\Data\Source\Scripts\TESV_Papyrus_Flags.flg"
       -i="papyrus\source;<PO3 sources>;<SKSE sources>;<Skyrim>\Data\Source\Scripts"
       -o="papyrus\pex"
   ```
   SKSE and PO3 must come **before** the vanilla folder, because the first
   match wins and SKSE extends `Actor.psc`, `Form.psc` and others.
4. The script writes `pex/*.pex` and records `compiledFromSha256`, `pexSha256`
   and the compiler version in `hashes.json`. Commit both.

Never commit the vanilla, SKSE or PO3 `.psc` files, or
`TESV_Papyrus_Flags.flg`.

### Syntax check (macOS / Linux)

```
./papyrus/check-syntax.sh /path/to/papyrus-compiler/papyrus
```

This uses the open-source [papyrus-compiler](https://github.com/russo-2025/papyrus-compiler)
(MIT; tested with the official release `2026.03.15`, `papyrus-compiler-macos.tar.gz`,
arm64, SHA-256 `0724f719…cb86`, which matches the digest GitHub publishes). It
compiles against `stubs/`, and checks syntax, types and the stubbed
signatures. **The `.pex` in `build/` are not for release.** The stubs declare
only what the scripts call, and their signatures were checked against the
public SKSE64 and PO3 headers.

### Stale `.pex` detection

`WearableDistributor.ResetTool.PapyrusAssetCheck.Check(papyrusRoot)` compares
`hashes.json` with the files on disk. It reports `NotCompiled`,
`ManifestOutdated` (a `.psc` was edited but `hashes.json` was not updated),
`PexStale` (the `.pex` was compiled from an older `.psc`), `PexMismatch`,
`PexMissing` and `PexOlderThanSource`. A unit test fails when a `.psc` changes
without an updated `sourceSha256`.

## Future work

- **MCM (SkyUI):** not included. A `SKI_ConfigBase` script needs the SkyUI SDK
  headers and its own quest. It should be a separate, optional script, so the
  tool keeps working without SkyUI. Until then, options are set by the app in
  the quest's properties.
- **Fallback without PO3 cell events:** distribute a one-shot ability through
  SPID (`Spell = SSPG_...`) whose effect runs the reset on the actor's load.
