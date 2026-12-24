# SketchUp Link

A SketchUp Ruby plugin with a localhost command bridge, an ASP.NET Core Minimal
API server, a Vue.js web UI, and a .NET 10 console client (C# 14). Projects —
named trees of PanelContainers with their panels — are stored in PostgreSQL (EF Core 10),
which runs in a podman container in WSL, and can be loaded back into SketchUp.

## Architecture

```text
SketchUp model (.skp)                    C# server (127.0.0.1:43126)          PostgreSQL (WSL podman)
┌──────────────────────────┐  TCP bridge  ┌──────────────────────────┐ EF Core ┌───────────────────┐
│ groups + AttributeDict.  │◄────────────►│ ProjectService           │◄───────►│ projects          │
│ 'SketchupLink' (truth)   │ :43125       │ ProjectStore             │         │ └ panel_containers│
│        ▲                 │              │ (DynamicData SourceCache)│         │   └ panels        │
│ Ruby Panel /             │  HTTP events │ /api/projects            │         └───────────────────┘
│ PanelContainer, observers│─────────────►│ /api/sketchup/changes    │          127.0.0.1:5434
│ SyncQueue (worker thread)│              │                          │
└──────────────────────────┘              └──────────────────────────┘
```

Responsibilities are split:

- **The SketchUp group and its AttributeDictionary are the plugin's storage inside the
  `.skp` file.** `Panel` and `PanelContainer` are Ruby wrappers (Data Mapper) for working
  with them in memory; they can always be rebuilt from the model.
- **PostgreSQL stores projects**: a project consists of PanelContainers; a
  PanelContainer contains panels and other PanelContainers (any depth). The name avoids
  confusion with SketchUp groups: every Panel and PanelContainer *is* a SketchUp group. It is the source of truth for the C# server and is accessed only through
  EF Core LINQ (no SQL in the code).
- **`ProjectStore` (DynamicData)** is the server's in-memory, observable view of
  PostgreSQL. It is loaded once at startup and updated write-through, only after the
  database operation succeeds.

### Ruby plugin

**State in the AttributeDictionary.** Every group created by the plugin carries the
`SketchupLink` dictionary:

| Group          | Attributes                                                           |
|----------------|----------------------------------------------------------------------|
| Panel          | `id`, `type`, `width_mm`, `height_mm`, `thickness_mm`, `container_id` |
| PanelContainer | `id`, `type`, `name`, `color`, `container_id` (parent), `project_id` (top level only) |
| Model          | `project_id`, `project_name` (the active project)                    |

A child is a SketchUp group inside its container's group, so every `transformation`
is relative to the parent container (to the model for a top-level container). Nested
containers belong to the project of their outermost container. Moving an object to
another container (`move_to_container`) recreates its group there with the same world
placement, because SketchUp cannot move a group between contexts. Old `.skp` files with
PanelGroups are not supported.

**Geometry and Transformation.** Panel geometry is always built from the local origin
`[0, 0, 0]` as the box `[0, width] x [0, height] x [0, thickness]`; the position is
the group transformation. The six faces are added explicitly and every face whose
normal points into the panel is reversed, so all normals point outward. The user can move and rotate
panels with the standard SketchUp tools, and `x_mm`/`y_mm`/`z_mm` are read from
`group.transformation.origin` (relative to the parent: the model or the
PanelContainer group). Changing the size rebuilds geometry inside the same group, so the group,
its transformation and attributes are kept. Changing `x_mm`/`y_mm`/`z_mm` only moves
the group.

**Restoring objects.** When the plugin loads and on `AppObserver#onOpenModel` /
`onNewModel`, `ObjectRegistry#reload_from_model` scans `model.entities` for groups
recursively for groups with `type` `Panel` or `PanelContainer` and creates Ruby objects without recreating
geometry. Entity IDs are not stable between sessions, so objects are found by the
`id` attribute.

**Observers** (`observers.rb`) only record IDs in the sync queue:

- `EntitiesObserver#onElementModified` (on `model.entities` and every
  PanelContainer's entities): a group was moved, rotated, scaled or edited → its ID is queued as changed.
- `EntitiesObserver#onElementRemoved`: the user deleted a group → the object (and the
  content of a PanelContainer) is removed from the registry and queued as deleted.
- `EntitiesObserver#onElementAdded`: the user copied a group → the copy has the same
  attributes as the original, so it is registered with a new `id` (and queued).
- `ModelObserver#onTransactionCommit`: the operation is finished → the queue is flushed
  (see below). `onTransactionAbort`: the IDs collected during it are dropped.
- `ModelObserver#onTransactionUndo` / `onTransactionRedo`: Ctrl+Z / Ctrl+Y → the
  registry is rebuilt from the restored groups and attributes; objects that disappeared
  are queued as deleted, restored ones as changed.

**Sync queue** (`sync_queue.rb`) sends changes to `POST /api/sketchup/changes`. The
SketchUp API may only be used on the main thread, so it has two stages:

1. *Main thread.* Observers and commands record IDs (`changed` / `deleted`); one
   operation may report the same object many times. On commit (also after every bridge
   command, and by a 0.5 s fallback timer for changes made outside an operation) the IDs
   become plain data records: a PanelContainer with its project, parent container, name,
   color and transformation; a panel with its container, sizes, position and
   transformation; or a
   deletion. Objects whose data did not change since the last send are skipped, and so
   are objects that do not belong to a project.
2. *Worker thread.* Waits for the queue, takes everything that is in it at the moment,
   merges records of the same object (the newest wins) and sends them in one request.
   If the server is unreachable the batch is kept and retried (1, 2, 5, 10 s), merged
   with newer changes; the error is logged once. The worker never calls the SketchUp API.

The server applies a batch incrementally in one transaction: PanelContainers (parents
before children) and panels are inserted or updated (new ones are appended; an object can
move to another container or project, nested containers follow their root), then
deletions are applied (a deleted container takes its content with it). Objects whose
project or parent container is not stored, and moves that would make a cycle, are
skipped and returned in `skipped`. Rows without real changes are not written.

**Projects** (`project_sync.rb`):

- The model remembers its *active project* (model attribute `SketchupLink/project_id`),
  set by **Load**, **Save** and **+ Контейнер**. Each top-level PanelContainer remembers
  its project (attribute `project_id`); top-level containers created in SketchUp without
  a project belong to the active one. Containers of different projects can be in one
  model; each goes to its own project.
- **Save** (`commands/save_project.rb`, the **Сохранить** button) makes the project the
  active one and replaces the project with the model's container trees (objects missing
  in the model are deleted). It is refused without changing the model when the model has
  no containers of a non-empty project, so an unrelated model cannot clear a saved project.
  Use it to bring the database in line after working with the server stopped.
- **Sync indicator.** The server keeps the status (`SyncStatusService`, an Rx
  `BehaviorSubject`) and pushes it to the page over Server-Sent Events:
  *Синхронизация…* → *Сохранено* (with what changed: containers/panels added, changed,
  removed) or *Ошибка*. The page shows it in the header and in a status bar at the
  bottom, and reloads the project list right after each save.

**Loading a project** (`commands/load_project.rb`) creates the whole PanelContainer
tree and the panels of a project in one undo step with their saved IDs, sizes, colors and
transformations, and makes it the active project of the model. Objects with the same
IDs already in the model are replaced without queuing a deletion, so loading never
deletes data from PostgreSQL. Other objects in the model are not touched. Deleting an
object through the bridge (`delete-object`, `delete-all`) queues the deletion.

Ruby files:

- `sketchup_link.rb`: menu, TCP bridge, command map, model/observer wiring.
- `object_registry.rb`: objects by ID; restore from the model, forget deleted groups (with their content).
- `objects/base_object.rb`: shared base type and the `SketchupLink` dictionary name.
- `objects/panel.rb`, `objects/panel_container.rb`, `objects/panel_color.rb`: object types and colors.
- `observers.rb`: observers; they record changed and deleted IDs in the sync queue.
- `sync_queue.rb`: the sync queue and the worker thread that sends changes to the server.
- `project_sync.rb`: active project and project snapshots (Save).
- `commands/select_object.rb`: selects a container or panel at any depth (opens the
  containers around it for editing).
- `commands/copy_project_panel_container.rb`: deep-copies a PanelContainer (nested
  containers and panels) with new IDs next to the original, in the same parent.
- `commands/create_project_panel_container.rb`, `commands/add_project_panel.rb`: create a
  PanelContainer (top-level or nested) / a sized panel of a project from the web page.
- `commands/add_panel_container.rb`, `commands/move_to_container.rb`: low-level
  container commands of the console client. A PanelContainer group contains
  a construction point at its origin, so SketchUp does not delete it while it is empty.
- `commands/`: one bridge command handler per protocol command.

New object types inherit from `SketchupLink::BaseObject`, write their state in
`save_attributes(group)`, and need an import branch in `ObjectRegistry#import_entity`.

### C# server

- `Data/ProjectEntity.cs`, `Data/PanelContainerEntity.cs`, `Data/PanelEntity.cs`: EF Core
  entities stored in the database.
- `Data/SketchupLinkDbContext.cs`: the `DbContext`; tables and columns are snake_case
  (`EFCore.NamingConventions`).
- `Data/Migrations/`: EF Core migrations, applied at startup (`Database.MigrateAsync`).
- `Services/ProjectRepository.cs`: EF Core LINQ only. Loads projects with
  `Include`/`ThenInclude` (split query) and builds the container tree in memory. All
  writes go through one tree writer: container rows (parents first) and panel rows are
  upserted with the containers of the involved projects tracked in memory (parents,
  root project, sibling positions), then deletions run with `ExecuteDeleteAsync`.
  `SavePanelContainerAsync` saves one container with its content (stale descendants
  removed), `ReplacePanelContainersAsync` makes the project equal to a SketchUp snapshot,
  `ApplyChangesAsync` applies a sync-queue batch.
- `Services/ProjectStore.cs`: `SourceCache<ProjectResponse, string>` of immutable
  snapshots with a derived summary cache (`Connect().Transform(...).AsObservableCache()`).
  Subscribe to `ProjectStore.Connect()` to react to changes; `ProjectStoreInitializer`
  applies migrations, loads the data at startup and logs change sets.
- `Services/ProjectService.cs`: reads from the store; writes to PostgreSQL first, then
  refreshes the changed projects in the store. `LoadProjectAsync` sends a project to
  SketchUp; `SaveProjectAsync` validates a snapshot and replaces the project;
  `ApplySketchupChangesAsync` applies sync-queue batches. Writes are serialized, so a save and an automatic sync never interleave.
- `Commands/LoadProjectCommand.cs`, `Commands/SaveProjectCommand.cs`: the
  `load_project` and `save_project` bridge commands.
- `Api/ProjectEndpoints.cs`, `Api/SketchupEventEndpoints.cs`: Minimal API routes.

Tables (`DELETE` cascades from projects to containers, from a container to its nested
containers and panels):

```text
projects          (id, name, created_at, updated_at)
panel_containers  (id, project_id → projects, parent_container_id → panel_containers (null at the top),
                   position, name, color, transformation double precision[], updated_at)
panels            (id, container_id → panel_containers, position,
                   width_mm, height_mm, thickness_mm, x_mm, y_mm, z_mm,
                   transformation double precision[], updated_at)
```

`project_id` of a nested container is the project of its outermost container.
`transformation` holds the 16 values of `Geom::Transformation#to_a` (inches): the
placement in the parent container (in the model for a top-level container).
The `ContainersSchema` migration replaced the old `panel_groups` schema: saved groups
and panels were dropped, projects kept.

Add a migration after changing the entities:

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

1. Start PostgreSQL: `.\scripts\postgres.ps1 start`.
2. Copy `plugin/sketchup_link.rb` and the `plugin/su_link` folder to your SketchUp
   `Plugins` folder, preserving the folder structure, then restart SketchUp.
3. Choose **Extensions > Start Local Command Bridge**.
4. Start Docker Desktop with Linux containers (used to build the Vue assets; Node.js
   is not installed on Windows), then run the C# application.
5. Choose **Extensions > Panel Containers** to open the server-hosted Vue page: the list
   of projects in the database. Create a project, select a PanelContainer (or anything in
   it) in SketchUp and press **Сохранить выбранный в SU контейнер** (the outermost
   container is saved with its content); press **Загрузить в SketchUp** to load a project
   into the active model, or **Сохранить** to write the project from the model to the
   server. The current project is shown in its own block (remembered between openings;
   `?project=<id>` opens a given one) as a tree of containers. **+ Контейнер** at the top
   creates an empty top-level container at the model origin. Each container can be
   expanded to its panels and nested containers and has **+ Панель** (a panel of the
   given size in mm, to the right of its panels), **+ Контейнер** (a nested container)
   and **Копировать** (a deep copy — a template — next to it). Clicking a container or
   panel at any level selects it in SketchUp. Move objects in SketchUp and the positions
   are synced.
   Changes made in SketchUp to objects of a project are sent to the server right
   after each operation; the indicator and the status bar show what is being saved.

The bridge listens only on `127.0.0.1:43125`. It accepts a limited JSON command
set and does not evaluate arbitrary Ruby code. Session tokens are generated by
SketchUp, kept privately by the client session, expire after eight hours, and
are revoked when the session closes.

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

| Route                                              | Description                                         |
|----------------------------------------------------|-----------------------------------------------------|
| `GET /api/projects`                                | Projects in the database (from the DynamicData store) |
| `POST /api/projects`                               | Create an empty project: `{ "name": "..." }`        |
| `GET /api/projects/{id}`                           | A project with its PanelContainer tree and panels   |
| `DELETE /api/projects/{id}`                        | Delete a project from PostgreSQL (the model is not changed) |
| `POST /api/projects/{id}/save-selected-panel-container` | Save the outermost PanelContainer of the SketchUp selection (with content) into the project |
| `POST /api/projects/{id}/load`                     | LoadProject: create the project in SketchUp         |
| `POST /api/projects/{id}/panel-containers`         | Create an empty PanelContainer in SketchUp: `{ "name": "...", "parent_id": "..." }` (both optional; `parent_id` makes it nested) |
| `POST /api/projects/{id}/panel-containers/{containerId}/panels` | Add a panel: `{ "width_mm", "height_mm", "thickness_mm" }` |
| `POST /api/projects/{id}/panel-containers/{containerId}/copy` | Deep-copy a PanelContainer (template): new IDs, same content, next to the original |
| `POST /api/projects/{id}/save`                     | Save: write the project from SketchUp, enable auto-sync |
| `POST /api/sketchup/changes`                       | A batch from the plugin's sync queue: `panel_container` / `panel` upserts, `deleted` |
| `POST /api/sketchup/select`                        | Select a PanelContainer or panel in SketchUp: `{ "id": "..." }` |
| `GET /api/sketchup/sync-status`                    | Current sync status |
| `GET /api/sketchup/sync-status/stream`             | Server-Sent Events: sync status changes (`event: status`) |

Example requests are in `client/SketchupLink.Client/Projects.http`.
The page never connects directly to SketchUp.

Vue sources are in `client/SketchupLink.WebUI`. The MSBuild target builds them
with the `node:22-alpine` Docker image and copies the production assets into the
ASP.NET `wwwroot`.

In the client console, enter:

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

Use `exit` to close the client session.

`SketchUpSession` creates and closes the bridge session and stores the token
internally. Bridge operations are command classes under
`client/SketchupLink.Client/Commands`; every command exposes `ExecuteAsync(session)`.
The C# client models bridge responses with a shared `SketchUpObject` base type
and concrete `Panel` and `PanelContainer` records, selected by the `object_type`
field in JSON.

`PanelContainer` owns a SketchUp group and contains panel IDs and nested container
IDs. Create it with `add_panel_container` (optionally pass existing `panel_ids` /
`container_ids` to move into it and a parent `container_id`), or pass `container_id`
when adding panels. A container color is a `#RRGGBB` color or an RGB array and is
applied to all faces of its own panels; panels outside containers are grey `#BDBDBD`.

Choose **Extensions > Stop Local Command Bridge** when finished.

## Default panel

**Extensions > Create Default Panel** uses the defaults in `sketchup_link.rb`:

```ruby
DEFAULT_WIDTH_MM = 600
DEFAULT_HEIGHT_MM = 400
DEFAULT_THICKNESS_MM = 18
```
