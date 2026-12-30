using System.Text.Json.Serialization;

namespace SketchupLink.Client.Commands;

public sealed class AddPanelsBatchCommand
{
    private readonly IReadOnlyList<PanelSpec> _panels;

    public AddPanelsBatchCommand(IReadOnlyList<PanelSpec> panels)
    {
        if (panels.Count == 0)
        {
            throw new ArgumentException("At least one panel is required.", nameof(panels));
        }
        if (panels.Count > 1000)
        {
            throw new ArgumentException("A batch cannot contain more than 1000 panels.", nameof(panels));
        }
        _panels = panels;
    }

    public async Task<IReadOnlyList<Panel>> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<AddPanelsBatchResponse>(
            new
            {
                command = "add_panels_batch",
                panels = _panels
            },
            cancellationToken);

        response.EnsureSuccess("SketchUp rejected the batch command.");
        return response.Objects;
    }
}

public sealed record PanelSpec(
    [property: JsonPropertyName("width_mm")] double width_mm,
    [property: JsonPropertyName("height_mm")] double height_mm,
    [property: JsonPropertyName("thickness_mm")] double thickness_mm,
    [property: JsonPropertyName("x_mm")] double x_mm = 0,
    [property: JsonPropertyName("y_mm")] double y_mm = 0,
    [property: JsonPropertyName("z_mm")] double z_mm = 0,
    [property: JsonPropertyName("container_id")] string? container_id = null,
    [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? name = null);
