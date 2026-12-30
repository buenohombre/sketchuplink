using System.Text.Json.Serialization;

namespace SketchupLink.Client.Commands;

/// <summary>
/// Synchronizes all Cutout objects for a panel into SketchUp and rebuilds the panel's
/// cutout markup and applied 3D through-cuts.
/// </summary>
public sealed class SyncPanelCutoutsCommand(string panelId, IReadOnlyList<Cutout> cutouts)
{
    public async Task ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<SyncPanelCutoutsResponse>(
            new Request("sync_panel_cutouts", panelId, cutouts),
            cancellationToken);

        response.EnsureSuccess("SketchUp could not sync panel cutouts.");
    }

    private sealed record Request(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("panel_id")] string PanelId,
        [property: JsonPropertyName("cutouts")] IReadOnlyList<Cutout> Cutouts);
}
