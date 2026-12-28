# Sourced, with the run's arguments, by a part's scripts/run.sh after its scripts/common.sh (part-common.sh says
# what that sets): build the part's shell (standalone/<ASSEMBLY>.csproj; Godot runs the assemblies on disk), import standalone/ on
# its first run, then start Godot on it. The part's run.sh documents the options its shell takes.
#
# Its own options, before the shell's: --headless, --no-build, --data-dir DIR (everything Godot writes in DIR, not your
# home: part_data_dir), then "--" or the first option it does not know.
headless=() build=1
while [ $# -gt 0 ]; do
  case "$1" in
    --headless) headless=(--headless --fixed-fps 60); shift ;;
    --no-build) build=0; shift ;;
    --data-dir) [ $# -ge 2 ] || die "--data-dir needs a folder"; part_data_dir "$2"; shift 2 ;;
    --) shift; break ;;
    *) break ;;
  esac
done
# Godot's first import writes a .uid beside each script of standalone/: inside a megaman-engine checkout that is an untracked
# file in repos/<part>, which its repos.sh clean refuses (the part's README.md, "Working on it"); that checkout's
# scripts/gate/standalone.sh runs a copy instead
[ "$IN_MME" = 0 ] || die "inside a megaman-engine checkout, run the shell through its scripts/gate/standalone.sh (a copy of standalone/), never here"
need_godot
imported=0; [ -f "$HERE/standalone/.godot/uid_cache.bin" ] || imported=1
STEP_OF=$((build + imported + 1))
if [ "$build" = 1 ]; then
  step "build standalone/$ASSEMBLY.csproj"
  build_shell
fi
if [ "$imported" = 1 ]; then
  # the part's logs/ has the main repository's tree: a tool's log in logs/tools/
  mkdir -p "$HERE/logs/tools"
  import_log="$HERE/logs/tools/import-$(date +%Y%m%d-%H%M%S).log"
  step "import standalone/ (Godot's first run here; log $import_log)"
  run_godot --headless --path "$HERE/standalone" --import >"$import_log" 2>&1 || { tail -20 "$import_log" >&2; die "the import failed (log: $import_log)"; }
fi
step "godot ${headless[*]+${headless[*]}} --path shell -- $*"
run_godot ${headless[@]+"${headless[@]}"} --path "$HERE/standalone" -- "$@"
