# SketchUp Link

A SketchUp Ruby plugin with a localhost command bridge, an ASP.NET Core Minimal
API server, a Vue.js web UI, and a .NET 10 console client (C# 14). Projects —
named trees of `PanelContainer`s with their panels, edge banding, and drilling
layouts (присадка) — are stored in PostgreSQL (EF Core 10), which runs in a
podman container in WSL, and can be loaded into and synced back from SketchUp.

## Architecture

```text
SketchUp model (.skp)                    C# server (127.0.0.1:43126)          PostgreSQL (WSL podman)
┌──────────────────────────┐  TCP bridge  ┌──────────────────────────┐ EF Core ┌───────────────────┐
│ groups + AttributeDict.  │◄────────────►│ ProjectService           │◄───────►│ projects          │
│ 'SketchupLink' (truth)   │ :43125       │ ProjectStore             │         │ └ panel_containers│
│ 'SketchupLinkDrillings'  │              │ (DynamicData SourceCache)│         │   └ panels        │
│        ▲                 │              │ SyncStatus / Selection   │         │     └ drillings   │
│ Ruby Panel / PanelFace / │  HTTP events │ /api/projects            │         └───────────────────┘
│ PanelContainer / Drilling│─────────────►│ /api/sketchup/changes    │          127.0.0.1:5434
│ SyncQueue & Selection    │              │ /api/sketchup/selection  │
└──────────────────────────┘              └──────────────────────────┘
```

Responsibilities are split:

- **The SketchUp model and its AttributeDictionaries are the plugin's storage inside
  the `.skp` file.** `Panel`, `PanelFace`, `PanelContainer`, and `Drilling` are Ruby
  wrappers (Data Mapper) for working with them in memory; they can always be rebuilt
  from the model.
- **PostgreSQL stores projects**: a project consists of `PanelContainer`s; a
  `PanelContainer` contains panels and nested `PanelContainer`s (any depth); each
  panel can have `Drilling` layouts stored in a separate table referencing `panel_id`.
  The container name avoids confusion with SketchUp groups: every `Panel` and
  `PanelContainer` *is* a SketchUp group. PostgreSQL is the source of truth for the
  C# server and is accessed only through EF Core LINQ (no raw SQL).
- **`ProjectStore` (DynamicData)** is the server's in-memory, observable view of
  PostgreSQL. It is loaded once at startup and updated write-through, only after the
  database operation succeeds.

### Ruby plugin

**State in the AttributeDictionaries.** Every group created by the plugin carries the
`SketchupLink` dictionary; drilling definitions live in the separate model-level
`SketchupLinkDrillings` dictionary:

| Entity / Group        | Dictionary              | Attributes                                                                                  |
|-----------------------|-------------------------|---------------------------------------------------------------------------------------------|
| Panel                 | `SketchupLink`          | `id`, `type`, `width_mm`, `height_mm`, `thickness_mm`, `faces` (JSON), `container_id`       |
| PanelContainer        | `SketchupLink`          | `id`, `type`, `name`, `color`, `container_id` (parent), `project_id` (top level only)       |
| Drilling markup group | `SketchupLink`          | `markup` (`true`), `drilling_id`                                                            |
| Hole markup group     | `SketchupLink`          | `markup` (`true`), `drilling_id`, `hole_index`, `hole_id` (`<drilling_id>:hole:<index>`)    |
| Model                 | `SketchupLink`          | `project_id`, `project_name` (the active project)                                           |
| Model                 | `SketchupLinkDrillings` | `<drilling_id>` → JSON (`id`, `panel_id`, `name`, `face_number`, `preset`, `applied`, `position`, `line`, `holes`) |

A child is a SketchUp group inside its container's group, so every `transformation`
is relative to the parent container (to the model for a top-level container). Nested
containers belong to the project of their outermost container. Moving an object to
another container (`move_to_container`) recreates its group there with the same world
placement, because SketchUp cannot move a group between contexts.

**Unified 6-face panel model and edge banding (`objects/panel_face.rb`, `objects/panel.rb`).**
Every `Panel` exposes six canonical numbered faces (`1..6`) used by both edge banding
and drillings:

| Face # | Code   | Kind  | Normal | Local 2D axes `(u, v)`        | Max depth | Edge banding (`edge_mm`) |
|--------|--------|-------|--------|-------------------------------|-----------|--------------------------|
| `1`    | `Ш1`   | edge  | `-Y`   | `u = X (0..W)`, `v = Z (0..T)` | `H`      | `0.1..50` mm (optional)  |
| `2`    | `Ш2`   | edge  | `+Y`   | `u = X (0..W)`, `v = Z (0..T)` | `H`      | `0.1..50` mm (optional)  |
| `3`    | `В1`   | edge  | `-X`   | `u = Y (0..H)`, `v = Z (0..T)` | `W`      | `0.1..50` mm (optional)  |
| `4`    | `В2`   | edge  | `+X`   | `u = Y (0..H)`, `v = Z (0..T)` | `W`      | `0.1..50` mm (optional)  |
| `5`    | `Верх` | face  | `+Z`   | `u = X (0..W)`, `v = Y (0..H)` | `T`      | —                        |
| `6`    | `Низ`  | face  | `-Z`   | `u = X (0..W)`, `v = Y (0..H)` | `T`      | —                        |

**Geometry and Transformation.** Panel geometry is always built from the local origin
`[0, 0, 0]` as the finished box `[0, width] × [0, height] × [0, thickness]`; the
position is the group transformation. Edge banding strips are inset flush inside the
outer box so furniture joints never shift when banding is toggled, and colored by
thickness (`≤ 0.6 mm` sky blue, `≤ 1.2 mm` amber, `> 1.2 mm` rose-red). All faces are
oriented with outward normals. The user can move and rotate panels with standard
SketchUp tools or rotate them in place by 90° (`rotate_panel`) around the parent's X,
Y, or Z axis; `x_mm`/`y_mm`/`z_mm` are read from `group.transformation.origin`.
Changing dimensions, edge banding, or drillings rebuilds geometry inside the same
group, preserving its transformation and attributes.

**Drillings / Присадка (`objects/drilling.rb`, `objects/panel.rb`).**
Each `Drilling` references a `panel_id` and a `face_number` (`1..6`), and stores a
marking line (`start_u_mm`, `start_v_mm` → `end_u_mm`, `end_v_mm`) plus functional
holes (`u_mm`, `v_mm`, `diameter_mm`, `depth_mm`, `kind`). Inside the panel's SketchUp
group:

- Non-destructive markup is drawn slightly proud of the face (`0.2 mm`): one child
  group per `Drilling` (marking line with end ticks) containing one child group per
  hole (construction point for snapping, crosshair, and diameter circle). Each
  drilling group and individual hole group can be selected in SketchUp and synced
  with the WebUI tree.
- When `applied` is `true`, real 3D cylindrical holes are cut into the panel solid
  via `pushpull` (colored with a darkened bore shade). Flat-face holes (`5`, `6`) are
  cut before edge holes (`1..4`) so intersecting edge bores (such as Hettich Rastex 15
  Ø8×34 meeting a Ø15×13 cam pocket) terminate cleanly at the pocket wall.

**Safe edit context (`edit_context.rb`).** Calling `entities.clear!` or `erase!` on a
group inside `model.active_path` (for example, while a drilling or hole markup group
is open for editing) crashes or freezes SketchUp. `EditContext` exits `active_path`
above target groups before destructive/rebuilding operations (`update_object`,
`rotate_panel`, `sync_panel_drillings`, `load_project`, `unload_project`,
`set_object_visibility`, `reparent`, `delete`) and restores the active drilling/hole
or panel selection afterward.

**Restoring objects.** When the plugin loads and on `AppObserver#onOpenModel` /
`onNewModel`, `ObjectRegistry#reload_from_model` loads drillings from
`SketchupLinkDrillings` and scans `model.entities` recursively for groups with `type`
`Panel` or `PanelContainer` (skipping `markup: true` groups) without recreating
geometry. Entity IDs are not stable between sessions, so objects are found by the
`id` attribute.

**Observers (`observers.rb`)**:

- `EntitiesObserver#onElementModified` (on `model.entities` and every
  `PanelContainer`'s entities): a group was moved, rotated, scaled, or edited → its ID
  is queued as changed.
- `EntitiesObserver#onElementRemoved`: the user deleted a group → the object (and the
  content of a `PanelContainer`, plus its drillings) is removed from the registry and
  queued as deleted.
- `EntitiesObserver#onElementAdded`: the user copied a group → the copy gets a new
  `id` and is registered and queued.
- `ModelObserver#onTransactionCommit`: flushes the sync queue. `onTransactionAbort`:
  drops pending IDs.
- `ModelObserver#onTransactionUndo` / `onTransactionRedo`: rebuilds the registry from
  restored groups and attributes; disappeared objects are queued as deleted, restored
  ones as changed.
- `SelectionObserver`: notifies `SelectionNotifier` (`selection_notifier.rb`), which
  debounces bursts (50 ms) and posts the selected `PanelContainer`, `Panel`,
  `Drilling`, or individual hole (`<drilling_id>:hole:<index>`) on a worker thread to
  `POST /api/sketchup/selection`.

**Sync queue (`sync_queue.rb`)** sends changes to `POST /api/sketchup/changes` in two
stages (the SketchUp API may only be called on the main thread):

1. *Main thread.* Observers and commands record IDs (`changed` / `deleted`). On
   commit (also after every bridge command and by a 0.5 s fallback timer) the IDs
   become plain data records (`PanelContainer` with project, parent, name, color, and
   transformation; `Panel` with container, sizes, faces, position, and transformation;
   or deletion). Unchanged objects and objects outside any project are skipped.
2. *Worker thread.* Drains the queue, coalesces records per object (newest wins), and
   sends them in one request. If the server is unreachable the batch is kept and
   retried (1, 2, 5, 10 s), merged with newer changes; errors are logged once.

The server applies each batch incrementally in one transaction: `PanelContainer`s
(parents before children) and panels are upserted, then deletions run (cascading to
nested containers, panels, and drillings). Objects with unknown project/parent or
cyclic moves are skipped and returned in `skipped`.

**Adaptive bridge polling (`sketchup_link.rb`).** The localhost TCP bridge
(`127.0.0.1:43125`) polls the request queue every `50 ms` when idle and switches to
`0 ms` hot polling for `0.5 s` after any command, keeping multi-command sequences fast
with minimal idle overhead.

**Projects (`project_sync.rb`)**:

- The model remembers its *active project* (`SketchupLink/project_id`), set by
  **Загрузить**, **Сохранить**, and **Добавить контейнер**. Each top-level
  `PanelContainer` remembers its `project_id`; containers of different projects can
  coexist in one model.
- **Сохранить** (`commands/save_project.rb`) makes the project active and replaces it
  in PostgreSQL with the model's container trees (missing objects are deleted). It is
  refused when the model has no containers of a non-empty project, preventing an
  unrelated model from wiping a saved project.
- **Загрузить** (`commands/load_project.rb`) creates the whole `PanelContainer` tree,
  panels, edge banding, and drillings in one undo step with saved IDs and
  transformations. Existing objects with the same IDs are replaced without queuing a
  deletion.
- **Выгрузить** (`commands/unload_project.rb`) removes a project's containers and
  panels from the active SketchUp model without notifying the server, leaving the
  project intact in PostgreSQL.
- **Sync & selection indicators.** The server broadcasts sync status
  (`SyncStatusService`) over `/api/sketchup/sync-status/stream` and live selection
  (`SketchupSelectionService`) over `/api/sketchup/selection/stream` using Server-Sent
  Events.

Ruby files under `plugin/`:

- `sketchup_link.rb`: menu, adaptive TCP bridge, command map, model/observer wiring.
- `su_link/edit_context.rb`: safe exit/restore of `model.active_path` around rebuilds and deletions.
- `su_link/object_registry.rb`: in-memory index of panels, containers, and drillings; reload and delete helpers.
- `su_link/objects/base_object.rb`: shared base class and `SketchupLink` dictionary name.
- `su_link/objects/panel_face.rb`: canonical 6 numbered faces (`1..6`), 2D-to-3D face coordinates, edge validation.
- `su_link/objects/panel.rb`: panel geometry, inset edge banding, 3D hole cutting, drilling/hole markup, 90° rotation.
- `su_link/objects/drilling.rb`: `Drilling` model and `SketchupLinkDrillings` persistence.
- `su_link/objects/panel_container.rb`, `su_link/objects/panel_color.rb`: container group wrapper (with origin construction point so empty containers survive) and colors.
- `su_link/observers.rb`: `AppObserver`, `ModelObserver`, `EntitiesObserver`, `SelectionObserver`.
- `su_link/sync_queue.rb`: main-thread snapshotter and worker-thread HTTP sync queue.
- `su_link/selection_notifier.rb`: debounced worker thread reporting selection to the C# server.
- `su_link/project_sync.rb`: active project tracking and container snapshots.
- `su_link/layout_exporter.rb`: native SketchUp LayOut (`.layout`) generator (A4 landscape summary specification + 3D model viewport + per-unique-panel drilling maps with unfolded edge strips, edge banding colors, and hole coordinates table).
- `su_link/commands/`: one handler per protocol command (`open_session`, `close_session`,
  `add_panel`, `add_panels_batch`, `add_panel_container`, `move_to_container`,
  `list_objects`, `get_object`, `update_object`, `delete_object`,
  `get_selected_panel_container`, `load_project`, `unload_project`, `save_project`,
  `create_project_panel_container`, `add_project_panel`, `select_object`,
  `set_object_visibility`, `copy_project_panel_container`, `rotate_panel`,
  `sync_panel_drillings`, `export_layout_drawing`).

New object types inherit from `SketchupLink::BaseObject`, write their state in
`save_attributes(group)`, and need an import branch in `ObjectRegistry#import_entity`.

### C# server

- `Data/Model/ProjectEntity.cs`, `PanelContainerEntity.cs`, `PanelEntity.cs`,
  `DrillingEntity.cs`: EF Core entities stored in PostgreSQL.
- `Data/SketchupLinkDbContext.cs`: `DbContext` with snake_case naming
  (`EFCore.NamingConventions`) and `jsonb` columns for `faces_json` and `holes_json`.
- `Data/Migrations/`: EF Core migrations, applied automatically at startup
  (`Database.MigrateAsync`).
- `Model/SketchupObjects/`: shared `SketchUpObject` base type with `Panel`,
  `PanelContainer`, `PanelFace`, and `Drilling` models (`object_type` polymorphic JSON).
- `Model/BridgeResponses/`: typed response records for bridge commands.
- `BridgeCommands/`: command classes implementing bridge operations (each exposes
  `ExecuteAsync(session)`).
- `Services/ProjectRepository.cs`: EF Core LINQ only. Loads projects with split
  queries and builds container trees in memory. Handles tree upserts, snapshot
  replacement, sync-queue batches, panel face updates, and drilling CRUD/apply.
- `Services/ProjectStore.cs`: `SourceCache<ProjectResponse, string>` of immutable
  snapshots with a derived summary cache; initialized by `ProjectStoreInitializer`.
- `Services/ProjectService.cs`: reads from `ProjectStore`, serializes writes to
  PostgreSQL first, then refreshes affected projects in the store and coordinates
  bridge calls to SketchUp.
- `Services/DrillingPatternGenerator.cs`: generates functional marking lines and holes
  for **Hettich Rastex 15** (`rastex15_cam`, `rastex15_edge`, `rastex15_bolt`),
  **wooden dowels / шканты** (`dowel_edge`, `dowel_face`), **System Master 32**
  (`master32_rastex_dowel_edge`, `master32_rastex_dowel_face`, `master32_row`), and
  `custom` layouts, with optional paired cam + edge entry generation and face bounds
  validation.
- `Services/SyncStatusService.cs`, `Services/SketchupSelectionService.cs`: Rx
  `BehaviorSubject` streams pushed to the WebUI over SSE.
- `Services/SketchupBridgeClient.cs`, `SketchUpSession.cs`: managed TCP bridge
  session and command execution.
- `Middleware/ApiExceptionHandler.cs`: translates domain/bridge errors to RFC 7807
  `ProblemDetails`.
- `Api/ProjectEndpoints.cs`, `Api/SketchupEventEndpoints.cs`: Minimal API routes.

Tables (`DELETE` cascades from `projects` → `panel_containers` → nested containers /
`panels` → `drillings`):

```text
projects          (id, name, created_at, updated_at)
panel_containers  (id, project_id → projects, parent_container_id → panel_containers (null at top),
                   position, name, color, transformation double precision[], updated_at)
panels            (id, container_id → panel_containers, position,
                   width_mm, height_mm, thickness_mm, faces_json jsonb,
                   x_mm, y_mm, z_mm, transformation double precision[], updated_at)
drillings         (id, panel_id → panels, position, name, face_number, preset, applied,
                   line_start_u_mm, line_start_v_mm, line_end_u_mm, line_end_v_mm,
                   holes_json jsonb, updated_at)
layout_drawings   (id, project_id → projects, name, file_name, page_format,
                   page_count, unique_panel_count, total_panel_count, total_hole_count,
                   size_bytes, content bytea, created_at, updated_at)
```

`project_id` of a nested container is the project of its outermost container.
`transformation` holds the 16 values of `Geom::Transformation#to_a` (inches): the
placement in the parent container (or in the model for a top-level container).

Add a migration after changing entities:

```powershell
cd .\client\SketchupLink.Client
dotnet ef migrations add <Name> --output-dir Data/Migrations
# if the Debug build is locked by a running client: add --configuration Release
```

## PostgreSQL in WSL podman

Ports 5432 and 5433 on the host are used by other PostgreSQL servers, so the
container publishes its default port 5432 as host port **5434**:

```powershell
.\scripts\postgres.ps1 start    # create or start the container, wait until ready
.\scripts\postgres.ps1 status
.\scripts\postgres.ps1 logs
.\scripts\postgres.ps1 psql     # interactive psql
.\scripts\postgres.ps1 stop
.\scripts\postgres.ps1 remove   # remove the container, keep the data volume
```

| Setting   | Value                                  |
|-----------|----------------------------------------|
| Container | `sketchuplink-postgres`                |
| Image     | `docker.io/library/postgres:17-alpine` |
| Port      | `127.0.0.1:5434` → container `5432`    |
| Database  | `sketchuplink`                         |
| User      | `sketchuplink` / `sketchuplink`        |
| Volume    | `sketchuplink-pgdata`                  |

The port is bound to `127.0.0.1` inside WSL. With a wildcard bind, rootless podman
listens on IPv6 and WSL forwards only `[::1]:5434` to Windows, so
`127.0.0.1:5434` would be refused.

The connection string is `ConnectionStrings:SketchupLink` in
`client/SketchupLink.Client/appsettings.json`. The server does not start if
PostgreSQL is unavailable. Migrations are applied automatically at startup.

## Start

### Quick launch (Windows + SketchUp 2023)

Make sure Docker Desktop (Linux containers) is running if the Vue assets need to be
rebuilt, then run:

```powershell
.\scripts\start-all.ps1 -KeepAlive
# options: -NoBuild (skip dotnet build), -SkipCopyPlugin
```

`start-all.ps1` enforces the required startup order:

1. Copies `plugin/sketchup_link.rb` and `plugin/su_link/` to SketchUp 2023's
   `Plugins` folder (`.agents/skills/copy-plugin-to-su/scripts/copy_plugin.ps1`).
2. Starts PostgreSQL (`127.0.0.1:5434`) if needed and launches `SketchupLink.Client`
   in a PowerShell window, waiting until `http://127.0.0.1:43126/` is listening
   (`.agents/skills/start-stop-client/scripts/control_client.ps1`).
3. Launches SketchUp 2023 with the local command bridge enabled and the **Panel
   Containers** dialog open (`.agents/skills/start-stop-su/scripts/control_su.ps1`).

> `SketchupLink.Client` must be listening on `http://127.0.0.1:43126/` **before**
> SketchUp opens the `Panel Containers` (`HtmlDialog`) window; otherwise the page
> fails to load.

### Manual start

1. Start PostgreSQL: `.\scripts\postgres.ps1 start`.
2. Copy `plugin/sketchup_link.rb` and the `plugin/su_link` folder to your SketchUp
   `Plugins` folder, preserving the folder structure, then restart SketchUp.
3. Start Docker Desktop with Linux containers (used to build the Vue assets; Node.js
   is not installed on Windows), then run the C# application.
4. In SketchUp, choose **Extensions > Start Local Command Bridge**.
5. Choose **Extensions > Panel Containers** to open the server-hosted Vue page:
   - **Projects:** create, rename (`✎`), **Загрузить** into SketchUp,
     **Выгрузить** from SketchUp (keeps DB data), **Сохранить** from the model, or
     delete. The selected project is remembered in `localStorage` (`?project=<id>`
     opens a specific one).
   - **Panel containers:** **Добавить контейнер** (top-level at origin),
     **Сохранить выбранный в SU контейнер** (saves the outermost selected container),
     rename, add nested container (`+`), **Копировать** (deep-copy template), toggle
     visibility (eye icon), or delete.
   - **Panels:** add panels (`Ш × В × Т` in mm), view cut dimensions (`пил`, net of
     edge banding), toggle edge banding per edge (`Ш1`, `Ш2`, `В1`, `В2`, `+4`, `×`)
     with thickness presets (`0.4`, `1`, `2` mm or custom `0.1–50` mm), rotate in place
     by `90°` (`X`, `Y`, `Z`; `Shift+click` for `-90°`), and toggle visibility.
   - **Drillings (Присадка):** expand a panel to add/edit drillings (Hettich Rastex
     15, dowels, Master 32, or custom) with live 2D face preview, per-hole editing,
     and apply/unapply controls to cut or revert 3D holes in SketchUp.
   - **Bidirectional selection & auto-sync:** clicking a container, panel, drilling,
     or hole selects it in SketchUp; selecting an object in SketchUp highlights and
     expands it in the tree. Edits in SketchUp sync automatically; the header badge
     and bottom status bar report sync status in real time.

The bridge listens only on `127.0.0.1:43125`. It accepts a limited JSON command set
and does not evaluate arbitrary Ruby code. Session tokens are generated by SketchUp,
kept privately by the client session, expire after eight hours, and are revoked when
the session closes.

## Build and run the C# client

Visual Studio 2026 / .NET 10 SDK and Docker Desktop. All packages, including EF Core
(`Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4, EF Core 10.0.16), target .NET 10:

```powershell
dotnet run --project .\client\SketchupLink.Client\SketchupLink.Client.csproj
# web server only, without the console client:
dotnet run --project .\client\SketchupLink.Client\SketchupLink.Client.csproj -- --web-only
```

The app serves the Vue page and Minimal API at `http://127.0.0.1:43126`.
OpenAPI is available at `/openapi/v1.json`.

### HTTP API routes

| Route                                                                  | Description |
|------------------------------------------------------------------------|-------------|
| `GET /api/projects`                                                    | List projects in PostgreSQL (from the DynamicData store) |
| `POST /api/projects`                                                   | Create an empty project: `{ "name": "..." }` |
| `GET /api/projects/{id}`                                               | Get a project with its `PanelContainer` tree, panels, and drillings |
| `DELETE /api/projects/{id}`                                            | Delete a project from PostgreSQL (the SketchUp model is not changed) |
| `POST /api/projects/{id}/save-properties`                              | Rename a project: `{ "name": "..." }` |
| `POST /api/projects/{id}/save`                                         | Write the project from SketchUp and enable auto-sync |
| `POST /api/projects/{id}/load`                                         | Load the project (containers, panels, banding, drillings) into SketchUp |
| `POST /api/projects/{id}/unload`                                       | Remove the project from SketchUp without deleting it from PostgreSQL |
| `GET /api/projects/{id}/layout-drawings`                               | List saved LayOut (`.layout`) drawings of a project stored in PostgreSQL |
| `POST /api/projects/{id}/layout-drawings`                              | Generate a LayOut drawing (A4 spec + 3D view + deduplicated panel drilling maps), store in PostgreSQL, and optionally open in LayOut |
| `GET /api/projects/{id}/layout-drawings/{drawingId}/download`          | Download a saved `.layout` file from PostgreSQL |
| `POST /api/projects/{id}/layout-drawings/{drawingId}/open`             | Extract a saved `.layout` file from PostgreSQL and open it in SketchUp LayOut |
| `DELETE /api/projects/{id}/layout-drawings/{drawingId}`                | Delete a saved LayOut drawing from PostgreSQL |
| `POST /api/projects/{id}/save-selected-panel-container`                | Save the outermost `PanelContainer` of the SketchUp selection into the project |
| `POST /api/projects/{id}/panel-containers`                             | Create an empty `PanelContainer` in SketchUp: `{ "name", "parent_id" }` (both optional) |
| `POST /api/projects/{id}/panel-containers/{containerId}/save-properties` | Rename a `PanelContainer` in PostgreSQL and (if loaded) in SketchUp |
| `DELETE /api/projects/{id}/panel-containers/{containerId}`             | Delete a `PanelContainer` (and its subtree) from SketchUp and PostgreSQL |
| `POST /api/projects/{id}/panel-containers/{containerId}/copy`          | Deep-copy a `PanelContainer` (template) with new IDs next to the original |
| `POST /api/projects/{id}/panel-containers/{containerId}/panels`        | Add a panel: `{ "width_mm", "height_mm", "thickness_mm" }` |
| `POST /api/projects/{id}/panel-containers/{containerId}/panels/{panelId}/faces` | Update edge banding on faces `1..4` (`Ш1`, `Ш2`, `В1`, `В2`) and rebuild panel |
| `POST /api/projects/{id}/panel-containers/{containerId}/panels/{panelId}/rotate` | Rotate a panel in place around `x`, `y`, or `z` (`angle_deg`, default `90`) |
| `POST /api/projects/{id}/panel-containers/{containerId}/panels/{panelId}/move` | Move a panel to exact `(x_mm, y_mm, z_mm)` relative to its container |
| `GET /api/projects/{id}/drillings`                                     | List drillings of a project (optional `?panel_id=...` filter) |
| `POST /api/projects/{id}/drillings`                                    | Create a drilling (preset or custom) on face `1..6` and sync to SketchUp |
| `PUT /api/projects/{id}/drillings/{drillingId}`                        | Update a drilling's name, face, marking line, and holes |
| `POST /api/projects/{id}/drillings/{drillingId}/apply`                 | Apply (`applied: true`, cut 3D holes) or unapply a drilling |
| `POST /api/projects/{id}/panels/{panelId}/drillings/apply`             | Apply or unapply all drillings of a panel |
| `DELETE /api/projects/{id}/drillings/{drillingId}`                     | Delete a drilling and rebuild the panel in SketchUp |
| `POST /api/sketchup/changes`                                           | Batch from the plugin's sync queue (`panel_container` / `panel` upserts, `deleted`) |
| `POST /api/sketchup/select`                                            | Select a container, panel, drilling, or hole (`<drilling_id>:hole:<index>`) in SketchUp |
| `POST /api/sketchup/visibility`                                        | Hide, show, or toggle visibility of a container or panel: `{ "id", "visible" }` |
| `GET /api/sketchup/sync-status`                                        | Current synchronization status |
| `GET /api/sketchup/sync-status/stream`                                 | Server-Sent Events: sync status updates (`event: status`) |
| `POST /api/sketchup/selection`                                         | Receive current SketchUp selection from `SelectionObserver` |
| `GET /api/sketchup/selection`                                          | Current SketchUp selection (`object_id`, `project_id`) |
| `GET /api/sketchup/selection/stream`                                   | Server-Sent Events: SketchUp selection updates (`event: selection`) |

Example requests are in `client/SketchupLink.Client/Projects.http`.
The Vue page never connects directly to SketchUp.

Vue sources are in `client/SketchupLink.WebUI` (`App.vue`, `ContainerNode.vue`,
`PanelDrillings.vue`). The MSBuild target builds them with the `node:22-alpine`
Docker image and copies the production assets into the ASP.NET `wwwroot`.

### Console client

In the interactive `SU>` console, enter:

```text
add-panel 600 400 18
add-panel 600 400 18 100 200 0
add-panel 600 400 18 <container-id>
add-panel-container name=Cabinet color=#FF0000 [parent=<container-id>] <panel-or-container-id> ...
move-to-container <id> <container-id|root>
list-objects
get-object <id>
set-panel <id> width_mm 800
delete-object <id>
delete-all
benchmark-panels 100
```

Use `exit` (or `Ctrl+C`) to close the client session gracefully.

`SketchUpSession` creates and closes the bridge session and stores the token
internally. Bridge operations live under
`client/SketchupLink.Client/BridgeCommands`; every command exposes
`ExecuteAsync(session)`.

`PanelContainer` owns a SketchUp group and contains panel IDs and nested container
IDs. Create it with `add_panel_container` (optionally passing existing `panel_ids` /
`container_ids` to move into it and a parent `container_id`), or pass `container_id`
when adding panels. A container color is a `#RRGGBB` color or an RGB array and is
applied to all faces of its own panels; panels outside containers are grey `#BDBDBD`.

Choose **Extensions > Stop Local Command Bridge** when finished.

## Test cabinet scripts

Three PowerShell scripts under `scripts/` generate a sample 600×500×720 mm cabinet
with edge banding and System Master 32 drillings (Hettich Rastex 15 + Ø8 dowels):

- `.\scripts\create-test-tumba.ps1` — builds the cabinet via the HTTP API with a
  running SketchUp bridge.
- `.\scripts\create-test-tumba-db.ps1` — populates PostgreSQL directly through the
  HTTP API without needing SketchUp running (pass `-LoadToSketchup` to load it
  afterward).
- `.\scripts\create-test-tumba-su.ps1` — creates the cabinet directly over the
  SketchUp TCP bridge (`127.0.0.1:43125`) and syncs its drillings.

## Default panel

**Extensions > Create Default Panel** uses the defaults in `plugin/sketchup_link.rb`:

```ruby
DEFAULT_WIDTH_MM = 600
DEFAULT_HEIGHT_MM = 400
DEFAULT_THICKNESS_MM = 18
```
