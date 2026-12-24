---
name: copy-plugin-to-su
description: >-
  Use this skill when the user asks to copy, deploy, install, or update the
  SketchUp plugin (sketchup_link.rb and su_link/) from the repository's plugin/
  folder to SketchUp 2023's Plugins directory.
---

# Copy Plugin to SketchUp 2023

Copies the SketchUp plugin files from this repository into the local SketchUp 2023 Plugins folder without affecting other installed SketchUp extensions.

- **Source:** `C:\Users\dmitry\source\repos\sketchupLink\plugin`
- **Destination:** `C:\Users\dmitry\AppData\Roaming\SketchUp\SketchUp 2023\SketchUp\Plugins`

## Steps

1. Run the helper script [copy_plugin.ps1](./scripts/copy_plugin.ps1) in PowerShell:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/copy-plugin-to-su/scripts/copy_plugin.ps1"
   ```

   Optional parameters if custom paths are requested:
   - `-SourceDir "<path>"` — defaults to `<repo>\plugin`
   - `-TargetDir "<path>"` — defaults to `C:\Users\dmitry\AppData\Roaming\SketchUp\SketchUp 2023\SketchUp\Plugins`

2. Verify the output:
   - The script exits with code `0`.
   - Reported copied files include `sketchup_link.rb` and all files under `su_link\`.
   - File count in the destination matches the source.

3. Remind the user that if SketchUp 2023 is currently running, it needs to be restarted (or the plugin reloaded) for the updated Ruby scripts to take effect.
