using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using SketchupLink.Client.Services;

namespace SketchupLink.Client.Api;

/// <summary>Routes used by the SketchUp plugin and the sync indicator of the web page.</summary>
public static class SketchupEventEndpoints
{
    public static WebApplication MapSketchupEventEndpoints(this WebApplication app)
    {
        app.MapPost("/api/sketchup/changes", async Task<Ok<SketchupChangesResponse>> (
            SketchupChangesRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.ApplySketchupChangesAsync(request.Changes, cancellationToken)))
        .WithTags("SketchUp Events")
        .WithName("ApplySketchupChanges")
        .WithSummary("Receive a batch of changes from the plugin's sync queue")
        .WithDescription("panel_container / panel: insert or update (new objects are appended to their parent); deleted: remove the PanelContainer (with its content) or panel. Objects whose project or parent container is not stored are skipped and listed in the response.")
        .ProducesProblem(StatusCodes.Status400BadRequest);

        app.MapPost("/api/sketchup/select", async Task<NoContent> (
            SelectObjectRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
        {
            await service.SelectInSketchupAsync(request.Id, cancellationToken);
            return TypedResults.NoContent();
        })
        .WithTags("SketchUp")
        .WithName("SelectInSketchup")
        .WithSummary("Select a PanelContainer or a panel in SketchUp")
        .WithDescription("The containers around the object are opened for editing.")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        app.MapPost("/api/sketchup/visibility", async Task<Ok<SetObjectVisibilityResult>> (
            SetObjectVisibilityRequest request,
            IProjectService service,
            CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.SetVisibilityInSketchupAsync(
                request.Id,
                request.Visible,
                cancellationToken)))
        .WithTags("SketchUp")
        .WithName("SetVisibilityInSketchup")
        .WithSummary("Hide or show a PanelContainer or a panel group in SketchUp")
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        app.MapGet("/api/sketchup/sync-status", Ok<SyncStatusResponse> (SyncStatusService status) =>
            TypedResults.Ok(status.Current))
        .WithTags("Sync status")
        .WithName("GetSyncStatus")
        .WithSummary("Current state of the SketchUp → PostgreSQL synchronization");

        app.MapGet("/api/sketchup/sync-status/stream", (
            SyncStatusService status,
            IOptions<JsonOptions> jsonOptions,
            CancellationToken cancellationToken) =>
            TypedResults.ServerSentEvents(
                StreamAsync(status.Changes, jsonOptions.Value.SerializerOptions, cancellationToken),
                eventType: "status"))
        .WithTags("Sync status")
        .WithName("StreamSyncStatus")
        .WithSummary("Server-Sent Events: the current sync status, then every change");

        app.MapPost("/api/sketchup/selection", Ok<SketchupSelectionResponse> (
            SketchupSelectionRequest request,
            SketchupSelectionService selection) =>
            TypedResults.Ok(selection.Update(request.ObjectId, request.ProjectId)))
        .WithTags("SketchUp Events")
        .WithName("ReportSketchupSelection")
        .WithSummary("Receive the current selection from the plugin's SelectionObserver");

        app.MapGet("/api/sketchup/selection", Ok<SketchupSelectionResponse> (SketchupSelectionService selection) =>
            TypedResults.Ok(selection.Current))
        .WithTags("SketchUp Events")
        .WithName("GetSketchupSelection")
        .WithSummary("Current SketchUp selection (Panel or PanelContainer ID)");

        app.MapGet("/api/sketchup/selection/stream", (
            SketchupSelectionService selection,
            IOptions<JsonOptions> jsonOptions,
            CancellationToken cancellationToken) =>
            TypedResults.ServerSentEvents(
                StreamAsync(selection.Changes, jsonOptions.Value.SerializerOptions, cancellationToken),
                eventType: "selection"))
        .WithTags("SketchUp Events")
        .WithName("StreamSketchupSelection")
        .WithSummary("Server-Sent Events: the current SketchUp selection, then every change");

        return app;
    }

    private static async IAsyncEnumerable<string> StreamAsync<T>(
        IObservable<T> source,
        JsonSerializerOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateBounded<T>(new BoundedChannelOptions(16)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });
        using var subscription = source.Subscribe(item => channel.Writer.TryWrite(item));

        await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken))
        {
            yield return JsonSerializer.Serialize(item, options);
        }
    }
}
