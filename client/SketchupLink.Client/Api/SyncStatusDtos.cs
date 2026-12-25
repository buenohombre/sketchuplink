using System.Text.Json.Serialization;

namespace SketchupLink.Client.Api;

/// <summary>What a write changed in PostgreSQL.</summary>
public sealed record SyncChanges(
    int ContainersAdded,
    int ContainersUpdated,
    int ContainersRemoved,
    int PanelsAdded,
    int PanelsUpdated,
    int PanelsRemoved)
{
    public static readonly SyncChanges None = new(0, 0, 0, 0, 0, 0);

    [JsonIgnore]
    public bool IsEmpty => this == None;
}

/// <summary>
/// State of the SketchUp → server synchronization, pushed to the web page.
/// <list type="bullet">
/// <item><c>idle</c>: nothing has happened since the server started.</item>
/// <item><c>syncing</c>: the server is writing a snapshot to PostgreSQL.</item>
/// <item><c>saved</c>: the last write succeeded (<see cref="Changes"/> tells what changed).</item>
/// <item><c>error</c>: the last write failed (<see cref="Message"/>).</item>
/// </list>
/// </summary>
public sealed record SyncStatusResponse(
    string State,
    string Message,
    string? ProjectId,
    string? ProjectName,
    SyncChanges? Changes,
    DateTimeOffset? LastSavedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// One change from the plugin's sync queue.
/// <c>panel_container</c>: id, project_id, container_id (parent; null at the top level), name, color, transformation.
/// <c>panel</c>: id, project_id, container_id, width_mm, height_mm, thickness_mm, x_mm, y_mm, z_mm, transformation.
/// <c>deleted</c>: id.
/// </summary>
public sealed record SketchupChange(
    string Type,
    string Id,
    string? ProjectId = null,
    string? ContainerId = null,
    string? Name = null,
    string? Color = null,
    IReadOnlyList<double>? Transformation = null,
    double? WidthMm = null,
    double? HeightMm = null,
    double? ThicknessMm = null,
    double? EdgeFrontMm = null,
    double? EdgeBackMm = null,
    double? EdgeLeftMm = null,
    double? EdgeRightMm = null,
    double? XMm = null,
    double? YMm = null,
    double? ZMm = null)
{
    public const string PanelContainerType = "panel_container";
    public const string PanelType = "panel";
    public const string DeletedType = "deleted";
}

/// <summary>A batch of changes taken from the plugin's sync queue.</summary>
public sealed record SketchupChangesRequest(IReadOnlyList<SketchupChange> Changes);

/// <param name="Applied">Number of changes received.</param>
/// <param name="Skipped">IDs that could not be stored (their project or container is missing).</param>
/// <param name="Changes">What changed in PostgreSQL.</param>
public sealed record SketchupChangesResponse(int Applied, IReadOnlyList<string> Skipped, SyncChanges Changes);

/// <summary>Current SketchUp selection reported by the plugin's SelectionObserver.</summary>
public sealed record SketchupSelectionRequest(string? ObjectId, string? ProjectId = null);

/// <summary>Current SketchUp selection pushed to the web page over Server-Sent Events.</summary>
public sealed record SketchupSelectionResponse(string? ObjectId, string? ProjectId, DateTimeOffset UpdatedAt);
