using System.Text.Json.Serialization;

namespace SketchupLink.Client.Commands;

/// <summary>
/// Rotates a panel in SketchUp in place around its center along one of the parent container's
/// principal axes (<c>x</c>, <c>y</c> or <c>z</c>) by <paramref name="angleDeg"/> degrees.
/// </summary>
public sealed class RotatePanelCommand(string id, string axis, double angleDeg = 90)
{
    public async Task<Panel> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<RotatePanelResponse>(
            new Request("rotate_panel", id, axis, angleDeg),
            cancellationToken);

        response.EnsureSuccess();

        return response.Object as Panel
            ?? throw new InvalidOperationException("SketchUp did not return the rotated Panel.");
    }

    private sealed record Request(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("axis")] string Axis,
        [property: JsonPropertyName("angle_deg")] double AngleDeg);
}
