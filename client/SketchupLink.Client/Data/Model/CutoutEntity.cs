namespace SketchupLink.Client.Data;

/// <summary>
/// A through-cutout layout ("вырез": скругления углов, прямоугольные пазы/выпилы, круглые вырезы)
/// stored separately from <see cref="PanelEntity"/>, referencing its panel by <see cref="PanelId"/>,
/// targeting a specific numbered face (1..6) and a base reference face (1..6) from which the drawing is made.
/// </summary>
public sealed class CutoutEntity
{
    public required string Id { get; set; }

    /// <summary>Reference to the panel this cutout belongs to.</summary>
    public required string PanelId { get; set; }
    public PanelEntity? Panel { get; set; }

    /// <summary>Display order in the panel's cutout subtree.</summary>
    public int Position { get; set; }

    public required string Name { get; set; }

    /// <summary>Numbered panel face where the cutout drawing is placed (1..6; typically 5: Верх or 6: Низ).</summary>
    public int FaceNumber { get; set; }

    /// <summary>
    /// Base reference face (adjacent to <see cref="FaceNumber"/>) from which the cutout drawing is measured/anchored
    /// (e.g. 1: Ш1, 2: Ш2, 3: В1, 4: В2 on flat faces 5/6).
    /// </summary>
    public int ReferenceEdge { get; set; }

    /// <summary>Preset identifier (e.g. corner_fillet, edge_fillets, all_corners_fillet, edge_notch, corner_notch, inner_rect, inner_circle, custom).</summary>
    public required string Preset { get; set; }

    /// <summary>Whether the cutouts are currently applied (through-cut in 3D) to the panel geometry.</summary>
    public bool Applied { get; set; }

    /// <summary>Functional cutout shape definitions serialized as JSONB.</summary>
    public required string ShapesJson { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
