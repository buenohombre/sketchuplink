using SketchupLink.Client.Api;

namespace SketchupLink.Client.Services;

/// <summary>Persistent storage of projects, their PanelContainer trees and panels.</summary>
public interface IProjectRepository
{
    /// <summary>Applies pending EF Core migrations.</summary>
    Task MigrateAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ProjectResponse>> GetAllAsync(CancellationToken cancellationToken);

    /// <summary>Returns the projects that still exist among the given IDs.</summary>
    Task<IReadOnlyList<ProjectResponse>> GetAsync(
        IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken);

    Task<ProjectResponse> CreateAsync(string name, CancellationToken cancellationToken);

    /// <summary>Deletes the project with its PanelContainers and panels. Returns false when it does not exist.</summary>
    Task<bool> DeleteAsync(string id, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts or updates a PanelContainer from SketchUp with all its content in a project:
    /// stored descendants that are no longer in it are deleted. A top-level container
    /// (<c>ContainerId</c> null) is appended to the project; a nested one must have its
    /// parent stored in the project. Objects stored elsewhere before are moved.
    /// </summary>
    Task<SavePanelContainerChange> SavePanelContainerAsync(
        string projectId,
        PanelContainer container,
        CancellationToken cancellationToken);

    /// <summary>
    /// Makes the project's container tree equal to <paramref name="containers"/> (the top-level
    /// containers of the SketchUp model): missing containers and panels are deleted, the rest
    /// are inserted or updated in order. Returns IDs of the changed projects.
    /// </summary>
    Task<ProjectChange> ReplacePanelContainersAsync(
        string projectId,
        IReadOnlyList<PanelContainer> containers,
        CancellationToken cancellationToken);

    /// <summary>
    /// Applies changes sent by the plugin's sync queue in one transaction: PanelContainers
    /// (parents before children) and panels are inserted or updated (new ones are appended),
    /// then deleted IDs are removed with their content. Objects whose project or parent
    /// container is not stored are skipped.
    /// </summary>
    Task<AppliedChanges> ApplyChangesAsync(
        IReadOnlyList<SketchupChange> containers,
        IReadOnlyList<SketchupChange> panels,
        IReadOnlyCollection<string> deletedIds,
        CancellationToken cancellationToken);

    Task<ProjectPropertiesResponse> ChangeProjectPropertiesAsync(
        string projectId,
        string name,
        CancellationToken cancellationToken);

    Task ChangePanelContainerNameAsync(
        string projectId,
        string containerId,
        string name,
        CancellationToken cancellationToken);

    Task ChangePanelNameAsync(
        string projectId,
        string containerId,
        string panelId,
        string name,
        CancellationToken cancellationToken);

    /// <summary>Deletes a PanelContainer (with its nested containers and panels) from a project.</summary>
    Task DeletePanelContainerAsync(
        string projectId,
        string containerId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Updates the serialized 6-face array (edge banding and base datum faces) of a panel.
    /// When base faces change, automatically transforms all drilling coordinates of the panel
    /// in the same transaction so physical 3D holes stay in place. Returns true when drillings were transformed.
    /// </summary>
    Task<bool> UpdatePanelFacesAsync(
        string projectId,
        string containerId,
        string panelId,
        IReadOnlyList<PanelFace> faces,
        CancellationToken cancellationToken);

    /// <summary>Updates the coordinates and transformation of a panel after rotating or moving it in SketchUp.</summary>
    Task UpdatePanelPlacementAsync(
        string projectId,
        string containerId,
        string panelId,
        double xMm,
        double yMm,
        double zMm,
        double[]? transformation,
        CancellationToken cancellationToken);

    /// <summary>Adds one or more Drilling records for a panel in the project.</summary>
    Task<IReadOnlyList<DrillingResponse>> AddDrillingsAsync(
        string projectId,
        string panelId,
        IReadOnlyList<DrillingPatternGenerator.GeneratedDrilling> items,
        bool applied,
        CancellationToken cancellationToken);

    /// <summary>Updates an existing Drilling record.</summary>
    Task<DrillingResponse> UpdateDrillingAsync(
        string projectId,
        string drillingId,
        string name,
        int faceNumber,
        string preset,
        DrillingLine line,
        IReadOnlyList<DrillingHole> holes,
        int? referenceEdge,
        double? edgeOffsetMm,
        CancellationToken cancellationToken);

    /// <summary>Sets the Applied flag on a single Drilling and returns its PanelId.</summary>
    Task<string> SetDrillingAppliedAsync(
        string projectId,
        string drillingId,
        bool applied,
        CancellationToken cancellationToken);

    /// <summary>Sets the Applied flag on all Drillings of a panel.</summary>
    Task SetPanelDrillingsAppliedAsync(
        string projectId,
        string panelId,
        bool applied,
        CancellationToken cancellationToken);

    /// <summary>Deletes a Drilling and returns the PanelId it referenced.</summary>
    Task<string> DeleteDrillingAsync(
        string projectId,
        string drillingId,
        CancellationToken cancellationToken);

    /// <summary>Copies all Drillings from source panel IDs to newly created copied panel IDs.</summary>
    Task CopyPanelDrillingsAsync(
        string projectId,
        IReadOnlyDictionary<string, string> panelIdMap,
        CancellationToken cancellationToken);

    /// <summary>Adds a Cutout record for a panel in the project.</summary>
    Task<CutoutResponse> AddCutoutAsync(
        string projectId,
        string panelId,
        CutoutPatternGenerator.GeneratedCutout item,
        bool applied,
        CancellationToken cancellationToken);

    /// <summary>Updates an existing Cutout record.</summary>
    Task<CutoutResponse> UpdateCutoutAsync(
        string projectId,
        string cutoutId,
        string name,
        int faceNumber,
        int referenceEdge,
        string preset,
        IReadOnlyList<CutoutShape> shapes,
        CancellationToken cancellationToken);

    /// <summary>Sets the Applied flag on a single Cutout and returns its PanelId.</summary>
    Task<string> SetCutoutAppliedAsync(
        string projectId,
        string cutoutId,
        bool applied,
        CancellationToken cancellationToken);

    /// <summary>Sets the Applied flag on all Cutouts of a panel.</summary>
    Task SetPanelCutoutsAppliedAsync(
        string projectId,
        string panelId,
        bool applied,
        CancellationToken cancellationToken);

    /// <summary>Deletes a Cutout and returns the PanelId it referenced.</summary>
    Task<string> DeleteCutoutAsync(
        string projectId,
        string cutoutId,
        CancellationToken cancellationToken);

    /// <summary>Copies all Cutouts from source panel IDs to newly created copied panel IDs.</summary>
    Task CopyPanelCutoutsAsync(
        string projectId,
        IReadOnlyDictionary<string, string> panelIdMap,
        CancellationToken cancellationToken);

    /// <summary>Lists saved LayOut drawings (metadata only, without binary content) for a project.</summary>
    Task<IReadOnlyList<LayoutDrawingSummaryResponse>> GetLayoutDrawingsAsync(
        string projectId,
        CancellationToken cancellationToken);

    /// <summary>Stores a generated .layout binary file and its summary metadata in PostgreSQL.</summary>
    Task<LayoutDrawingSummaryResponse> SaveLayoutDrawingAsync(
        string projectId,
        string name,
        string fileName,
        string pageFormat,
        int pageCount,
        int uniquePanelCount,
        int totalPanelCount,
        int totalHoleCount,
        byte[] content,
        CancellationToken cancellationToken);

    /// <summary>Loads the raw .layout binary content for download or opening in LayOut.</summary>
    Task<LayoutDrawingBinary?> GetLayoutDrawingContentAsync(
        string projectId,
        string drawingId,
        CancellationToken cancellationToken);

    /// <summary>Deletes a saved LayOut drawing from PostgreSQL.</summary>
    Task<bool> DeleteLayoutDrawingAsync(
        string projectId,
        string drawingId,
        CancellationToken cancellationToken);
}

public sealed record LayoutDrawingBinary(
    string Id,
    string Name,
    string FileName,
    byte[] Content);

/// <param name="Created">True when the PanelContainer was not stored before.</param>
/// <param name="AffectedProjectIds">The target project and projects objects were moved from.</param>
public sealed record SavePanelContainerChange(
    bool Created,
    IReadOnlyCollection<string> AffectedProjectIds,
    SyncChanges Changes);

/// <param name="AffectedProjectIds">Projects whose content changed (to refresh in the store).</param>
/// <param name="Changes">What changed in PostgreSQL.</param>
public sealed record ProjectChange(IReadOnlyCollection<string> AffectedProjectIds, SyncChanges Changes)
{
    public static readonly ProjectChange None = new([], SyncChanges.None);
}

public sealed class ProjectNotFoundException(string id) : Exception($"Project not found: {id}")
{
    public string ProjectId { get; } = id;
}

public sealed class PanelContainerNotFoundException(string projectId, string containerId)
    : Exception($"PanelContainer {containerId} not found in project {projectId}.");

public sealed class PanelNotFoundException(string projectId, string containerId, string panelId)
    : Exception($"Panel {panelId} not found in PanelContainer {containerId} of project {projectId}.");

public sealed class DrillingNotFoundException(string projectId, string drillingId)
    : Exception($"Drilling {drillingId} not found in project {projectId}.");

public sealed class CutoutNotFoundException(string projectId, string cutoutId)
    : Exception($"Cutout {cutoutId} not found in project {projectId}.");

public sealed class LayoutDrawingNotFoundException(string projectId, string drawingId)
    : Exception($"LayOut drawing {drawingId} not found in project {projectId}.");

/// <param name="Change">Changed projects and what changed.</param>
/// <param name="SkippedIds">Objects that could not be stored (their project or container is missing).</param>
public sealed record AppliedChanges(ProjectChange Change, IReadOnlyList<string> SkippedIds);
