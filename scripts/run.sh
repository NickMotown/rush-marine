#!/usr/bin/env bash
# Build and play mme-classic-brew's own shell, Mega Man: Rush Marine alone: dotnet builds standalone/MmeClassicBrew.csproj (Godot runs the assemblies on disk), then
# Godot starts the project in standalone/.
#
# Requires: the .NET SDK global.json names, Godot 4.7.x .NET (GODOT, or the usual macOS places)
# and a pack (scripts/extract.sh).
#
# usage: scripts/run.sh [--headless] [--no-build] [--data-dir DIR] -- <the shell's options>
#   --data-dir DIR: everything Godot writes (the game's save, its caches; the default pack folder) in DIR, not
#                   your home (common.sh: MME_CLASSIC_BREW_DATA_DIR, which it sets)
#   the shell's options: [--pack DIR] [--ticks N] [--windowed | --fullscreen] [--shot TICK /DIR/FILE.png]
#                        [--build STAMP] [--mute] [--wav FILE]
#                        (full screen, unless --ticks or --windowed; --shot: a picture of the window at that tick)
#                        (no stage: the game starts as the phone starts it)
#   (the "--" may be left out: the first option this script does not know starts the shell's)
# The game's save is in the user folder (common.sh: USER_DIR, saves/rushmarine/).
set -euo pipefail
trap 'echo "run.sh: failed at line $LINENO: $BASH_COMMAND" >&2' ERR
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"
# the body is megaman-engine's, the same for every part (scripts/parts/part-run.sh)
source "$MME_SHELL_SCRIPTS/part-run.sh" "$@"
