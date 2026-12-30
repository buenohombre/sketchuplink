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

## SketchUp Ruby & WebUI Guardrails

- **Never identify objects by geometry — always use explicit IDs (notify user if an exception seems needed):**
  - Do **not** determine which SketchUp/WebUI object an entity belongs to by inspecting geometry (coordinates, normals, planes, bounding boxes, or dimensions).
  - Every SketchUp entity that can be selected or addressed from the WebUI (`PanelContainer`, `Panel`, `Panel` outer faces `1..6`, `Drilling`, `Drilling` hole, `Cutout`, `Cutout` shape) must carry its exact WebUI ID in `AttributeDictionary(DICT_NAME, 'id')` (set on creation/build and updated on copy, e.g., `ObjectRegistry#sync_copied_panel_face_ids`).
  - Lookup and selection (`SelectObject`, `Panel#face_entities`, `SelectionNotifier`) must resolve strictly by `DICT_NAME / 'id'` on the entity itself or on its nearest parent group in `model.active_path`.
  - **Mandatory escalation:** if a situation arises where you believe you have to identify an object by geometry (even temporarily or as a fallback), **stop and inform the user** before implementing it.
- **SketchUp active edit context coordinates (`model.edit_transform`):** whenever building/mutating geometry or reading `group.transformation` while a group or its parent may be open for editing (`model.active_path&.last == group`), SketchUp returns coordinates and child transformations in **world space** instead of group-local space — close the edit context first (`EditContext.with_panel_closed` / `with_container_closed` / `exit_if_inside`) or explicitly convert via `model.edit_transform.inverse`.
- **Deploying Ruby plugin edits:** after modifying files under `plugin/`, copy them to SketchUp 2023 via `copy_plugin.ps1` and remind the user to restart SketchUp (or reload the plugin) for Ruby changes to take effect.
- **WebUI layout & selection invariants (`client/SketchupLink.WebUI`):**
  - Keep `.page` and `.message-dock` full-width (`width: 100%`) without a narrow `max-width` cap so widening the `Panel Containers` window stretches the layout and panel table.
  - In `.panel-table`, keep compact columns (`#`, dimensions, rotation, drilling, cutouts, visibility) shrink-to-fit (`width: 1%; white-space: nowrap;`) so extra horizontal space goes to the middle `Кромка` column, and keep `.edge-buttons` on a single line (`flex-wrap: nowrap`).
  - Guard SSE selection handlers (`applySketchupSelection`) from overwriting `selectedObjectId` with stale events while a newer `selectInSketchup` request is in flight.

## Furniture Creation Scripts Guardrails

When writing or updating scripts that generate furniture projects (e.g., under `scripts/create-*.ps1`):

- **Whole millimeters (integers) for all holes (присадка / drillings) and cutouts (вырезы):**
  - Every drilling coordinate and parameter (`u_mm`, `v_mm`, marking line `start_u_mm`, `start_v_mm`, `end_u_mm`, `end_v_mm`, `edge_offset_mm`, `start_offset_mm`, `end_offset_mm`, `step_mm`, `thickness_offset_mm`, `diameter_mm`, `depth_mm`) **must be a whole integer in millimeters** — never fractional values (such as `37.5`, `67.5`, `51.75`, `303.75`, `8.5`).
  - Every cutout coordinate, dimension, and radius (`u_mm`, `v_mm`, `width_u_mm`, `height_v_mm`, `radius_mm`, `corner_radius_mm`, `width_mm`, `depth_mm`, `offset_mm`, `end_offset_mm`, `edge_offset_mm`, `step_mm`) **must be a whole integer in millimeters**.
  - Panel dimensions and placement coordinates (`width_mm`, `height_mm`, `thickness_mm`, `x_mm`, `y_mm`, `z_mm`) must also be whole integer millimeters so mating cutouts and drillings align on integer coordinates. (Standard fractional edge-banding thicknesses such as `edge_mm = 0.4` are the only allowed exception.)
- **Avoid fractional division and preset rounding pitfalls:**
  - Never leave raw floating-point divisions or ratios (e.g., `height / 2` on odd dimensions like `75 / 2 = 37.5`, `span * 0.25`, `span * 0.21`, or `thickness_mm / 2` on odd sheet thicknesses like `15 mm`) in hole/cutout parameters. Use explicit integer splits (e.g., `37` + `38` for `75 mm`), explicit integer `thickness_offset_mm` on odd-thickness edge drillings, or even dimensions where exact symmetry is required.
  - **Beware of `even_row` / uniform-distribution server presets** (`grid_slots`, `edge_notch`, `inner_rect`, `inner_circle`, `symmetric_ends` with `count > 2`): the C# server computes `first + (last - first) * i / (n - 1)` in floating point (`Math.Round(..., 3)`). Only use `even_row` when `(last - first)` is evenly divisible by `(n - 1)`; otherwise compute explicit integer coordinates in the script (sharing the exact same integer positions with mating panels) and pass explicit `shapes` / `holes` with `preset = "custom"`.
  - **Compute shared/mirrored integer coordinates once:** for mating panels (e.g., leg ↔ beam/stretcher, box-joint tenons ↔ mortises), compute each integer offset or boundary array once and derive mirrored coordinates via subtraction (`$LengthMm - $offset`), never rounding independently on each part, so mating holes and slots align with `0 mm` error.
- **Enforce integers in script code:**
  - Type dimension and coordinate parameters as `[int]` and validate inside helper functions (e.g., `Assert-IntegerMm`) that every panel, cutout, and drilling coordinate/size is an exact integer before calling the API.
- **Prefer DB-first batch creation with UTF-8 JSON:**
  - Create the project (`POST /api/projects`), upsert all containers and panels in one batch (`POST /api/sketchup/changes`, checking `skipped.Count -eq 0`), then add cutouts and drillings with `sync_sketchup = $false`, and support an optional `-LoadToSketchup` switch (`POST /api/projects/{id}/load`).
  - In Windows PowerShell 5.1, always encode JSON request bodies with `[System.Text.Encoding]::UTF8.GetBytes($json)` so Cyrillic names are preserved.
