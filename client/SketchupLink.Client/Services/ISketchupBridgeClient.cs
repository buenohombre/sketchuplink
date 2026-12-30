using SketchupLink.Client.Api;

namespace SketchupLink.Client.Services;

public interface ISketchupBridgeClient
{
    /// <summary>The outermost PanelContainer of the SketchUp selection with its content.</summary>
    Task<PanelContainer> GetSelectedPanelContainerAsync(CancellationToken cancellationToken);

    /// <summary>Creates the project in SketchUp. Returns the created top-level PanelContainers with their content.</summary>
    Task<IReadOnlyList<PanelContainer>> LoadProjectAsync(ProjectResponse project, CancellationToken cancellationToken);

    /// <summary>Removes the project's containers and panels from the active SketchUp model without touching PostgreSQL.</summary>
    Task<UnloadProjectResult> UnloadProjectAsync(
        string projectId,
        string projectName,
        CancellationToken cancellationToken);

    /// <summary>
    /// Makes the project the active project of the SketchUp model and returns its top-level
    /// PanelContainers with their content as they are in the model now. Unless
    /// <paramref name="allowEmpty"/> is set, SketchUp refuses (without changing the model) when the
    /// model has no containers of the project, so that an unrelated model cannot clear a saved project.
    /// </summary>
    Task<IReadOnlyList<PanelContainer>> SaveProjectAsync(
        string projectId,
        string projectName,
        bool allowEmpty,
        CancellationToken cancellationToken);

    /// <summary>Creates an empty PanelContainer of the project in SketchUp (inside <paramref name="parentId"/> when given).</summary>
    Task<PanelContainer> CreateProjectPanelContainerAsync(
        string projectId,
        string projectName,
        string? name,
        string? parentId,
        CancellationToken cancellationToken);

    /// <summary>Adds a panel to a PanelContainer of the project in SketchUp. Returns the container with its content.</summary>
    Task<PanelContainer> AddProjectPanelAsync(
        string projectId,
        string containerId,
        double widthMm,
        double heightMm,
        double thicknessMm,
        string? name,
        CancellationToken cancellationToken);

    /// <summary>Deep-copies a PanelContainer of the project in SketchUp. Returns the copy with its content.</summary>
    Task<PanelContainer> CopyProjectPanelContainerAsync(
        string projectId,
        string containerId,
        string? name,
        CancellationToken cancellationToken);

    /// <summary>Updates a PanelContainer's name and/or color in SketchUp.</summary>
    Task<PanelContainer> UpdatePanelContainerAsync(
        string containerId,
        string? name,
        string? color,
        CancellationToken cancellationToken);

    /// <summary>Updates the name of a panel in SketchUp.</summary>
    Task<Panel> UpdatePanelNameAsync(
        string panelId,
        string name,
        CancellationToken cancellationToken);

    /// <summary>Updates the faces (edge banding on faces 1..4) of a panel in SketchUp.</summary>
    Task<Panel> UpdatePanelFacesAsync(
        string panelId,
        IReadOnlyList<PanelFace> faces,
        CancellationToken cancellationToken);

    /// <summary>Rotates a panel in place in SketchUp around its center along the given axis (<c>x</c>, <c>y</c> or <c>z</c>).</summary>
    Task<Panel> RotatePanelAsync(
        string panelId,
        string axis,
        double angleDeg,
        CancellationToken cancellationToken);

    /// <summary>Moves a panel in SketchUp to exact coordinates relative to its parent container (mm).</summary>
    Task<Panel> UpdatePanelPositionAsync(
        string panelId,
        double xMm,
        double yMm,
        double zMm,
        CancellationToken cancellationToken);

    /// <summary>Synchronizes all Drillings of a panel into SketchUp and rebuilds its marking lines and 3D holes.</summary>
    Task SyncPanelDrillingsAsync(
        string panelId,
        IReadOnlyList<Drilling> drillings,
        CancellationToken cancellationToken);

    /// <summary>Synchronizes all Cutouts of a panel into SketchUp and rebuilds its cutout markup and 3D through-cuts.</summary>
    Task SyncPanelCutoutsAsync(
        string panelId,
        IReadOnlyList<Cutout> cutouts,
        CancellationToken cancellationToken);

    /// <summary>Deletes a PanelContainer (with its content) or a panel from SketchUp.</summary>
    Task<DeleteResult> DeleteObjectAsync(string id, CancellationToken cancellationToken);

    /// <summary>Selects a PanelContainer or a panel in SketchUp.</summary>
    Task SelectObjectAsync(string id, CancellationToken cancellationToken);

    /// <summary>Hides or shows a PanelContainer or a panel in SketchUp. Returns the resulting visibility.</summary>
    Task<bool> SetObjectVisibilityAsync(string id, bool? visible, CancellationToken cancellationToken);

    /// <summary>Renders a declarative C#-composed drawing document into a native .layout file via SketchUp's LayOut Ruby API.</summary>
    Task<Commands.ExportLayoutDrawingBridgeResult> ExportLayoutDrawingAsync(
        Layout.LayoutRenderDocument document,
        string? outputPath,
        CancellationToken cancellationToken);
}
