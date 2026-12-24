namespace SketchupLink.Client.Commands;

public sealed class GetObjectCommand(string id)
{
    public string Id { get; } = id;

    public async Task<SketchUpObject> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<GetObjectResponse>(
            new { command = "get_object", id = Id },
            cancellationToken);

        response.EnsureSuccess();

        return response.Object
            ?? throw new InvalidOperationException("SketchUp did not return the object.");
    }
}
