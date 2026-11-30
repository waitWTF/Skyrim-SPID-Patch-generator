**Latest nightly — test build of the new cross-platform app. Not tested in the game yet.** Try it on a copy of your setup or with the built-in demo ("Try the demo – no game needed"). The older Windows-only app is still available as [0.4.11 preview](https://github.com/waitWTF/Skyrim-SPID-Patch-generator/releases/tag/v0.4.11-preview) (also the first main file on Nexus).

### Which file?
| File | For |
|---|---|
| `…-ModManager.zip` | **MO2** (Install a new mod from an archive), **Vortex** (drop on the Mods page) or manual unzip. Installs to `Tools/SkyrimSPIDPatchGenerator/`; then add `SkyrimSPIDPatchGenerator.Desktop.exe` as a tool (MO2: gear menu → Modify Executables; Vortex: Dashboard → Tools → Add Tool). |
| `…-win-x64.zip` | Plain app folder. Unzip anywhere and start `SkyrimSPIDPatchGenerator.Desktop.exe`, or add it as a tool in any mod manager. |
| `…-linux-x64.tar.gz` | Linux / Steam Deck (the app finds Proton and other Wine prefixes). |

No .NET install is needed. Windows SmartScreen may warn because the app is not code-signed: **More info → Run anyway**. Checksums are in `SHA256SUMS.txt`.

### Needed in the game
- SKSE64, Address Library for SKSE Plugins, **Spell Perk Item Distributor (SPID) 7.2+** (7.3 recommended).
- Only for the optional "refresh outfits" tool: powerofthree's Papyrus Extender (its scripts still need compiling on Windows; this nightly ships the sources only).

### New in this nightly
- All five languages (English, Deutsch, Français, Español, 简体中文) now cover the whole new app; about 1,200 texts were English-only before.
- "Mod manager profile" replaces "Mod Organizer 2 profile" (behaviour unchanged; profiles are read from MO2).
- Packaged like a normal mod for MO2, Vortex and Nexus "Mod Manager Download".

The full list of what the new app does is in the [changelog](https://github.com/waitWTF/Skyrim-SPID-Patch-generator/blob/nightly/CHANGELOG.md).

### Not in the new app yet
Use the 0.4.x Windows app for: the armour-piece outfit builder, trader/merchant stock, SkyPatcher output, NPC group presets, the outfit library tools, per-folder overrides, history and error-report pages, and managing patches made outside a build.

### Licence
Source code: MIT. The downloads include Mutagen and GameFinder (GPL-3.0), so each download as a whole is distributed under the GPL-3.0; the full source is this repository.
