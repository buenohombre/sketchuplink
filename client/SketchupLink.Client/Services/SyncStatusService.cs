using System.Reactive.Linq;
using System.Reactive.Subjects;
using SketchupLink.Client.Api;

namespace SketchupLink.Client.Services;

/// <summary>
/// Current state of the SketchUp → PostgreSQL synchronization. The web page receives every
/// change through <see cref="Changes"/> (Server-Sent Events).
/// </summary>
public sealed class SyncStatusService : IDisposable
{
    private readonly object _gate = new();
    private readonly BehaviorSubject<SyncStatusResponse> _status = new(new SyncStatusResponse(
        "idle",
        "Изменений пока не было",
        null,
        null,
        null,
        null,
        DateTimeOffset.UtcNow));

    public SyncStatusResponse Current => _status.Value;

    /// <summary>The current status followed by every change.</summary>
    public IObservable<SyncStatusResponse> Changes => _status.AsObservable();

    public void Syncing(string projectId, string? projectName, string what) =>
        Publish(current => current with
        {
            State = "syncing",
            Message = $"Сохранение {Describe(projectName)}: {what}…",
            ProjectId = projectId,
            ProjectName = projectName,
            Changes = null
        });

    public void Saved(string projectId, string? projectName, SyncChanges changes, string source)
    {
        var now = DateTimeOffset.UtcNow;
        var summary = changes.IsEmpty ? "без изменений" : FormatChanges(changes);
        Publish(current => current with
        {
            State = "saved",
            Message = $"{source}: {Describe(projectName)} — {summary}",
            ProjectId = projectId,
            ProjectName = projectName,
            Changes = changes,
            LastSavedAt = now
        });
    }

    public void Failed(string? projectId, string? projectName, string error) =>
        Publish(current => current with
        {
            State = "error",
            Message = $"Не удалось сохранить {Describe(projectName)}: {error}",
            ProjectId = projectId,
            ProjectName = projectName,
            Changes = null
        });

    public void Dispose() => _status.Dispose();

    private void Publish(Func<SyncStatusResponse, SyncStatusResponse> update)
    {
        lock (_gate)
        {
            _status.OnNext(update(_status.Value) with { UpdatedAt = DateTimeOffset.UtcNow });
        }
    }

    private static string Describe(string? projectName) =>
        projectName is null ? "проекта" : $"проекта «{projectName}»";

    public static string FormatChanges(SyncChanges changes)
    {
        var parts = new List<string>();
        Add(parts, changes.ContainersAdded, "добавлено контейнеров");
        Add(parts, changes.ContainersUpdated, "изменено контейнеров");
        Add(parts, changes.ContainersRemoved, "удалено контейнеров");
        Add(parts, changes.PanelsAdded, "добавлено панелей");
        Add(parts, changes.PanelsUpdated, "изменено панелей");
        Add(parts, changes.PanelsRemoved, "удалено панелей");
        return string.Join(", ", parts);

        static void Add(List<string> parts, int count, string label)
        {
            if (count > 0)
            {
                parts.Add($"{label}: {count}");
            }
        }
    }
}
