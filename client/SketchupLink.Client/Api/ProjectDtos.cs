namespace SketchupLink.Client.Api;

/// <summary>A project in the list of projects stored in PostgreSQL.</summary>
/// <param name="ContainerCount">All PanelContainers, nested ones included.</param>
public sealed record ProjectSummaryResponse(
    string Id,
    string Name,
    int ContainerCount,
    int PanelCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ProjectPropertiesResponse(
    string Id,
    string Name,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>Projects returned by the list endpoint.</summary>
public sealed record ProjectListResponse(IReadOnlyList<ProjectSummaryResponse> Items);

/// <summary>A project with its tree of PanelContainers and separately stored Drillings and Cutouts.</summary>
public sealed record ProjectResponse(
    string Id,
    string Name,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<PanelContainerResponse> PanelContainers,
    IReadOnlyList<DrillingResponse> Drillings,
    IReadOnlyList<CutoutResponse> Cutouts)
{
    /// <summary>All containers of the project, depth first.</summary>
    public IEnumerable<PanelContainerResponse> AllContainers() =>
        PanelContainers.SelectMany(container => container.SelfAndDescendants());

    public PanelContainerResponse? FindContainer(string id) =>
        AllContainers().FirstOrDefault(container => container.Id == id);

    public (PanelContainerResponse Container, PanelResponse Panel)? FindPanel(string panelId)
    {
        foreach (var container in AllContainers())
        {
            var panel = container.Panels.FirstOrDefault(item => item.Id == panelId);
            if (panel is not null)
            {
                return (container, panel);
            }
        }
        return null;
    }
}

/// <summary>
/// A drilling layout ("присадка") stored separately from <see cref="PanelResponse"/>,
/// referencing its target panel by <see cref="PanelId"/> and a numbered face (1..6).
/// </summary>
public sealed record DrillingResponse(
    string Id,
    string PanelId,
    string Name,
    int FaceNumber,
    string Preset,
    bool Applied,
    int Position,
    DrillingLine Line,
    IReadOnlyList<DrillingHole> Holes,
    int? ReferenceEdge = null,
    double? EdgeOffsetMm = null);

/// <summary>
/// A through-cutout layout ("вырез": скругления, пазы, выпилы) stored separately from <see cref="PanelResponse"/>,
/// referencing its target panel by <see cref="PanelId"/>, a numbered face (1..6) for the drawing,
/// and an adjacent base reference face (1..6).
/// </summary>
public sealed record CutoutResponse(
    string Id,
    string PanelId,
    string Name,
    int FaceNumber,
    int ReferenceEdge,
    string Preset,
    bool Applied,
    int Position,
    IReadOnlyList<CutoutShape> Shapes);

/// <summary>
/// A saved PanelContainer with its panels and nested containers. <c>Transformation</c> is the
/// placement in the parent container (in the model for a top-level container), 16 values, inches.
/// </summary>
public sealed record PanelContainerResponse(
    string Id,
    string Name,
    string? Color,
    IReadOnlyList<double>? Transformation,
    IReadOnlyList<PanelResponse> Panels,
    IReadOnlyList<PanelContainerResponse> Containers)
{
    public IEnumerable<PanelContainerResponse> SelfAndDescendants() =>
        new[] { this }.Concat(Containers.SelectMany(child => child.SelfAndDescendants()));
}

/// <summary>A saved panel. Coordinates and <c>Transformation</c> are relative to its PanelContainer.</summary>
public sealed record PanelResponse(
    string Id,
    string Name,
    double WidthMm,
    double HeightMm,
    double ThicknessMm,
    IReadOnlyList<PanelFace> Faces,
    double XMm,
    double YMm,
    double ZMm,
    IReadOnlyList<double>? Transformation);

public sealed record CreateProjectRequest(string Name);

/// <summary>The result of saving a PanelContainer (with its content) from SketchUp into a project.</summary>
public sealed record SavePanelContainerResult(ProjectResponse Project, PanelContainerResponse PanelContainer, bool Created);

/// <summary>The result of loading a project into SketchUp.</summary>
public sealed record LoadProjectResult(string ProjectId, int ContainerCount, int PanelCount);

/// <summary>The result of unloading a project from SketchUp.</summary>
public sealed record UnloadProjectResult(string ProjectId, int ContainerCount, int PanelCount);

/// <summary>
/// A new empty PanelContainer. The name is optional (SketchUp generates one);
/// <c>ParentId</c> creates it inside that container of the project, otherwise it is top-level.
/// </summary>
public sealed record CreatePanelContainerRequest(string? Name, string? ParentId);

/// <summary>Size and optional name of a new panel, in millimetres.</summary>
public sealed record AddPanelRequest(double WidthMm, double HeightMm, double ThicknessMm, string? Name = null);

/// <summary>A deep copy of a PanelContainer; the name is optional ("&lt;name&gt; (копия)" by default).</summary>
public sealed record CopyPanelContainerRequest(string? Name);

/// <summary>A PanelContainer or panel to select in SketchUp.</summary>
public sealed record SelectObjectRequest(string Id);

/// <summary>Hides or shows a PanelContainer or panel in SketchUp (toggles when <c>Visible</c> is omitted).</summary>
public sealed record SetObjectVisibilityRequest(string Id, bool? Visible = null);

public sealed record SetObjectVisibilityResult(string Id, bool Visible);

public sealed record ChangeProjectPropertiesRequest(string Name);

public sealed record ChangePanelContainerPropertiesRequest(string Name);

public sealed record ChangePanelPropertiesRequest(string Name);

/// <summary>Edge banding and/or base datum face updates for a panel's numbered faces (1..6).</summary>
public sealed record UpdatePanelFacesRequest(
    IReadOnlyList<PanelFaceEdgeUpdate>? Faces = null,
    IReadOnlyList<int>? BaseFaces = null);

/// <summary>Rotates a panel around one of the parent container's axes (<c>x</c>, <c>y</c> or <c>z</c>).</summary>
public sealed record RotatePanelRequest(string Axis, double AngleDeg = 90);

/// <summary>Moves a panel to exact coordinates relative to its parent PanelContainer, in millimetres.</summary>
public sealed record MovePanelRequest(double XMm, double YMm, double ZMm);

/// <summary>
/// Creates a drilling layout ("присадка") referencing a panel and one of its numbered faces (1..6),
/// either from a Master 32 / Hettich Rastex 15 / dowel preset or with explicit functional holes.
/// </summary>
public sealed record CreateDrillingRequest(
    string PanelId,
    int FaceNumber,
    string? Preset = "custom",
    string? Name = null,
    int? ReferenceEdge = null,
    double? EdgeOffsetMm = null,
    double? ThicknessOffsetMm = null,
    double? StartOffsetMm = null,
    double? EndOffsetMm = null,
    double? StepMm = null,
    string? LayoutMode = null,
    int? Count = null,
    bool? RastexFirst = null,
    double? DiameterMm = null,
    double? DepthMm = null,
    double? DowelDiameterMm = null,
    double? DowelDepthMm = null,
    bool? CreatePairedEdgeDrilling = null,
    double? PairedEdgeDiameterMm = null,
    bool? ApplyImmediately = null,
    DrillingLine? Line = null,
    IReadOnlyList<DrillingHole>? Holes = null,
    bool? SyncSketchup = null);

public sealed record CreateDrillingResult(
    ProjectResponse Project,
    IReadOnlyList<DrillingResponse> Created);

public sealed record UpdateDrillingRequest(
    string Name,
    int FaceNumber,
    string Preset,
    DrillingLine Line,
    IReadOnlyList<DrillingHole> Holes,
    int? ReferenceEdge = null,
    double? EdgeOffsetMm = null);

public sealed record ApplyDrillingRequest(bool Applied = true);

/// <summary>
/// Creates a through-cutout layout ("вырез") referencing a panel, a numbered face (1..6) where the
/// cutout drawing is placed, and an adjacent base reference face (1..6), either from a preset
/// (corner_fillet, edge_fillets, all_corners_fillet, edge_notch, corner_notch, inner_rect, inner_circle)
/// or with explicit functional shapes.
/// </summary>
public sealed record CreateCutoutRequest(
    string PanelId,
    int FaceNumber,
    int? ReferenceEdge = null,
    string? Preset = "edge_notch",
    string? Name = null,
    string? Corner = null,
    string? PositionMode = null,
    double? OffsetMm = null,
    double? EndOffsetMm = null,
    double? StepMm = null,
    int? Count = null,
    double? EdgeOffsetMm = null,
    double? WidthMm = null,
    double? DepthMm = null,
    double? RadiusMm = null,
    double? CornerRadiusMm = null,
    int? Segments = null,
    bool? ApplyImmediately = null,
    IReadOnlyList<CutoutShape>? Shapes = null,
    bool? SyncSketchup = null);

public sealed record CreateCutoutResult(
    ProjectResponse Project,
    CutoutResponse Created);

public sealed record UpdateCutoutRequest(
    string Name,
    int FaceNumber,
    int ReferenceEdge,
    string Preset,
    IReadOnlyList<CutoutShape> Shapes);

public sealed record ApplyCutoutRequest(bool Applied = true);

/// <summary>Metadata of a LayOut (.layout) drawing stored in PostgreSQL.</summary>
public sealed record LayoutDrawingSummaryResponse(
    string Id,
    string ProjectId,
    string Name,
    string FileName,
    string PageFormat,
    int PageCount,
    int UniquePanelCount,
    int TotalPanelCount,
    int TotalHoleCount,
    int SizeBytes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record LayoutDrawingListResponse(IReadOnlyList<LayoutDrawingSummaryResponse> Items);

public sealed record GenerateLayoutDrawingRequest(
    string? Name = null,
    string? ContainerId = null,
    bool OpenInLayout = true,
    double? SheetLengthMm = null,
    double? SheetWidthMm = null,
    double? KerfMm = null,
    double? TrimMm = null);

public sealed record GenerateLayoutDrawingResult(
    LayoutDrawingSummaryResponse Drawing,
    [property: System.Text.Json.Serialization.JsonPropertyName("has_3d_view")] bool Has3dView,
    bool OpenedInLayout,
    string? LocalFilePath);

public sealed record OpenLayoutDrawingResult(
    string DrawingId,
    string FileName,
    string FilePath,
    bool Launched);
