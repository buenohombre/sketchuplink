# SketchUp Ruby Bridge API Reference (`127.0.0.1:43125`)

The SketchUp plugin (`plugin/sketchup_link.rb`) exposes a local TCP server on `127.0.0.1:43125`.

## Wire Protocol

- **Transport**: TCP (`127.0.0.1:43125`), one request/response per connection.
- **Framing**: One newline-terminated (`\n`) UTF-8 JSON object per request (max 8 MB) and per response.
- **Session**:
  1. Send `{"command":"open_session"}` → returns `{"ok":true,"command":"open_session","session_token":"..."}`.
  2. Include `"session_token"` in every subsequent command.
  3. Send `{"command":"close_session","session_token":"..."}` when finished.
- **Automatic PostgreSQL Sync**: Every object created, updated, or deleted via the bridge is queued in `SyncQueue` (`plugin/su_link/sync_queue.rb`) and flushed to `POST http://127.0.0.1:43126/api/sketchup/changes` automatically (typically within ~200–500 ms).

## Commands

All commands except `open_session` require `"command"` and `"session_token"`.

| Command | Required keys | Optional keys | Description |
| :--- | :--- | :--- | :--- |
| `open_session` | `command` | — | Opens a bridge session and returns `session_token`. |
| `close_session` | `command`, `session_token` | — | Closes the session token. |
| `list_objects` | `command`, `session_token` | — | Lists all registered `PanelContainer` and `Panel` objects in the active model. |
| `get_object` | `command`, `session_token`, `id` | — | Returns a single `PanelContainer` or `Panel` by ID. |
| `get_selected_panel_container` | `command`, `session_token` | — | Returns the outermost `PanelContainer` of the current SketchUp selection with all its content. |
| `create_project_panel_container` | `command`, `session_token`, `project_id`, `project_name` | `name`, `container_id` | Creates an empty `PanelContainer` at model root (or inside `container_id`) and activates the project in the model. |
| `add_project_panel` | `command`, `session_token`, `project_id`, `container_id`, `width_mm`, `height_mm`, `thickness_mm` | — | Creates a panel inside a project's `PanelContainer` (50 mm to the right of existing panels) and returns the container snapshot. |
| `copy_project_panel_container` | `command`, `session_token`, `project_id`, `container_id` | `name` | Deep-copies a `PanelContainer` (with nested containers & panels) to the right of the original. |
| `add_panel` | `command`, `session_token`, `width_mm`, `height_mm`, `thickness_mm` | `x_mm`, `y_mm`, `z_mm`, `container_id` | Creates a panel at model root or inside `container_id` at explicit coordinates. |
| `add_panels_batch` | `command`, `session_token`, `panels` | — | Creates up to 1000 panels in one undo step (`panels`: array of `{width_mm, height_mm, thickness_mm, x_mm?, y_mm?, z_mm?, container_id?}`). |
| `add_panel_container` | `command`, `session_token` | `name`, `color`, `panel_ids`, `container_ids`, `container_id` | Creates a `PanelContainer` and wraps existing panels/containers into it while keeping their world placement. |
| `update_object` | `command`, `session_token`, `id`, `properties` | — | Updates a `Panel` (`x_mm`, `y_mm`, `z_mm`, `width_mm`, `height_mm`, `thickness_mm`, `faces`) or `PanelContainer` (`name`, `color`). |
| `rotate_panel` | `command`, `session_token`, `id`, `axis` | `angle_deg` | Rotates a panel in place around its center along parent container axis `x`, `y`, or `z` (`angle_deg` defaults to `90`). |
| `move_to_container` | `command`, `session_token`, `id`, `container_id` | — | Moves a panel or container into `container_id` (or `null` for model root), keeping world placement. |
| `delete_object` | `command`, `session_token`, `id` | — | Deletes a `PanelContainer` (with content) or `Panel` from the model and queues deletion for sync. |
| `select_object` | `command`, `session_token`, `id` | — | Selects a `PanelContainer`, `Panel`, `Drilling`, hole, `Cutout`, or shape in SketchUp, opening parent containers as needed. |
| `set_object_visibility` | `command`, `session_token`, `id` | `visible` | Shows (`true`), hides (`false`), or toggles (when omitted) a `PanelContainer` or `Panel`. |
| `load_project` | `command`, `session_token`, `project` | — | Loads a full project snapshot (`id`, `name`, `panel_containers`, `drillings`, `cutouts`) into SketchUp in one undo step. |
| `unload_project` | `command`, `session_token`, `project_id` | `project_name` | Removes a project's containers from SketchUp without deleting them from PostgreSQL. |
| `save_project` | `command`, `session_token`, `project_id`, `project_name`, `allow_empty` | — | Activates the project and returns snapshots of all its top-level containers. |
| `sync_panel_drillings` | `command`, `session_token`, `panel_id`, `drillings` | — | Synchronizes all `Drilling` objects on a panel and rebuilds its SketchUp geometry. |
| `sync_panel_cutouts` | `command`, `session_token`, `panel_id`, `cutouts` | — | Synchronizes all `Cutout` objects on a panel and rebuilds its SketchUp geometry. |
| `export_layout_drawing` | `command`, `session_token`, `document` | `output_path` | Renders a LayOut drawing document into a `.layout` file using SketchUp's LayOut Ruby API. |

## Face Numbers (`update_object` → `properties.faces`)

| Number | Code | Face |
| :---: | :---: | :--- |
| `1` | `Ш1` | Edge `-Y` (length) |
| `2` | `Ш2` | Edge `+Y` (length) |
| `3` | `В1` | Edge `-X` (width/height) |
| `4` | `В2` | Edge `+X` (width/height) |
| `5` | `Верх` | Top face `+Z` |
| `6` | `Низ` | Bottom face `-Z` |
