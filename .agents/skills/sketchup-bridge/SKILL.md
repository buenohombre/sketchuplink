---
name: sketchup-bridge
description: >-
  Use this skill whenever the user asks to interact with SketchUp 2023 directly
  via the local SketchUp Ruby Bridge API (127.0.0.1:43125) — including adding
  panels or PanelContainers to a project, inspecting or listing model objects,
  moving/resizing/rotating/coloring/deleting/selecting objects, toggling
  visibility, loading or unloading projects, or sending raw/batch JSON bridge
  commands.
---

# SketchUp Ruby Bridge API (`127.0.0.1:43125`)

Fast CLI wrapper for the SketchUp 2023 local Ruby command bridge (`127.0.0.1:43125`) via [bridge.ps1](./scripts/bridge.ps1). Handles `open_session` / `close_session`, UTF-8 JSON framing, project name-to-ID resolution (`http://127.0.0.1:43126/api/projects`), and automatic container creation or project loading when needed.

All changes applied via the bridge are automatically flushed by SketchUp's `SyncQueue` to PostgreSQL (`POST /api/sketchup/changes`).

> **Whole-millimeter rule:** Always pass whole integer millimeters for panel dimensions and coordinates (`-WidthMm`, `-HeightMm`, `-ThicknessMm`, `-XMm`, `-YMm`, `-ZMm`). Standard fractional edge-banding thicknesses (e.g., `edge_mm: 0.4` in `faces`) are the only allowed exception.

## Quick Commands

Run [bridge.ps1](./scripts/bridge.ps1) with `-Action`:

- **Check bridge & client status + projects summary:**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action status
  ```

- **List projects stored in PostgreSQL:**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action projects
  ```

- **List objects currently in SketchUp:**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action list
  ```

- **Add a panel to a project (by project name or ID):**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action add-panel -Project "test" -WidthMm 600 -HeightMm 400 -ThicknessMm 18
  ```
  - Defaults to `600 × 400 × 18` mm if sizes are omitted.
  - If `-ContainerId` is omitted: uses an already-loaded container of the project in SketchUp; if the project has containers in PostgreSQL that aren't loaded yet, loads the project first; if the project is empty, creates a top-level `PanelContainer` automatically (using `-Name` if provided).
  - Pass `-XMm`, `-YMm`, `-ZMm` to place the panel at exact container-local coordinates in the same session.
  - Omit `-Project` / `-ProjectId` to call `add_panel` directly at the model root (or inside `-ContainerId`).

- **Create a `PanelContainer` in a project (top-level or nested via `-ParentId`):**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action add-container -Project "test" -Name "Корпус"
  ```

- **Update a panel or container** (dimensions, position, name, color, or arbitrary JSON properties such as `faces` edge banding via stdin or `-PropertiesJson`):
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action update -Id "panel-..." -WidthMm 800 -XMm 100 -YMm 0 -ZMm 0
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action update -Id "panel-container-..." -Name "Столешница" -Color "#D99B52"
  '{"faces":[{"number":1,"edge_mm":2},{"number":2,"edge_mm":0.4}]}' | powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action update -Id "panel-..." -Stdin
  ```

- **Rotate a panel in place (`-Axis x|y|z`, default `-AngleDeg 90`):**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action rotate -Id "panel-..." -Axis x -AngleDeg 90
  ```

- **Move object to another container (omit `-ContainerId` to move to model root):**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action move-to-container -Id "panel-..." -ContainerId "panel-container-..."
  ```

- **Deep-copy a container within a project:**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action copy-container -Project "test" -ContainerId "panel-container-..." -Name "Секция 2"
  ```

- **Select, toggle visibility, inspect, or delete an object:**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action select -Id "panel-..."
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action visibility -Id "panel-..." -Visible $false
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action get -Id "panel-..."
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action selected
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action delete -Id "panel-..."
  ```

- **Load or unload a project in SketchUp:**
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action load-project -Project "test"
  powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action unload-project -Project "test"
  ```

- **Run any raw bridge command** (auto-injects `session_token`; pipe JSON params via `-Stdin` to avoid Windows PowerShell `powershell -File` quote-stripping):
  ```powershell
  '{"panels":[{"width_mm":500,"height_mm":300,"thickness_mm":18,"x_mm":0,"y_mm":0,"z_mm":0}]}' | powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action raw -Command "add_panels_batch" -Stdin
  ```

- **Run a batch of commands inside one session** (pipe JSON array with `-Stdin`, or pass `-BatchFile <path>`):
  ```powershell
  '[{"command":"list_objects"},{"command":"get_selected_panel_container"}]' | powershell -NoProfile -ExecutionPolicy Bypass -File ".agents/skills/sketchup-bridge/scripts/bridge.ps1" -Action batch -Stdin
  ```

## Full Protocol & Command Reference

See [commands.md](./references/commands.md) for the complete list of all 23 Ruby bridge commands, required/optional keys, and face numbering (`1..6`).

## Troubleshooting & Validation

1. If connection to `127.0.0.1:43125` times out or is refused, SketchUp 2023 is not running with the bridge enabled — use the `start-stop-su` skill (and `start-stop-client` if `127.0.0.1:43126` is down).
2. Confirm the script exits with code `0` and prints JSON with `"ok": true` (or the requested status/project payload).
3. If immediately reading back the project from `http://127.0.0.1:43126/api/projects/{id}` right after a bridge write, pass `-SyncWaitMs 500` so SketchUp's `SyncQueue` finishes flushing to PostgreSQL first.
