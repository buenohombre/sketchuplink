using System.Reactive.Linq;
using System.Reactive.Subjects;
using SketchupLink.Client.Api;

namespace SketchupLink.Client.Services;

/// <summary>
/// Tracks the currently selected Panel or PanelContainer in SketchUp (reported by
/// SelectionObserver) and broadcasts updates to connected WebUI clients over SSE.
/// </summary>
public sealed class SketchupSelectionService : IDisposable
{
    private readonly object _gate = new();
    private readonly BehaviorSubject<SketchupSelectionResponse> _selection =
        new(new SketchupSelectionResponse(null, null, DateTimeOffset.UtcNow));

    public SketchupSelectionResponse Current => _selection.Value;

    public IObservable<SketchupSelectionResponse> Changes => _selection.AsObservable();

    public SketchupSelectionResponse Update(string? objectId, string? projectId)
    {
        var normalizedObjectId = string.IsNullOrWhiteSpace(objectId) ? null : objectId.Trim();
        var normalizedProjectId = string.IsNullOrWhiteSpace(projectId) ? null : projectId.Trim();
        lock (_gate)
        {
            var next = new SketchupSelectionResponse(normalizedObjectId, normalizedProjectId, DateTimeOffset.UtcNow);
            _selection.OnNext(next);
            return next;
        }
    }

    public void Dispose() => _selection.Dispose();
}
