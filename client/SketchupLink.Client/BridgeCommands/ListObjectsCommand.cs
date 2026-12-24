namespace SketchupLink.Client.Commands;

public sealed class ListObjectsCommand
{
    public async Task<IReadOnlyList<SketchUpObject>> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<ListObjectsResponse>(
            new { command = "list_objects" },
            cancellationToken);

        response.EnsureSuccess();
        return response.Objects;
    }
}
