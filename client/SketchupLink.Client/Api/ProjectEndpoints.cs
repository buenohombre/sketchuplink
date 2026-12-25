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

        projects.MapPost("/{id}/panel-containers/{containerId}/panels/{panelId}/edges", async Task<Ok<ProjectResponse>> (
            string id,
            string containerId,
            string panelId,
            UpdatePanelEdgesRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.UpdatePanelEdgesAsync(id, containerId, panelId, request, cancellationToken)))
        .WithName("UpdatePanelEdges")
        .WithSummary("Update edge banding thicknesses (mm) on the 4 sides of a panel")
        .WithDescription("Updates the panel's edge banding in PostgreSQL and, if loaded, rebuilds its visual edge bands in SketchUp.")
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

        return app;
    }
}
