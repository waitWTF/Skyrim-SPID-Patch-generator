# 07 – Stack and platforms (porting the existing WPF app to macOS, then Linux and Windows)

Status: research, 2026-11-24. Read-only web research plus a read of `src/` and `tests/`. No code was changed.

> **Scope correction.** `00-codebase-map.md` says the folder was empty ("greenfield"). That is out of date.
> The project is an existing C# WPF app: `src/WearableDistributor.csproj` targets `net10.0-windows` with `UseWPF`,
> references `Mutagen.Bethesda.Skyrim` 0.54.4, and has about 7.6k lines of C# plus about 540 lines of XAML
> (`MainWindow.xaml`, `UiTheme.xaml`). `tests/` is a console integration-check project that also targets
> `net10.0-windows` with `UseWPF`. This document is therefore about **porting**, not choosing a stack from scratch.

---

## 0. What the current code base ties to Windows

Measured from `src/` (49 `.cs` files):

| Coupling | Where | Port effort |
|---|---|---|
| WPF (`System.Windows.*`) | 17 files, about 3.2k lines: `MainWindow.xaml(.cs)`, `MainWindow.Language.cs`, `PatchOptionsWindow.cs` (849), `PatchReviewWindow.cs`, `WardrobePoolWindow.cs`, `OutfitPartsEditor.cs`, `StartupWindow.cs`, `ScanLocationWindow.cs`, `TextPromptWindow.cs`, `SupportReportWindow.cs`, `ActivityHistory*.cs`, `LoadingIcon.cs`, `ValidationNotice.cs`, `UiTheme.cs`, `App.xaml.cs`, **and `Localization.cs`** | UI rewrite to Avalonia. `Localization.cs` mixes the catalog logic with a WPF markup extension (`{local:Tr Key=…}`) and converters, so it must be split. |
| Win32 P/Invoke | `UiTheme.cs:73` `[DllImport("dwmapi.dll")]` (dark title bar) | Drop. Avalonia handles theme variants itself. |
| Registry | `MainWindow.xaml.cs:149-151` Steam path and `Installed Path` lookups via `Microsoft.Win32.Registry` | Move to Core behind `OperatingSystem.IsWindows()`, or replace with Mutagen's `GameLocator` (see 2.2). |
| Windows folder layout | `MainWindow.xaml.cs:141-146` (`ProgramFilesX86\Steam\…`), `ScanLocationDiscovery.cs:47` (`%LOCALAPPDATA%\ModOrganizer`) | Make per-OS candidate lists in Core. On macOS these resolve to nothing, so the user picks the folder. |
| WPF dialogs | `OpenFolderDialog` and `OpenFileDialog` in `MainWindow.xaml.cs` (167, 174, 180, 187, 645, 813, 949) | Avalonia `StorageProvider.OpenFolderPickerAsync` and `OpenFilePickerAsync`. |
| `Process.Start(… UseShellExecute = true)` | `MainWindow.xaml.cs:842` (open a folder) | Works on macOS and Linux (.NET calls `open` or `xdg-open`). Keep. |
| Mutagen | `DetectedPatchReader.cs` (`SkyrimMod.CreateFromBinaryOverlay(path, SkyrimRelease.SkyrimSE)`), `OutfitMeshPolicy.cs` (`Archive.CreateReader`) | **No `GameEnvironment` is used.** Everything already takes explicit paths, which is the right shape for macOS. |
| Release tooling | `tools/Publish-Release.ps1`, `tools/ReleaseLayout.targets`, `CETCompat=false` (MO2/USVFS workaround) | Windows-only. Keep it for the Windows build. Add bash scripts for macOS and Linux. `CETCompat` is ignored off Windows. |

About 4.4k lines (scanner, classifier, rule compiler, SPID writer, chance logic, patch transaction, health and inventory services, models) have **no** WPF dependency. That code can move to a `net10.0` class library largely unchanged.

---

## 1. Port options

### 1.1 Option (a): `net10.0` Core library plus an Avalonia UI for all platforms (recommended)

**Proposed layout**

```
src/SpidGen.Core/        net10.0 class library: Mutagen, scan, classify, SPID grammar, chance math,
                         validation, manifest, backups, path discovery (per-OS), localization catalogs
src/SpidGen.Cli/         net10.0 console app: headless scan/generate/validate on a Data folder (CI and macOS smoke tests)
src/SpidGen.Desktop/     net10.0 Avalonia app (osx-arm64, win-x64, linux-x64)
tests/SpidGen.Tests/     net10.0, references Core only; synthetic fixtures (section 4)
src/WearableDistributor/ existing WPF app, kept building until Avalonia reaches parity, then retired
```

**How much carries over from WPF**

- **Concepts carry over and syntax mostly does.** The panels, `Grid`, bindings, `ContextMenu`, `StaticResource`/`DynamicResource` and `MergedDictionaries` all exist in Avalonia. The XAML namespace changes, and several WPF idioms need rewriting ([WPF migration guide](https://docs.avaloniaui.net/docs/get-started/wpf/), [cheat sheet](https://docs.avaloniaui.net/docs/migration/wpf/cheat-sheet)):
  - `Visibility` becomes `IsVisible` (bool).
  - `Style.Triggers`, `DataTrigger` and `EventTrigger` do not exist. Use selectors, pseudo-classes and converters instead.
  - `DependencyProperty` becomes `StyledProperty` or `DirectProperty`.
  - `Preview*` tunnelling events become routing-strategy flags, and mouse events become pointer events (`PreviewMouseRightButtonDown` → `PointerPressed`).
  - `Dispatcher.Invoke` becomes `Dispatcher.UIThread.InvokeAsync`.
- **`UiTheme.xaml` (90 lines)** has to be rewritten as Avalonia `Styles` plus `ResourceDictionary` and `ThemeVariant` resources (Fluent or Simple theme as the base). Expect a full rewrite, but a small one.
- **`MainWindow.xaml` (452 lines)** becomes a line-by-line translation. The two `DataGrid`s map to Avalonia's `DataGrid`. Remove `CanUserAddRows`, which does not exist in Avalonia. Replace `EnableRowVirtualization`, because Avalonia's DataGrid virtualizes rows by default.
- **Code-behind windows built in C#** (`PatchOptionsWindow.cs` and the others) port mechanically. `OutfitPartsEditor.cs` builds `DataTemplate { VisualTree = FrameworkElementFactory }`, which becomes `FuncDataTemplate<T>`. `new Binding(nameof(...))` stays almost the same.
- **The `{local:Tr Key=…}` markup extension** can be re-implemented by deriving from Avalonia's `MarkupExtension`. The translation JSON catalogs and the lookup logic move to Core unchanged.
- **Rough effort:** about 3.2k lines of UI to port and about 4.4k lines moved without change. A realistic first pass is a few focused days for one developer, followed by a visual polish pass.

**Grids, trees and virtualization**

- `DataGrid` ships as the separate `Avalonia.Controls.DataGrid` NuGet package. It virtualizes rows and is free, but Avalonia now describes it as "in maintenance mode" ([12.1 release notes](https://avaloniaui.net/blog/release-12-1), [NuGet](https://feed.nuget.org/packages/Avalonia.Controls.DataGrid)).
- Avalonia 12.1 adds **`TableView`**, a read-only grid with row and cell recycling. It suits the 50k-NPC list.
- **Avoid `TreeDataGrid`.** From 11.2.0 it needs an Avalonia Accelerate (commercial) licence or AGPL ([discussion #19804](https://github.com/AvaloniaUI/Avalonia/discussions/19804), [NuGet](https://feed.nuget.org/packages/Avalonia.Controls.TreeDataGrid/)). The framework itself stays MIT.
- For trees, use `TreeView` with lazy children, or a flattened `ListBox` with indentation. `ListBox` and `ItemsRepeater` use `VirtualizingStackPanel` by default.
- **Version.** The coordinator mentioned Avalonia 11, but **Avalonia 12.x is current** (12.1 was released 2026-07-08). Start on 12.x so the project does not port twice. Pin the exact version.

**Folder pickers**

- `TopLevel.GetTopLevel(this).StorageProvider.OpenFolderPickerAsync(...)` and `OpenFilePickerAsync(...)` show native dialogs on macOS, Windows and Linux. Check `CanPickFolder` first ([Storage Provider docs](https://docs.avaloniaui.net/docs/concepts/services/storage-provider/)).
- Convert the result to a path with `IStorageItem.TryGetLocalPath()`.
- These calls are async, so the synchronous `dialog.ShowDialog() == true` call sites become `await`.

**Packaging**

| Target | How |
|---|---|
| macOS `.app` | `dotnet publish -r osx-arm64 -c Release --self-contained -p:UseAppHost=true`, then assemble `X.app/Contents/{MacOS,Resources,Info.plist}` with `CFBundleExecutable`, `CFBundleIdentifier`, `CFBundleIconFile` (.icns) and `NSHighResolutionCapable` ([Avalonia macOS deployment](https://docs.avaloniaui.net/docs/deployment/macos)). A 30-line bash script is enough. |
| macOS `.dmg` | `hdiutil create -volname … -srcfolder X.app -format UDZO X.dmg`. Avalonia Parcel automates bundling, signing, notarization and DMG creation, but it needs a licence key ([Parcel](https://docs.avaloniaui.net/tools/parcel/packaging-for-macos), [CLI reference](https://docs.avaloniaui.net/tools/parcel/command-line-reference)). |
| macOS signing | Without an Apple Developer ID, ad-hoc sign: `codesign --force --deep -s - X.app`. Apple Silicon refuses to run unsigned arm64 code at all ([Tauri macOS signing notes](https://v2.tauri.app/distribute/sign/macos/)). For real distribution, sign each binary with `--options=runtime` plus the `com.apple.security.cs.allow-jit` entitlement, then notarize ([Avalonia docs](https://docs.avaloniaui.net/docs/deployment/macos)). |
| Windows | `dotnet publish -r win-x64 --self-contained` as a portable zip, which is what the existing release layout already ships. Add an Inno Setup or MSI installer later if wanted. |
| Linux | `dotnet publish -r linux-x64 --self-contained`, then build an AppImage, .deb, .rpm or Flatpak with [PupNet Deploy](https://github.com/kuiperzone/PupNet-Deploy) (which needs no AppImage tooling installed), or a tarball. On Steam Deck, Flatpak or AppImage in Desktop Mode is the natural route. |

**Size.** A self-contained .NET 10 plus Avalonia app is typically about 60–100 MB unpacked (about 30–45 MB zipped). Trimming is risky with Mutagen's reflection and generated code, so measure before enabling it. A framework-dependent build is small but requires the user to install the .NET runtime, which is bad for novice users. Ship self-contained.

### 1.2 Option (b): keep WPF for Windows, add a separate Avalonia shell, share Core

- **Pros.** No regression risk for current Windows users during the port. The WPF app keeps its look.
- **Cons.**
  - Every UI feature has to be built twice, with two themes, two localization bindings and two sets of UI bugs. The UI is about 40% of the code base and is the part that changes most.
  - Avalonia runs on Windows too, so the WPF shell adds no capability.
  - The MO2/USVFS `CETCompat=false` workaround is an apphost setting, not a WPF feature, so the Avalonia Windows build can set it as well.
- **Verdict.** Use (b) only as a **transition state**: Core is shared, WPF stays frozen (bug fixes only), and Avalonia is developed on the Mac. Once Avalonia reaches parity and has been smoke-tested on Windows with MO2, delete WPF. Do not maintain both long term.

### 1.3 Option (c): Core plus a web UI (Photino or Blazor Hybrid, or Tauri with a .NET sidecar)

- **Photino.Blazor.** The upstream project is lightly maintained. Activity has moved to forks such as [PhotinoX.Blazor](https://www.nuget.org/packages/PhotinoX.Blazor) (net8/9/10, WKWebView on macOS) and [PhotinoXDX](https://www.nuget.org/packages/PhotinoXDX.Blazor/) (preview). Native folder dialogs are not clearly covered. [Hermes](https://github.com/mythetech/Hermes) lists native dialogs but is young.
- **.NET MAUI Blazor Hybrid.** It does not target Linux at all.
- **Tauri 2 with a .NET sidecar.**
  - Two runtimes and two languages, plus a JSON IPC layer.
  - The sidecar is still a self-contained .NET binary (60+ MB), so Tauri's size advantage (single-digit MB for a hello-world app, versus 60–180 MB for Electron; [comparison](https://dev.to/gethopp/tauri-vs-electron-performance-bundle-size-and-the-real-trade-offs-1el4)) disappears.
  - On Windows, Tauri needs WebView2 ([Tauri Windows installer docs](https://v2.tauri.app/distribute/windows-installer/)). On Linux it needs WebKitGTK, which on Steam Deck/SteamOS is a common source of packaging trouble.
- **The whole UI would be rewritten in HTML/JS.** The WPF XAML transfers nothing.
- **Verdict.** This is the most work, has the most moving parts, and gives no gain for this app. Reject it.

### 1.4 Why not rewrite the parser (Tauri plus Rust, Electron, PySide6, Flutter)

These options were in the original brief. With a working Mutagen-based app they are a net loss:

- **Rust's [`esplugin`](https://docs.rs/esplugin/latest/esplugin/struct.Plugin.html)** (LOOT, GPL-3.0) exposes only header metadata: masters, flags, counts and overlap checks. It has **no API for record contents**: no NPC_, ARMO, OTFT, EDID or subrecords. The compressed-fields feature is opt-in ([features](https://docs.rs/crate/esplugin/latest/features)). You would have to write and maintain a TES4 record parser and a STRINGS loader yourself (see the [UESP string table format](https://en.uesp.net/wiki/Skyrim_Mod:String_Table_File_Format)).
- **Rust's [`ba2`](https://docs.rs/crate/ba2/2.0.0)** (0BSD) is a solid BSA/BA2 reader and writer.
- **JS/TS.** The only plugin reader found is [`@fcrick/tes-data`](https://libraries.io/npm/@fcrick%2Ftes-data/0.0.1) at version 0.0.1. [`xelib`](https://github.com/z-edit/xelib) wraps the xEdit DLL and is Windows-only.
- **Python and Flutter** have no maintained Skyrim plugin library.
- **libbsarch** ([Guekka/libbsarch](https://github.com/Guekka/libbsarch)) is Delphi-based and Windows-oriented. [libbsarchpp](https://github.com/Kaedras/libbsarchpp) is a C++ port tested on Linux and Windows.
- **Mutagen** already covers typed records, overlays, compressed records, localized strings and BSA reading ([Mutagen docs](https://mutagen-modding.github.io/Mutagen/)). It is the most complete library in this space, and the app already depends on it.

Packaging and Gatekeeper friction (below) is the same for every stack because it is an OS policy, so it does not favour any of the alternatives.

### 1.5 Unsigned-app friction on macOS (applies to every option)

- **macOS 15 (Sequoia) removed the Control-click → Open override** for unnotarized apps. Users must try to launch the app, then go to **System Settings → Privacy & Security → Open Anyway** and authenticate ([idownloadblog](https://www.idownloadblog.com/2024/08/07/apple-macos-sequoia-gatekeeper-change-install-unsigned-apps-mac/), [Michael Tsai](https://mjtsai.com/blog/2024/07/05/sequoia-removes-gatekeeper-contextual-menu-override), [Apple guide](https://support.apple.com/ta-in/guide/mac-help/open-a-mac-app-from-an-unknown-developer-mh40616/15.0/mac/15.0), [Eclectic Light](https://eclecticlight.co/2024/10/01/living-without-notarization/)).
- **For the developer's own builds this does not apply.** Locally built apps are not quarantined.
- **For testers who download a build**, ship it ad-hoc signed (otherwise arm64 code will not run) and document either of these:
  - `xattr -dr com.apple.quarantine "/Applications/Skyrim SPID Patch Generator.app"`, or
  - the Open Anyway flow above.
- **For a public macOS release**, use Developer ID signing plus notarization (Apple Developer Program, USD 99/year). That is not needed now.

---

## 2. Mutagen on macOS and Linux

### 2.1 Does Mutagen 0.54+ run on osx-arm64?

- **Target frameworks.** `Mutagen.Bethesda.Skyrim` 0.54.4 (2026-08-08) targets **net9.0 and net10.0**, with no Windows-only dependency group ([NuGet](https://www.nuget.org/packages/Mutagen.Bethesda.Skyrim)). Core references only portable packages: LZ4, SharpZipLib, `System.Text.Encoding.CodePages`, ini-parser and GameFinder. This was checked in [`Mutagen.Bethesda.Core.csproj`](https://github.com/Mutagen-Modding/Mutagen/blob/dev/Mutagen.Bethesda.Core/Mutagen.Bethesda.Core.csproj).
- **Linux is tested upstream.** Mutagen CI builds and tests `Mutagen.Records.Linux.sln` on `ubuntu-latest` with .NET 10 ([ci-build.yml](https://github.com/Mutagen-Modding/Mutagen/blob/dev/.github/workflows/ci-build.yml)). That solution includes Core, Skyrim, the unit tests and even an Avalonia test GUI (`Mutagen.Bethesda.Tests.GUI.Avalonia`).
- **macOS is not in Mutagen's CI matrix.** The code is pure managed .NET with no native binaries, and Linux (also Unix and case-sensitive) passes, so osx-arm64 is expected to work. This is a strong inference, not a documented guarantee. **Verify in the first port step** by running the integration checks on the Mac.
- **Synthesis is a different matter.** Its Linux troubles (NuGet signature errors NU3037/NU3028, its Windows-targeted UI; [discussion #302](https://github.com/Mutagen-Modding/Synthesis/discussions/302)) concern Synthesis's runtime patcher compilation and WPF UI, not the Mutagen library. This app does not compile patchers at runtime, so they do not apply.

### 2.2 GameEnvironment and Steam detection

From [`GameLocator.cs`](https://github.com/Mutagen-Modding/Mutagen/blob/dev/Mutagen.Bethesda.Core/Installs/GameLocator.cs) and the [Game Locations docs](https://mutagen-modding.github.io/Mutagen/environment/Game-Locations/):

- **Windows:** registry plus Steam, GOG and Xbox, via GameFinder.
- **Linux:** a Steam handler without the registry, plus Proton prefix discovery (`TryGetProtonLocalAppData`, `TryGetProtonMyDocuments`). This finds `plugins.txt` and the INIs inside `steamapps/compatdata/489830/pfx`.
- **macOS:** every handler is guarded with `OperatingSystem.IsWindows()` or `IsLinux()`, so **automatic detection returns nothing on macOS**. It must be bypassed with explicit paths:
  - The existing code already does this (`CreateFromBinaryOverlay(path)` and `Archive.CreateReader(release, path)`).
  - If a load-order-aware environment is wanted later, use `GameEnvironment.Typical.Builder<ISkyrimMod, ISkyrimModGetter>(GameRelease.SkyrimSE).WithTargetDataFolder(dataPath).WithLoadOrder(...)` ([Environment construction](https://mutagen-modding.github.io/Mutagen/environment/Environment-Construction/)). Parse the MO2 profile's `plugins.txt` or `loadorder.txt` yourself. The app already asks for that file.

**Case sensitivity** affects Linux and is optional on macOS APFS. Bethesda data is mixed-case (for example `Strings/skyrim_english.STRINGS` versus `Strings/Skyrim_English.strings`, or `meshes/` versus `Meshes/`). Core should resolve files case-insensitively through a directory index, especially for STRINGS files and loose-mesh existence checks ([background](https://forums.nexusmods.com/topic/7995338-is-there-any-way-to-rename-mod-files-to-all-lowercaseuppercase-beforeduring-deploymentactivation)). Whether Mutagen's own Strings lookup is case-insensitive on Linux is unverified, so add a fixture test with deliberately odd casing.

### 2.3 Avalonia plus Mutagen versus Tauri plus esplugin plus a custom parser

| | Avalonia + Mutagen (port) | Tauri + esplugin + custom parser (rewrite) |
|---|---|---|
| Record parsing | Done: typed NPC_, ARMO, ARMA, OTFT, LVLI and FLST records, overlays, compression, localization | Write it yourself. esplugin gives headers only. |
| BSA | `Archive.CreateReader` (read) | `ba2` crate (read and write) |
| Existing 7.6k lines | About 4.4k reused as-is, about 3.2k UI ported | All rewritten in Rust plus TypeScript |
| Size | About 30–45 MB zipped | Under 15 MB |
| Linux and Deck | Self-contained, no WebKitGTK dependency | Needs WebKitGTK |
| Licence | Mutagen GPL-3.0, Avalonia MIT. The app must be GPL-compatible, which `LICENSE` and `THIRD_PARTY_NOTICES.md` should already reflect. | esplugin is GPL-3.0 too |

Size is Tauri's only advantage, and it does not justify a rewrite.

### 2.4 Installing .NET on the Mac (not installed yet)

The Mac runs macOS 27.0.1 on arm64. Homebrew is present at `/opt/homebrew/bin/brew`. `dotnet` is not installed.

**.NET 10 supports macOS 27, 26 and 15 on Arm64 and x64** ([supported OS](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md)). .NET 10 is the current LTS release. The latest SDK is 10.0.404 (runtime 10.0.15, 2026-11-10) ([download page](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)).

Install options:

1. **Official installer:** the Arm64 `.pkg` from https://dotnet.microsoft.com/en-us/download/dotnet/10.0. It installs to `/usr/local/share/dotnet` and adds `dotnet` to the PATH.
2. **Homebrew:** run `brew install --cask dotnet-sdk@10`. Note that **`brew install --cask dotnet-sdk` now installs .NET 11** (cask version 11.0.100; [formulae.brew.sh](https://formulae.brew.sh/cask/dotnet-sdk)). .NET 11 can build `net10.0` projects, but pinning the SDK through `global.json` (`"version": "10.0.404", "rollForward": "latestFeature"`) keeps local builds and CI identical, so use `dotnet-sdk@10`.
3. **Script, no admin rights:** `curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0`. It installs into `~/.dotnet`, so add that folder to the PATH.

---

## 3. Compiling Papyrus (.psc to .pex) without Windows

| Tool | Skyrim SE | macOS/Linux | Notes |
|---|---|---|---|
| Creation Kit `PapyrusCompiler.exe` | Yes, the reference compiler | Under Wine/CrossOver only, which is not documented as tested | Needs the CK install (Steam, owner of Skyrim SE), the base script sources (`Scripts.zip`, Bethesda files, must not be committed) and `TESV_Papyrus_Flags.flg`. Command: `PapyrusCompiler X.psc -i=<sources> -o=<out> -f=TESV_Papyrus_Flags.flg` ([CK wiki](https://ck.uesp.net/wiki/Papyrus_Compiler_Reference)). |
| [Caprica](https://github.com/Orvid/Caprica) (Orvid, MIT) | Not documented. The README cites Fallout 4. Community builds add `--game fallout4\|starfield` ([Nexus](https://www.nexusmods.com/starfield/mods/3921?tab=posts)). | No. "Will currently only compile under MSVC" (uses PPL). | The original author recommended the CK compiler instead ([forum](https://forums.nexusmods.com/topic/3638775-wip-caprica-papyrus-compiler)). Not suitable here. |
| [russo-2025/papyrus-compiler](https://github.com/russo-2025/papyrus-compiler) (V language, MIT) | Yes, "only supports Skyrim (tested on SE/AE)" | Plausible (V is cross-platform and the repo has a `flake.nix`), but no Linux/macOS release confirmed | Can compile against **your own header stubs** (`-h`) instead of Bethesda's sources. That makes it CI-friendly without game files. |
| [Champollion](https://github.com/Orvid/Champollion) (LGPL-3.0) | Decompiler for Skyrim, FO4 and Starfield .pex | CMake + Boost, Windows-documented | Use it only to verify a compiled .pex round-trips. It is not a compiler. |

**Recommendation for shipping the .pex**

1. Commit the `.psc` source under `papyrus/source/` and the compiled `.pex` under `papyrus/compiled/` as a **checked-in build asset**. The app copies the asset into the output mod. Users and the macOS build never compile anything.
2. Compile the `.pex` **once on Windows** with the CK's `PapyrusCompiler.exe` (the reference output; Wine is an untested fallback). Record `papyrus/compiled/MANIFEST.json` with `{psc_sha256, pex_sha256, compiler, compiled_at}`.
3. Add a CI/test check, runnable on any OS, that fails if `sha256(psc)` differs from the manifest. A stale `.pex` is then caught on the Mac, even though the Mac cannot recompile it.
4. Optional later: a Windows CI job that recompiles with russo-2025's compiler against hand-written stubs for the few native functions the script uses (stubs are our own text, not Bethesda data) and checks that it at least compiles. The released `.pex` should still come from the CK compiler.

Do not compile in GitHub-hosted CI with the CK. That would mean putting the Creation Kit and Bethesda's base scripts on a CI runner, which runs into the legal issue in section 5.

---

## 4. Testing on a Mac without Skyrim

### 4.1 Synthetic fixture plugins, generated in tests

Mutagen writes plugins as well as reading them, so fixtures can be **generated at test time** instead of committed:

```csharp
var mod = new SkyrimMod(ModKey.FromFileName("FixtureArmor.esp"), SkyrimRelease.SkyrimSE);
var arma = mod.ArmorAddons.AddNew("FX_Boots_AA");          // + WorldModel paths: meshes\fx\boots_1.nif
var armo = mod.Armors.AddNew("FX_Boots");                   // BodyTemplate slots, Armature -> arma
var otft = mod.Outfits.AddNew("FX_GuardOutfit");
var npc  = mod.Npcs.AddNew("FX_Guard01");
mod.WriteToBinary(Path.Combine(tmpData, "FixtureArmor.esp"));
```

Cover these cases:

- **ESM, ESP and ESL-flagged files and master chains.** FormIDs must resolve through masters.
- **Localized plugins.** Set the TES4 Localized flag (0x80) and the mod's `UsingLocalization`, then check that Mutagen emits `Strings/<name>_english.STRINGS/.DLSTRINGS/.ILSTRINGS` ([format](https://en.uesp.net/wiki/Skyrim_Mod:String_Table_File_Format)). Include a variant with the wrong case on Linux.
- **Compressed records** (record flag 0x00040000). Verify Mutagen writes them compressed. If it does not, add a tiny raw-bytes builder in the test project that zlib-compresses a record body by hand.
- **Corrupt and truncated plugins**, to test error paths.
- **About 50k generated NPCs**, as a scan-performance and virtualized-UI benchmark.
- **BSA fixtures.** Mutagen archives are read-only, so add a small test-only writer for an uncompressed BSA v105, or use the `ba2` crate or libbsarchpp offline to produce one checked-in tiny archive of synthetic files. This tests mesh-existence lookups.

Keep the existing `tests/` console checks, but retarget them to `net10.0` against Core. Many of them (`InstalledAudit`, `InstalledVariantAudit`, `InstalledVisibilityAudit`) appear to read a real install, so mark those as **opt-in** (they run only when `SPIDGEN_DATA_DIR` is set) and make the fixture-based checks the default.

### 4.2 Demo mode

Ship a "Demo data" button that generates the synthetic fixture set into a temp folder with the same Core code, then opens it. Benefits:

- It allows UI work, screenshots and novice onboarding on a Mac with no game installed.
- No Bethesda data is involved.
- It also serves as the end-to-end smoke test in CI: CLI `generate --demo`, then validate the written INI, manifest and backups.

### 4.3 Pointing at a CrossOver or Whisky bottle

- **Data folder.** Bottles hold a normal `drive_c`. In CrossOver this is `~/Library/Application Support/CrossOver/Bottles/<bottle>/drive_c/…` ([CodeWeavers forum](https://www.codeweavers.com/compatibility/crossover/forum/the-elder-scrolls-v-skyrim-special-edition?msg=363683)), so the Data folder is `…/drive_c/Program Files (x86)/Steam/steamapps/common/Skyrim Special Edition/Data`.
- **MO2 instance.** It is under `…/drive_c/users/<user>/AppData/Local/ModOrganizer/<instance>`, with `profiles/<p>/plugins.txt` and a `mods/` folder.
- **Path translation.** `ModOrganizer.ini` stores Windows paths (`C:/…` or `C:\\…`), which Core must translate to the bottle's `drive_c`.
- **Whisky is no longer maintained** ([repo](https://github.com/Whisky-App/whisky)). Prefer CrossOver, or just copy a Data folder.
- **Discovery.** Add a macOS-only discovery candidate that scans `~/Library/Application Support/CrossOver/Bottles/*/drive_c` for the paths above.
- **No MO2 virtual file system outside Wine.** Reading from the Mac side sees the *unmerged* MO2 layout, so Core has to overlay `mods/*` in profile order, as the existing `ScanLocationDiscovery` presumably does on Windows.

### 4.4 GitHub Actions matrix (prepared config, no remote needed now)

Runner labels per [actions/runner-images](https://github.com/actions/runner-images) as of 2026-11:

- **`macos-14` retired on 2026-11-02**, and it was an x64 image. Use `macos-15` (arm64) or `macos-latest` (macOS 26 arm64) instead.
- `windows-latest` is Windows Server 2025.
- `ubuntu-24.04` is x64, and `ubuntu-24.04-arm` is available as well.

Save the workflow below as `.github/workflows/ci.yml`. It only runs once a remote is added.

```yaml
name: ci
on: [push, pull_request]
jobs:
  build-test:
    strategy:
      fail-fast: false
      matrix:
        include:
          - { os: macos-15,       rid: osx-arm64 }
          - { os: windows-latest, rid: win-x64 }
          - { os: ubuntu-24.04,   rid: linux-x64 }
    runs-on: ${{ matrix.os }}
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with: { global-json-file: global.json }
      - run: dotnet test tests/SpidGen.Tests -c Release
      - run: dotnet run --project src/SpidGen.Cli -c Release -- generate --demo --out out/demo
      - run: dotnet publish src/SpidGen.Desktop -c Release -r ${{ matrix.rid }} --self-contained -o publish/${{ matrix.rid }}
      - run: dotnet build src/WearableDistributor -c Release   # legacy WPF, only while it still exists
        if: runner.os == 'Windows'
      - uses: actions/upload-artifact@v4
        with: { name: spidgen-${{ matrix.rid }}, path: publish/${{ matrix.rid }} }
```

Add packaging steps later: `.app` plus `.dmg` on macOS (bash script, ad-hoc `codesign -s -`), a portable zip on Windows (existing `Publish-Release.ps1`), and AppImage or Flatpak via PupNet on Linux.

---

## 5. Legal: no Bethesda data in the repository or releases

- **Do not commit or ship** `Skyrim.esm`, `Update.esm`, DLC masters, any `.bsa`, `Strings/*` from the game, CK base script sources (`Scripts.zip`, `.psc` files from Bethesda), `TESV_Papyrus_Flags.flg`, or `.pex` files compiled by Bethesda. Do not commit mods from Nexus either.
- **All fixtures must be synthetic**, generated by our own code (section 4.1) with made-up EditorIDs (an `FX_` prefix) and made-up mesh paths. Synthetic plugins may list `Skyrim.esm` as a master *by name*, because a filename is not game data, but the test must not need the file to exist. Use our own synthetic `FixtureBase.esm` as the master instead.
- **Our own Papyrus script** (`.psc`) and the `.pex` compiled from it are our work and may be shipped. Hand-written header stubs are also our work. Copying Bethesda's script sources is not allowed.
- **CI never downloads game data or the Creation Kit.** Tests that need a real install run only locally, opt-in, through `SPIDGEN_DATA_DIR`.
- **Mutagen is GPL-3.0**, so distributing the app with it bundled carries GPL obligations (source availability, licence notices). Check that `LICENSE` and `THIRD_PARTY_NOTICES.md` cover Mutagen, Avalonia (MIT), any DataGrid package and PupNet output.

---

## Recommendation

**Option (a), reached through a short (b) transition.**

1. **Install the .NET 10 SDK** on the Mac (`brew install --cask dotnet-sdk@10` or the Arm64 `.pkg`) and add `global.json`.
2. **Extract `SpidGen.Core` (`net10.0`).** Move the about 4.4k non-WPF lines and split `Localization.cs` into catalog (Core) and markup extension (UI). Replace the registry and `ProgramFiles` probing with per-OS discovery: Windows registry, Linux Mutagen `GameLocator` with Proton prefixes, macOS CrossOver bottles plus manual pick.
3. **Retarget the integration checks to `net10.0`** against Core. Add synthetic Mutagen-generated fixtures and demo mode. Run them on the Mac: this is the first proof that Mutagen works on osx-arm64.
4. **Add `SpidGen.Cli`** for headless runs.
5. **Build `SpidGen.Desktop` on Avalonia 12.x** (MIT). Use `DataGrid` or `TableView` for big lists, `StorageProvider` for pickers, and `FuncDataTemplate` for code-built cells. Package as an ad-hoc-signed `.app`/`.dmg` now, a Windows zip and a Linux AppImage/Flatpak later.
6. **Keep the WPF project frozen** until the Avalonia build passes a Windows plus MO2 smoke test, then delete it.
7. **Ship the `.pex`** compiled once on Windows with the CK compiler and checked in with a hash manifest, plus a check that catches a stale `.pex`.

**Rejected:**
- **Web UI (option c):** a full UI rewrite with extra runtimes, for no gain.
- **Rewriting the parser in Rust/TS:** esplugin cannot read record contents, and Mutagen already does everything needed.
