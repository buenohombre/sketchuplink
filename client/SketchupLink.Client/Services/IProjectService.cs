using SketchupLink.Client.Api;

namespace SketchupLink.Client.Services;

public interface IProjectService
{
    ProjectListResponse GetAll();
    ProjectResponse? GetById(string id);
    Task<ProjectResponse> CreateAsync(string name, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(string id, CancellationToken cancellationToken);

    /// <summary>Reads the outermost PanelContainer of the SketchUp selection (with its content) and saves it into the project.</summary>
    Task<SavePanelContainerResult> SaveSelectedPanelContainerAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>
    /// "Save": makes the project the active project of the SketchUp model and writes the
    /// project's container tree from the model to PostgreSQL (objects missing in the model are deleted).
    /// </summary>
    Task<ProjectResponse> SaveProjectAsync(string projectId, CancellationToken cancellationToken);

    Task<ProjectPropertiesResponse> ChangeProjectPropertiesAsync(string projectId, string name, CancellationToken cancellationToken);

    Task<ProjectResponse> ChangePanelContainerPropertiesAsync(
        string projectId,
        string containerId,
        string name,
        CancellationToken cancellationToken);

    /// <summary>Deletes a PanelContainer (with its content) from SketchUp (if loaded) and from PostgreSQL.</summary>
    Task<ProjectResponse> DeletePanelContainerAsync(
        string projectId,
        string containerId,
        CancellationToken cancellationToken);

    /// <summary>Creates the project's PanelContainers and panels in SketchUp with their saved IDs and placement.</summary>
    Task<LoadProjectResult> LoadProjectAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>Removes the project's PanelContainers and panels from the active SketchUp model without deleting them from PostgreSQL.</summary>
    Task<UnloadProjectResult> UnloadProjectAsync(string projectId, CancellationToken cancellationToken);

    /// <summary>Applies a batch of changes from the plugin's sync queue and reports it to the sync status.</summary>
    Task<SketchupChangesResponse> ApplySketchupChangesAsync(
        IReadOnlyList<SketchupChange> changes,
        CancellationToken cancellationToken);

    /// <summary>Creates an empty PanelContainer of the project in SketchUp (top-level or inside ParentId) and saves it.</summary>
    Task<SavePanelContainerResult> CreatePanelContainerAsync(
        string projectId,
        CreatePanelContainerRequest request,
        CancellationToken cancellationToken);

    /// <summary>Adds a panel of the given size to a PanelContainer of the project in SketchUp and saves the container.</summary>
    Task<SavePanelContainerResult> AddPanelAsync(
        string projectId,
        string containerId,
        AddPanelRequest request,
        CancellationToken cancellationToken);

    /// <summary>Updates edge banding thicknesses (mm) on the 4 sides of a panel in SketchUp (if loaded) and PostgreSQL.</summary>
    Task<ProjectResponse> UpdatePanelEdgesAsync(
        string projectId,
        string containerId,
        string panelId,
        UpdatePanelEdgesRequest request,
        CancellationToken cancellationToken);

    /// <summary>Rotates a panel in place in SketchUp by 90 degrees (or the requested angle) around the given axis and saves its new placement.</summary>
    Task<ProjectResponse> RotatePanelAsync(
        string projectId,
        string containerId,
        string panelId,
        RotatePanelRequest request,
        CancellationToken cancellationToken);

    /// <summary>Moves a panel in SketchUp to exact coordinates relative to its container and saves its new placement.</summary>
    Task<ProjectResponse> MovePanelAsync(
        string projectId,
        string containerId,
        string panelId,
        MovePanelRequest request,
        CancellationToken cancellationToken);

    /// <summary>Lists all Drillings of a project, optionally filtered by panelId.</summary>
    IReadOnlyList<DrillingResponse> GetDrillings(string projectId, string? panelId = null);

    /// <summary>Creates one or more Drilling records for a panel and syncs marking lines (and holes if ApplyImmediately) to SketchUp.</summary>
    Task<CreateDrillingResult> CreateDrillingAsync(
        string projectId,
        CreateDrillingRequest request,
        CancellationToken cancellationToken);

    /// <summary>Updates a Drilling record and syncs the panel in SketchUp.</summary>
    Task<ProjectResponse> UpdateDrillingAsync(
        string projectId,
        string drillingId,
        UpdateDrillingRequest request,
        CancellationToken cancellationToken);

    /// <summary>Applies (cuts 3D holes) or unapplies (reverts to marking lines) a single Drilling on its panel.</summary>
    Task<ProjectResponse> ApplyDrillingAsync(
        string projectId,
        string drillingId,
        bool applied,
        CancellationToken cancellationToken);

    /// <summary>Applies or unapplies all Drillings belonging to a panel.</summary>
    Task<ProjectResponse> ApplyPanelDrillingsAsync(
        string projectId,
        string panelId,
        bool applied,
        CancellationToken cancellationToken);

    /// <summary>Deletes a Drilling record and updates the panel in SketchUp.</summary>
    Task<ProjectResponse> DeleteDrillingAsync(
        string projectId,
        string drillingId,
        CancellationToken cancellationToken);

    /// <summary>Deep-copies a PanelContainer of the project in SketchUp (template) and saves the copy.</summary>
    Task<SavePanelContainerResult> CopyPanelContainerAsync(
        string projectId,
        string containerId,
        CopyPanelContainerRequest request,
        CancellationToken cancellationToken);

    /// <summary>Selects a PanelContainer or a panel in SketchUp.</summary>
    Task SelectInSketchupAsync(string id, CancellationToken cancellationToken);

    /// <summary>Hides or shows a PanelContainer or a panel in SketchUp.</summary>
    Task<SetObjectVisibilityResult> SetVisibilityInSketchupAsync(
        string id,
        bool? visible,
        CancellationToken cancellationToken);
}
