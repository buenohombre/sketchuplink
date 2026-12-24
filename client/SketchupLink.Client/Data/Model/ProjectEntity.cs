namespace SketchupLink.Client.Data;

/// <summary>A project: a named tree of PanelContainers that can be loaded into SketchUp.</summary>
public sealed class ProjectEntity
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>All containers of the project (top-level and nested).</summary>
    public List<PanelContainerEntity> PanelContainers { get; set; } = [];
}
