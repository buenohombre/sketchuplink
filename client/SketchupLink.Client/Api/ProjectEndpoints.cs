using Microsoft.AspNetCore.Http.HttpResults;
using SketchupLink.Client.Services;

namespace SketchupLink.Client.Api;

public static class ProjectEndpoints
{
    public static WebApplication MapProjectEndpoints(this WebApplication app)
    {
        var projects = app.MapGroup("/api/projects").WithTags("Projects");

        projects.MapGet("", Ok<ProjectListResponse> (IProjectService service) =>
            TypedResults.Ok(service.GetAll()))
        .WithName("ListProjects")
        .WithSummary("List projects")
        .WithDescription("Returns the projects stored in PostgreSQL (from the in-memory DynamicData store).");

        projects.MapGet("/{id}", Results<Ok<ProjectResponse>, NotFound> (string id, IProjectService service) =>
            service.GetById(id) is { } project
                ? TypedResults.Ok(project)
                : TypedResults.NotFound())
        .WithName("GetProject")
        .WithSummary("Get a project with its PanelContainer tree and panels");

        projects.MapPost("", async Task<Created<ProjectResponse>> (
            CreateProjectRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
        {
            var project = await service.CreateAsync(request.Name, cancellationToken);
            return TypedResults.Created($"/api/projects/{project.Id}", project);
        })
        .WithName("CreateProject")
        .WithSummary("Create an empty project")
        .ProducesProblem(StatusCodes.Status400BadRequest);

        projects.MapDelete("/{id}", async Task<Results<NoContent, NotFound>> (
            string id,
            IProjectService service,
            CancellationToken cancellationToken) =>
            await service.DeleteAsync(id, cancellationToken)
                ? TypedResults.NoContent()
                : TypedResults.NotFound())
        .WithName("DeleteProject")
        .WithSummary("Delete a project with its PanelContainers and panels from PostgreSQL")
        .WithDescription("The model in SketchUp is not changed.");

        projects.MapPost("/{id}/save-selected-panel-container", async Task<Results<
            Created<SavePanelContainerResult>,
            Ok<SavePanelContainerResult>>> (
            string id,
            IProjectService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.SaveSelectedPanelContainerAsync(id, cancellationToken);
            return result.Created
                ? TypedResults.Created($"/api/projects/{id}", result)
                : TypedResults.Ok(result);
        })
        .WithName("SaveSelectedPanelContainer")
        .WithSummary("Save the PanelContainer selected in SketchUp into the project")
        .WithDescription("Reads the outermost PanelContainer of the selection with its nested containers and panels through the Ruby bridge and creates or updates it as a top-level container of the project. A container saved in another project is moved.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        projects.MapPost("/{id}/panel-containers", async Task<Created<SavePanelContainerResult>> (
            string id,
            CreatePanelContainerRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreatePanelContainerAsync(id, request, cancellationToken);
            return TypedResults.Created($"/api/projects/{id}", result);
        })
        .WithName("CreatePanelContainer")
        .WithSummary("Create an empty PanelContainer of the project in SketchUp")
        .WithDescription("Without parent_id the container is created at the model origin as a top-level container; with parent_id it is created inside that container of the project. The project becomes active in the model and the container is saved.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        projects.MapPost("/{id}/panel-containers/{containerId}/panels", async Task<Created<SavePanelContainerResult>> (
            string id,
            string containerId,
            AddPanelRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.AddPanelAsync(id, containerId, request, cancellationToken);
            return TypedResults.Created($"/api/projects/{id}", result);
        })
        .WithName("AddPanel")
        .WithSummary("Add a panel of the given size to a PanelContainer of the project")
        .WithDescription("Creates the panel in SketchUp inside the container, to the right of its existing panels, and saves the container.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        projects.MapPost("/{id}/panel-containers/{containerId}/panels/{panelId}/save-properties", async Task<Ok<ProjectResponse>> (
            string id,
            string containerId,
            string panelId,
            ChangePanelPropertiesRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.ChangePanelPropertiesAsync(id, containerId, panelId, request.Name, cancellationToken)))
        .WithName("ChangePanelProperties")
        .WithSummary("Change the properties of a panel")
        .WithDescription("Updates the name of the panel in PostgreSQL and, if loaded, in the active SketchUp model.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/panel-containers/{containerId}/panels/{panelId}/faces", async Task<Ok<ProjectResponse>> (
            string id,
            string containerId,
            string panelId,
            UpdatePanelFacesRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.UpdatePanelFacesAsync(id, containerId, panelId, request, cancellationToken)))
        .WithName("UpdatePanelFaces")
        .WithSummary("Update edge banding on numbered panel faces (1: Ш1, 2: Ш2, 3: В1, 4: В2)")
        .WithDescription("Updates the panel's faces (edge banding) in PostgreSQL and, if loaded, rebuilds its visual edge bands in SketchUp.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/panel-containers/{containerId}/panels/{panelId}/rotate", async Task<Ok<ProjectResponse>> (
            string id,
            string containerId,
            string panelId,
            RotatePanelRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.RotatePanelAsync(id, containerId, panelId, request, cancellationToken)))
        .WithName("RotatePanel")
        .WithSummary("Rotate a panel in place by 90 degrees around the X, Y or Z axis")
        .WithDescription("Rotates the panel around its center along one of the parent container's axes in SketchUp and saves its new transformation.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        projects.MapPost("/{id}/panel-containers/{containerId}/panels/{panelId}/move", async Task<Ok<ProjectResponse>> (
            string id,
            string containerId,
            string panelId,
            MovePanelRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.MovePanelAsync(id, containerId, panelId, request, cancellationToken)))
        .WithName("MovePanel")
        .WithSummary("Move a panel to exact (x_mm, y_mm, z_mm) coordinates relative to its container")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        projects.MapGet("/{id}/drillings", Ok<IReadOnlyList<DrillingResponse>> (
            string id,
            string? panel_id,
            IProjectService service) =>
            TypedResults.Ok(service.GetDrillings(id, panel_id)))
        .WithName("ListDrillings")
        .WithSummary("List Drillings of a project (optionally filtered by panel_id)")
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/drillings", async Task<Created<CreateDrillingResult>> (
            string id,
            CreateDrillingRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateDrillingAsync(id, request, cancellationToken);
            return TypedResults.Created($"/api/projects/{id}/drillings", result);
        })
        .WithName("CreateDrilling")
        .WithSummary("Create a Drilling (Master 32 / Hettich Rastex 15 / dowel / custom) referencing a panel and face 1..6")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPut("/{id}/drillings/{drillingId}", async Task<Ok<ProjectResponse>> (
            string id,
            string drillingId,
            UpdateDrillingRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.UpdateDrillingAsync(id, drillingId, request, cancellationToken)))
        .WithName("UpdateDrilling")
        .WithSummary("Update a Drilling's face, line and functional holes")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/drillings/{drillingId}/apply", async Task<Ok<ProjectResponse>> (
            string id,
            string drillingId,
            ApplyDrillingRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.ApplyDrillingAsync(id, drillingId, request.Applied, cancellationToken)))
        .WithName("ApplyDrilling")
        .WithSummary("Apply (cut 3D holes in SketchUp) or unapply (revert to marking lines) a Drilling")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/panels/{panelId}/drillings/apply", async Task<Ok<ProjectResponse>> (
            string id,
            string panelId,
            ApplyDrillingRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.ApplyPanelDrillingsAsync(id, panelId, request.Applied, cancellationToken)))
        .WithName("ApplyPanelDrillings")
        .WithSummary("Apply or unapply all Drillings belonging to a panel")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapDelete("/{id}/drillings/{drillingId}", async Task<Ok<ProjectResponse>> (
            string id,
            string drillingId,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.DeleteDrillingAsync(id, drillingId, cancellationToken)))
        .WithName("DeleteDrilling")
        .WithSummary("Delete a Drilling and rebuild the panel in SketchUp")
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapGet("/{id}/cutouts", Ok<IReadOnlyList<CutoutResponse>> (
            string id,
            string? panel_id,
            IProjectService service) =>
            TypedResults.Ok(service.GetCutouts(id, panel_id)))
        .WithName("ListCutouts")
        .WithSummary("List Cutouts of a project (optionally filtered by panel_id)")
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/cutouts", async Task<Created<CreateCutoutResult>> (
            string id,
            CreateCutoutRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateCutoutAsync(id, request, cancellationToken);
            return TypedResults.Created($"/api/projects/{id}/cutouts", result);
        })
        .WithName("CreateCutout")
        .WithSummary("Create a through-cutout (fillets, edge notches, interior slots/circles) referencing a panel, face 1..6 and base reference face")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPut("/{id}/cutouts/{cutoutId}", async Task<Ok<ProjectResponse>> (
            string id,
            string cutoutId,
            UpdateCutoutRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.UpdateCutoutAsync(id, cutoutId, request, cancellationToken)))
        .WithName("UpdateCutout")
        .WithSummary("Update a Cutout's face, base reference face and functional shapes")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/cutouts/{cutoutId}/apply", async Task<Ok<ProjectResponse>> (
            string id,
            string cutoutId,
            ApplyCutoutRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.ApplyCutoutAsync(id, cutoutId, request.Applied, cancellationToken)))
        .WithName("ApplyCutout")
        .WithSummary("Apply (cut 3D through-cutouts in SketchUp) or unapply (revert to markup) a Cutout")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/panels/{panelId}/cutouts/apply", async Task<Ok<ProjectResponse>> (
            string id,
            string panelId,
            ApplyCutoutRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.ApplyPanelCutoutsAsync(id, panelId, request.Applied, cancellationToken)))
        .WithName("ApplyPanelCutouts")
        .WithSummary("Apply or unapply all Cutouts belonging to a panel")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapDelete("/{id}/cutouts/{cutoutId}", async Task<Ok<ProjectResponse>> (
            string id,
            string cutoutId,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.DeleteCutoutAsync(id, cutoutId, cancellationToken)))
        .WithName("DeleteCutout")
        .WithSummary("Delete a Cutout and rebuild the panel in SketchUp")
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/panel-containers/{containerId}/copy", async Task<Created<SavePanelContainerResult>> (
            string id,
            string containerId,
            CopyPanelContainerRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CopyPanelContainerAsync(id, containerId, request, cancellationToken);
            return TypedResults.Created($"/api/projects/{id}", result);
        })
        .WithName("CopyPanelContainer")
        .WithSummary("Deep-copy a PanelContainer of the project (use it as a template)")
        .WithDescription("Creates a copy in SketchUp with new IDs, the same colors, nested containers, panel sizes and layout, in the same parent next to the original; selects it and saves it to the project.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        projects.MapPost("/{id}/panel-containers/{containerId}/save-properties", async Task<Ok<ProjectResponse>> (
            string id,
            string containerId,
            ChangePanelContainerPropertiesRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.ChangePanelContainerPropertiesAsync(id, containerId, request.Name, cancellationToken)))
        .WithName("ChangePanelContainerProperties")
        .WithSummary("Change the properties of a PanelContainer")
        .WithDescription("Updates the name of the PanelContainer in PostgreSQL and, if loaded, in the active SketchUp model.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapDelete("/{id}/panel-containers/{containerId}", async Task<Ok<ProjectResponse>> (
            string id,
            string containerId,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.DeletePanelContainerAsync(id, containerId, cancellationToken)))
        .WithName("DeletePanelContainer")
        .WithSummary("Delete a PanelContainer from the project")
        .WithDescription("Deletes the PanelContainer with its nested containers and panels from SketchUp (if loaded) and from PostgreSQL.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/save", async Task<Ok<ProjectResponse>> (
            string id,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.SaveProjectAsync(id, cancellationToken)))
        .WithName("SaveProject")
        .WithSummary("Save the project from SketchUp")
        .WithDescription("Makes the project the active project of the SketchUp model and writes its PanelContainer tree and panels from the model to PostgreSQL; objects missing in the model are deleted. After that the plugin's sync queue sends changes automatically. Refused when the model has no containers of a non-empty project.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        projects.MapPost("/{id}/save-properties", async Task<Ok<ProjectPropertiesResponse>> (
            string id,
            ChangeProjectPropertiesRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.ChangeProjectPropertiesAsync(id, request.Name, cancellationToken)))
        .WithName("ChangeProjectProperties")
        .WithSummary("Change the properties of the project")
        .WithDescription("Updates the name of the project in the database.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        projects.MapPost("/{id}/load", async Task<Ok<LoadProjectResult>> (
            string id,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.LoadProjectAsync(id, cancellationToken)))
        .WithName("LoadProject")
        .WithSummary("Load the project into SketchUp")
        .WithDescription("Creates the project's PanelContainers and panels in the active model with their saved IDs, sizes, colors and transformations. Objects with the same IDs already in the model are replaced.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        projects.MapPost("/{id}/unload", async Task<Ok<UnloadProjectResult>> (
            string id,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.UnloadProjectAsync(id, cancellationToken)))
        .WithName("UnloadProject")
        .WithSummary("Unload the project from SketchUp")
        .WithDescription("Removes the project's PanelContainers and panels from the active SketchUp model without deleting them from PostgreSQL.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        projects.MapGet("/{id}/layout-drawings", async Task<Ok<LayoutDrawingListResponse>> (
            string id,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.GetLayoutDrawingsAsync(id, cancellationToken)))
        .WithName("ListLayoutDrawings")
        .WithSummary("List saved LayOut (.layout) drawings of a project stored in PostgreSQL")
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/layout-drawings", async Task<Created<GenerateLayoutDrawingResult>> (
            string id,
            GenerateLayoutDrawingRequest? request,
            IProjectService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.GenerateLayoutDrawingAsync(id, request, cancellationToken);
            return TypedResults.Created($"/api/projects/{id}/layout-drawings/{result.Drawing.Id}", result);
        })
        .WithName("GenerateLayoutDrawing")
        .WithSummary("Generate a LayOut (.layout) technical drawing (summary + deduplicated panels + drilling maps), save in PostgreSQL, and optionally open in LayOut")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        projects.MapGet("/{id}/layout-drawings/{drawingId}/download", async Task<FileContentHttpResult> (
            string id,
            string drawingId,
            IProjectService service,
            CancellationToken cancellationToken) =>
        {
            var binary = await service.GetLayoutDrawingBinaryAsync(id, drawingId, cancellationToken);
            return TypedResults.File(binary.Content, "application/octet-stream", binary.FileName);
        })
        .WithName("DownloadLayoutDrawing")
        .WithSummary("Download a saved LayOut (.layout) file from PostgreSQL")
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapPost("/{id}/layout-drawings/{drawingId}/open", async Task<Ok<OpenLayoutDrawingResult>> (
            string id,
            string drawingId,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.OpenLayoutDrawingAsync(id, drawingId, cancellationToken)))
        .WithName("OpenLayoutDrawing")
        .WithSummary("Extract a saved LayOut (.layout) drawing from PostgreSQL and open it in SketchUp LayOut")
        .ProducesProblem(StatusCodes.Status404NotFound);

        projects.MapDelete("/{id}/layout-drawings/{drawingId}", async Task<Results<NoContent, NotFound>> (
            string id,
            string drawingId,
            IProjectService service,
            CancellationToken cancellationToken) =>
            await service.DeleteLayoutDrawingAsync(id, drawingId, cancellationToken)
                ? TypedResults.NoContent()
                : TypedResults.NotFound())
        .WithName("DeleteLayoutDrawing")
        .WithSummary("Delete a saved LayOut (.layout) drawing from PostgreSQL")
        .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
