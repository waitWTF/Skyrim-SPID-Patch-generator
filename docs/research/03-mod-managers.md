# 03 – Mod managers, game discovery and load order

Scope: how a cross-platform (macOS now, Windows/Linux later) Skyrim SE/AE tool can
auto-discover a user's mod setup **without ever writing to game or mod folders**.
Every path below is opened read-only; the tool writes only to its own app-data folder.

Conventions: `%LOCALAPPDATA%` = `C:\Users\<u>\AppData\Local`, `%APPDATA%` = `...\AppData\Roaming`,
`<prefix>` = a Wine/Proton prefix root (the folder that contains `drive_c/` and `dosdevices/`).

Primary sources (verified 2026-11-24):
- MO2 source: https://github.com/ModOrganizer2/modorganizer (`src/instancemanager.cpp`, `src/settings.cpp`, `src/profile.cpp`, `src/modinfo.cpp`, `src/modinforegular.cpp`, `src/shared/appconfig.inc`)
- Vortex source: https://github.com/Nexus-Mods/Vortex (`src/renderer/src/extensions/mod_management/util/activationStore.ts`, `.../types/IDeploymentManifest.ts`, `.../types/IDeploymentMethod.ts`, `extensions/games/game-skyrimse/src/index.js`, `extensions/local-gamesettings/src/util/gameSupport.ts`)
- Vortex wiki, deployment methods: https://github.com/Nexus-Mods/Vortex/wiki/MODDINGWIKI-Users-General-Deployment-Methods
- libloadorder (LOOT's load-order library): https://github.com/Ortham/libloadorder (`src/game_settings.rs`)
- esplugin (LOOT's plugin parser): https://github.com/Ortham/esplugin (`src/plugin.rs`)
- UESP file format: https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format
- Whisky end-of-development: https://www.macrumors.com/2025/04/23/whisky-ends-mac-gaming-tool-crossover/ and fork https://github.com/frankea/Whisky
- Linux MO2 helpers: https://github.com/SulfurNitride/NaK, https://github.com/rockerbacon/modorganizer2-linux-installer (fork releases: https://github.com/furglitch/modorganizer2-linux-installer/releases), https://github.com/bobbycomet/Kalium/wiki, Steam Tinker Launch MO2 wiki https://github.com/sonic2kk/steamtinkerlaunch/wiki/Mod-Organizer-2

Items marked **(unverified)** come from community knowledge, not a primary source. Check them against real installs before relying on them.

---

## 1. Mod Organizer 2 (MO2)

### 1.1 Instances: portable vs global

From `instancemanager.cpp` and `appconfig.inc`:

| Kind | Where `ModOrganizer.ini` lives | How MO2 picks it |
|---|---|---|
| **Portable** | Next to `ModOrganizer.exe` (`qApp->applicationDirPath()/ModOrganizer.ini`) | `portableInstanceExists()` is simply "does `ModOrganizer.ini` exist in the exe folder". A `portable.txt` lock file in the exe folder forces portable mode and blocks switching instances. |
| **Global** | `QStandardPaths::AppLocalDataLocation`/`<instance>/ModOrganizer.ini`, which on Windows is `%LOCALAPPDATA%\ModOrganizer\<instance>\ModOrganizer.ini` | Every subfolder of `%LOCALAPPDATA%\ModOrganizer\` that contains a `ModOrganizer.ini` is an instance. The *current* one is stored in QSettings organization `Mod Organizer Team`, application `Mod Organizer`, value `CurrentInstance`. On Windows that is registry key `HKCU\Software\Mod Organizer Team\Mod Organizer` → `CurrentInstance`. Under Wine it is the same key inside `<prefix>/user.reg`, a plain text file you can parse without Windows. |

For portable instances, the "base directory" defaults to the folder that contains the ini. For global instances, it is the instance folder.

### 1.2 `ModOrganizer.ini` keys

QSettings INI format. Relevant keys (`settings.cpp`):

```ini
[General]
gameName=Skyrim Special Edition
gamePath=@ByteArray(C:\\Program Files (x86)\\Steam\\steamapps\\common\\Skyrim Special Edition)
game_edition=Steam                      ; optional: Steam / GOG / Epic Games Store / Microsoft Store (values vary by game plugin)
selected_profile=@ByteArray(Default)

[Settings]
base_directory=D:/Modding/SSE           ; optional; default = folder containing ModOrganizer.ini
mod_directory=%BASE_DIR%/mods           ; default "%BASE_DIR%/mods"
profiles_directory=%BASE_DIR%/profiles  ; default "%BASE_DIR%/profiles"
overwrite_directory=%BASE_DIR%/overwrite; default "%BASE_DIR%/overwrite"
download_directory=%BASE_DIR%/downloads
cache_directory=%BASE_DIR%/webcache
```

Parsing rules:
- **`@ByteArray(...)`**: Qt's QSettings serialization of a `QByteArray`. Strip the `@ByteArray(` prefix and the `)` suffix and treat the content as UTF-8 (MO2 writes `name.toUtf8()` / `path.toUtf8()`). `gamePath` and `selected_profile` use it. A value without the wrapper is a plain string; accept both forms.
- **QSettings escaping** inside the value: `\\` → `\`, `\"` → `"`. Non-ASCII may appear as `\xNNNN` (UTF-16 code unit) in plain string values. Values may also be wrapped in double quotes; strip them. Also accept `@Variant(...)` without failing (ignore it).
- `gamePath` uses native Windows separators (`C:\...`). The `[Settings]` paths use `/` (MO2 calls `QDir::fromNativeSeparators`).
- `%BASE_DIR%` is replaced literally with `base_directory`, or with the ini folder when `base_directory` is missing (`PathSettings::resolve`/`base()`). Any key that is missing defaults to `%BASE_DIR%/<name>` with names `mods`, `profiles`, `overwrite`, `downloads`, `webcache`.
- The active profile folder is `profiles_directory/<selected_profile>`. If that folder is missing, fall back to `Default`, then to the first profile folder.

### 1.3 Profile files (`<profiles_directory>/<profile>/`)

| File | Format | Notes |
|---|---|---|
| `modlist.txt` | One mod per line. `+Name` = enabled, `-Name` = disabled, `*Name` = unmanaged/foreign (always on; for example `*DLC: Dawnguard` and Creation Club entries), `#` = comment. A line with no prefix counts as enabled (`profile.cpp`). | **Reverse priority**: the first line has the HIGHEST priority, the last line the lowest. The MO2 source says the priorities "are reversed to match the plugin list (highest wins) since the mod list is written in reverse order". Duplicate names: the first one read wins. `overwrite` must not appear here. Mods found in `mods/` but missing from the list are added by MO2 at high priority, so treat them as "enabled-unknown" and warn the user. |
| `plugins.txt` | Same as the game's own file: `*Plugin.esp` = active, a bare name = inactive, `#` comments. | MO2 virtualizes this file to `%LOCALAPPDATA%\Skyrim Special Edition\plugins.txt` when it launches the game. Implicit plugins (base game, DLC, CC) usually do **not** appear. |
| `loadorder.txt` | Every plugin (active and inactive) in load order, one per line. | MO2 keeps it for compatibility. The game itself uses the order in `plugins.txt`. Prefer `loadorder.txt` for the full order and `plugins.txt` for active state. |
| `archives.txt` | BSA list (legacy). | Usually irrelevant for SSE. `*_DISTR.ini` files are loose files anyway. |
| `settings.ini` | `[General] LocalSaves=true/false`, `LocalSettings=true/false` | Profile-local saves and INIs. |
| `Skyrim.ini`, `SkyrimPrefs.ini`, `SkyrimCustom.ini` | Game INIs | Present when `LocalSettings=true`. They replace `Documents\My Games\Skyrim Special Edition\*.ini`. |
| `saves/` | Save games | Present when `LocalSaves=true`. |

### 1.4 Mods, separators, `meta.ini`

- Each mod is a folder `<mod_directory>/<Mod Name>/` whose contents mirror `Data/` (for example `<mod>/MyMod_DISTR.ini`, `<mod>/MyMod.esp`). **The mod's display name is the folder name.** `meta.ini` has no name key.
- **Separators** are folders whose name ends in `_separator` (regex `.*_separator`, `modinfo.cpp`). Example: `-Armor_separator` in `modlist.txt`, shown as "Armor" (strip the suffix). They contain no files. Use them for grouping in the UI and do not treat them as file providers.
- **Backups** (regex `.*backup[0-9]*`) sort above regular mods. Exclude them from the virtual file system unless they are enabled.
- **`meta.ini`** (QSettings, section `[General]`, `modinforegular.cpp`): `modid` (Nexus mod ID, -1/0 = none), `version`, `newestVersion`, `gameName` (Nexus domain game, for example `SkyrimSE`), `installationFile`, `repository` (default `Nexus`), `url` + `hasCustomURL`, `author`, `uploader`, `nexusCategory`, `category`, `comments`, `notes`, `nexusFileStatus`, `color`, `endorsed`, `tracked`. Section `[installedFiles]` holds `1\modid`, `1\fileid`, and so on. Nexus URL: `https://www.nexusmods.com/skyrimspecialedition/mods/<modid>`.
- **Hidden files**: MO2 hides a file by renaming it `<name>.mohidden`. Skip any path that ends in `.mohidden` (case-insensitive). The same applies to directories.
- **Overwrite**: `<overwrite_directory>` acts as a pseudo-mod with the highest priority. It holds files that tools wrote at run time, for example generated `_DISTR.ini` files or Nemesis/Bodyslide output.
- **Foreign/unmanaged** (`*` entries): files that are physically in the real `Data/` folder. These are the lowest layer.
- Common add-ons: **Root Builder** (files in `<mod>/Root/` go to the game root, not Data; ignore them for Data) and the **"Stock Game"** pattern, where `gamePath` points to a copy such as `D:\Modding\SSE\Stock Game`. Always honor `gamePath`.

### 1.5 Computing MO2's virtual Data folder

The game sees `RealData ∪ mods (ascending priority) ∪ overwrite`, and the later layer wins per relative path, compared case-insensitively. That is what USVFS does:

1. Layer 0: the real `<gamePath>/Data` (base game, DLC, CC, "unmanaged" files).
2. Layers 1..N: **enabled** mods in ascending priority. Read `modlist.txt` from the bottom to the top and skip `-`, `*`, separators, and missing folders.
3. Layer N+1: `overwrite/`.

For each layer, walk its files, normalize the relative path (`/` separators, case-folded key, original case kept for display), and set `winner[key] = (layerIndex, modName, absPath)`, replacing any earlier entry. Record every provider in `providers[key]` (ascending) so the UI can show conflicts ("MyMod_DISTR.ini provided by A, overridden by B").

**Mapping `*_DISTR.ini` and plugins to their mod**: SPID reads `Data/*_DISTR.ini` (root level of Data only). Filter `winner` for keys that match `^[^/]+_distr\.ini$`. For plugins, filter `^[^/]+\.(esp|esm|esl)$`. `winner[key].modName` is the providing mod (or `"<game>"` for layer 0, `"<overwrite>"` for overwrite). Join it with `meta.ini` for the Nexus ID and version.

---

## 2. Vortex

### 2.1 Staging and deployment

- Vortex installs each mod into a **staging folder** (`<staging>/<modId-folder>/...`). The default and configured path is in Vortex settings (`Settings → Mods → Mod Staging Folder`). Common defaults are `%APPDATA%\Vortex\skyrimse\mods` and, for newer installs, a `<drive>:\Vortex Mods\skyrimse` folder on the game's drive **(unverified; read it from the manifest instead)**.
- Deployment methods (Vortex wiki): **Hardlink** (default; staging must be on the same NTFS volume), **Symlink** (needs admin on Windows; per the wiki it *cannot* be used for Gamebryo/Creation games, so Skyrim uses hardlinks), **Move** (experimental; leaves `.lnk` markers). With hardlinks, the deployed files in `Data/` are real files. Their link target cannot be read back cheaply, so the manifest is the authoritative mapping.

### 2.2 `vortex.deployment.json`

From `activationStore.ts`: for each mod type, the manifest is written to `<deployPath>/vortex.deployment.<typeTag>json`. The default mod type has an empty tag, so the file is `Data/vortex.deployment.json`. A backup goes to `<stagingPath>/vortex.deployment.json` (plus `.msgpack` in newer builds). Other mod types (for example SKSE plugins deployed to the game root) produce `<gameRoot>/vortex.deployment.<type>.json`.

Schema (`IDeploymentManifest.ts`, `IDeploymentMethod.ts`):

```ts
interface IDeploymentManifest {
  version: number; instance: string; deploymentMethod?: string; // "hardlink_activator" etc.
  deploymentTime?: number; stagingPath?: string; gameId?: string; // "skyrimse"
  targetPath?: string; files: IDeployedFile[];
}
interface IDeployedFile {
  relPath: string;   // path relative to the deploy target (Data/)
  source: string;    // the mod's folder name in staging (= Vortex mod id)
  merged?: string[]; // mods merged into this file
  target?: string;   // sub-target dir; empty for Skyrim
  time: number;      // mtime at deployment
}
```

**Mapping files to mods**: for each `files[i]`, the provider of `Data/<relPath>` is `source`. Vortex already resolved conflicts, so the manifest lists only winners. The display name, Nexus ID and version live in Vortex's state database (`%APPDATA%\Vortex\state.v2` LevelDB, **unverified path**), which is impractical to read. Alternatives: (a) show `source` (usually the archive-derived folder name, for example `Mod Name-12345-1-2-1700000000`, from which the Nexus ID and version can be parsed heuristically), or (b) read `<stagingPath>/<source>/` for a `fomod/info.xml` or similar. Vortex's own docs say the manifest "may be missing or outdated", so cross-check `time` against the file's mtime and mark entries that differ as "modified since deploy". Files in `Data/` that are absent from the manifest belong to the game or were placed manually.

### 2.3 plugins.txt / loadorder.txt with Vortex

Vortex writes the game's own files: `%LOCALAPPDATA%\<folder>\plugins.txt` (the `*` = active format) and `loadorder.txt` in the same folder. Per-profile copies live under `%APPDATA%\Vortex\skyrimse\profiles\<profileId>\` **(unverified)**; the game-side file is the one to trust.

### 2.4 Store variants (folder names from libloadorder `skyrim_se_appdata_folder_name` and Vortex `gameSupport.ts`)

| Store | Detection marker in game root | `%LOCALAPPDATA%\…` and `Documents\My Games\…` folder | IDs (Vortex `game-skyrimse`) |
|---|---|---|---|
| Steam | none of the below | `Skyrim Special Edition` | Steam app 489830 |
| GOG | `Galaxy64.dll` | `Skyrim Special Edition GOG` | GOG 1711230643 |
| Epic | `EOSSDK-Win64-Shipping.dll` | `Skyrim Special Edition EPIC` | Epic `ac82db5035584c7f8a2c548d98c86b2c` |
| MS Store / Game Pass | MS Store layout (`appxmanifest.xml`, `MicrosoftGame.config`) | `Skyrim Special Edition MS` | `BethesdaSoftworks.SkyrimSE-PC` |

AE is not a separate game. "Anniversary Edition" is the SE executable (1.6.x) plus the AE Creation Club bundle (more `cc*.esm/esl` files and a longer `Skyrim.ccc`). It uses the same folders and IDs. Enderal SE is a different game; detect it and reject or label it.

---

## 3. Plain Data folder (no manager)

### 3.1 Steam library detection

- Steam roots:
  - Windows: registry `HKCU\Software\Valve\Steam\SteamPath`, `HKLM\SOFTWARE\WOW6432Node\Valve\Steam\InstallPath`; default `C:\Program Files (x86)\Steam`.
  - Linux: `~/.local/share/Steam`, `~/.steam/steam` (symlink), `~/.steam/root`, Flatpak `~/.var/app/com.valvesoftware.Steam/.local/share/Steam` (also `.../data/Steam`), Snap `~/snap/steam/common/.local/share/Steam`.
  - macOS native Steam: `~/Library/Application Support/Steam`. It cannot run Skyrim, but appears when users copy files.
- `<steam>/steamapps/libraryfolders.vdf` (Valve KeyValues text). Every numbered entry has `"path"` and an `"apps"` map. The library containing key `"489830"` holds the game at `<path>/steamapps/common/Skyrim Special Edition`. Confirm with `<path>/steamapps/appmanifest_489830.acf` (`"installdir"`). Paths in the VDF escape backslashes (`\\`).
- Windows registry for the game itself: `HKLM\SOFTWARE\WOW6432Node\Bethesda Softworks\Skyrim Special Edition` → `Installed Path` (Vortex uses this). GOG: `HKLM\SOFTWARE\WOW6432Node\GOG.com\Games\1711230643` → `path` **(key pattern unverified)**. Epic: `C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests\*.item` (JSON, `AppName`/`InstallLocation`) **(unverified)**.
- Folder names: Steam `Skyrim Special Edition`. GOG defaults to `C:\Program Files (x86)\GOG Galaxy\Games\Skyrim Anniversary Edition` **(unverified name)**. Epic defaults to `C:\Program Files\Epic Games\SkyrimAE` **(unverified)**. Do not rely on folder names. Validate any candidate by `SkyrimSE.exe` + `Data/Skyrim.esm`.
- **MS Store / Game Pass**: installs under `WindowsApps` / `XboxGames\...\Content`, which are ACL-protected and often encrypted. SKSE, and therefore SPID, is not supported there. Detect it, warn the user, and stop.

### 3.2 Creation Club content

- `<gameRoot>/Skyrim.ccc` (game root, next to `SkyrimSE.exe`, not in Data; libloadorder `ccc_file_paths`) lists CC plugin filenames in order. A listed plugin that **exists in Data** is implicitly active.
- CC plugins are `Data/cc*.esl` / `cc*.esm` with matching `cc*.bsa`. AE installs ~70+. Since 1.6.1130 the base game also ships `_ResourcePack.esl` (listed via Skyrim.ccc in current builds; check on a real install).

---

## 4. Implicit load order (Skyrim SE/AE)

1. **Hardcoded**, always active and always first, in this order (libloadorder `SKYRIM_SE_HARDCODED_PLUGINS`): `Skyrim.esm`, `Update.esm`, `Dawnguard.esm`, `HearthFires.esm`, `Dragonborn.esm`.
2. **Skyrim.ccc entries** present in Data, in `.ccc` order (implicitly active "early loaders").
3. **plugins.txt order** for the rest. The `*` prefix = active. Lines are in load order. Plugins absent from plugins.txt are inactive.
4. **Master partitioning**: the engine loads all *master* plugins (ESM flag `0x1` set, *or* `.esm`/`.esl` extension) before all non-masters, whatever order the file gives. esplugin: on SkyrimSE, `.esl` implies master and light, `.esm` implies master. An `.esp` with the ESM flag counts as a master too.
5. **Light (ESL) plugins**: TES4 header flag `0x200` (SkyrimSE/FO4, esplugin `is_light_flag_set`), or the `.esl` extension. Light plugins occupy the `FE xxx` index space (up to 4096) and do not consume one of the 254 full slots. They still sort among masters/non-masters by flags. Light FormID range: `0x800–0xFFF` when header version < 1.71, and `0x000–0xFFF` when ≥ 1.71 (game 1.6.1130+; esplugin `valid_light_form_id_range`, UESP). A 1.71-header plugin is skipped by older executables.
6. **Medium master flag** (`0x400`): **Starfield only** (esplugin `is_medium_flag_set` only for `GameId::Starfield`). Not relevant to Skyrim SE/AE. Ignore it for Skyrim and do not mis-flag `0x400`.
7. Load-order index for FormID resolution: full plugins get `00..FD` in order. Light plugins get `FE 000..FE FFF` in order.

To read plugin flags, parse only the first record (`TES4`, 24-byte header: `flags` at offset 8 as u32 LE; `HEDR` subrecord float version), then `MAST` subrecords for masters. UESP: https://en.uesp.net/wiki/Skyrim_Mod:Mod_File_Format

---

## 5. macOS and Linux reality

Skyrim SE has no native macOS or Linux build. Every non-Windows user runs the Windows binary through Wine (CrossOver, Whisky, Proton, Lutris, Bottles) or a VM, or just copies files over. To the tool, each of these is "a Windows file tree under some host folder".

### 5.1 macOS probe paths

| Setup | Paths to probe (`<B>` = each bottle dir) |
|---|---|
| **CrossOver** (CodeWeavers) | `~/Library/Application Support/CrossOver/Bottles/<B>/` (bottle dir = Wine prefix). Inside: `drive_c/Program Files (x86)/Steam/steamapps/libraryfolders.vdf`, `drive_c/Program Files (x86)/Steam/steamapps/common/Skyrim Special Edition`, `drive_c/GOG Games/...`, `drive_c/users/crossover/AppData/Local/{ModOrganizer,Skyrim Special Edition*}`, `drive_c/users/crossover/Documents/My Games/Skyrim Special Edition*`. Also `cxbottle.conf` per bottle. Users can relocate bottles (custom dir in CrossOver prefs, **unverified key**), so let them add one. |
| **Whisky** (archived Apr 2025, still used) | `~/Library/Containers/com.isaacmarovitz.Whisky/Bottles/<UUID>/drive_c/...`. Bottles at custom paths are listed in `~/Library/Containers/com.isaacmarovitz.Whisky/BottleVM.plist` **(unverified filename)**. Fork: `~/Library/Containers/com.franke.Whisky/...` (different bundle ID, per the fork README). Whisky ships CrossOver's Wine, so the user is typically `crossover`. |
| **Plain Wine / Homebrew wine / Kegworks / Porting Kit** | `~/.wine`, `~/Wineskin/*.app/Contents/SharedSupport/prefix`, `~/Applications/Wineskin/*.app/...`, `~/Library/Application Support/Porting Kit/Libraries/...` **(unverified)**. User = macOS short username. |
| **Parallels / VMware Fusion / UTM VM** | The Windows disk is not readable from the host while the VM runs. With Parallels shared folders, the user exposes the folder (for example `/Volumes/[C] Windows 11` or `~/Parallels/...`), or uses a network share. Manual override only. |
| **Copied Data folder / MO2 instance copied to Mac** | Manual pick of `Data/`, a game root, or an MO2 instance folder (with `ModOrganizer.ini`). Paths inside the ini then point to `C:\...` that do not exist. Re-root them relative to the chosen instance (see 5.4). |

### 5.2 Linux probe paths

| Setup | Paths |
|---|---|
| **Steam + Proton** | Game: `<library>/steamapps/common/Skyrim Special Edition` (native Linux path; libraries come from `libraryfolders.vdf` as in 3.1). Prefix: `<library>/steamapps/compatdata/489830/pfx/`. Game app data: `pfx/drive_c/users/steamuser/AppData/Local/Skyrim Special Edition/plugins.txt`. Documents: `pfx/drive_c/users/steamuser/Documents/My Games/Skyrim Special Edition/`. MO2 global instances: `pfx/drive_c/users/steamuser/AppData/Local/ModOrganizer/<inst>/`. |
| **MO2 as non-Steam game (NaK, Kalium, Steam Tinker Launch)** | Its own prefix: `<steam>/steamapps/compatdata/<shortcutAppId>/pfx/` (arbitrary large ID). Enumerate every `compatdata/*/pfx` and probe for `drive_c/users/steamuser/AppData/Local/ModOrganizer` or a portable MO2 (`ModOrganizer.exe` + `ModOrganizer.ini`). The MO2 install itself is often native, for example `~/Games/mod-organizer-2-skyrimspecialedition/` (rockerbacon installer) or a NaK-chosen folder. |
| **rockerbacon/furglitch mo2-linux-installer** | Installs MO2 into the game's Proton prefix (489830) and redirects the launcher. Probe as in Proton plus `~/Games/mod-organizer-2-*`. |
| **Lutris** | Prefixes usually `~/Games/<slug>/` (configured in `~/.config/lutris/games/*.yml` → `game.prefix`/`wine.prefix`). Parse those YAMLs. |
| **Bottles** | `~/.local/share/bottles/bottles/<name>/` (Flatpak: `~/.var/app/com.usebottles.bottles/data/bottles/bottles/<name>/`). Each has `bottle.yml`. Prefix = that dir (`drive_c` inside). |
| **Heroic (Epic/GOG)** | Prefixes default `~/Games/Heroic/Prefixes/<game>/` **(unverified)**. Game under `~/Games/Heroic/<Title>`. |
| **Plain wine** | `~/.wine` and `$WINEPREFIX`. |

### 5.3 Wine user folder

The user folder differs by runner: `steamuser` (Proton), `crossover` (CrossOver/Whisky), the `$USER` name (plain Wine/Lutris/Bottles). Do not hardcode it. Enumerate `drive_c/users/*/` excluding `Public`, and probe `AppData/Local/...` in each. (`Local Settings/Application Data` is a legacy alias.)

### 5.4 Translating Windows paths from `ModOrganizer.ini`

Given a prefix and a Windows path `X:\a\b`:

1. Drive letter → host path: read the symlink `<prefix>/dosdevices/x:` (lowercase letter + colon). Normally `c:` → `../drive_c` and `z:` → `/`. Other letters map to mounted volumes. Resolve the link relative to `dosdevices/`.
2. Fallback if `dosdevices` is missing (copied bottles): `C:` → `<prefix>/drive_c`, `Z:` → `/`, anything else → unresolved.
3. Append the remaining components with `/`, resolving each case-insensitively (5.5).
4. UNC paths (`\\server\share`) and paths outside the prefix → unresolved. Ask the user.
5. **Copied instance (no prefix)**: if `gamePath`/`base_directory` do not resolve, re-root them. Treat the folder containing `ModOrganizer.ini` as `%BASE_DIR%`, and ask for the game Data folder.

Example (Proton): `gamePath=@ByteArray(Z:\\home\\u\\.local\\share\\Steam\\steamapps\\common\\Skyrim Special Edition)` → `z:` → `/` → `/home/u/.local/share/Steam/steamapps/common/Skyrim Special Edition`.

### 5.5 Case sensitivity

Windows and default macOS (APFS case-insensitive) ignore case. Linux ext4/btrfs and case-sensitive APFS volumes do not. Mods routinely mix `Data/meshes` vs `Data/Meshes` and `MyMod.ESP` vs `plugins.txt` saying `mymod.esp`. Wine fakes case-insensitivity at run time, so the game works, but direct host file access will miss files.

Rules:
- Never build a host path by string concatenation alone. Resolve each segment by listing the parent directory and matching with a case-fold (Unicode simple case-folding, or ASCII lower-casing for practicality, as Bethesda tools do). Cache listings per directory.
- In the VFS, key every relative path by its case-folded form. Merge directories that differ only by case across layers and within one layer (on Linux, `Data/SKSE` and `Data/skse` can coexist; treat them as one, last-listed wins, and warn).
- Compare plugin names from `plugins.txt`, `Skyrim.ccc`, `modlist.txt` and masters case-insensitively.
- Some Proton setups use `casefold` ext4 directories. Do not assume either way.

---

## 6. Algorithms

### 6.1 Discovery

```text
discover(manualOverride?):
  if manualOverride: return validate(manualOverride)          # user path always wins; persist it

  candidates = []
  roots = hostRoots()          # macOS: CrossOver bottles, Whisky bottles(+BottleVM.plist), ~/.wine, Wineskin
                               # Linux: steam libs' compatdata/*/pfx, Lutris yml prefixes, Bottles, ~/.wine, $WINEPREFIX
                               # Windows: "native" pseudo-prefix (C:\ etc.)
  for prefix in roots:
     users = list(prefix/drive_c/users/*) - Public
     # --- MO2 ---
     for u in users:
        for inst in dirs(u/AppData/Local/ModOrganizer/*) with ModOrganizer.ini:
            candidates += mo2Candidate(prefix, inst, global=true)
     for ini in findPortableMO2(prefix/drive_c, depth<=4, plus known native folders like ~/Games/mod-organizer-2-*):
            candidates += mo2Candidate(prefix, dir(ini), global=false)
     # --- games (Steam/GOG/Epic) ---
     for lib in steamLibraries(prefix and host Steam):     # libraryfolders.vdf
            candidates += gameCandidate(lib/steamapps/common/Skyrim Special Edition)
     candidates += gameCandidates(prefix/drive_c/{GOG Games,Program Files*/GOG Galaxy/Games,Program Files/Epic Games}/*)
  for each gameCandidate: attach vortexManifest if Data/vortex.deployment.json exists
                          attach appDataDir = <user>/AppData/Local/<storeFolder(gameRoot)>

  for c in candidates: c.score = score(c)
  sort desc by score; dedupe by resolved game root (MO2 candidate absorbs plain candidate with same gamePath)
  if top.score - second.score < THRESHOLD: ask user to choose (show manager, profile, mod count, last-modified)
  return top

score(c):
  +50 game root valid (SkyrimSE.exe + Data/Skyrim.esm)          ; hard requirement, else discard
  +30 MO2: gameName contains "Skyrim Special Edition" and gamePath resolves to valid root
  +20 MO2: global instance == CurrentInstance (from registry / user.reg)
  +15 Vortex manifest present with gameId=="skyrimse"
  +10 SKSE present (skse64_loader.exe) ; +10 Data/SKSE/Plugins/po3_SpellPerkItemDistributor.dll (SPID) in VFS
  +mtime recency of modlist.txt / plugins.txt (0..10)
  -40 MS Store install (unsupported)   ; -100 Enderal / Skyrim VR / LE (different game)
```

`mo2Candidate` parses the ini (1.2), resolves `%BASE_DIR%` and translates paths (5.4), then lists the profiles and picks `selected_profile`. Let the user switch profiles and instances in the UI.

### 6.2 Building the VFS and the `_DISTR.ini` → mod map

```text
buildVfs(setup):
  layers = [ Layer("<game>", gameRoot/Data) ]
  if setup.kind == MO2:
     lines = readLines(profile/modlist.txt)                  # top = highest priority
     for line in reversed(lines):                            # ascending priority
         if line starts '#' or empty: continue
         state, name = parsePrefix(line)                     # '+', '-', '*', or none(=enabled)
         if state != '+' : continue                          # '-' disabled; '*' already in real Data
         if name endswith "_separator": continue
         dir = resolveCI(mod_directory, name); if !exists: warn; continue
         layers += Layer(name, dir, meta=readMetaIni(dir/meta.ini))
     layers += Layer("<overwrite>", overwrite_directory)
  winner = {}; providers = defaultdict(list)
  for i, L in enumerate(layers):
     for f in walk(L.dir):                                    # read-only; don't follow symlinks out of root
        rel = relpath(f, L.dir).replace('\\','/')
        if any segment endswith ".mohidden" (ci): continue
        if L is mod and rel startswith "meta.ini" at root: continue
        key = casefold(rel)
        providers[key].append(i); winner[key] = (i, f, rel)
  if setup.kind == VORTEX and manifest ok:
     for e in manifest.files: owner[casefold(e.relPath)] = e.source   # attribute layer-0 files
  return winner, providers, owner

distrMap(winner):
  for key,(i,f,rel) in winner where re.fullmatch(r'[^/]+_distr\.ini', key):
      yield DistrFile(path=f, name=rel, mod=layers[i].name or owner.get(key,"<game/manual>"),
                      nexusId=layers[i].meta.modid, version=layers[i].meta.version,
                      overridden=[layers[j].name for j in providers[key][:-1]])
pluginMap(winner): same with r'[^/]+\.(esp|esm|esl)'
```

Load order = section 4 applied to: hardcoded → `Skyrim.ccc` ∩ VFS → MO2 `loadorder.txt` (or `plugins.txt`) / game `plugins.txt` for Vortex/plain. Active flags come from `plugins.txt`. Then partition masters/non-masters using the plugin headers read from the VFS winners.

### 6.3 Change detection (what to watch)

Watch these (FSEvents/inotify/ReadDirectoryChangesW). Also keep a fingerprint and re-check it on focus or every few seconds as a fallback (watchers are unreliable across Wine/network mounts):

- MO2: `ModOrganizer.ini` (profile/instance switch), `<profile>/modlist.txt`, `plugins.txt`, `loadorder.txt`, the `mod_directory` top-level listing (mod added/removed/renamed), `overwrite/` root.
- Vortex: `Data/vortex.deployment.json` (redeploy), `<appData>/plugins.txt`, `loadorder.txt`.
- Plain: `<appData>/plugins.txt`, `loadorder.txt`, `<gameRoot>/Skyrim.ccc`, the `Data/` root listing.
- Fingerprint = SHA-256 of (`modlist.txt`, `plugins.txt`, `loadorder.txt`, `Skyrim.ccc`, the manifest) + for each VFS-winning `*.esp/esm/esl` and `*_DISTR.ini`: (relpath, size, mtime). A changed fingerprint invalidates the cached VFS. Recompute plugin headers only for entries whose (size, mtime) changed. Debounce about 500 ms, because MO2 rewrites `modlist.txt` and `plugins.txt` together and Vortex writes many files per deploy.
- Never hold files locked. Open, read, and close.
