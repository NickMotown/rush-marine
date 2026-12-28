# This repository's parameters for megaman-engine's shared part scripts (its scripts/parts/): sourced
# by scripts/common.sh. PART names the user folder (standalone/project.godot: custom_user_dir_name),
# ASSEMBLY the shell's project (standalone/<ASSEMBLY>.csproj, project.godot's assembly_name), DATA_VAR the variable that keeps
# everything Godot writes in one folder (README.md, Running alone).
PART=mme-classic-brew
ASSEMBLY=MmeClassicBrew
DATA_VAR=MME_CLASSIC_BREW_DATA_DIR
# the sibling parts this repository's projects reference as $(MmeRoot)repos/<name>: none
SIBLINGS=()
# the files scripts/export.sh copies beside the exported exe (megaman-engine's scripts/parts/part-export.sh): the
# installer a player runs once (install.cmd starts install.ps1)
EXPORT_EXTRA=(install.cmd install.ps1)
# the programs scripts/export.sh publishes beside the exported exe, each self-contained (no .NET needed on the player's
# machine), into a folder of its own named here (megaman-engine's scripts/parts/part-export.sh): the pack's extractor the
# installer runs, as <folder>|<its project>
EXPORT_TOOLS=(
  "extract|tools/extract/Run/Extract.ClassicBrew.Run.csproj"
)
