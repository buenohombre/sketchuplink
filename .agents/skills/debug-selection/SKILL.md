---
name: debug-selection
description: >-
  Use this skill when diagnosing or fixing selection issues in SketchUp (SU) or
  the Panel Containers WebUI — including objects not highlighting, selection
  resetting or jumping back, edge-face cycling (Ш1 → Ш2 → В1 → В2) breaking,
  world vs. local coordinate mismatches (`active_path` / `edit_transform`),
  drilling/cutout/hole/shape selection not syncing, or SketchUp ↔ WebUI
  selection desynchronization.
---

# Debug Selection (SketchUp ↔ Panel Containers)

Runbook for isolating and fixing selection bugs across the full bidirectional pipeline between **Panel Containers** (`client/SketchupLink.WebUI`), **SketchupLink.Client** (`http://127.0.0.1:43126`), and the **SketchUp Ruby plugin** (`plugin/`).

> **Strict rule — never identify objects by geometry:**
> Every selectable SketchUp entity (or its enclosing parent group) must be resolved strictly by its `AttributeDictionary(DICT_NAME, 'id')` attribute — never by coordinates, normals, planes, or dimensions. If a fix ever appears to require identifying an object by geometry, **stop and inform the user first**.

## 1. Selection Pipeline & ID Formats

### Supported Selection ID Formats

Every WebUI-selectable SketchUp entity carries its exact WebUI selection ID in `AttributeDictionary(DICT_NAME, 'id')` (set at geometry build time). Selection is **never** resolved by geometric coordinates — always by the entity's own `id` attribute or the nearest parent group's `id` in `model.active_path`.

| Target | ID format (`DICT_NAME / 'id'`) | SketchUp entity | WebUI DOM / handler |
| :--- | :--- | :--- | :--- |
| PanelContainer | `panel-container-<hex>` | Group (`type = 'PanelContainer'`) | `ContainerNode.vue` (`:data-object-id="container.id"`) |
| Panel | `panel-<hex>` | Group (`type = 'Panel'`) | `ContainerNode.vue` (`:data-object-id="panel.id"`) |
| Panel face (1–6) | `<panel_id>:face:<1-6>` | `Sketchup::Face` inside panel (`face_number = 1..6`) | `ContainerNode.vue` (`selectedEdgeFace`, `cycleSelectEdgeFace`) |
| Drilling | `drilling-<hex>` | Child markup group (`drilling_id`) | `PanelDrillings.vue` (`:data-object-id="drilling.id"`) |
| Drilling hole | `<drilling_id>:hole:<idx>` | Nested markup group (`drilling_id`, `hole_index`, `hole_id`) | `PanelDrillings.vue` (`holeSelectionId`) |
| Cutout | `cutout-<hex>` | Child markup group (`cutout_id`) | `PanelCutouts.vue` (`:data-object-id="cutout.id"`) |
| Cutout shape | `<cutout_id>:shape:<idx>` | Nested markup group (`cutout_id`, `shape_index`, `shape_id`) | `PanelCutouts.vue` (`shapeSelectionId`) |

### Two Directions

1. **WebUI → SketchUp:**
   - `App.vue#selectInSketchup(id)` sets `selectedObjectId` + `selecting` → `POST /api/sketchup/select`
   - `SketchupEventEndpoints.cs` → `ProjectService.SelectInSketchupAsync` → `SelectObjectCommand`
   - `plugin/su_link/commands/select_object.rb` resolves the ID, calls `EditContext.safe_set_active_path`, clears and populates `model.selection`.
2. **SketchUp → WebUI:**
   - `plugin/su_link/observers.rb` (`SelectionObserver`) → `SelectionNotifier.schedule` (50 ms debounce)
   - `plugin/su_link/selection_notifier.rb` inspects `model.selection` and `model.active_path`, deduplicates against `@last_payload`, and posts `POST /api/sketchup/selection` on a background worker thread.
   - `SketchupSelectionService.cs` pushes the update over SSE `GET /api/sketchup/selection/stream` (`event: selection`).
   - `App.vue#applySketchupSelection` switches project if needed, expands ancestor containers / panel subtrees (`panelExpanded`, `openDrillingHoles`, `openCutoutShapes`), sets `selectedObjectId`, and scrolls `[data-object-id="..."]` into view.

## 2. Quick Live Checks (While Client & SU Are Running)

Inspect what SketchUp last reported to the server and test programmatic selection directly:

```powershell
# 1. Check current selection stored in SketchupLink.Client (what SSE broadcasts)
Invoke-RestMethod -Uri "http://127.0.0.1:43126/api/sketchup/selection"

# 2. Test selecting a specific object / face / drilling / cutout in SketchUp
$body = @{ id = "<object-or-face-id>" } | ConvertTo-Json
Invoke-RestMethod -Method POST -Uri "http://127.0.0.1:43126/api/sketchup/select" -ContentType "application/json" -Body $body

# 3. Wait ~150 ms and re-read what SelectionNotifier reported back
Start-Sleep -Milliseconds 150
Invoke-RestMethod -Uri "http://127.0.0.1:43126/api/sketchup/selection"
```

Compare step 2 (`id` sent) against step 3 (`object_id` reported back):
- If step 2 throws `400`/`503`: the bug is on the **WebUI → SU** path (`SelectObject`, bridge, or `ObjectRegistry`).
- If step 2 succeeds (`204`) but step 3 returns a different ID (e.g., `panel-<hex>` instead of `panel-<hex>:face:1`, or `null`): the bug is in **`SelectObject` fallback**, **`SelectionNotifier`**, or a **missing/stale `DICT_NAME / 'id'` attribute** on the SketchUp entity.
- If step 3 returns the right ID but WebUI does not highlight/expand it: the bug is in **`App.vue#applySketchupSelection`** or the Vue component template.

## 3. World vs. Local Coordinates in SketchUp

Even though selection itself uses `DICT_NAME / 'id'` (never geometry), **coordinate-space mismatches** still occur whenever geometry is built/tagged or `group.transformation` is read while a group is open for editing. Bugs often hide on flat panels at `(0, 0, 0)` because `edit_transform == IDENTITY` (world == local).

### Coordinate Spaces in SketchupLink
- **Panel-local space (`PanelFace` / `Panel#face_plane_spec`):** geometry is built in `[0..width_mm]` (`X`), `[0..height_mm]` (`Y`), `[0..thickness_mm]` (`Z`):
  - `1: Ш1` (`y = 0`, normal `-Y`), `2: Ш2` (`y = height`, normal `+Y`)
  - `3: В1` (`x = 0`, normal `-X`), `4: В2` (`x = width`, normal `+X`)
  - `5: Верх` (`z = thickness`, normal `+Z`), `6: Низ` (`z = 0`, normal `-Z`)
- **Container-relative space:** each `Panel` / nested `PanelContainer` stores `group.transformation` relative to its direct parent container (`BaseObject#world_transformation` multiplies down from the root container).
- **World space (`model.edit_transform`):** cumulative transform from the currently open editing context (`model.active_path.last`) to the model root.

### The Active Edit Context Coordinate Trap
In SketchUp's Ruby API, the coordinate space returned by `group.entities` **changes dynamically** depending on `model.active_path`:

| `model.active_path` state | `vertex.position`, `face.normal`, `face.plane` inside `panel_group.entities` | What to do during geometry build/mutation |
| :--- | :--- | :--- |
| `nil`, ancestor container, or deeper subgroup (`active_path&.last != panel_group`) | **Panel-local coordinates** | Safe for local geometry creation and face tagging. |
| Inside panel (`model.active_path&.last == panel_group`) | **World coordinates** (transformed by `model.edit_transform`) | Close the edit context first (`EditContext.exit_if_inside` / `with_panel_closed`), or convert back via `model.edit_transform.inverse` if reading coordinates while open. Never use geometry to identify objects for selection. |

Additional coordinate pitfalls to check:
- **`child_group.transformation` when parent is open:** when `model.active_path&.last == parent_group`, SketchUp returns direct children's `.transformation` in **world coordinates** rather than parent-local coordinates. Close the edit context (`EditContext.with_panel_closed` / `EditContext.with_container_closed`) before reading/writing `group.transformation` or rebuilding geometry.
- **Two-step click failure signature:** if click 1 works (while `active_path` was outside the group), then 50 ms later `SelectionNotifier` resets it or click 2 fails, check whether any code is still relying on geometry/coordinates instead of `DICT_NAME / 'id'` — if so, replace it with ID-based lookup (and inform the user if geometric matching ever seems unavoidable).

## 4. Common Failure Modes & Where to Check

### A. Edge-face selection resets or won't cycle (`Ш1 → Ш2 → В1 → В2`)
- **Missing face `id` attribute (e.g. old `.skp` model before reload or copied panel):** `Panel#face_entities` and `SelectionNotifier` match faces strictly by `DICT_NAME / 'id' == "<panel_id>:face:<1..6>"` (written by `Panel#tag_panel_faces` during `build_geometry` and updated by `ObjectRegistry#sync_copied_panel_face_ids` on copy). If a model was loaded/saved before face tagging existed, reload the project into SketchUp so `build_geometry` tags all faces.
- **Missing outer face due to cutouts:** If cutouts removed 100% of an edge face, `panel.face_entities(face_number, model)` returns `[]` and `SelectObject` falls back to selecting `panel_group`, causing `SelectionNotifier` to report `panel.id`.
- **Non-tagged interior face or multiple faces selected:** Clicking an interior cutout/bore wall (no `id`) or selecting two different canonical faces falls back to the parent `Panel` group in `model.active_path`.

### B. Selection flickers or reverts on rapid clicks
- **Stale SSE event race:** `SelectionNotifier` debounces for `50 ms` and posts asynchronously. While a newer `selectInSketchup` call is in flight (`selecting.value`), `App.vue#applySketchupSelection` must ignore stale SSE events (`if (selecting.value && objectId !== selecting.value) return`).
- **`@last_payload` deduplication:** `SelectionNotifier` skips posting when `payload == @last_payload`. If the WebUI state diverges locally while SketchUp's selection did not change, no new SSE event will fire until SketchUp's selection changes.

### C. Clicking in SketchUp does not highlight/expand in Panel Containers
- **Observer/bridge attachment:** Verify `SketchupLink.attach_model` attached `SelectionObserver` to `model.selection`, and check SketchUp Ruby Console for `SketchUp Link: could not send selection update` or `SelectionObserver failed`.
- **Missing attributes on entities / markup groups:** `SelectionNotifier#resolve_entity` reads `DICT_NAME / 'id'` on the selected entity (ignoring `axes_helper == true` so helper axes resolve to their parent drilling/cutout via `active_path`), with legacy fallback to `hole_id`, `shape_id`, `drilling_id`, `cutout_id`. If the selected entity has no `id`, `SelectionNotifier` walks up `model.active_path` to the nearest parent group with an `id`.
- **WebUI regex / tree lookup:** In `App.vue#applySketchupSelection`, check the ID regexes (`:face:([1-6])`, `:hole:(\d+)`, `:shape:(\d+)`), `findAncestorContainerIds`, `panelExpanded[panelId]` (`'drillings'` vs `'cutouts'`), `openDrillingHoles` / `openCutoutShapes`, and that the rendered element has matching `:data-object-id` and `:class="{ current: ... }"`.

### D. Selection resets after editing a panel, drilling, or cutout
- **SketchUp edit context restoration:** Geometry rebuilds call `EditContext.with_panel_closed` (`plugin/su_link/edit_context.rb`). Check `capture_snapshot` and `restore_panel_context` if a drilling/cutout/face context should be preserved after rebuild.
- **WebUI state preservation:** Check `App.vue#applyProjectUpdate` and `isSelectionWithinPanel(project, objectId, panelId)` — if a new selection ID pattern is not recognized there, `selectedObjectId` falls back to `fallbackObjectId`.

### E. Fix appears ignored
- **Ruby plugin:** Deploy via `copy-plugin-to-su` (`copy_plugin.ps1`) and restart SketchUp 2023 (or reload the plugin).
- **Vue WebUI:** Rebuild and sync `wwwroot` into the running `SketchupLink.Client` via the `build-webui` skill, then press `F5` in **Panel Containers**.

## 5. Verification

1. Test on both **origin-aligned** and **rotated/translated** panels (including panels inside nested containers and panels with applied cutouts/drillings).
2. Verify **WebUI → SU**: click container, panel, edge-preview cycle (`Ш1 → Ш2 → В1 → В2 → Ш1`), drilling, hole, cutout, and shape; confirm SketchUp opens the right edit context, selects the expected entity, and stays selected after 200+ ms.
3. Verify **SU → WebUI**: click groups and panel faces directly in SketchUp; confirm **Panel Containers** expands ancestors/subtrees, highlights the exact item, and scrolls to it.
