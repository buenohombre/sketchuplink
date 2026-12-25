---
name: start-stop-client
description: >-
  Use this skill when the user asks to start, stop, restart, or check the
  running status of SketchupLink.Client (the ASP.NET Core Minimal API, Vue
  WebUI server on http://127.0.0.1:43126, and interactive SU> console client),
  including automatically starting its PostgreSQL container when needed.
---

# Start and Stop SketchupLink.Client

Starts, stops, restarts, or checks the status of `SketchupLink.Client` (`http://127.0.0.1:43126/`) and its PostgreSQL dependency (`127.0.0.1:5434`).

## Usage

Run the helper script [control_client.ps1](./scripts/control_client.ps1) in PowerShell with the requested `-Action`:

- **Check status** (running client process, HTTP listener on `127.0.0.1:43126`, and PostgreSQL listener on `127.0.0.1:5434`):

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-client/scripts/control_client.ps1" -Action status
  ```

- **Start `SketchupLink.Client` in a visible PowerShell window** (default; ensures PostgreSQL is running, builds the client + Vue WebUI, opens a titled `SketchupLink.Client` console window with live logs and the interactive `SU> ` prompt, and waits until `http://127.0.0.1:43126/` is listening):

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-client/scripts/control_client.ps1" -Action start
  ```

- **Important when running from an agent tool (`run_command`)**:
  Non-daemon tool commands terminate child processes when they exit. To keep the `SketchupLink.Client` PowerShell window running across subsequent commands, pass `-KeepAlive` and run the command with `IsDaemon: true` and `WaitMsBeforeAsync: 500` (fire-and-forget; do not wait or poll status afterward):

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-client/scripts/control_client.ps1" -Action start -KeepAlive
  ```

  If you want to skip rebuilding (e.g., when nothing changed or Docker Desktop is stopped), add `-NoBuild`. When you later run `-Action stop` in a normal command (or close the PowerShell window / type `exit`), the daemon task finishes cleanly.

- **Start in headless web-only mode** (no separate window, no `SU> ` stdin prompt — run with `IsDaemon: true` when using `run_command`):

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-client/scripts/control_client.ps1" -Action start -NoNewWindow -WebOnly
  ```

- **Stop `SketchupLink.Client`**:

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-client/scripts/control_client.ps1" -Action stop
  ```

- **Restart `SketchupLink.Client`** (rebuilds by default; pass `-KeepAlive` with `IsDaemon: true` from agent tool calls):

  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-client/scripts/control_client.ps1" -Action restart -KeepAlive
  ```

## Optional Parameters

- `-ProjectPath "<path>"` — defaults to `<repo>\client\SketchupLink.Client\SketchupLink.Client.csproj`
- `-Port <int>` — HTTP port to check/wait for (default: `43126`)
- `-PostgresPort <int>` — PostgreSQL port to check before starting (default: `5434`)
- `-SkipPostgres` — do not automatically start PostgreSQL via `scripts/postgres.ps1 start`
- `-NoBuild` — skip `dotnet build` (and Vue WebUI Docker build) and pass `--no-build` directly
- `-WebOnly` — pass `-- --web-only` (web server + API only, without interactive `SU> ` console)
- `-NoNewWindow` — run `dotnet run` in the current shell instead of opening a separate PowerShell window
- `-NoExit` — keep the spawned PowerShell window open after `SketchupLink.Client` exits
- `-KeepAlive` — keep the script alive until the spawned PowerShell window exits (use with `IsDaemon: true` in agent tool runs)
- `-StartTimeoutSeconds <int>` — wait timeout for `127.0.0.1:43126` to start listening (default: `20`)
- `-StopTimeoutSeconds <int>` — wait timeout for shutdown before forcing (default: `8`)

## Validation

1. Confirm the script exits with code `0` (or prints the `LISTENING` line when running with `-KeepAlive` as a daemon).
2. Verify the printed status matches the requested action (`SketchupLink.Client started ... and is LISTENING on http://127.0.0.1:43126/`, `SketchupLink.Client stopped.`, or current running status).
3. Remember that `dotnet build` runs the `BuildVueWebUI` target via Docker (`node:22-alpine`); if Docker Desktop is not running, either start Docker Desktop or pass `-NoBuild` when binaries and `wwwroot` are already built.
