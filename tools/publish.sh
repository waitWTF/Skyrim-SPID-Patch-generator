#!/usr/bin/env bash
# Builds local test builds of Skyrim SPID Patch Generator into dist/testbuild-<version>/.
#
#   tools/publish.sh [--skip-tests] [--rid osx-arm64,win-x64,linux-x64] [--version <v>]
#
# Runs on macOS and Linux (bash 3.2+). Produces, per runtime:
#   osx-arm64  SkyrimSPIDPatchGenerator-<v>-osx-arm64.app (+ .app.zip) and sspg-<v>-osx-arm64.tar.gz (CLI)
#   win-x64    SkyrimSPIDPatchGenerator-<v>-win-x64.zip      (desktop app + sspg.exe)
#   linux-x64  SkyrimSPIDPatchGenerator-<v>-linux-x64.tar.gz (desktop app + sspg)
# plus README, TESTING, CHANGELOG, START-HERE, the Papyrus sources and SHA256SUMS.txt.
# Everything is self-contained (no .NET install needed). The .app bundle can only be assembled on macOS.
# Test builds are for local testing only while the licence question is open (see README → Licence).
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo"

skip_tests=0
rids="osx-arm64,win-x64,linux-x64"
version=""
while [ $# -gt 0 ]; do
  case "$1" in
    --skip-tests) skip_tests=1 ;;
    --rid|--rids) rids="$2"; shift ;;
    --version) version="$2"; shift ;;
    -h|--help) sed -n '2,12p' "$0"; exit 0 ;;
    *) echo "publish.sh: unknown option $1" >&2; exit 2 ;;
  esac
  shift
done

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then export PATH="$HOME/.dotnet:$PATH"; fi
command -v dotnet >/dev/null 2>&1 || { echo "publish.sh: the .NET 10 SDK is required (see AGENTS.md)." >&2; exit 1; }
[ -n "${DOTNET_ROOT:-}" ] || export DOTNET_ROOT="$(dirname "$(command -v dotnet)")"

# Version: Directory.Build.props, plus .<yyyymmdd> for nightly builds.
if [ -z "$version" ]; then
  version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -n 1)"
  [ -n "$version" ] || { echo "publish.sh: no <Version> in Directory.Build.props" >&2; exit 1; }
  case "$version" in *nightly*) version="$version.$(date +%Y%m%d)" ;; esac
fi
numeric="${version%%-*}"
echo "== Skyrim SPID Patch Generator $version =="

out="$repo/dist/testbuild-$version"
work="$repo/dist/.work-$version"
rm -rf "$out" "$work"
mkdir -p "$out" "$work"
log="$work/publish.log"

step() { echo; echo "-- $*"; }

if [ "$skip_tests" -eq 0 ]; then
  step "Running tests (use --skip-tests to skip)"
  dotnet test tests/Core.Tests/WearableDistributor.Core.Tests.csproj -c Release --nologo -v:q
  dotnet test tests/Desktop.Tests/WearableDistributor.Desktop.Tests.csproj -c Release --nologo -v:q
fi

publish() { # project rid outdir
  dotnet publish "$1" -c Release -r "$2" --self-contained true -p:UseAppHost=true \
    -p:Version="$version" -p:DebugType=none -p:DebugSymbols=false -o "$3" --nologo -v:q >>"$log" 2>&1 \
    || { echo "publish.sh: dotnet publish $1 for $2 failed; see $log" >&2; tail -n 30 "$log" >&2; exit 1; }
}

# Copies the CLI next to the desktop app. Shared runtime files are identical; report any that are not.
merge_cli() { # clidir appdir
  local f rel
  (cd "$1" && find . -type f) | while read -r rel; do
    f="$2/${rel#./}"
    if [ -e "$f" ]; then
      cmp -s "$1/$rel" "$f" || echo "   note: $rel differs between CLI and app; the app's copy is kept"
    else
      mkdir -p "$(dirname "$f")"; cp -p "$1/$rel" "$f"
    fi
  done
}

add_docs() { # dir
  cp README.md TESTING.md CHANGELOG.md START-HERE.txt LICENSE THIRD_PARTY_NOTICES.md VERSION.txt "$1/"
  echo "$version" >"$1/VERSION.txt"
  cp -R licenses "$1/licenses"
}

size() { du -sh "$1" | cut -f1; }

IFS=',' read -r -a rid_list <<<"$rids"
for rid in "${rid_list[@]}"; do
  name="SkyrimSPIDPatchGenerator-$version-$rid"
  step "Publishing $rid"
  publish src/Desktop/WearableDistributor.Desktop.csproj "$rid" "$work/$rid/app"
  publish src/Cli/WearableDistributor.Cli.csproj "$rid" "$work/$rid/cli"

  case "$rid" in
    osx-*)
      if [ "$(uname -s)" != "Darwin" ]; then echo "   skipped: the .app bundle needs macOS (sips, iconutil, codesign)"; continue; fi
      app="$out/$name.app"
      mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
      cp -R "$work/$rid/app/." "$app/Contents/MacOS/"
      # Icon: AppIcon.png → .iconset → .icns
      iconset="$work/AppIcon.iconset"; rm -rf "$iconset"; mkdir -p "$iconset"
      for s in 16 32 128 256 512; do
        sips -z $s $s src/Desktop/assets/AppIcon.png --out "$iconset/icon_${s}x${s}.png" >/dev/null
        d=$((s * 2)); sips -z $d $d src/Desktop/assets/AppIcon.png --out "$iconset/icon_${s}x${s}@2x.png" >/dev/null
      done
      iconutil -c icns "$iconset" -o "$app/Contents/Resources/AppIcon.icns"
      cat >"$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>SPID Patch Generator</string>
  <key>CFBundleDisplayName</key><string>Skyrim SPID Patch Generator</string>
  <key>CFBundleIdentifier</key><string>io.github.waitwtf.skyrimspidpatchgenerator</string>
  <key>CFBundleExecutable</key><string>SkyrimSPIDPatchGenerator.Desktop</string>
  <key>CFBundleIconFile</key><string>AppIcon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$numeric</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.utilities</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSPrincipalClass</key><string>NSApplication</string>
  <key>NSHumanReadableCopyright</key><string>Local test build. Not for redistribution.</string>
</dict>
</plist>
PLIST
      mkdir -p "$app/Contents/Resources/Documentation"; add_docs "$app/Contents/Resources/Documentation"
      codesign --force --deep -s - "$app" >>"$log" 2>&1
      codesign --verify --deep "$app"
      ditto -c -k --sequesterRsrc --keepParent "$app" "$out/$name.app.zip"
      # The CLI on its own.
      cli="$work/sspg-$version-$rid"; mkdir -p "$cli"; cp -R "$work/$rid/cli/." "$cli/"; add_docs "$cli"
      tar -C "$work" -czf "$out/sspg-$version-$rid.tar.gz" "sspg-$version-$rid"
      echo "   $name.app ($(size "$app")), .app.zip ($(size "$out/$name.app.zip")), sspg ($(size "$out/sspg-$version-$rid.tar.gz"))"
      ;;
    win-*)
      dir="$work/$name"; mkdir -p "$dir"; cp -R "$work/$rid/app/." "$dir/"
      merge_cli "$work/$rid/cli" "$dir"; add_docs "$dir"
      (cd "$work" && rm -f "$out/$name.zip" && zip -qr -X "$out/$name.zip" "$name")
      echo "   $name.zip ($(size "$out/$name.zip"))"
      ;;
    linux-*)
      dir="$work/$name"; mkdir -p "$dir"; cp -R "$work/$rid/app/." "$dir/"
      merge_cli "$work/$rid/cli" "$dir"; add_docs "$dir"
      chmod +x "$dir/SkyrimSPIDPatchGenerator.Desktop" "$dir/sspg"
      tar -C "$work" -czf "$out/$name.tar.gz" "$name"
      echo "   $name.tar.gz ($(size "$out/$name.tar.gz"))"
      ;;
    *) echo "publish.sh: unsupported runtime $rid" >&2; exit 2 ;;
  esac
done

step "Documentation and Papyrus sources"
add_docs "$out"
mkdir -p "$out/papyrus"
cp -R papyrus/source "$out/papyrus/source"
cp papyrus/README.md papyrus/hashes.json "$out/papyrus/"
if [ -d papyrus/pex ] && ls papyrus/pex/*.pex >/dev/null 2>&1; then
  cp -R papyrus/pex "$out/papyrus/pex"
else
  echo "   no compiled .pex in papyrus/pex: the reset tool needs a Windows compile (papyrus/README.md)" | tee "$out/papyrus/PEX-NOT-INCLUDED.txt"
fi

step "Checksums"
(cd "$out" && find . -maxdepth 1 -type f \( -name '*.zip' -o -name '*.tar.gz' \) -print | sed 's:^\./::' | sort | while read -r f; do
  if command -v shasum >/dev/null 2>&1; then shasum -a 256 "$f"; else sha256sum "$f"; fi
done) >"$out/SHA256SUMS.txt"
cat "$out/SHA256SUMS.txt"

rm -rf "$work"
step "Done: $out"
ls -lh "$out"
