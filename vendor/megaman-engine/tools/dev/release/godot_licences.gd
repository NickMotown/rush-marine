# The engine's own copyright and licence texts, as the Godot that exports the game holds them: read by
# tools/dev/release/notices.py through `godot --headless --script` and written to the file named after `--`.
extends SceneTree


func _init() -> void:
	var out := FileAccess.open(OS.get_cmdline_user_args()[0], FileAccess.WRITE)
	if out == null:
		printerr("godot_licences: cannot write ", OS.get_cmdline_user_args())
		quit(1)
		return
	out.store_line(Engine.get_license_text())
	out.store_line("")
	out.store_line("The engine's third-party parts, by file, as the engine lists them (Engine.get_copyright_info()):")
	out.store_line("")
	for component in Engine.get_copyright_info():
		out.store_line("- " + component["name"])
		for part in component["parts"]:
			for line in part["copyright"]:
				out.store_line("  (c) " + line)
			out.store_line("  License: " + part["license"])
	var texts := Engine.get_license_info()
	for name in texts.keys():
		out.store_line("")
		out.store_line("----- License: " + name + " -----")
		out.store_line(texts[name])
	out.close()
	quit(0)
