namespace SketchupLink.Client.Commands;

public sealed class DeleteObjectCommand(string id)
{
    public string Id { get; } = id;

    public async Task<DeleteResult> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<DeleteObjectResponse>(
            new { command = "delete_object", id = Id },
            cancellationToken);

        response.EnsureSuccess();

        return response.Result
            ?? throw new InvalidOperationException("SketchUp did not return a delete result.");
    }
}
