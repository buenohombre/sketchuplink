namespace SketchupLink.Client.Data;

/// <summary>
/// A PanelContainer saved in a project: the SketchUp group that contains panels and other
/// PanelContainers. Top-level containers have no <see cref="ParentContainerId"/>.
/// </summary>
public sealed class PanelContainerEntity
{
    /// <summary>The <c>id</c> attribute of the SketchUp group; kept when the project is loaded.</summary>
    public required string Id { get; set; }

    /// <summary>The project of the outermost container (the same for the whole tree).</summary>
    public required string ProjectId { get; set; }
    public ProjectEntity? Project { get; set; }

    /// <summary>The containing PanelContainer; null for a top-level container.</summary>
    public string? ParentContainerId { get; set; }
    public PanelContainerEntity? ParentContainer { get; set; }
    public List<PanelContainerEntity> Children { get; set; } = [];

    /// <summary>Order among the siblings (top-level containers of the project or children of the parent).</summary>
    public int Position { get; set; }

    public required string Name { get; set; }

    /// <summary><c>#RRGGBB</c> or <c>R,G,B</c>.</summary>
    public string? Color { get; set; }

    /// <summary>
    /// Placement in the parent container (in the model for a top-level container):
    /// 16 values of <c>Geom::Transformation#to_a</c> (inches).
    /// </summary>
    public double[]? Transformation { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<PanelEntity> Panels { get; set; } = [];
}
