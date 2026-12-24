using System.Text.Json.Serialization;

namespace SketchupLink.Client.Commands;

/// <summary>Updates a PanelContainer's name and/or color in SketchUp via <c>update_object</c>.</summary>
public sealed class UpdatePanelContainerCommand(string id, string? name = null, string? color = null)
{
    public async Task<PanelContainer> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        if (name is not null)
        {
            properties["name"] = name;
        }
        if (color is not null)
        {
            properties["color"] = color;
        }
        if (properties.Count == 0)
        {
            throw new InvalidOperationException("No properties were provided for update.");
        }

        var response = await session.SendRequestAsync<UpdateObjectResponse>(
            new Request("update_object", id, properties),
            cancellationToken);

        response.EnsureSuccess();
        return response.Object as PanelContainer
            ?? throw new InvalidOperationException("SketchUp did not return the updated PanelContainer.");
    }

    private sealed record Request(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("properties")] IReadOnlyDictionary<string, string> Properties);
}
