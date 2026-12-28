# Workspace Launch Instructions

When asked to launch the project, SketchUp, or `SketchupLink.Client`, always use the repository skills under `.agents/skills/` and follow these rules:

## Default Launch Behavior

- **Strict startup order — `SketchupLink.Client` MUST start BEFORE SketchUp 2023:** never launch `SketchupLink.Client` and SketchUp in parallel. `SketchupLink.Client` must be listening on `http://127.0.0.1:43126/` **before** SketchUp opens the `Panel Containers` (`HtmlDialog`) window, otherwise the Panels page fails to load.
- **Fire and forget — do not wait:** launch the daemon command with `IsDaemon: true` and `WaitMsBeforeAsync: 500`, immediately report what was launched, and stop. Do **not** poll ports, sleep, or run follow-up `-Action status` verification checks after launching.
- **SketchUp 2023:** always deploy the plugin first (`copy_plugin.ps1`) when starting SketchUp with the plugin, and always launch SketchUp with **both** the local command bridge and the **Panel Containers** window open (`-StartBridge -OpenPanelContainers -KeepAlive`).
- **`SketchupLink.Client`:** always launch in a visible PowerShell window (`control_client.ps1` default — do not use `-NoNewWindow` or `-WebOnly` unless explicitly requested). The script automatically starts PostgreSQL (`127.0.0.1:5434`) if needed and waits until `http://127.0.0.1:43126/` is listening before returning.

## Commands

1. **Launch everything in the required order (recommended — single daemon command, `IsDaemon: true`, `WaitMsBeforeAsync: 500`):**
   Deploys the plugin, starts `SketchupLink.Client` and waits for `127.0.0.1:43126`, then starts SketchUp 2023 with bridge and Panel Containers:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File "scripts/start-all.ps1" -KeepAlive
   ```

2. **Copy plugin to SketchUp 2023:**
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/copy-plugin-to-su/scripts/copy_plugin.ps1"
   ```

3. **Start `SketchupLink.Client` alone** (`IsDaemon: true`, `WaitMsBeforeAsync: 500`):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-client/scripts/control_client.ps1" -Action start -KeepAlive
   ```

4. **Start SketchUp 2023 alone (only when `SketchupLink.Client` is already listening on `127.0.0.1:43126`)** (`IsDaemon: true`, `WaitMsBeforeAsync: 500`):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-su/scripts/control_su.ps1" -Action start -StartBridge -OpenPanelContainers -KeepAlive
   ```

When launching everything at once: use `scripts/start-all.ps1 -KeepAlive` (or chain `copy_plugin.ps1`, `control_client.ps1 -Action start`, and `control_su.ps1 -Action start -StartBridge -OpenPanelContainers -KeepAlive` sequentially in one daemon command) so `SketchupLink.Client` is guaranteed to be listening before SketchUp starts, then immediately tell the user what was started without waiting or checking status.
