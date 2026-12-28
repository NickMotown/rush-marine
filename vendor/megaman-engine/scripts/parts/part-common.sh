# Sourced by a part's scripts/common.sh (.claude/rules/repos.md "A part runs alone through its own shell"): where
# things are, and the toolchain, for any part's standalone shell. One body for every part; the part's own
# scripts/common.sh sets, before sourcing it:
#
# HERE      the part's root (its real path: a checkout reached through a symlink builds a project twice), the current
#           directory (dotnet reads global.json, the pinned SDK, from there)
# PART      its name (mme-dos)
# USER_DIR_NAME  (optional) its user folder's name (project.godot: config/custom_user_dir_name) when that is
#           not PART: a renamed part keeps the folder of its former name, where its saves are
# ASSEMBLY  its shell's assembly (project.godot: assembly_name; the project is standalone/<ASSEMBLY>.csproj)
# DATA_VAR  the name of its data-dir variable (MME_DOS_DATA_DIR)
# IN_MME    1 when the part sits inside a megaman-engine checkout (repos/<part>), else 0
#
# It sets:
# GODOT     the Godot 4.7 .NET editor binary; set it, or it is looked for at the usual macOS places and on PATH
# USER_DIR  the standalone shell's user folder: its logs, replays and packs
# $DATA_VAR (optional, the player's) keep everything Godot writes in this one folder instead of your home: run_godot
#           starts Godot with its home there (macOS HOME, Windows APPDATA and LOCALAPPDATA, Linux XDG_DATA_HOME,
#           XDG_CONFIG_HOME and XDG_CACHE_HOME), which is where Godot 4.7 puts user:// and its caches; dotnet, NuGet and
#           git keep your real home. USER_DIR is then <dir>/Library/Application Support/<name> on macOS, <dir>/<name>
#           elsewhere (<name>: USER_DIR_NAME, else PART).
#
# Every step prints a "==> [n/N] what" line before it runs (megaman-engine's waiting.md).

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0

STEP_N=0 STEP_OF=0
step() { STEP_N=$((STEP_N + 1)); echo "==> [$STEP_N/$STEP_OF] $(date +%T) $*" >&2; }
die() { echo "$(basename "$0"): $*" >&2; exit 1; }

# USER_DIR and GODOT_ENV from $DATA_VAR. Godot 4.7 resolves user:// as <data path>/<custom_user_dir_name>: on macOS the
# data path is $HOME/Library/Application Support (platform/macos/os_macos.mm, get_config_path, read from HOME, never from
# NSSearchPath), on Windows %APPDATA% (platform/windows/os_windows.cpp), on Linux $XDG_DATA_HOME or ~/.local/share
part_user_dir() {
  local dir="${!DATA_VAR:-}" data name="${USER_DIR_NAME:-$PART}"
  GODOT_ENV=()
  if [ -n "$dir" ]; then
    mkdir -p "$dir" || die "cannot create $DATA_VAR $dir"
    data="$(cd "$dir" && pwd -P)"
    case "$(uname -s)" in
      Darwin) USER_DIR="$data/Library/Application Support/$name" GODOT_ENV=("HOME=$data") ;;
      MINGW*|MSYS*|CYGWIN*) USER_DIR="$data/$name" GODOT_ENV=("APPDATA=$data" "LOCALAPPDATA=$data/cache") ;;
      *) USER_DIR="$data/$name" GODOT_ENV=("XDG_DATA_HOME=$data" "XDG_CONFIG_HOME=$data/config" "XDG_CACHE_HOME=$data/cache") ;;
    esac
  else
    case "$(uname -s)" in
      Darwin) USER_DIR="${USER_DIR:-$HOME/Library/Application Support/$name}" ;;
      MINGW*|MSYS*|CYGWIN*) USER_DIR="${USER_DIR:-$APPDATA/$name}" ;;
      *) USER_DIR="${USER_DIR:-${XDG_DATA_HOME:-$HOME/.local/share}/$name}" ;;
    esac
  fi
}
# a data dir given on the command line (scripts/run.sh --data-dir): exported, so the processes started read it too
part_data_dir() { export "$DATA_VAR=$1"; part_user_dir; }
part_user_dir

# Godot, with its home in $DATA_VAR when that is set (above)
run_godot() { env ${GODOT_ENV[@]+"${GODOT_ENV[@]}"} "$GODOT" "$@"; }

if [ -z "${GODOT:-}" ]; then
  for g in "$HOME/Applications/Godot_mono.app/Contents/MacOS/Godot" "/Applications/Godot_mono.app/Contents/MacOS/Godot"; do
    if [ -x "$g" ]; then GODOT="$g"; break; fi
  done
fi
if [ -z "${GODOT:-}" ]; then GODOT="$(command -v godot || true)"; fi

need_godot() {
  [ -n "$GODOT" ] && [ -x "$GODOT" ] || die "Godot 4.7 .NET not found: set GODOT to its binary (README.md, Requirements)"
}

# the standalone's assemblies: built here (Godot runs what is on disk), inside a megaman-engine checkout only under its
# main gate (MAIN_GATE=1: that repository builds nothing else, its Directory.Build.targets)
build_shell() {
  if [ "$IN_MME" = 1 ] && [ "${MAIN_GATE:-0}" != 1 ]; then
    die "inside a megaman-engine checkout only its main gate builds (MAIN_GATE=1); build the standalone from a clone of $PART of its own (README.md, Running alone)"
  fi
  dotnet build "$HERE/standalone/$ASSEMBLY.csproj" -v q -nologo -nodeReuse:false -p:UseSharedCompilation=false -m:2 "$@"
}

# extract_pack <game> <the player's files> <pack folder> <log> [<the extractor's own options>…]: the game's pack made
# by this part's C# extractor (the kit's ExtractCli, the same command as megaman-engine's
# cli extract). Inside a megaman-engine checkout, that checkout's built reader (scripts/run/cli.sh extract), since only
# its main gate builds there; alone, tools/extract/Run built and run by dotnet. The extractor makes <packs>/<game>, so
# the pack folder's own name is the game's; the pack is written aside and swapped in whole.
extract_pack() {
  local game="$1" src="$2" out="$3" log="$4" packs project; shift 4
  [ "$(basename "$out")" = "$game" ] || die "the pack folder must be named $game (the extractor makes <packs>/$game), not '$out'"
  packs="$(dirname "$out")"; mkdir -p "$packs"
  if [ "$IN_MME" = 1 ]; then
    "$HERE/../../scripts/run/cli.sh" extract "$game" --from "$src" --to "$packs" "$@" >"$log" 2>&1 \
      || { tail -20 "$log" >&2; die "the $game extractor failed (above; the whole log: $log)"; }
  else
    command -v dotnet >/dev/null || die "dotnet not found (README.md, Requirements)"
    project="$(find "$HERE/tools/extract/Run" -maxdepth 1 -name '*.csproj' | head -1)"
    [ -n "$project" ] || die "no tools/extract/Run/*.csproj in $HERE: this part has no C# extractor"
    dotnet run --project "$project" -v q -- "$game" --from "$src" --to "$packs" "$@" >"$log" 2>&1 \
      || { tail -20 "$log" >&2; die "the $game extractor failed (above; the whole log: $log)"; }
  fi
  [ -f "$out/manifest.json" ] || die "the extractor exited 0 but wrote no $out/manifest.json (log: $log)"
}
