---
name: start-stop-su
description: >-
  Use this skill when the user asks to start, stop, close, kill, restart, or
  check the running status of SketchUp 2023 (SU), including launching SketchUp
  with the local SketchUp Link command bridge enabled via -RubyStartup.
---

# Start and Stop SketchUp 2023

Starts, stops, restarts, or checks the status of local SketchUp 2023 (`C:\Program Files\SketchUp\SketchUp 2023\SketchUp.exe`).

## Usage

Run the helper script [control_su.ps1](./scripts/control_su.ps1) in PowerShell with the requested `-Action`:

- **Check status** (running process + bridge listener on `127.0.0.1:43125`):

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-su/scripts/control_su.ps1" -Action status
  ```

- **Start SketchUp**:

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-su/scripts/control_su.ps1" -Action start
  ```

  By default (when `-ModelPath` and `-ShowWelcome` are not specified), the script passes the user's default (hearted) template `.skp` file from `PrivatePreferences.json` (`DefaultTemplate23`) to bypass the Welcome Screen and runs [skip_welcome.rb](./scripts/skip_welcome.rb) via `-RubyStartup` to call `Sketchup.file_new`, opening a clean unsaved document in that template.

- **Start SketchUp and auto-start the local command bridge (`127.0.0.1:43125`) via `-RubyStartup`**:

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-su/scripts/control_su.ps1" -Action start -StartBridge
  ```

  This skips the Welcome Screen, opens a clean unsaved document in the user's default (hearted) template via [start_bridge.rb](./scripts/start_bridge.rb), calls `SketchupLink.start_bridge`, and waits until port `127.0.0.1:43125` is listening.

- **Start SketchUp with the local command bridge AND open the Panel Containers window (`http://127.0.0.1:43126/`)**:

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-su/scripts/control_su.ps1" -Action start -StartBridge -OpenPanelContainers
  ```

  Calls `SketchupLink.show_panel_containers_page` automatically right after startup. (Can also be used without `-StartBridge`.)

- **Important when running from an agent tool (`run_command`)**:
  Non-daemon tool commands terminate child processes when they exit. To keep SketchUp running after launch across subsequent commands, pass `-KeepAlive` and run the command with `IsDaemon: true` and `WaitMsBeforeAsync: 500` (fire-and-forget; do not wait or poll status afterward). By default, include `-StartBridge -OpenPanelContainers`:

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-su/scripts/control_su.ps1" -Action start -StartBridge -OpenPanelContainers -KeepAlive
  ```

  When you later run `-Action stop` in a normal command, SketchUp closes and the daemon task finishes cleanly.

- **Stop SketchUp (graceful first)**:

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-su/scripts/control_su.ps1" -Action stop
  ```

  Graceful stop sends `CloseMainWindow` and waits up to 8 seconds. If SketchUp stays open (for example, showing a "Save changes?" prompt), the script exits with a non-zero code instead of discarding unsaved work. Use `-Force` only when force-closing is acceptable or requested by the user:

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-su/scripts/control_su.ps1" -Action stop -Force
  ```

- **Restart SketchUp** (optionally with `-StartBridge`, `-KeepAlive`, and/or `-Force`):

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-su/scripts/control_su.ps1" -Action restart -StartBridge
  ```

## Optional Parameters

- `-SketchUpExe "<path>"` — defaults to `C:\Program Files\SketchUp\SketchUp 2023\SketchUp.exe`
- `-ModelPath "<path>"` — optional `.skp` model file to open on `start` / `restart`
- `-ShowWelcome` — omit `-RubyStartup` when `-StartBridge` is not set so SketchUp displays its Welcome Screen
- `-StartBridge` — launches SketchUp with `-RubyStartup` ([start_bridge.rb](./scripts/start_bridge.rb)) and waits for `127.0.0.1:43125` to listen
- `-OpenPanelContainers` — automatically opens the `Panel Containers` HtmlDialog (`SketchupLink.show_panel_containers_page`, `http://127.0.0.1:43126/`) after startup
- `-KeepAlive` — keeps the script alive until the launched SketchUp process exits (use with `IsDaemon: true` in agent tool runs)
- `-StopTimeoutSeconds <int>` — graceful shutdown timeout in seconds (default: `8`)
- `-StartTimeoutSeconds <int>` — wait timeout for the SketchUp window to appear (default: `15`)
- `-BridgeTimeoutSeconds <int>` — wait timeout for `127.0.0.1:43125` when `-StartBridge` is set (default: `20`)

## Validation

1. Confirm the script exits with code `0`.
2. Verify the printed status matches the requested action (`SketchUp started (PID ...)`, `bridge is LISTENING on 127.0.0.1:43125`, `SketchUp stopped.`, or current running PIDs).
3. If `-StartBridge` times out while SketchUp is waiting on the Welcome Screen, open a model (or re-run with `-ModelPath`).
