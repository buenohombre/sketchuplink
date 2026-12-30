namespace SketchupLink.Client.Data;

/// <summary>
/// A drilling layout ("присадка") stored separately from <see cref="PanelEntity"/>,
/// referencing its panel by <see cref="PanelId"/> and targeting a specific numbered face (1..6).
/// </summary>
public sealed class DrillingEntity
{
    public required string Id { get; set; }

    /// <summary>Reference to the panel this drilling belongs to.</summary>
    public required string PanelId { get; set; }
    public PanelEntity? Panel { get; set; }

    /// <summary>Display order in the panel's drilling subtree.</summary>
    public int Position { get; set; }

    public required string Name { get; set; }

    /// <summary>Numbered panel face (1: Ш1, 2: Ш2, 3: В1, 4: В2, 5: Верх +Z, 6: Низ -Z).</summary>
    public int FaceNumber { get; set; }

    /// <summary>
    /// Base reference edge (1: Ш1, 2: Ш2, 3: В1, 4: В2) from which <see cref="EdgeOffsetMm"/> is measured
    /// on flat faces (5/6). Null for edge faces (1..4) or custom drillings without a base edge.
    /// </summary>
    public int? ReferenceEdge { get; set; }

    /// <summary>Distance in millimetres from <see cref="ReferenceEdge"/> to the marking line on flat faces (5/6).</summary>
    public double? EdgeOffsetMm { get; set; }

    /// <summary>Preset identifier (e.g. rastex15_cam, rastex15_edge, master32_rastex_dowel_edge, dowel_edge, custom).</summary>
    public required string Preset { get; set; }

    /// <summary>Whether the holes are currently applied (cut as 3D holes) to the panel geometry.</summary>
    public bool Applied { get; set; }

    /// <summary>Marking line coordinates on the target face in millimetres.</summary>
    public double LineStartUMm { get; set; }
    public double LineStartVMm { get; set; }
    public double LineEndUMm { get; set; }
    public double LineEndVMm { get; set; }

    /// <summary>Functional hole definitions serialized as JSONB: [{ u_mm, v_mm, diameter_mm, depth_mm, kind }].</summary>
    public required string HolesJson { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
