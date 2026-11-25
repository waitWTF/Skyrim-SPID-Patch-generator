#!/usr/bin/env bash
# Syntax check for the SSPG Papyrus scripts on macOS or Linux.
#
# Uses the open-source papyrus-compiler (https://github.com/russo-2025/papyrus-compiler,
# MIT) against the declaration-only stubs in papyrus/stubs. The resulting .pex files
# in papyrus/build are a SYNTAX CHECK ONLY. Release .pex files must be compiled on
# Windows with the Creation Kit PapyrusCompiler.exe against the real headers
# (see papyrus/README.md).
#
# Usage: papyrus/check-syntax.sh /path/to/papyrus-compiler/papyrus
set -euo pipefail

compiler="${1:?pass the path to the papyrus-compiler binary}"
here="$(cd "$(dirname "$0")" && pwd)"
mkdir -p "$here/build"

"$compiler" compile -nocache \
  -h "$here/stubs" \
  -i "$here/source" \
  -o "$here/build"

echo "Syntax check passed. Output (not for release): $here/build"
