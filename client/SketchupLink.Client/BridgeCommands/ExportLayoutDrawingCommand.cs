using System.Text.Json.Serialization;
using SketchupLink.Client.Services;

namespace SketchupLink.Client.Commands;

/// <summary>
/// Asks SketchUp's embedded LayOut Ruby API to generate a native .layout technical drawing
/// document from a deduplicated furniture drawing specification.
/// </summary>
public sealed class ExportLayoutDrawingCommand(LayoutDrawingSpec spec, string? outputPath = null)
{
    public async Task<ExportLayoutDrawingBridgeResult> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var request = outputPath is null
            ? (object)new ExportRequest("export_layout_drawing", spec)
            : new ExportRequestWithPath("export_layout_drawing", spec, outputPath);

        var response = await session.SendRequestAsync<ExportLayoutDrawingResponse>(
            request,
            cancellationToken);

        response.EnsureSuccess("SketchUp could not generate the LayOut drawing.");
        if (string.IsNullOrWhiteSpace(response.FilePath))
        {
            throw new InvalidOperationException("SketchUp did not return the generated .layout file path.");
        }

        return new ExportLayoutDrawingBridgeResult(
            response.FilePath,
            response.PageCount,
            response.SizeBytes,
            response.Has3dView);
    }

    private sealed record ExportRequest(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("spec")] LayoutDrawingSpec Spec);

    private sealed record ExportRequestWithPath(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("spec")] LayoutDrawingSpec Spec,
        [property: JsonPropertyName("output_path")] string OutputPath);
}

public sealed record ExportLayoutDrawingBridgeResult(
    string FilePath,
    int PageCount,
    int SizeBytes,
    bool Has3dView);
