<#
.SYNOPSIS
  Compiles the SSPG Papyrus scripts into release .pex files with the Creation Kit
  compiler and records the result in papyrus/hashes.json. Windows only.

.DESCRIPTION
  Needs the Creation Kit (Steam) with its Scripts.zip extracted, plus the Papyrus
  sources of SKSE64 and powerofthree's Papyrus Extender. None of those files are
  part of this repository and must never be committed.

  Import order matters: the first folder that contains a script wins, so SKSE and
  PO3 come before the vanilla sources (SKSE ships extended Actor.psc, Form.psc ...).

.EXAMPLE
  .\papyrus\compile-release.ps1 -SkyrimDir "C:\Steam\steamapps\common\Skyrim Special Edition" `
      -SkseSourceDir "C:\Modding\skse64\Scripts\Source" -Po3SourceDir "C:\Modding\PapyrusExtender\Source\Scripts"
#>
param(
  [Parameter(Mandatory = $true)] [string] $SkyrimDir,
  [Parameter(Mandatory = $true)] [string] $SkseSourceDir,
  [Parameter(Mandatory = $true)] [string] $Po3SourceDir,
  [string] $VanillaSourceDir = (Join-Path $SkyrimDir "Data\Source\Scripts")
)
$ErrorActionPreference = "Stop"

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$compiler = Join-Path $SkyrimDir "Papyrus Compiler\PapyrusCompiler.exe"
$flags = Join-Path $VanillaSourceDir "TESV_Papyrus_Flags.flg"
$sourceDir = Join-Path $here "source"
$pexDir = Join-Path $here "pex"

foreach ($p in @($compiler, $flags, $SkseSourceDir, $Po3SourceDir)) {
  if (-not (Test-Path $p)) { throw "Not found: $p" }
}
New-Item -ItemType Directory -Force -Path $pexDir | Out-Null

$imports = @($sourceDir, $Po3SourceDir, $SkseSourceDir, $VanillaSourceDir) -join ";"
& $compiler $sourceDir -all -optimize -f="$flags" -i="$imports" -o="$pexDir"
if ($LASTEXITCODE -ne 0) { throw "PapyrusCompiler.exe failed with exit code $LASTEXITCODE" }

# Same hashing rule as WearableDistributor.ResetTool.PapyrusAssetCheck:
# .psc text with CRLF converted to LF, .pex bytes as they are; lowercase hex SHA-256.
function Get-Sha256Hex([byte[]] $bytes) {
  $sha = [System.Security.Cryptography.SHA256]::Create()
  try { return (($sha.ComputeHash($bytes) | ForEach-Object { $_.ToString("x2") }) -join "") } finally { $sha.Dispose() }
}

$compilerLabel = "Creation Kit PapyrusCompiler.exe " + (Get-Item $compiler).VersionInfo.FileVersion
$scripts = @()
foreach ($psc in Get-ChildItem $sourceDir -Filter *.psc | Sort-Object Name) {
  $name = $psc.BaseName
  $text = [System.IO.File]::ReadAllText($psc.FullName).Replace("`r`n", "`n")
  $sourceHash = Get-Sha256Hex ([System.Text.UTF8Encoding]::new($false).GetBytes($text))
  $pex = Join-Path $pexDir "$name.pex"
  if (-not (Test-Path $pex)) { throw "Compiler produced no $name.pex" }
  $scripts += [ordered]@{
    name = $name
    source = "source/$name.psc"
    sourceSha256 = $sourceHash
    pex = "pex/$name.pex"
    compiledFromSha256 = $sourceHash
    pexSha256 = Get-Sha256Hex ([System.IO.File]::ReadAllBytes($pex))
    compiler = $compilerLabel
  }
}
$manifest = [ordered]@{
  schemaVersion = 1
  hashAlgorithm = "SHA-256 (lowercase hex); .psc text is hashed with CRLF converted to LF, .pex bytes as they are"
  scripts = $scripts
}
$json = ($manifest | ConvertTo-Json -Depth 5).Replace("`r`n", "`n") + "`n"
[System.IO.File]::WriteAllText((Join-Path $here "hashes.json"), $json, [System.Text.UTF8Encoding]::new($false))
Write-Host "Compiled $($scripts.Count) scripts into $pexDir and updated hashes.json."
