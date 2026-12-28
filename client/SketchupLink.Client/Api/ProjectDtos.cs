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

/// <summary>A project with its tree of PanelContainers and separately stored Drillings.</summary>
public sealed record ProjectResponse(
    string Id,
    string Name,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<PanelContainerResponse> PanelContainers,
    IReadOnlyList<DrillingResponse> Drillings)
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
    IReadOnlyList<DrillingHole> Holes);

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
    double WidthMm,
    double HeightMm,
    double ThicknessMm,
    double? EdgeFrontMm,
    double? EdgeBackMm,
    double? EdgeLeftMm,
    double? EdgeRightMm,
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

/// <summary>Size of a new panel, in millimetres.</summary>
public sealed record AddPanelRequest(double WidthMm, double HeightMm, double ThicknessMm);

/// <summary>A deep copy of a PanelContainer; the name is optional ("&lt;name&gt; (копия)" by default).</summary>
public sealed record CopyPanelContainerRequest(string? Name);

/// <summary>A PanelContainer or panel to select in SketchUp.</summary>
public sealed record SelectObjectRequest(string Id);

/// <summary>Hides or shows a PanelContainer or panel in SketchUp (toggles when <c>Visible</c> is omitted).</summary>
public sealed record SetObjectVisibilityRequest(string Id, bool? Visible = null);

public sealed record SetObjectVisibilityResult(string Id, bool Visible);

public sealed record ChangeProjectPropertiesRequest(string Name);

public sealed record ChangePanelContainerPropertiesRequest(string Name);

/// <summary>Edge banding thickness in millimetres for each of the 4 panel sides (null = no edge banding).</summary>
public sealed record UpdatePanelEdgesRequest(
    double? EdgeFrontMm,
    double? EdgeBackMm,
    double? EdgeLeftMm,
    double? EdgeRightMm);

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
    IReadOnlyList<DrillingHole>? Holes = null);

public sealed record CreateDrillingResult(
    ProjectResponse Project,
    IReadOnlyList<DrillingResponse> Created);

public sealed record UpdateDrillingRequest(
    string Name,
    int FaceNumber,
    string Preset,
    DrillingLine Line,
    IReadOnlyList<DrillingHole> Holes);

public sealed record ApplyDrillingRequest(bool Applied = true);
