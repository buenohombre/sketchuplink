namespace SketchupLink.Client.Data;

/// <summary>A panel saved in a PanelContainer.</summary>
public sealed class PanelEntity
{
    /// <summary>The <c>id</c> attribute of the SketchUp group; kept when the project is loaded.</summary>
    public required string Id { get; set; }

    public required string ContainerId { get; set; }
    public PanelContainerEntity? Container { get; set; }

    /// <summary>Order of the panel in the container.</summary>
    public int Position { get; set; }

    public required string Name { get; set; }

    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    public double ThicknessMm { get; set; }

    /// <summary>Serialized JSON array of the 6 numbered faces (1..6) including edge banding on faces 1..4.</summary>
    public string FacesJson { get; set; } = PanelFaces.DefaultJson;

    /// <summary>Origin relative to the PanelContainer group, for display; the placement is <see cref="Transformation"/>.</summary>
    public double XMm { get; set; }
    public double YMm { get; set; }
    public double ZMm { get; set; }

    /// <summary>Transformation relative to the PanelContainer group: 16 values of <c>Geom::Transformation#to_a</c> (inches).</summary>
    public double[]? Transformation { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
