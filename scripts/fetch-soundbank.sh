#!/usr/bin/env bash
# Fetch the free General MIDI sound bank Mega Man: Rush Marine's music is played on (
# docs/decisions/2026-12-23-classic-brew-sound-bank.md): GeneralUser GS 2.0.3 by S. Christian Collins, its
# GeneralUser-GS.sf2 (32,319,396 bytes) from the author's own repository at a pinned commit, checked by its SHA-256,
# into the root checkout's gitignored data/ (megaman-engine's scripts/data/layout/classic-brew.tsv, key
# classic-brew.soundbank). Never committed, never shipped: the game's songs name General MIDI instruments and the
# phone played them on sounds of its own, which the game's files do not hold. Its licence (the bank's
# documentation/LICENSE.txt) allows any use; it is fetched beside the bank.
#
# Then megaman-engine's scripts/extract/extract.sh rushmarine puts it in the game's pack. Alone (a clone of this
# repository), it is kept in this clone's gitignored .deps/soundbank/, and scripts/extract.sh's
# --soundbank takes it; a player on Windows has the installer fetch it (install.ps1, the same pinned file and sum).
#
# Requires: curl, shasum, about 33 MB of disk; inside a megaman-engine checkout, that checkout.
#
# usage: scripts/fetch-soundbank.sh            # fetch it, or say it is already there
#        scripts/fetch-soundbank.sh --where    # print where it is kept, fetch nothing
set -euo pipefail
SELF="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)"
die() { echo "fetch-soundbank.sh: $*" >&2; exit 1; }
# inside a megaman-engine checkout (repos/<name>, Game.sln two folders up): the root checkout's data/; alone, this clone's
if [ -f "$SELF/../../Game.sln" ]; then
  MAIN="$(cd "$SELF/../.." && pwd -P)"
  source "$MAIN/scripts/lib/env.sh"
  source "$MAIN/scripts/data/paths.sh"
  dir="$(data_path classic-brew.soundbank)"
  next="scripts/extract/extract.sh rushmarine (from the megaman-engine checkout)"
else
  dir="$SELF/.deps/soundbank"
  next="scripts/extract.sh <the folder holding mmassault.mod> --soundbank \"\$(scripts/fetch-soundbank.sh --where)\""
fi

repo=mrbumpy409/GeneralUser-GS
pin=684543d5e5efaef08d02be50dcda8d552478fa60
file=GeneralUser-GS.sf2
bytes=32319396
sha256=9575028c7a1f589f5770fccc8cff2734566af40cd26ed836944e9a5152688cfe
dest="$dir/$file"

if [ "${1:-}" = --where ]; then echo "$dest"; exit 0; fi
[ $# -eq 0 ] || die "unknown argument '$1' (usage: scripts/fetch-soundbank.sh [--where])"

sum() { shasum -a 256 "$1" | cut -d' ' -f1; }
if [ -f "$dest" ] && [ "$(sum "$dest")" = "$sha256" ]; then
  echo "fetch-soundbank.sh: already there: $dest ($bytes bytes, SHA-256 $sha256)" >&2
  exit 0
fi
mkdir -p "$dir"
free_kb="$(df -Pk "$dir" | awk 'NR == 2 { print $4 }')"
[ "$free_kb" -ge 100000 ] || die "only $free_kb KB free under $dir: the sound bank needs 33 MB, and 100 MB are asked for"
echo "==> [1/3] $(date +%H:%M:%S) fetching $file ($bytes bytes) from github.com/$repo at $pin" >&2
part="$dest.part"
curl -sSfL --max-time 600 --retry 2 -o "$part" "https://raw.githubusercontent.com/$repo/$pin/$file" \
  || { rm -f "$part"; die "the download of $file failed (above): check the network and run this script again"; }
echo "==> [2/3] $(date +%H:%M:%S) checking it" >&2
got_bytes="$(wc -c < "$part" | tr -d ' ')" got_sum="$(sum "$part")"
if [ "$got_bytes" != "$bytes" ] || [ "$got_sum" != "$sha256" ]; then
  rm -f "$part"
  die "the download is $got_bytes bytes with SHA-256 $got_sum, not the pinned $bytes bytes and $sha256: nothing was kept; run this script again"
fi
mv "$part" "$dest"
echo "==> [3/3] $(date +%H:%M:%S) its licence" >&2
curl -sSfL --max-time 60 -o "$dir/LICENSE.txt" "https://raw.githubusercontent.com/$repo/$pin/documentation/LICENSE.txt" \
  || echo "fetch-soundbank.sh: the licence text was not fetched (above); it is at github.com/$repo, documentation/LICENSE.txt" >&2
echo "fetch-soundbank.sh: $dest ($bytes bytes). Next: $next" >&2
