namespace SketchupLink.Client.Data;

/// <summary>
/// Binary payload (.layout document bytes) stored separately from <see cref="LayoutDrawingEntity"/>
/// so listing and querying drawing metadata never touches the large bytea column.
/// </summary>
public sealed class LayoutDrawingContentEntity
{
    public required string LayoutDrawingId { get; set; }
    public LayoutDrawingEntity? LayoutDrawing { get; set; }

    /// <summary>Raw binary contents of the .layout document (PostgreSQL bytea).</summary>
    public required byte[] Content { get; set; }
}
