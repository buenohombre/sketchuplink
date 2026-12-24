using System.Text.Json.Serialization;

namespace SketchupLink.Client;

/// <summary>
/// A PanelContainer: a SketchUp group with panels and nested PanelContainers. Snapshots
/// returned by the project commands fill <see cref="Panels"/> and <see cref="Containers"/>.
/// </summary>
public sealed record PanelContainer : SketchUpObject
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("color")]
    public string? Color { get; init; }

    /// <summary>The project of a top-level container (nested ones belong to the project of their root).</summary>
    [JsonPropertyName("project_id")]
    public string? ProjectId { get; init; }

    /// <summary>The parent PanelContainer; null at the model root.</summary>
    [JsonPropertyName("container_id")]
    public string? ContainerId { get; init; }

    /// <summary>Placement in the parent (in the model at the root): 16 values of Geom::Transformation#to_a (inches).</summary>
    [JsonPropertyName("transformation")]
    public List<double>? Transformation { get; init; }

    [JsonPropertyName("panel_ids")]
    public List<string> PanelIds { get; init; } = [];

    [JsonPropertyName("container_ids")]
    public List<string> ContainerIds { get; init; } = [];

    [JsonPropertyName("panels")]
    public List<Panel> Panels { get; init; } = [];

    [JsonPropertyName("containers")]
    public List<PanelContainer> Containers { get; init; } = [];

    /// <summary>This container and all nested ones, depth first.</summary>
    public IEnumerable<PanelContainer> SelfAndDescendants() =>
        new[] { this }.Concat(Containers.SelectMany(child => child.SelfAndDescendants()));
}
