using System.Text.Json.Serialization;

namespace SketchupLink.Client.Commands;

/// <summary>
/// Synchronizes all Drilling objects for a panel into SketchUp and rebuilds the panel's
/// marking lines and applied 3D holes.
/// </summary>
public sealed class SyncPanelDrillingsCommand(string panelId, IReadOnlyList<Drilling> drillings)
{
    public async Task ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<SyncPanelDrillingsResponse>(
            new Request("sync_panel_drillings", panelId, drillings),
            cancellationToken);

        response.EnsureSuccess("SketchUp could not sync panel drillings.");
    }

    private sealed record Request(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("panel_id")] string PanelId,
        [property: JsonPropertyName("drillings")] IReadOnlyList<Drilling> Drillings);
}
