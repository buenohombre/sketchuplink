using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class ExportLayoutDrawingResponse : BridgeResponse
{
    [JsonPropertyName("file_path")]
    public string? FilePath { get; init; }

    [JsonPropertyName("page_count")]
    public int PageCount { get; init; }

    [JsonPropertyName("size_bytes")]
    public int SizeBytes { get; init; }

    [JsonPropertyName("has_3d_view")]
    public bool Has3dView { get; init; }
}
