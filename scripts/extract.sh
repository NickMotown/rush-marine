#!/usr/bin/env bash
# Build Mega Man: Rush Marine's pack from your own copy of the game, its 1.0.7 BREW build: its
# mmassault.mod and mmassaultqcif.bar copied unchanged, with a manifest.json (the C# extractor,
# tools/extract/RushMarineExtractor.cs). Nothing from the game is ever committed or shipped. megaman-engine's
# scripts/extract/extract.sh rushmarine runs this script for its own pack folder; alone, it makes the pack of this
# repository's own app. A player on Windows runs the installer instead (install.cmd, README.md).
#
# Requires: the .NET SDK (global.json).
#
# usage: scripts/extract.sh <folder holding mmassault.mod and mmassaultqcif.bar> [--out <pack folder>] [--soundbank <file>] [--log <file>]
#   default --out: the own app's user folder, <user dir>/packs/rushmarine (common.sh: USER_DIR, which
#   MME_CLASSIC_BREW_DATA_DIR moves), where scripts/run.sh looks for it; a pack folder is named rushmarine
#   --soundbank: GeneralUser-GS.sf2, the free General MIDI sound bank the music is played on (scripts/fetch-soundbank.sh
#          fetches it and prints where with --where); without it the pack is made and the game plays silent
#   --log: the file the extractor's output goes to (megaman-engine's scripts/extract/extract.sh names its own); default
#          logs/tools/extract-rushmarine/<date-time>.log here
set -euo pipefail
trap 'echo "extract.sh: failed at line $LINENO: $BASH_COMMAND" >&2' ERR
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

usage="usage: scripts/extract.sh <folder holding mmassault.mod and mmassaultqcif.bar> [--out <pack folder>] [--soundbank <file>] [--log <file>]"
[ $# -ge 1 ] || die "$usage"
game=rushmarine src="$1"; shift
out="$USER_DIR/packs/$game" log="" soundbank=""
while [ $# -gt 0 ]; do
  case "$1" in
    --out) [ $# -ge 2 ] || die "--out needs a folder"; out="$2"; shift 2 ;;
    --soundbank) [ $# -ge 2 ] || die "--soundbank needs a file"; soundbank="$2"; shift 2 ;;
    --log) [ $# -ge 2 ] || die "--log needs a file"; log="$2"; shift 2 ;;
    *) die "unknown option '$1' (known: --out, --soundbank, --log)" ;;
  esac
done
case "$out" in /*) ;; *) die "--out must be an absolute path, not '$out'" ;; esac
for f in mmassault.mod mmassaultqcif.bar; do
  [ -f "$src/$f" ] || die "rushmarine: no $f in $src: give the folder of your Rush Marine 1.0.7 (BREW, 176x220) holding mmassault.mod and mmassaultqcif.bar (README.md, What you must supply)"
done

STEP_OF=1
if [ -z "$log" ]; then
  mkdir -p "$HERE/logs/tools/extract-$game"
  log="$HERE/logs/tools/extract-$game/$(date +%Y%m%d-%H%M%S).log"
fi
bank=()
if [ -n "$soundbank" ]; then
  [ -f "$soundbank" ] || die "no file $soundbank (--soundbank): run scripts/fetch-soundbank.sh"
  bank=(--soundbank "$soundbank")
  echo "extract.sh: sound bank $soundbank, $(wc -c < "$soundbank" | tr -d ' ') bytes" >&2
else
  echo "extract.sh: no --soundbank: the pack is made without the music's sound bank, the game plays silent" >&2
fi
echo "extract.sh: mmassault.mod $(wc -c < "$src/mmassault.mod" | tr -d ' ') bytes, mmassaultqcif.bar $(wc -c < "$src/mmassaultqcif.bar" | tr -d ' ') bytes" >&2
step "$game from $src into $out (log $log)"
extract_pack "$game" "$src" "$out" "$log" ${bank[@]+"${bank[@]}"}
tail -2 "$log" >&2
[ "$IN_MME" = 1 ] || echo "extract.sh: $game pack ready in $out. Next: scripts/run.sh" >&2
