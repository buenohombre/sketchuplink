using System.Reactive.Linq;
using DynamicData;
using SketchupLink.Client.Api;

namespace SketchupLink.Client.Services;

/// <summary>
/// In-memory, observable view of the projects stored in PostgreSQL.
/// PostgreSQL is the source of truth: the store is filled at startup and then updated
/// only after a database operation succeeds. Items are immutable snapshots.
/// </summary>
public sealed class ProjectStore : IDisposable
{
    private readonly SourceCache<ProjectResponse, string> _projects = new(project => project.Id);
    private readonly IObservableCache<ProjectSummaryResponse, string> _summaries;

    public ProjectStore()
    {
        _summaries = _projects
            .Connect()
            .Transform(ToSummary)
            .AsObservableCache();
    }

    /// <summary>Change sets of projects. Subscribe to react to additions, updates and removals.</summary>
    public IObservable<IChangeSet<ProjectResponse, string>> Connect() => _projects.Connect();

    /// <summary>Project summaries derived by a DynamicData pipeline, ordered by name.</summary>
    public IReadOnlyList<ProjectSummaryResponse> Summaries =>
        _summaries.Items
            .OrderBy(summary => summary.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

    public ProjectResponse? Find(string id)
    {
        var item = _projects.Lookup(id);
        return item.HasValue ? item.Value : null;
    }

    public void Load(IEnumerable<ProjectResponse> projects)
    {
        _projects.Edit(updater =>
        {
            updater.Clear();
            updater.AddOrUpdate(projects);
        });
    }

    public void AddOrUpdate(ProjectResponse project) => _projects.AddOrUpdate(project);

    public void Remove(string id) => _projects.RemoveKey(id);

    /// <summary>Replaces the given projects with fresh snapshots; IDs missing from <paramref name="loaded"/> are removed.</summary>
    public void Refresh(IReadOnlyCollection<string> ids, IReadOnlyList<ProjectResponse> loaded)
    {
        _projects.Edit(updater =>
        {
            updater.RemoveKeys(ids.Except(loaded.Select(project => project.Id)));
            updater.AddOrUpdate(loaded);
        });
    }

    public void Dispose()
    {
        _summaries.Dispose();
        _projects.Dispose();
    }

    private static ProjectSummaryResponse ToSummary(ProjectResponse project) =>
        new(
            project.Id,
            project.Name,
            project.AllContainers().Count(),
            project.AllContainers().Sum(container => container.Panels.Count),
            project.CreatedAt,
            project.UpdatedAt);
}

/// <summary>Applies migrations, loads projects from PostgreSQL into the store and logs store changes.</summary>
public sealed class ProjectStoreInitializer(
    IProjectRepository repository,
    ProjectStore store,
    ILogger<ProjectStoreInitializer> logger) : IHostedService, IDisposable
{
    private IDisposable? _changeLog;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await repository.MigrateAsync(cancellationToken);
            store.Load(await repository.GetAllAsync(cancellationToken));
        }
        catch (Exception error) when (error is Npgsql.NpgsqlException or System.Net.Sockets.SocketException)
        {
            throw new InvalidOperationException(
                "PostgreSQL is unavailable. Start it with: .\\scripts\\postgres.ps1 start", error);
        }

        _changeLog = store.Connect()
            .Skip(1) // the initial snapshot
            .Subscribe(changes => logger.LogInformation(
                "Projects changed: +{Adds} ~{Updates} -{Removes}",
                changes.Adds,
                changes.Updates,
                changes.Removes));

        logger.LogInformation("Loaded {Count} project(s) from PostgreSQL.", store.Summaries.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void Dispose() => _changeLog?.Dispose();
}
