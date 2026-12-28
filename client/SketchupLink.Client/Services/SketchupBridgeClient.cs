using System.Net.Sockets;
using SketchupLink.Client.Api;
using SketchupLink.Client.Commands;

namespace SketchupLink.Client.Services;

public sealed class SketchupBridgeClient : ISketchupBridgeClient
{
    public Task<PanelContainer> GetSelectedPanelContainerAsync(CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new GetSelectedPanelContainerCommand().ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task<IReadOnlyList<PanelContainer>> LoadProjectAsync(
        ProjectResponse project,
        CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new LoadProjectCommand(project).ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task<UnloadProjectResult> UnloadProjectAsync(
        string projectId,
        string projectName,
        CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new UnloadProjectCommand(projectId, projectName).ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task<IReadOnlyList<PanelContainer>> SaveProjectAsync(
        string projectId,
        string projectName,
        bool allowEmpty,
        CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new SaveProjectCommand(projectId, projectName, allowEmpty).ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task<PanelContainer> CreateProjectPanelContainerAsync(
        string projectId,
        string projectName,
        string? name,
        string? parentId,
        CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new CreateProjectPanelContainerCommand(projectId, projectName, name, parentId)
                .ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task<PanelContainer> AddProjectPanelAsync(
        string projectId,
        string containerId,
        double widthMm,
        double heightMm,
        double thicknessMm,
        CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new AddProjectPanelCommand(projectId, containerId, widthMm, heightMm, thicknessMm)
                .ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task<PanelContainer> CopyProjectPanelContainerAsync(
        string projectId,
        string containerId,
        string? name,
        CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new CopyProjectPanelContainerCommand(projectId, containerId, name)
                .ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task<PanelContainer> UpdatePanelContainerAsync(
        string containerId,
        string? name,
        string? color,
        CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new UpdatePanelContainerCommand(containerId, name, color)
                .ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task<Panel> UpdatePanelEdgesAsync(
        string panelId,
        double? edgeFrontMm,
        double? edgeBackMm,
        double? edgeLeftMm,
        double? edgeRightMm,
        CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new UpdatePanelCommand(panelId)
                .Set("edge_front_mm", edgeFrontMm)
                .Set("edge_back_mm", edgeBackMm)
                .Set("edge_left_mm", edgeLeftMm)
                .Set("edge_right_mm", edgeRightMm)
                .ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task<Panel> RotatePanelAsync(
        string panelId,
        string axis,
        double angleDeg,
        CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new RotatePanelCommand(panelId, axis, angleDeg)
                .ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task<Panel> UpdatePanelPositionAsync(
        string panelId,
        double xMm,
        double yMm,
        double zMm,
        CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new UpdatePanelCommand(panelId)
                .Set("x_mm", xMm)
                .Set("y_mm", yMm)
                .Set("z_mm", zMm)
                .ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task SyncPanelDrillingsAsync(
        string panelId,
        IReadOnlyList<Drilling> drillings,
        CancellationToken cancellationToken) =>
        WithSessionAsync(async session =>
        {
            await new SyncPanelDrillingsCommand(panelId, drillings)
                .ExecuteAsync(session, cancellationToken);
            return true;
        }, cancellationToken);

    public Task<DeleteResult> DeleteObjectAsync(string id, CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new DeleteObjectCommand(id).ExecuteAsync(session, cancellationToken),
            cancellationToken);

    public Task SelectObjectAsync(string id, CancellationToken cancellationToken) =>
        WithSessionAsync(async session =>
        {
            await new SelectObjectCommand(id).ExecuteAsync(session, cancellationToken);
            return true;
        }, cancellationToken);

    public Task<bool> SetObjectVisibilityAsync(string id, bool? visible, CancellationToken cancellationToken) =>
        WithSessionAsync(
            session => new SetObjectVisibilityCommand(id, visible).ExecuteAsync(session, cancellationToken),
            cancellationToken);

    private static async Task<T> WithSessionAsync<T>(
        Func<SketchUpSession, Task<T>> action,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var session = await SketchUpSession.CreateAsync(
                cancellationToken: cancellationToken);
            return await action(session);
        }
        catch (SocketException error)
        {
            throw new SketchupBridgeUnavailableException(error);
        }
        catch (IOException error)
        {
            throw new SketchupBridgeUnavailableException(error);
        }
    }
}

public sealed class SketchupBridgeUnavailableException(Exception innerException)
    : Exception("The SketchUp Ruby bridge is unavailable.", innerException);
