# Workspace Launch Instructions

When asked to launch the project, SketchUp, or `SketchupLink.Client`, always use the repository skills under `.agents/skills/` and follow these rules:

## Default Launch Behavior

- **Fire and forget — do not wait:** launch the daemon commands with `IsDaemon: true` and `WaitMsBeforeAsync: 500`, immediately report what was launched, and stop. Do **not** poll ports, sleep, or run follow-up `-Action status` verification checks after launching.
- **SketchUp 2023:** always deploy the plugin first (`copy_plugin.ps1`) when starting SketchUp with the plugin, and always launch SketchUp with **both** the local command bridge and the **Panel Containers** window open (`-StartBridge -OpenPanelContainers -KeepAlive`).
- **`SketchupLink.Client`:** always launch in a visible PowerShell window (`control_client.ps1` default — do not use `-NoNewWindow` or `-WebOnly` unless explicitly requested). The script automatically starts PostgreSQL (`127.0.0.1:5434`) if needed.

## Commands

1. **Copy plugin to SketchUp 2023:**
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/copy-plugin-to-su/scripts/copy_plugin.ps1"
   ```

2. **Start `SketchupLink.Client`** (`IsDaemon: true`, `WaitMsBeforeAsync: 500`):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-client/scripts/control_client.ps1" -Action start -KeepAlive
   ```

3. **Start SketchUp 2023 with bridge and Panel Containers** (`IsDaemon: true`, `WaitMsBeforeAsync: 500`):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/start-stop-su/scripts/control_su.ps1" -Action start -StartBridge -OpenPanelContainers -KeepAlive
   ```

When launching everything at once: copy the plugin first (or run `copy_plugin.ps1` and `control_client.ps1` in parallel), then start SketchUp, then immediately tell the user what was started without waiting or checking status.
