using System.Text.Json.Serialization;

namespace SketchupLink.Client.Commands;

/// <summary>
/// Creates a PanelContainer (at the model root or inside <c>parentId</c>) and moves the given
/// panels and containers into it, keeping their placement.
/// </summary>
public sealed class AddPanelContainerCommand(
    IReadOnlyList<string>? panelIds = null,
    IReadOnlyList<string>? containerIds = null,
    string? name = null,
    string? color = null,
    string? parentId = null)
{
    public async Task<PanelContainer> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<AddPanelContainerResponse>(
            new Request(
                "add_panel_container",
                name,
                color,
                panelIds?.ToArray() ?? [],
                containerIds?.ToArray() ?? [],
                parentId),
            cancellationToken);

        response.EnsureSuccess();

        return response.Object
            ?? throw new InvalidOperationException("SketchUp did not return the created PanelContainer.");
    }

    private sealed record Request(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
        [property: JsonPropertyName("color"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Color,
        [property: JsonPropertyName("panel_ids")] IReadOnlyList<string> PanelIds,
        [property: JsonPropertyName("container_ids")] IReadOnlyList<string> ContainerIds,
        [property: JsonPropertyName("container_id"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ContainerId);
}
