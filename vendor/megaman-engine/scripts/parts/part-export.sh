# Sourced, with the platform, by a part's scripts/export.sh after its scripts/common.sh (part-common.sh says what
# that sets): export the part's shell for Windows (or macOS) into build/windows/<part>/ (or build/macos/<part>/) of the
# part (gitignored; the layout megaman-engine's own export has, its STRUCTURE.md). Godot builds the C#
# itself on export (ExportRelease) and exits 0 even when that build failed, so the result is checked here.
platform="${1:-windows}"
case "$platform" in
  windows) preset="Windows Desktop" out="$HERE/build/windows/$PART/$PART.exe" data="$HERE/build/windows/$PART/data_${ASSEMBLY}_windows_x86_64" ;;
  macos) preset="macOS" out="$HERE/build/macos/$PART/$PART.zip" data="" ;;
  *) die "the platform is windows or macos, not '$platform'" ;;
esac
need_godot
[ "$IN_MME" = 0 ] || [ "${MAIN_GATE:-0}" = 1 ] || die "inside a megaman-engine checkout only its main gate builds (MAIN_GATE=1)"
STEP_OF=3
# the part's logs/ has the main repository's tree: a delivery's full output in logs/delivery/runs/<stamp>/
run_dir="$HERE/logs/delivery/runs/$(date +%Y%m%d-%H%M%S)"
mkdir -p "$run_dir" "$(dirname "$out")"
log="$run_dir/export-$platform.log"

step "import the project (Godot's first run in standalone/)"
"$GODOT" --headless --path "$HERE/standalone" --import >"$log.import" 2>&1 || { tail -20 "$log.import" >&2; die "the import failed (log: $log.import)"; }
step "export '$preset' to $out (log $log)"
rm -rf "$out" ${data:+"$data"}
"$GODOT" --headless --path "$HERE/standalone" --export-release "$preset" "$out" >"$log" 2>&1 || { tail -20 "$log" >&2; die "the export failed (log: $log)"; }
step "check the export"
if grep -E 'error CS[0-9]+|Build FAILED|^ERROR:' "$log" >&2; then
  # Godot only says that the C# build failed; the compiler's own errors are in its build log, in its user folder
  builds="$HOME/Library/Application Support/Godot/mono/build_logs"
  if [ -d "$builds" ]; then
    find "$builds" -name msbuild_issues.csv -newer "$log.import" -exec grep -h '^error' {} + | sort -u | head -20 >&2 || true
  else
    echo "export.sh: no Godot build log in $builds: the C# errors are not shown" >&2
  fi
  die "the export logged errors (above; log: $log)"
fi
[ -f "$out" ] || die "no $out after the export (log: $log)"
[ -z "$data" ] || [ -f "$data/$ASSEMBLY.dll" ] || die "no $data/$ASSEMBLY.dll: the export's C# build failed (log: $log)"
# the part's files that go beside the exe (scripts/part.sh EXPORT_EXTRA, optional: mme-mega-maker's installer and the
# scripts it runs), each by its name alone
for extra in ${EXPORT_EXTRA[@]+"${EXPORT_EXTRA[@]}"}; do
  [ -f "$HERE/$extra" ] || die "EXPORT_EXTRA names $extra, which $HERE lacks (scripts/part.sh)"
  cp "$HERE/$extra" "$(dirname "$out")/" || die "cannot copy $extra beside $out"
  echo "export.sh: $(basename "$extra") beside the exe" >&2
done
# the part's programs published beside the exe (scripts/part.sh EXPORT_TOOLS, optional, as <folder>|<project>:
# mme-classic-brew's extractor, which its installer runs): each self-contained and in one file, so the player's
# machine needs no .NET; Windows only (a Mac player builds from the repository, the part's README)
for tool in ${EXPORT_TOOLS[@]+"${EXPORT_TOOLS[@]}"}; do
  folder="${tool%%|*}" project="${tool#*|}"
  [ -n "$folder" ] && [ "$folder" != "$tool" ] || die "EXPORT_TOOLS holds '$tool', not <folder>|<project> (scripts/part.sh)"
  [ -f "$HERE/$project" ] || die "EXPORT_TOOLS names $project, which $HERE lacks (scripts/part.sh)"
  if [ "$platform" != windows ]; then
    echo "export.sh: $project not published: EXPORT_TOOLS are for the Windows export" >&2
    continue
  fi
  tool_log="$run_dir/publish-$folder.log"
  echo "export.sh: publishing $project, self-contained, into $folder\\ beside the exe (log $tool_log)" >&2
  rm -rf "$(dirname "$out")/$folder"
  dotnet publish "$HERE/$project" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true \
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "$(dirname "$out")/$folder" -v q -nologo -nodeReuse:false \
    -p:UseSharedCompilation=false -m:2 >"$tool_log" 2>&1 || { tail -20 "$tool_log" >&2; die "the publish of $project failed (log: $tool_log)"; }
  exe_name="$(basename "$project" .csproj).exe"
  [ -f "$(dirname "$out")/$folder/$exe_name" ] || die "no $folder/$exe_name after the publish of $project (log: $tool_log)"
  echo "export.sh: $folder\\$exe_name beside the exe ($(du -sh "$(dirname "$out")/$folder" | cut -f1))" >&2
done
echo "export.sh: $out ready. Copy its folder to the other machine; the packs go in that machine's user folder (README.md)." >&2
