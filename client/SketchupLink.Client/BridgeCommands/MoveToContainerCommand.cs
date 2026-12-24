namespace SketchupLink.Client.Commands;

/// <summary>
/// Moves a panel or a PanelContainer into another PanelContainer, keeping its placement.
/// <c>containerId</c> null moves it to the model root.
/// </summary>
public sealed class MoveToContainerCommand(string id, string? containerId)
{
    public async Task<SketchUpObject> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<MoveToContainerResponse>(
            new
            {
                command = "move_to_container",
                id,
                container_id = containerId
            },
            cancellationToken);

        response.EnsureSuccess();

        return response.Object
            ?? throw new InvalidOperationException("SketchUp did not return the moved object.");
    }
}
