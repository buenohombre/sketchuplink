namespace SketchupLink.Client.Data;

/// <summary>
/// A generated SketchUp LayOut (.layout) furniture technical drawing stored in PostgreSQL
/// (summary specification + deduplicated panels + drilling maps).
/// </summary>
public sealed class LayoutDrawingEntity
{
    public required string Id { get; set; }
    public required string ProjectId { get; set; }
    public ProjectEntity? Project { get; set; }

    public required string Name { get; set; }
    public required string FileName { get; set; }
    public required string PageFormat { get; set; }

    public int PageCount { get; set; }
    public int UniquePanelCount { get; set; }
    public int TotalPanelCount { get; set; }
    public int TotalHoleCount { get; set; }
    public int SizeBytes { get; set; }

    /// <summary>Binary .layout payload stored in the separate layout_drawing_contents table.</summary>
    public LayoutDrawingContentEntity? BinaryContent { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
