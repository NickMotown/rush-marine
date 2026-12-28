#!/usr/bin/env bash
# The Windows download of Mega Man: Rush Marine's own app: this repository's app exported for
# Windows (scripts/export.sh windows: mme-classic-brew.exe, the installer install.cmd and install.ps1 beside it, the
# extractor it runs in extract\), zipped, and published as the GitHub release rushmarine-<date> of this repository, the
# zip its one asset with its SHA-256 in the notes. A player downloads that zip from the repository's Releases page,
# unzips it anywhere and double-clicks install.cmd (README.md, Installing on Windows). Nothing of the game is in it: the
# installer makes the pack on the player's machine from the player's own files.
#
# Run from a clone of this repository alone (inside a megaman-engine checkout only its main gate
# builds), by the maintainer: it builds (Godot's export and a .NET publish, about 5 minutes, 1 GB of memory) and
# publishes. It refuses a repository whose visibility is not PRIVATE unless --public is given (who may download it is
# the maintainer's choice, never this script's).
#
# usage: scripts/release.sh [<YYYY-MM-DD>[.<n>]] [--dry-run] [--public]
#   date: today's by default; .<n>: a second release that day. --dry-run: export and zip, publish nothing.
set -euo pipefail
trap 'echo "release.sh: failed at line $LINENO: $BASH_COMMAND" >&2' ERR
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

DATE="$(date +%F)" DRY=0 PUBLIC=0
for a in "$@"; do
  case "$a" in
    --dry-run) DRY=1 ;;
    --public) PUBLIC=1 ;;
    [0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]|[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9].[2-9]) DATE="$a" ;;
    *) die "usage: scripts/release.sh [<YYYY-MM-DD>[.<n>]] [--dry-run] [--public]" ;;
  esac
done
[ "$IN_MME" = 0 ] || die "inside a megaman-engine checkout only its main gate builds: run this from a clone of $PART alone (README.md, Running alone)"
TAG="rushmarine-$DATE"
ZIP="$HERE/build/release/$PART-windows-$DATE.zip"
mkdir -p "$HERE/logs/delivery" "$(dirname "$ZIP")"
LOG="$HERE/logs/delivery/release-$TAG-$(date +%H%M%S).log"
exec > >(tee -a "$LOG") 2>&1
STEP_OF=4

step "checks (log $LOG)"
command -v gh >/dev/null || die "gh (GitHub's command line) not found"
[ -z "$(git -C "$HERE" status --porcelain --untracked-files=no)" ] || die "this clone has changes not committed: the release is of a commit"
commit="$(git -C "$HERE" rev-parse HEAD)"
repo="$(gh repo view --json nameWithOwner -q .nameWithOwner)"
visibility="$(gh repo view --json visibility -q .visibility)"
echo "release.sh: $repo ($visibility), commit ${commit:0:9}, tag $TAG"
[ "$visibility" = PRIVATE ] || [ "$PUBLIC" = 1 ] || die "$repo is $visibility: a release there is downloadable by anyone who can see it; give --public if that is meant"
[ "$DRY" = 1 ] || ! gh release view "$TAG" --repo "$repo" >/dev/null 2>&1 || die "$repo already has a release $TAG: give the date with .<n> for another"

step "the Windows export (scripts/export.sh windows)"
"$HERE/scripts/export.sh" windows
out="$HERE/build/windows/$PART"
for f in "$PART.exe" install.cmd install.ps1 extract/Extract.ClassicBrew.Run.exe NOTICES.txt licences/godot.txt licences/dotnet.txt licences/dotnet-third-party.txt; do
  [ -f "$out/$f" ] || die "the export lacks $f ($out)"
done
# nothing of the game: no pack, no .mod, .bar or sound bank in the folder
if find "$out" \( -iname '*.mod' -o -iname '*.bar' -o -iname '*.sf2' -o -name manifest.json \) | grep .; then
  die "the export holds game or sound bank files (above): nothing of them is ever released"
fi
echo "$PART $(git -C "$HERE" rev-parse --short HEAD) exported $(date -u +%Y-%m-%dT%H:%M:%SZ)" >"$out/BUILD.txt"

step "the zip $ZIP"
rm -f "$ZIP"
(cd "$(dirname "$out")" && zip -q -r -X "$ZIP" "$PART")
sha="$(shasum -a 256 "$ZIP" | cut -d' ' -f1)"
echo "release.sh: $ZIP ($(du -h "$ZIP" | cut -f1)), SHA-256 $sha"

step "the release $TAG"
notes="$HERE/build/release/$TAG-notes.md"
cat >"$notes" <<EOF
🤖 Mega Man: Rush Marine, its own app for Windows (commit ${commit:0:9}).

1. Download \`$(basename "$ZIP")\` below and unzip it anywhere.
2. Double-click \`install.cmd\` in the unzipped folder. It asks for the folder of your own copy of the game (its 1.0.7
   BREW build, the folder holding \`mmassault.mod\` and \`mmassaultqcif.bar\`), fetches the free sound bank the music is
   played on, makes the game's files and adds a Start menu shortcut.
3. Start **Mega Man Rush Marine** from the Start menu.

Nothing of the game is in this download. SHA-256 of the zip: \`$sha\`.
EOF
if [ "$DRY" = 1 ]; then
  echo "release.sh: --dry-run: nothing published; the zip is $ZIP, the notes $notes"
  exit 0
fi
gh release create "$TAG" --repo "$repo" --target "$commit" --title "🤖 Rush Marine $DATE" --notes-file "$notes" "$ZIP"
gh release view "$TAG" --repo "$repo" --json url,assets -q '.url, (.assets[] | .name + " " + (.size|tostring))'
