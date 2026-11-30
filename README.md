# Skyrim SPID Patch Generator

> **0.5.0-nightly – test build, not tested in the game yet.** Use it on a copy of your setup or with the built-in demo. See [Status](#status).

**Tell the app who should wear what ("farmers and hunters get these clothes, bandit archers sometimes get this armour"), and it writes a small mod that dresses those people in your game – without you ever touching an INI file.**

It works with Skyrim Special Edition / Anniversary Edition and the mod **Spell Perk Item Distributor (SPID)**. It runs on Windows, macOS and Linux, and it never changes your game or your other mods: it only writes its own new mod folder.

---

## Quick start in 5 steps

1. **Start the app and choose your game.** The app looks for Mod Organizer 2, Vortex, Steam, GOG and Epic installs (also inside CrossOver, Whisky and Proton). Pick the one you play with. No game at hand? Choose **Try the demo – no game needed**.
   ![Choose where your game is](docs/images/desktop/02-onboarding-choose.png)
2. **Let it read your mods.** This only reads files. Mods it can't read are skipped and listed, so you know which ones.
   ![Reading your mods](docs/images/desktop/03-onboarding-scanning.png)
3. **Pick the people.** Open **People**, click a group such as *Farmers* or *Bandits → Archers*, and see who is in it and what they wear today.
   ![People page with the Farmers group](docs/images/desktop/people.png)
4. **Pick what they wear.** Choose an outfit to *always* wear, or let them *sometimes* wear one of several outfits (for example 40 of 100 get Scrap Plate, 35 get Patched Leathers, 25 keep their own clothes). The **Outfits** page shows which outfits fit men, women or both.
   ![Outfits page](docs/images/desktop/outfits.png)
   ![The rule wizard: Who? → Always gets → Sometimes gets → Check & save](docs/images/desktop/wizard-sometimes.png)
5. **Check & save.** The safety check warns you before anything could make people naked or invisible, and offers a one-click fix. Then the app writes the mod folder (for example `SPID Outfits - My Build`). Turn it on in your mod manager and start the game.
   ![A safety warning with a fix](docs/images/desktop/outfit-detail-warning.png)

That's it. When you change your mod list later, the app notices and offers **Check & update**.

---

## Install

**Downloads:** the newest nightly is on the [GitHub nightly release](https://github.com/waitWTF/Skyrim-SPID-Patch-generator/releases/tag/nightly) and on Nexus Mods. Nightly builds are tested with the demo and the automated tests, not yet in the game.

### With a mod manager (MO2, Vortex, Nexus "Mod Manager Download")
1. Install `SkyrimSPIDPatchGenerator-<version>-ModManager.zip` like any other mod (MO2: **Install a new mod from an archive**; Vortex: drop it on the Mods page or **Install From File**; or click **Mod Manager Download** on Nexus). It contains only the app and no game files, so enabling it changes nothing in the game.
2. The app is in `Tools/SkyrimSPIDPatchGenerator/` inside that mod. Add `SkyrimSPIDPatchGenerator.Desktop.exe` as a tool: in MO2 open the gear menu **Modify Executables** and add it; in Vortex open **Dashboard → Tools → Add Tool**.
3. Start it from your mod manager. The app also finds your MO2 or Vortex setup when started on its own.

### Windows
1. Download `SkyrimSPIDPatchGenerator-<version>-win-x64.zip` and unzip the **whole folder** somewhere outside your game folder (for example `Documents\SSPG`).
2. Start `SkyrimSPIDPatchGenerator.Desktop.exe`. No .NET install is needed; everything is included.
3. Windows SmartScreen may say "Windows protected your PC" because the build is not signed. Click **More info → Run anyway**.

### macOS (Apple Silicon)
1. Download `SkyrimSPIDPatchGenerator-<version>-osx-arm64.app.zip`, unzip it and drag the app into **Applications**.
2. The app is not notarised by Apple, so the first start is blocked ("cannot be opened" or "is damaged"). Either:
   - open **System Settings → Privacy & Security**, scroll down and click **Open Anyway** next to the app's name, then confirm; or
   - in Terminal run `xattr -dr com.apple.quarantine /Applications/SkyrimSPIDPatchGenerator*.app`.
3. Your game probably lives in a CrossOver or Whisky bottle. The app finds it there; you can also choose a folder yourself.

### Linux (x64)
1. Download `SkyrimSPIDPatchGenerator-<version>-linux-x64.tar.gz` and unpack it: `tar xzf SkyrimSPIDPatchGenerator-*-linux-x64.tar.gz`.
2. Run `./SkyrimSPIDPatchGenerator.Desktop` inside the unpacked folder. Steam/Proton installs (`compatdata/489830`), Lutris, Bottles and plain Wine prefixes are searched.

### What you need in the game

| Mod | Needed for |
|---|---|
| **SKSE64** (matching your game version) | everything |
| **Address Library for SKSE Plugins** | everything |
| **Spell Perk Item Distributor (SPID) 7.2 or newer** – **7.3 recommended** | everything. 7.3 is needed for "each person keeps their pick" |
| **powerofthree's Papyrus Extender** | only the optional [inventory reset tool](#inventory-reset-tool) |

The outfit mods you want to hand out must of course be installed too, including their built body meshes (BodySlide output).

---

## Demo mode (no game needed)

Choose **Try the demo – no game needed** on the first screen (it is always offered, also when a game was found). The app creates a small, fully made-up game (258 characters, of which 257 are people and one is a wolf; three outfit mods, two other mods' SPID files, a few deliberately broken outfits) in its own data folder (`…/WearableDistributor/DemoGame`) and opens it like a Mod Organizer 2 setup. It contains no Bethesda data. Everything works in the demo, including saving a build to a folder, so you can learn the app safely.

From the command line: `sspg demo --out ~/sspg-demo`, then `sspg demo-build --demo ~/sspg-demo --out demo.sspgbuild.json`.

## Builds

A **build** is one set of rules for one playthrough, and it becomes one mod folder:

```
SPID Outfits - My Build/
  !SSPG_10_MyBuild_DISTR.ini       the SPID rules, with a plain comment above each line
  !SSPG_10_MyBuild.esp             only when needed (pick lists, reset tool); flagged as a light plugin (ESL)
  !SSPG_10_MyBuild.manifest.json   what was written, so the app can update it safely
```

- The `!` at the start is there because **My rules win over other mods’ outfit rules** is on (the default for new builds): SPID reads the files in name order and uses the first rule that fits, and `!` sorts first. Turn the switch off on the Builds page and the names start with `SSPG_` instead (the next save renames the files).

- You can have several builds (switch, duplicate, rename, export and import as `.sspgbuild.json`) and link a build to a mod manager profile (profiles are read from Mod Organizer 2).
- The number (`10`) only orders your own builds: when two of your builds dress the same people, the lower number wins. Choose the winner on the Builds page (*When two builds dress the same people*).
- Saving again with the same rules produces byte-identical files. A **backup** is always made before anything is overwritten.
- If you edited the file by hand, the app notices and asks: keep yours, replace it, or keep your extra lines and add the app's.
- Existing 0.4.x patches (`WearableDistributor.esp` / `WearableDistributor_DISTR.ini`) are imported as a build called "My existing patch" and keep their file names. Your old settings are backed up first.

## Safety: no naked or invisible NPCs

Before saving, every rule is checked against the people it targets. Only **Must fix** problems block saving; everything else can be ignored per rule, and the number of ignored warnings stays visible.

| Check | What you see |
|---|---|
| A piece has a model for women only | **Must fix** for men in the rule – they would be invisible. Fix: leave men out. |
| A piece has a model for men only | Good to know – women then use the men's model (may clip, not invisible). |
| A race has no model (vampires, beast races, custom races) | Should fix. Fix: leave those races out. |
| Two pieces use the same body slot, or the outfit has no body piece / is empty | Should fix. Fix: keep one piece / pick another outfit. |
| The person has no everyday outfit (SPID can't change them) | Good to know, with the count. |
| A model file is missing (loose file or a BSA that is actually loaded) | Should fix. |
| Broken reference or missing master | **Must fix**. |
| The rule also hits children, followers or essential characters | Should fix. Fix: add the exclusion. |
| Another rule or another mod also dresses these people | Good to know, with "keep A / keep B / mix". |

The checks read your plugins and meshes; they cannot see inside every mesh or prove what happens in a running game. Treat them as a strong safety net, not a guarantee.

## Inventory reset tool

People you have already met keep the clothes they had. The optional reset tool (turn on **Include the “refresh outfits” tool** for a build on the Builds page, or pass `--reset-tool` to `sspg generate`) adds a lesser power, **Refresh outfits nearby**, plus a console command. It removes only armour from the outfit mods the build hands out, re-applies the outfit, skips the player, followers, quest characters, children and essential NPCs, and writes a short report of anyone left without body armour.

- Needs **SKSE**, **Address Library** and **powerofthree's Papyrus Extender**.
- Its scripts **must be compiled on Windows** with the Creation Kit's Papyrus compiler. **Nightly builds may not include the compiled scripts**; the app then tells you the tool is unavailable. Details: [`papyrus/README.md`](papyrus/README.md).

## FAQ and troubleshooting

**Outfits don't change on people I have already met.** Skyrim keeps what an NPC already wears. Wait a few in-game days away from them, or use the [inventory reset tool](#inventory-reset-tool). For a single NPC: open the console, click the NPC and type `resetinventory`. New games and people you haven't met yet are dressed straight away.

**Another mod wins.** SPID uses the first rule that fits, reading files in name order. The People page shows which rule dresses someone ("Most likely result"). Make sure **My rules win over other mods’ outfit rules** is on for your build (Builds page; it is on for new builds), or choose **Use my rule** where Check & save shows the overlap.

**macOS says the app is damaged or can't be opened.** That's Gatekeeper, because the build is not notarised. See [Install → macOS](#macos-apple-silicon).

**Mod Organizer 2 users.** Point the save folder at your MO2 `mods` folder (the default is `<MO2>/mods/SPID Outfits - <build name>`). Then refresh MO2, tick the new mod in the left pane and its plugin in the right pane. You don't need to start the app through MO2: it reads your profile's mod list directly.

**Vortex users.** Save the build to a folder outside the game, zip it, and install the zip with **Mods → Install From File**, then deploy. Or save into a new folder of its own inside your staging folder (for example `SPID Outfits - <build name>`) and press Deploy. The app never saves into the game's `Data` folder, the game folder, another mod's folder or MO2's `overwrite` folder: it explains why and suggests a folder of its own instead.

**Where are my settings and backups?** Windows `%LOCALAPPDATA%\WearableDistributor`, macOS `~/Library/Application Support/WearableDistributor`, Linux `~/.local/share/WearableDistributor`.

**Nothing changes at all.** Check that SPID loaded our file: open `Documents/My Games/Skyrim Special Edition/SKSE/po3_SpellPerkItemDistributor.log` and look for your `_DISTR.ini` and any errors.

---

## Advanced

### Command line (`sspg`)

The test builds include a headless command line, `sspg` (`sspg.exe` on Windows). It runs on every OS and is what the automated tests and CI use.

| Command | What it does |
|---|---|
| `sspg version` | Prints the version and platform. |
| `sspg discover [--path <folder>] [--json]` | Lists the game setups it found (MO2, Vortex, Steam/GOG/Epic, Wine prefixes) with a score. |
| `sspg scan --data <Data> [--plugins <plugins.txt>] [--json <file>]` or `--setup <n\|best>` | Reads plugins, outfits and NPCs read-only and prints a summary. |
| `sspg demo --out <folder>` | Creates the synthetic demo game, then scans and classifies it. |
| `sspg demo-build --demo <demo> --out <file.sspgbuild.json>` | Writes the example build (Farmers & Hunters always; bandit archers 40/35/25). |
| `sspg check --distr <folder> [--spid 7.3\|7.2\|6.x] [--order AtoZ\|ZtoA]` | Parses every `_DISTR.ini` and lists unreachable, duplicate and risky lines. |
| `sspg simulate --distr <folder> --actors <actors.json> [--json <file>]` | Shows, per actor, which line most likely wins and with what probability. |
| `sspg simulate --demo <folder> \| --setup best \| --data <Data> [--distr <your output>] [--who archer]` | The same for the people of a scanned game (no actors file needed); the mods' own `_DISTR.ini` files are included. |
| `sspg generate (--setup <n> \| --data <Data> \| --demo <demo>) --build <file> --out <folder> [--dry-run] [--hand-edits merge\|keep\|overwrite] [--reset-tool]` | Checks a build and writes (or previews) its mod folder. It never writes into the game, another mod or MO2 overwrite. |

### How rules become SPID lines
[`docs/SPID_METHOD.md`](docs/SPID_METHOD.md) explains the method: first-wins order, conditional chances (40/35/25 becomes `40` and `58.3333`), stable picks with `!`, filters instead of NPC lists.

### Architecture and contributing
- [`AGENTS.md`](AGENTS.md) – layout, rules and how to build and test (for human and AI contributors).
- [`docs/ARCHITECTURE-CORE.md`](docs/ARCHITECTURE-CORE.md) – the Core library, platform abstractions and tests.
- [`src/Desktop/README.md`](src/Desktop/README.md) – desktop UI rules, tokens and shared pieces.
- [`docs/PLAN.md`](docs/PLAN.md) – the 0.5.0 plan; research in [`docs/research/`](docs/research/README.md).
- [`TESTING.md`](TESTING.md) – automated tests, the demo walkthrough and the in-game checklist.
- [`CHANGELOG.md`](CHANGELOG.md) – what changed.

### Building from source

Install the **.NET 10 SDK** (10.0.4xx, pinned by `global.json`).

| OS | Install the SDK | Then |
|---|---|---|
| Windows | `winget install Microsoft.DotNet.SDK.10` | `dotnet test SkyrimSpidPatchGenerator.sln` · `dotnet run --project src/Desktop` |
| macOS | Official Arm64 `.pkg`, or `brew install --cask dotnet-sdk@10` (**not** `dotnet-sdk`, which installs .NET 11) | `dotnet test SkyrimSpidPatchGenerator.sln` · `dotnet run --project src/Desktop` |
| Linux | [dotnet-install script](https://learn.microsoft.com/dotnet/core/install/linux-scripted-manual) with `--channel 10.0` | same as macOS |

Test builds for all three OSes: `tools/publish.sh` (macOS/Linux; writes `dist/testbuild-<version>/`). See [TESTING.md](TESTING.md).

### Legacy Windows app (0.4.x, WPF)

The original Windows-only app is still in `src/Wpf/` and still builds, but it is frozen: new features go into the cross-platform app (`src/Desktop/`). It will be removed once the new app can do everything it does. Release history: [`RELEASE_NOTES.md`](RELEASE_NOTES.md).

<details>
<summary>Using the 0.4.x Windows app</summary>

**Build and start.** `dotnet build src/Wpf/WearableDistributor.csproj -c Release`, then run `SkyrimSPIDPatchGenerator.exe` from `src/Wpf/bin/Release/net10.0-windows/`. It needs the .NET 10 Desktop Runtime x64. In MO2, add the EXE as a tool and launch it through MO2 so the active profile's virtual Data is visible. For Vortex, use the deployed game Data. The game Data folder must contain `Skyrim.esm`.

**Workflow.** Scan for outfits → search and right-click **Configure this outfit** (or tick several and **Configure checked**) → choose NPC outfits, trader sales or both → pick an NPC group, roles/races/sex and a chance → choose a matching colour and parts preset → **Save & close** (draft) or **Review & generate** → install the generated folder or ZIP and enable `WearableDistributor.esp` with its INI files.

**Random outfit pools (0.4.11).** Several SPID outfit lines aimed at the same people compete (the first passing line wins), so three lines at 100 % are not a wardrobe. Pools generate one shared rule and a weighted selector of complete outfits (2–20 members, weights 1–10, a shared overall chance). This is random selection, not daily rotation. Pool patches use schema 7.

**Matching colours and garment alternatives (0.4.10).** With **Balanced** or another parts preset, one outfit record holds a colour selector; each colour bundle has one version per garment (normal/torn are alternatives). Belts, ponchos and accessories are optional at the preset's chance. Marked lewd variants and wigs stay excluded unless you enable them.

**Missing or invisible bodies.** A correct female filter does not fix missing female meshes. Some armour mods need BodySlide to build their worn meshes. The scanner checks worn ArmorAddon mesh paths (including _0/_1 pairs) in loose files and BSA directories and blocks parts whose meshes are confirmed missing. BodySlide's output folder is the mod/Data root, not its `meshes` subfolder – a second `meshes/meshes` level hides the files from the game.

**Traders.** Selling outfits through blacksmiths, general goods and clothing traders needs **SkyPatcher** with container patching enabled.

**Languages.** English, German, French, Spanish and Simplified Chinese, chosen under **Settings → Interface language**. Catalogs are editable JSON in `src/Core/Translations` ([guide](docs/TRANSLATING.md)).

**Developer checks.**
```
dotnet run --project tests/IntegrationChecks/WearableDistributor.IntegrationChecks.csproj -c Release
dotnet run --project tools/UiPreview/WearableDistributor.UiPreview.csproj -c Release -- workflow-checks
```
`tools/Publish-Release.ps1` builds the Windows/source ZIPs of the WPF app. It stays on hold until the licence question below is settled.
</details>

---

## Status

- **Nightly test build.** Everything is covered by automated tests on synthetic data and walked through in the demo, but **nothing has been tested in a running Skyrim yet**. The in-game checklist is in [TESTING.md](TESTING.md#3-in-game-checklist-windows-or-proton).
- Windows and Linux builds are cross-built on a Mac and have not been started on those systems yet.

## Licence

The app's own source code is under the [MIT licence](LICENSE). The downloadable app also contains **Mutagen** and **GameFinder**, which are **GPL-3.0**, so the downloads as a whole are distributed under the terms of the GPL-3.0; the complete source is in this repository. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and [docs/DEPENDENCY_REVIEW.json](docs/DEPENDENCY_REVIEW.json).

Thanks to the authors of Mutagen, SPID, powerofthree's plugins, SkyPatcher, BodySlide and all mod authors. This app bundles none of their mods or any Bethesda data and is not affiliated with them.
