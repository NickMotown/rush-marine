#!/usr/bin/env bash
# Export mme-classic-brew's own shell for Windows (or macOS), into build/<platform>/mme-classic-brew/ (gitignored). Godot builds the C#
# itself on export (ExportRelease) and exits 0 even when that build failed, so the result is checked here.
#
# Requires: the .NET SDK global.json names, Godot 4.7.x .NET with its export templates installed (Editor > Manage Export
# Templates, the same 4.7.x).
#
# usage: scripts/export.sh [windows|macos]     (default windows)
#   beside the exe: NOTICES.txt and licences/, the texts of Godot and .NET
#   the packs are not in the export: on the other machine the installer beside the exe (install.cmd, scripts/part.sh's
#   EXPORT_EXTRA; its extractor in extract\, EXPORT_TOOLS) makes it from the player's own files there
set -euo pipefail
trap 'echo "export.sh: failed at line $LINENO: $BASH_COMMAND" >&2' ERR
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"
# the body is megaman-engine's, the same for every part (scripts/parts/part-export.sh)
source "$MME_SHELL_SCRIPTS/part-export.sh" "$@"

# The notices of what the Windows download holds of others, beside the exe: each text read from its own source, never
# written here, and an export without one of them fails. Godot's: from the Godot that exports, which holds them
# (megaman-engine's tools/dev/release/godot_licences.gd). .NET's: from the runtime package the export took, whose version
# its runtimeconfig.json names.
if [ "$platform" = windows ]; then
  out_dir="$(dirname "$out")"
  licences="$out_dir/licences"
  rm -rf "$licences"
  mkdir -p "$licences"
  script="$(cd "$MME_SHELL_SCRIPTS/../.." && pwd -P)/tools/dev/release/godot_licences.gd"
  [ -f "$script" ] || die "no $script: this clone is incomplete: git checkout -- vendor"
  scratch="$(mktemp -d "$run_dir/licences.XXXXXX")"
  (cd "$scratch" && HOME="$scratch" "$GODOT" --headless --script "$script" -- "$scratch/godot.txt") >"$run_dir/licences.log" 2>&1 \
    && [ -s "$scratch/godot.txt" ] || { tail -20 "$run_dir/licences.log" >&2; die "Godot did not give its licence texts (log: $run_dir/licences.log)"; }
  mv "$scratch/godot.txt" "$licences/godot.txt"
  rm -rf "$scratch"
  runtime="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' "$data/$ASSEMBLY.runtimeconfig.json" | head -1)"
  [ -n "$runtime" ] || die "$data/$ASSEMBLY.runtimeconfig.json names no .NET version"
  package="${NUGET_PACKAGES:-$HOME/.nuget/packages}/microsoft.netcore.app.runtime.win-x64/$runtime"
  for text in LICENSE.TXT:dotnet.txt THIRD-PARTY-NOTICES.TXT:dotnet-third-party.txt; do
    [ -f "$package/${text%%:*}" ] || die "no $package/${text%%:*}: the notices would be incomplete"
    cp "$package/${text%%:*}" "$licences/${text#*:}"
  done
  sed 's/$/\r/' >"$out_dir/NOTICES.txt" <<EOF
What this download holds that others made, with their own licence texts:

- Godot Engine $("$GODOT" --version | cut -d. -f1-3), and the parts it is built from: licences\\godot.txt
- .NET $runtime, in the data folder and in extract\\: licences\\dotnet.txt, licences\\dotnet-third-party.txt

Not in this download: the sound bank GeneralUser GS, by S. Christian Collins, which install.cmd fetches from
https://github.com/mrbumpy409/GeneralUser-GS with its licence beside it. Nothing of the game is in this download.
EOF
  echo "export.sh: NOTICES.txt and licences\\ beside the exe (Godot's texts; .NET $runtime's)" >&2
fi
