# Sourced by this repository's scripts: its parameters (scripts/part.sh), then megaman-engine's body shared by
# every part (scripts/parts/part-common.sh: GODOT, USER_DIR, run_godot, step, die, need_godot, build_shell): inside a
# megaman-engine checkout that checkout's, alone this repository's own copy of them, vendor/megaman-engine.
#
# HERE      this repository's root (its real path: a checkout reached through a symlink builds a project twice)
# IN_MME    1 when this repository sits inside a megaman-engine checkout (repos/<part>), else 0
# MME_SHELL_SCRIPTS  megaman-engine's scripts/parts, where the shared bodies are
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)"
# dotnet reads global.json (the pinned SDK) from the current directory
cd "$HERE"
source "$HERE/scripts/part.sh"
if [ -f "$HERE/../../Game.sln" ]; then
  IN_MME=1 MME_SHELL_SCRIPTS="$(cd "$HERE/../.." && pwd -P)/scripts/parts"
else
  IN_MME=0 MME_SHELL_SCRIPTS="$HERE/vendor/megaman-engine/scripts/parts"
fi
[ -f "$MME_SHELL_SCRIPTS/part-common.sh" ] \
  || { echo "$(basename "$0"): no $MME_SHELL_SCRIPTS/part-common.sh: this clone is incomplete: git checkout -- vendor" >&2; exit 1; }
source "$MME_SHELL_SCRIPTS/part-common.sh"
