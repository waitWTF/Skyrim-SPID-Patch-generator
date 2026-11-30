#!/usr/bin/env bash
# Packages the Windows app like a standard Skyrim mod download, for Nexus Mods and GitHub nightlies.
#
#   tools/package-mod.sh [--version <v>] [--skip-publish]
#
# Produces in dist/mod-<version>/:
#   SkyrimSPIDPatchGenerator-<v>-ModManager.zip
#       For MO2 "Install a new mod from an archive", Vortex (drag in or "Install From File"), Nexus
#       "Mod Manager Download" and manual unzip. A small FOMOD installs the app to
#       Tools/SkyrimSPIDPatchGenerator/ inside the mod, the same layout BodySlide uses, so mod managers
#       accept it without a "this does not look like a mod" warning. Add the .exe as a tool afterwards.
#   SkyrimSPIDPatchGenerator-<v>-win-x64.zip
#       The plain app folder: unzip anywhere and add the .exe as an executable/tool in any mod manager.
#   SkyrimSPIDPatchGenerator-<v>-linux-x64.tar.gz   (Linux / Proton users)
#   SHA256SUMS.txt
#
# Self-contained (no .NET install needed), not single-file and not compressed: single-file/compressed
# .NET executables are a common antivirus false-positive trigger.
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo"

version=""; skip_publish=0
while [ $# -gt 0 ]; do
  case "$1" in
    --version) version="$2"; shift ;;
    --skip-publish) skip_publish=1 ;;
    -h|--help) sed -n '2,20p' "$0"; exit 0 ;;
    *) echo "package-mod.sh: unknown option $1" >&2; exit 2 ;;
  esac
  shift
done

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
if [ -z "$version" ]; then
  version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -n 1)"
  case "$version" in *nightly*) version="$version.$(date -u +%Y%m%d)" ;; esac
fi
numeric="${version%%-*}"
out="$repo/dist/mod-$version"
work="$repo/dist/.mod-work-$version"
[ "$skip_publish" -eq 1 ] || rm -rf "$work"
rm -rf "$out"; mkdir -p "$out" "$work"
log="$work/publish.log"
echo "== Packaging $version =="

publish() { # project rid outdir
  dotnet publish "$1" -c Release -r "$2" --self-contained true -p:UseAppHost=true -p:PublishSingleFile=false \
    -p:Version="$version" -p:DebugType=none -p:DebugSymbols=false -o "$3" --nologo -v:q >>"$log" 2>&1 \
    || { echo "dotnet publish $1 for $2 failed; see $log" >&2; tail -n 30 "$log" >&2; exit 1; }
}

docs() { # dir
  cp README.md CHANGELOG.md TESTING.md LICENSE THIRD_PARTY_NOTICES.md "$1/"
  sed "s/0\.5\.0-nightly/$version/" START-HERE.txt >"$1/START-HERE.txt"
  echo "$version" >"$1/VERSION.txt"
  cp -R licenses "$1/licenses"
  mkdir -p "$1/papyrus"; cp -R papyrus/source "$1/papyrus/source"; cp papyrus/README.md papyrus/hashes.json "$1/papyrus/"
}

app_folder() { # rid dest
  local rid="$1" dest="$2"
  if [ ! -f "$work/$rid/.published" ] && { [ "$skip_publish" -eq 0 ] || [ ! -d "$work/$rid/app" ]; }; then
    echo "-- dotnet publish $rid"
    publish src/Desktop/WearableDistributor.Desktop.csproj "$rid" "$work/$rid/app"
    publish src/Cli/WearableDistributor.Cli.csproj "$rid" "$work/$rid/cli"
    # Native debug symbols of SkiaSharp/HarfBuzz (~100 MB) are not needed to run the app.
    find "$work/$rid" -name '*.pdb' -delete
    touch "$work/$rid/.published"
  fi
  mkdir -p "$dest"; cp -R "$work/$rid/app/." "$dest/"
  (cd "$work/$rid/cli" && find . -type f) | while read -r rel; do
    [ -e "$dest/${rel#./}" ] || { mkdir -p "$(dirname "$dest/${rel#./}")"; cp -p "$work/$rid/cli/$rel" "$dest/${rel#./}"; }
  done
  docs "$dest"
}

zipdir() { # parent name zipfile
  (cd "$1" && rm -f "$3" && zip -qr -X -9 "$3" "$2")
}

# 1. Plain Windows app folder.
plain="SkyrimSPIDPatchGenerator-$version-win-x64"
app_folder win-x64 "$work/plain/$plain"
zipdir "$work/plain" "$plain" "$out/$plain.zip"

# 2. Mod-manager archive: fomod/ + Tools/SkyrimSPIDPatchGenerator/.
mm="$work/mm"; rm -rf "$mm"; mkdir -p "$mm/fomod" "$mm/Tools"
app_folder win-x64 "$mm/Tools/SkyrimSPIDPatchGenerator"
cp src/Desktop/assets/AppIcon.png "$mm/fomod/AppIcon.png"
cat >"$mm/fomod/info.xml" <<XML
<?xml version="1.0" encoding="utf-8"?>
<fomod>
  <Name>Skyrim SPID Patch Generator</Name>
  <Author>waitWTF</Author>
  <Version MachineVersion="$numeric">$version</Version>
  <Website>https://github.com/waitWTF/Skyrim-SPID-Patch-generator</Website>
  <Description>A desktop app that writes SPID outfit rules for you. It installs to Tools/SkyrimSPIDPatchGenerator; add SkyrimSPIDPatchGenerator.Desktop.exe as a tool (executable) in your mod manager and start it from there.</Description>
  <Groups><element>Utilities</element></Groups>
</fomod>
XML
cat >"$mm/fomod/ModuleConfig.xml" <<'XML'
<?xml version="1.0" encoding="utf-8"?>
<config xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:noNamespaceSchemaLocation="http://qconsulting.ca/fo3/ModConfig5.0.xsd">
  <moduleName>Skyrim SPID Patch Generator</moduleName>
  <moduleImage path="fomod\AppIcon.png" />
  <requiredInstallFiles>
    <folder source="Tools\SkyrimSPIDPatchGenerator" destination="Tools\SkyrimSPIDPatchGenerator" />
  </requiredInstallFiles>
</config>
XML
mmzip="SkyrimSPIDPatchGenerator-$version-ModManager.zip"
(cd "$mm" && rm -f "$out/$mmzip" && zip -qr -X -9 "$out/$mmzip" fomod Tools)

# 3. Linux tarball (Proton/Steam Deck users run the app natively).
lin="SkyrimSPIDPatchGenerator-$version-linux-x64"
app_folder linux-x64 "$work/lin/$lin"
chmod +x "$work/lin/$lin/SkyrimSPIDPatchGenerator.Desktop" "$work/lin/$lin/sspg"
tar -C "$work/lin" -czf "$out/$lin.tar.gz" "$lin"

(cd "$out" && sha256sum *.zip *.tar.gz >SHA256SUMS.txt)
cat "$out/SHA256SUMS.txt"
ls -lh "$out"
