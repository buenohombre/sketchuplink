namespace SketchupLink.Client.Commands;

public sealed class DeleteAllObjectsCommand
{
    public async Task<int> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var objects = await new ListObjectsCommand().ExecuteAsync(session, cancellationToken);
        var deleted = 0;

        foreach (var item in objects)
        {
            await new DeleteObjectCommand(item.Id).ExecuteAsync(session, cancellationToken);
            deleted++;
        }

        return deleted;
    }
}
