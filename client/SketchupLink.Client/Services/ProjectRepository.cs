using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SketchupLink.Client.Api;
using SketchupLink.Client.Data;

namespace SketchupLink.Client.Services;

public sealed class ProjectRepository(IDbContextFactory<SketchupLinkDbContext> contextFactory)
    : IProjectRepository
{
    private static readonly JsonSerializerOptions HolesJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    /// <summary>Maximum nesting of PanelContainers (the same limit as in the plugin).</summary>
    public const int MaxDepth = 32;

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProjectResponse>> GetAllAsync(CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var projects = await QueryProjects(db).ToListAsync(cancellationToken);
        var drillingsByProject = await LoadDrillingsByProjectAsync(db, projects, cancellationToken);
        var cutoutsByProject = await LoadCutoutsByProjectAsync(db, projects, cancellationToken);
        return projects.Select(project => Map(
            project,
            drillingsByProject.GetValueOrDefault(project.Id, []),
            cutoutsByProject.GetValueOrDefault(project.Id, []))).ToArray();
    }

    public async Task<IReadOnlyList<ProjectResponse>> GetAsync(
        IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var projects = await QueryProjects(db)
            .Where(project => ids.Contains(project.Id))
            .ToListAsync(cancellationToken);
        var drillingsByProject = await LoadDrillingsByProjectAsync(db, projects, cancellationToken);
        var cutoutsByProject = await LoadCutoutsByProjectAsync(db, projects, cancellationToken);
        return projects.Select(project => Map(
            project,
            drillingsByProject.GetValueOrDefault(project.Id, []),
            cutoutsByProject.GetValueOrDefault(project.Id, []))).ToArray();
    }

    public async Task<ProjectResponse> CreateAsync(string name, CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var project = new ProjectEntity
        {
            Id = $"project-{Guid.NewGuid():N}"[..24],
            Name = name,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync(cancellationToken);
        return Map(project, [], []);
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        // PanelContainers and panels are removed by the cascading foreign keys.
        var deleted = await db.Projects
            .Where(project => project.Id == id)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }

    public async Task<SavePanelContainerChange> SavePanelContainerAsync(
        string projectId,
        PanelContainer source,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await EnsureProjectAsync(db, projectId, cancellationToken);

        var rows = new TreeRows();
        rows.Add(source, source.ContainerId, projectId, position: null);
        var writer = await TreeWriter.LoadAsync(
            db, [projectId], rows.AllIds.Append(source.ContainerId ?? ""), cancellationToken);

        if (source.ContainerId is { } parentId &&
            (!writer.Containers.TryGetValue(parentId, out var parent) || parent.ProjectId != projectId))
        {
            throw new PanelContainerNotFoundException(projectId, parentId);
        }

        // Stored content of the container that is no longer in it.
        var oldSubtree = writer.Containers.TryGetValue(source.Id, out var existing)
            ? writer.SelfAndDescendants(existing).Select(container => container.Id).ToArray()
            : [];
        var staleContainers = oldSubtree.Where(id => !rows.ContainerIds.Contains(id)).ToArray();
        var incomingPanels = rows.PanelIds.ToArray();
        var stalePanels = await db.Panels
            .Where(panel => oldSubtree.Contains(panel.ContainerId) && !incomingPanels.Contains(panel.Id))
            .Select(panel => panel.Id)
            .ToListAsync(cancellationToken);

        var changes = await writer.WriteAsync(rows, staleContainers, stalePanels, cancellationToken);
        await TouchProjectsAsync(db, writer.Affected, changes, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new SavePanelContainerChange(writer.CreatedIds.Contains(source.Id), writer.Affected, changes);
    }

    public async Task<ProjectChange> ReplacePanelContainersAsync(
        string projectId,
        IReadOnlyList<PanelContainer> sources,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await EnsureProjectAsync(db, projectId, cancellationToken);

        var rows = new TreeRows();
        for (var index = 0; index < sources.Count; index++)
        {
            rows.Add(sources[index], parentId: null, projectId, position: index);
        }
        var writer = await TreeWriter.LoadAsync(db, [projectId], rows.AllIds, cancellationToken);

        // Containers and panels of the project that are no longer in the model.
        var staleContainers = writer.Containers.Values
            .Where(container => container.ProjectId == projectId && !rows.ContainerIds.Contains(container.Id))
            .Select(container => container.Id)
            .ToArray();
        var incomingPanels = rows.PanelIds.ToArray();
        var stalePanels = await db.Panels
            .Where(panel => panel.Container!.ProjectId == projectId && !incomingPanels.Contains(panel.Id))
            .Select(panel => panel.Id)
            .ToListAsync(cancellationToken);

        var changes = await writer.WriteAsync(rows, staleContainers, stalePanels, cancellationToken);
        writer.Affected.Add(projectId);
        await TouchProjectsAsync(db, writer.Affected, changes, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new ProjectChange(writer.Affected, changes);
    }

    public async Task<ProjectPropertiesResponse> ChangeProjectPropertiesAsync(
        string projectId,
        string name,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var updated = await db.Projects
            .Where(item => item.Id == projectId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Name, name)
                .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);

        if (updated == 0)
        {
            throw new ProjectNotFoundException(projectId);
        }

        await transaction.CommitAsync(cancellationToken);

        return new ProjectPropertiesResponse(projectId, name, now, now);
    }

    public async Task ChangePanelContainerNameAsync(
        string projectId,
        string containerId,
        string name,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var updated = await db.PanelContainers
            .Where(item => item.Id == containerId && item.ProjectId == projectId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Name, name)
                .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);

        if (updated == 0)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new PanelContainerNotFoundException(projectId, containerId);
        }

        await db.Projects
            .Where(item => item.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.UpdatedAt, now), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ChangePanelNameAsync(
        string projectId,
        string containerId,
        string panelId,
        string name,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var updated = await db.Panels
            .Where(item => item.Id == panelId && item.ContainerId == containerId && item.Container!.ProjectId == projectId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Name, name)
                .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);

        if (updated == 0)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new PanelNotFoundException(projectId, containerId, panelId);
        }

        await db.Projects
            .Where(item => item.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.UpdatedAt, now), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task DeletePanelContainerAsync(
        string projectId,
        string containerId,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var deleted = await db.PanelContainers
            .Where(item => item.Id == containerId && item.ProjectId == projectId)
            .ExecuteDeleteAsync(cancellationToken);

        if (deleted == 0)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new PanelContainerNotFoundException(projectId, containerId);
        }

        var now = DateTimeOffset.UtcNow;
        await db.Projects
            .Where(item => item.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.UpdatedAt, now), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> UpdatePanelFacesAsync(
        string projectId,
        string containerId,
        string panelId,
        IReadOnlyList<PanelFace> faces,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var panel = await db.Panels
            .FirstOrDefaultAsync(
                item => item.Id == panelId && item.ContainerId == containerId && item.Container!.ProjectId == projectId,
                cancellationToken);

        if (panel is null)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new PanelNotFoundException(projectId, containerId, panelId);
        }

        var oldFaces = PanelFaces.Deserialize(panel.FacesJson);
        var normalizedFaces = PanelFaces.NormalizeFaces(faces);
        var now = DateTimeOffset.UtcNow;

        panel.FacesJson = PanelFaces.Serialize(normalizedFaces);
        panel.UpdatedAt = now;

        var featuresTransformed = false;
        if (PanelFaces.BaseFacesChanged(oldFaces, normalizedFaces))
        {
            var drillings = await db.Drillings
                .Where(d => d.PanelId == panelId)
                .ToListAsync(cancellationToken);

            foreach (var d in drillings)
            {
                var line = new DrillingLine(d.LineStartUMm, d.LineStartVMm, d.LineEndUMm, d.LineEndVMm);
                var holes = JsonSerializer.Deserialize<List<DrillingHole>>(d.HolesJson, HolesJsonOptions) ?? [];
                var (newLine, newHoles, newRefEdge, newEdgeOffset) = PanelFaces.TransformDrillingForBaseChange(
                    panel.WidthMm,
                    panel.HeightMm,
                    panel.ThicknessMm,
                    oldFaces,
                    normalizedFaces,
                    d.FaceNumber,
                    line,
                    holes);

                d.LineStartUMm = newLine.StartUMm;
                d.LineStartVMm = newLine.StartVMm;
                d.LineEndUMm = newLine.EndUMm;
                d.LineEndVMm = newLine.EndVMm;
                d.HolesJson = JsonSerializer.Serialize(newHoles, HolesJsonOptions);
                d.ReferenceEdge = newRefEdge;
                d.EdgeOffsetMm = newEdgeOffset;
                d.UpdatedAt = now;
            }

            var cutouts = await db.Cutouts
                .Where(c => c.PanelId == panelId)
                .ToListAsync(cancellationToken);

            foreach (var c in cutouts)
            {
                var shapes = JsonSerializer.Deserialize<List<CutoutShape>>(c.ShapesJson, HolesJsonOptions) ?? [];
                var newShapes = PanelFaces.TransformCutoutShapesForBaseChange(
                    panel.WidthMm,
                    panel.HeightMm,
                    panel.ThicknessMm,
                    oldFaces,
                    normalizedFaces,
                    c.FaceNumber,
                    shapes);

                c.ShapesJson = JsonSerializer.Serialize(newShapes, HolesJsonOptions);
                c.UpdatedAt = now;
            }

            featuresTransformed = drillings.Count > 0 || cutouts.Count > 0;
        }

        await db.SaveChangesAsync(cancellationToken);
        await db.Projects
            .Where(item => item.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.UpdatedAt, now), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return featuresTransformed;
    }

    public async Task UpdatePanelPlacementAsync(
        string projectId,
        string containerId,
        string panelId,
        double xMm,
        double yMm,
        double zMm,
        double[]? transformation,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var updated = await db.Panels
            .Where(item => item.Id == panelId && item.ContainerId == containerId && item.Container!.ProjectId == projectId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.XMm, xMm)
                .SetProperty(item => item.YMm, yMm)
                .SetProperty(item => item.ZMm, zMm)
                .SetProperty(item => item.Transformation, transformation)
                .SetProperty(item => item.UpdatedAt, now),
                cancellationToken);

        if (updated == 0)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new PanelNotFoundException(projectId, containerId, panelId);
        }

        await db.Projects
            .Where(item => item.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.UpdatedAt, now), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DrillingResponse>> AddDrillingsAsync(
        string projectId,
        string panelId,
        IReadOnlyList<DrillingPatternGenerator.GeneratedDrilling> items,
        bool applied,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var panelExists = await db.Panels
            .AnyAsync(p => p.Id == panelId && p.Container!.ProjectId == projectId, cancellationToken);
        if (!panelExists)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new PanelNotFoundException(projectId, "", panelId);
        }

        var nextPosition = await db.Drillings
            .Where(d => d.PanelId == panelId)
            .Select(d => (int?)d.Position)
            .MaxAsync(cancellationToken) ?? -1;

        var now = DateTimeOffset.UtcNow;
        var entities = new List<DrillingEntity>(items.Count);
        foreach (var item in items)
        {
            nextPosition++;
            var entity = new DrillingEntity
            {
                Id = $"drilling-{Guid.NewGuid():N}"[..25],
                PanelId = panelId,
                Position = nextPosition,
                Name = item.Name.Length > SketchupLinkDbContext.NameMaxLength
                    ? item.Name[..SketchupLinkDbContext.NameMaxLength]
                    : item.Name,
                FaceNumber = item.FaceNumber,
                ReferenceEdge = item.ReferenceEdge,
                EdgeOffsetMm = item.EdgeOffsetMm,
                Preset = item.Preset,
                Applied = applied,
                LineStartUMm = item.Line.StartUMm,
                LineStartVMm = item.Line.StartVMm,
                LineEndUMm = item.Line.EndUMm,
                LineEndVMm = item.Line.EndVMm,
                HolesJson = JsonSerializer.Serialize(item.Holes, HolesJsonOptions),
                UpdatedAt = now
            };
            entities.Add(entity);
            db.Drillings.Add(entity);
        }

        await db.SaveChangesAsync(cancellationToken);
        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return entities.Select(e => MapDrilling(e)).ToArray();
    }

    public async Task<DrillingResponse> UpdateDrillingAsync(
        string projectId,
        string drillingId,
        string name,
        int faceNumber,
        string preset,
        DrillingLine line,
        IReadOnlyList<DrillingHole> holes,
        int? referenceEdge,
        double? edgeOffsetMm,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var entity = await db.Drillings
            .FirstOrDefaultAsync(d => d.Id == drillingId && d.Panel!.Container!.ProjectId == projectId, cancellationToken);
        if (entity is null)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new DrillingNotFoundException(projectId, drillingId);
        }

        var now = DateTimeOffset.UtcNow;
        entity.Name = name.Length > SketchupLinkDbContext.NameMaxLength
            ? name[..SketchupLinkDbContext.NameMaxLength]
            : name;
        entity.FaceNumber = faceNumber;
        entity.ReferenceEdge = referenceEdge;
        entity.EdgeOffsetMm = edgeOffsetMm;
        entity.Preset = preset;
        entity.LineStartUMm = line.StartUMm;
        entity.LineStartVMm = line.StartVMm;
        entity.LineEndUMm = line.EndUMm;
        entity.LineEndVMm = line.EndVMm;
        entity.HolesJson = JsonSerializer.Serialize(holes, HolesJsonOptions);
        entity.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken);
        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return MapDrilling(entity);
    }

    public async Task<string> SetDrillingAppliedAsync(
        string projectId,
        string drillingId,
        bool applied,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var entity = await db.Drillings
            .FirstOrDefaultAsync(d => d.Id == drillingId && d.Panel!.Container!.ProjectId == projectId, cancellationToken);
        if (entity is null)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new DrillingNotFoundException(projectId, drillingId);
        }

        var now = DateTimeOffset.UtcNow;
        entity.Applied = applied;
        entity.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken);
        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return entity.PanelId;
    }

    public async Task SetPanelDrillingsAppliedAsync(
        string projectId,
        string panelId,
        bool applied,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var panelExists = await db.Panels
            .AnyAsync(p => p.Id == panelId && p.Container!.ProjectId == projectId, cancellationToken);
        if (!panelExists)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new PanelNotFoundException(projectId, "", panelId);
        }

        var now = DateTimeOffset.UtcNow;
        await db.Drillings
            .Where(d => d.PanelId == panelId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.Applied, applied)
                .SetProperty(d => d.UpdatedAt, now),
                cancellationToken);

        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<string> DeleteDrillingAsync(
        string projectId,
        string drillingId,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var panelId = await db.Drillings
            .Where(d => d.Id == drillingId && d.Panel!.Container!.ProjectId == projectId)
            .Select(d => d.PanelId)
            .FirstOrDefaultAsync(cancellationToken);

        if (panelId is null)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new DrillingNotFoundException(projectId, drillingId);
        }

        await db.Drillings
            .Where(d => d.Id == drillingId)
            .ExecuteDeleteAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return panelId;
    }

    public async Task CopyPanelDrillingsAsync(
        string projectId,
        IReadOnlyDictionary<string, string> panelIdMap,
        CancellationToken cancellationToken)
    {
        if (panelIdMap.Count == 0)
        {
            return;
        }

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var sourceIds = panelIdMap.Keys.ToArray();
        var sources = await db.Drillings
            .AsNoTracking()
            .Where(d => sourceIds.Contains(d.PanelId))
            .OrderBy(d => d.Position)
            .ThenBy(d => d.Id)
            .ToListAsync(cancellationToken);

        if (sources.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var src in sources)
        {
            if (!panelIdMap.TryGetValue(src.PanelId, out var targetPanelId))
            {
                continue;
            }
            db.Drillings.Add(new DrillingEntity
            {
                Id = $"drilling-{Guid.NewGuid():N}"[..25],
                PanelId = targetPanelId,
                Position = src.Position,
                Name = src.Name,
                FaceNumber = src.FaceNumber,
                ReferenceEdge = src.ReferenceEdge,
                EdgeOffsetMm = src.EdgeOffsetMm,
                Preset = src.Preset,
                Applied = src.Applied,
                LineStartUMm = src.LineStartUMm,
                LineStartVMm = src.LineStartVMm,
                LineEndUMm = src.LineEndUMm,
                LineEndVMm = src.LineEndVMm,
                HolesJson = src.HolesJson,
                UpdatedAt = now
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<CutoutResponse> AddCutoutAsync(
        string projectId,
        string panelId,
        CutoutPatternGenerator.GeneratedCutout item,
        bool applied,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var panelExists = await db.Panels
            .AnyAsync(p => p.Id == panelId && p.Container!.ProjectId == projectId, cancellationToken);
        if (!panelExists)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new PanelNotFoundException(projectId, "", panelId);
        }

        var nextPosition = await db.Cutouts
            .Where(c => c.PanelId == panelId)
            .Select(c => (int?)c.Position)
            .MaxAsync(cancellationToken) ?? -1;

        var now = DateTimeOffset.UtcNow;
        var entity = new CutoutEntity
        {
            Id = $"cutout-{Guid.NewGuid():N}"[..23],
            PanelId = panelId,
            Position = nextPosition + 1,
            Name = item.Name.Length > SketchupLinkDbContext.NameMaxLength
                ? item.Name[..SketchupLinkDbContext.NameMaxLength]
                : item.Name,
            FaceNumber = item.FaceNumber,
            ReferenceEdge = item.ReferenceEdge,
            Preset = item.Preset,
            Applied = applied,
            ShapesJson = JsonSerializer.Serialize(item.Shapes, HolesJsonOptions),
            UpdatedAt = now
        };
        db.Cutouts.Add(entity);

        await db.SaveChangesAsync(cancellationToken);
        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return MapCutout(entity);
    }

    public async Task<CutoutResponse> UpdateCutoutAsync(
        string projectId,
        string cutoutId,
        string name,
        int faceNumber,
        int referenceEdge,
        string preset,
        IReadOnlyList<CutoutShape> shapes,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var entity = await db.Cutouts
            .FirstOrDefaultAsync(c => c.Id == cutoutId && c.Panel!.Container!.ProjectId == projectId, cancellationToken);
        if (entity is null)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new CutoutNotFoundException(projectId, cutoutId);
        }

        var now = DateTimeOffset.UtcNow;
        entity.Name = name.Length > SketchupLinkDbContext.NameMaxLength
            ? name[..SketchupLinkDbContext.NameMaxLength]
            : name;
        entity.FaceNumber = faceNumber;
        entity.ReferenceEdge = referenceEdge;
        entity.Preset = preset;
        entity.ShapesJson = JsonSerializer.Serialize(shapes, HolesJsonOptions);
        entity.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken);
        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return MapCutout(entity);
    }

    public async Task<string> SetCutoutAppliedAsync(
        string projectId,
        string cutoutId,
        bool applied,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var entity = await db.Cutouts
            .FirstOrDefaultAsync(c => c.Id == cutoutId && c.Panel!.Container!.ProjectId == projectId, cancellationToken);
        if (entity is null)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new CutoutNotFoundException(projectId, cutoutId);
        }

        var now = DateTimeOffset.UtcNow;
        entity.Applied = applied;
        entity.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken);
        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return entity.PanelId;
    }

    public async Task SetPanelCutoutsAppliedAsync(
        string projectId,
        string panelId,
        bool applied,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var panelExists = await db.Panels
            .AnyAsync(p => p.Id == panelId && p.Container!.ProjectId == projectId, cancellationToken);
        if (!panelExists)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new PanelNotFoundException(projectId, "", panelId);
        }

        var now = DateTimeOffset.UtcNow;
        await db.Cutouts
            .Where(c => c.PanelId == panelId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(c => c.Applied, applied)
                .SetProperty(c => c.UpdatedAt, now),
                cancellationToken);

        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<string> DeleteCutoutAsync(
        string projectId,
        string cutoutId,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var panelId = await db.Cutouts
            .Where(c => c.Id == cutoutId && c.Panel!.Container!.ProjectId == projectId)
            .Select(c => c.PanelId)
            .FirstOrDefaultAsync(cancellationToken);

        if (panelId is null)
        {
            await EnsureProjectAsync(db, projectId, cancellationToken);
            throw new CutoutNotFoundException(projectId, cutoutId);
        }

        await db.Cutouts
            .Where(c => c.Id == cutoutId)
            .ExecuteDeleteAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return panelId;
    }

    public async Task CopyPanelCutoutsAsync(
        string projectId,
        IReadOnlyDictionary<string, string> panelIdMap,
        CancellationToken cancellationToken)
    {
        if (panelIdMap.Count == 0)
        {
            return;
        }

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var sourceIds = panelIdMap.Keys.ToArray();
        var sources = await db.Cutouts
            .AsNoTracking()
            .Where(c => sourceIds.Contains(c.PanelId))
            .OrderBy(c => c.Position)
            .ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);

        if (sources.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var src in sources)
        {
            if (!panelIdMap.TryGetValue(src.PanelId, out var targetPanelId))
            {
                continue;
            }
            db.Cutouts.Add(new CutoutEntity
            {
                Id = $"cutout-{Guid.NewGuid():N}"[..23],
                PanelId = targetPanelId,
                Position = src.Position,
                Name = src.Name,
                FaceNumber = src.FaceNumber,
                ReferenceEdge = src.ReferenceEdge,
                Preset = src.Preset,
                Applied = src.Applied,
                ShapesJson = src.ShapesJson,
                UpdatedAt = now
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await db.Projects
            .Where(p => p.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.UpdatedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LayoutDrawingSummaryResponse>> GetLayoutDrawingsAsync(
        string projectId,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await EnsureProjectAsync(db, projectId, cancellationToken);

        return await db.LayoutDrawings
            .AsNoTracking()
            .Where(d => d.ProjectId == projectId)
            .OrderByDescending(d => d.CreatedAt)
            .ThenByDescending(d => d.Id)
            .Select(d => new LayoutDrawingSummaryResponse(
                d.Id,
                d.ProjectId,
                d.Name,
                d.FileName,
                d.PageFormat,
                d.PageCount,
                d.UniquePanelCount,
                d.TotalPanelCount,
                d.TotalHoleCount,
                d.SizeBytes,
                d.CreatedAt,
                d.UpdatedAt))
            .ToArrayAsync(cancellationToken);
    }

    public async Task<LayoutDrawingSummaryResponse> SaveLayoutDrawingAsync(
        string projectId,
        string name,
        string fileName,
        string pageFormat,
        int pageCount,
        int uniquePanelCount,
        int totalPanelCount,
        int totalHoleCount,
        byte[] content,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await EnsureProjectAsync(db, projectId, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var drawingId = $"layout-{Guid.NewGuid():N}"[..23];
        var entity = new LayoutDrawingEntity
        {
            Id = drawingId,
            ProjectId = projectId,
            Name = name.Length > SketchupLinkDbContext.NameMaxLength
                ? name[..SketchupLinkDbContext.NameMaxLength]
                : name,
            FileName = fileName.Length > 260 ? fileName[..260] : fileName,
            PageFormat = pageFormat,
            PageCount = pageCount,
            UniquePanelCount = uniquePanelCount,
            TotalPanelCount = totalPanelCount,
            TotalHoleCount = totalHoleCount,
            SizeBytes = content.Length,
            CreatedAt = now,
            UpdatedAt = now
        };
        var contentEntity = new LayoutDrawingContentEntity
        {
            LayoutDrawingId = drawingId,
            Content = content
        };

        db.LayoutDrawings.Add(entity);
        db.LayoutDrawingContents.Add(contentEntity);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new LayoutDrawingSummaryResponse(
            entity.Id,
            entity.ProjectId,
            entity.Name,
            entity.FileName,
            entity.PageFormat,
            entity.PageCount,
            entity.UniquePanelCount,
            entity.TotalPanelCount,
            entity.TotalHoleCount,
            entity.SizeBytes,
            entity.CreatedAt,
            entity.UpdatedAt);
    }

    public async Task<LayoutDrawingBinary?> GetLayoutDrawingContentAsync(
        string projectId,
        string drawingId,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.LayoutDrawingContents
            .AsNoTracking()
            .Where(c => c.LayoutDrawingId == drawingId && c.LayoutDrawing!.ProjectId == projectId)
            .Select(c => new LayoutDrawingBinary(
                c.LayoutDrawingId,
                c.LayoutDrawing!.Name,
                c.LayoutDrawing.FileName,
                c.Content))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> DeleteLayoutDrawingAsync(
        string projectId,
        string drawingId,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var deleted = await db.LayoutDrawings
            .Where(d => d.Id == drawingId && d.ProjectId == projectId)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }

    public async Task<AppliedChanges> ApplyChangesAsync(
        IReadOnlyList<SketchupChange> containers,
        IReadOnlyList<SketchupChange> panels,
        IReadOnlyCollection<string> deletedIds,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var rows = new TreeRows();
        foreach (var change in containers)
        {
            rows.Containers.Add(new ContainerRow(
                change.Id, change.ProjectId, change.ContainerId, change.Name, change.Color,
                change.Transformation?.ToArray(), Position: null));
        }
        foreach (var change in panels)
        {
            rows.Panels.Add(new PanelRow(
                change.Id, change.ContainerId!, change.Name,
                change.WidthMm!.Value, change.HeightMm!.Value, change.ThicknessMm!.Value,
                PanelFaces.Serialize(change.Faces),
                change.XMm ?? 0, change.YMm ?? 0, change.ZMm ?? 0,
                change.Transformation?.ToArray(), Position: null));
        }

        var projectIds = containers.Concat(panels)
            .Select(change => change.ProjectId)
            .OfType<string>();
        var writer = await TreeWriter.LoadAsync(
            db,
            projectIds,
            rows.AllIds
                .Concat(rows.Containers.Select(row => row.ParentId).OfType<string>())
                .Concat(rows.Panels.Select(row => row.ContainerId))
                .Concat(deletedIds),
            cancellationToken);

        // Deletions run after the upserts, so objects moved out of a deleted container survive.
        var changes = await writer.WriteAsync(rows, deletedIds, deletedIds, cancellationToken);
        await TouchProjectsAsync(db, writer.Affected, changes, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new AppliedChanges(new ProjectChange(writer.Affected, changes), writer.Skipped);
    }
    
    #region private methods

    private static async Task EnsureProjectAsync(
        SketchupLinkDbContext db,
        string projectId,
        CancellationToken cancellationToken)
    {
        if (!await db.Projects.AnyAsync(project => project.Id == projectId, cancellationToken))
        {
            throw new ProjectNotFoundException(projectId);
        }
    }

    private static async Task TouchProjectsAsync(
        SketchupLinkDbContext db,
        IReadOnlyCollection<string> projectIds,
        SyncChanges changes,
        CancellationToken cancellationToken)
    {
        if (changes.IsEmpty || projectIds.Count == 0)
        {
            return;
        }

        var ids = projectIds.ToArray();
        var now = DateTimeOffset.UtcNow;
        await db.Projects
            .Where(project => ids.Contains(project.Id))
            .ExecuteUpdateAsync(setters => setters.SetProperty(project => project.UpdatedAt, now), cancellationToken);
    }

    /// <summary>
    /// Counts tracked changes of containers and panels. Rows whose only change is UpdatedAt are
    /// left untouched, so a snapshot without real changes writes nothing.
    /// </summary>
    private static SyncChanges CountChanges(SketchupLinkDbContext db)
    {
        db.ChangeTracker.DetectChanges();
        int containersAdded = 0, containersUpdated = 0, containersRemoved = 0;
        int panelsAdded = 0, panelsUpdated = 0, panelsRemoved = 0;

        foreach (var entry in db.ChangeTracker.Entries().ToArray())
        {
            if (entry.Entity is not (PanelContainerEntity or PanelEntity))
            {
                continue;
            }

            var isContainer = entry.Entity is PanelContainerEntity;
            switch (entry.State)
            {
                case EntityState.Added:
                    if (isContainer) containersAdded++; else panelsAdded++;
                    break;
                case EntityState.Deleted:
                    if (isContainer) containersRemoved++; else panelsRemoved++;
                    break;
                case EntityState.Modified:
                    var changed = entry.Properties.Any(property =>
                        property.IsModified && property.Metadata.Name != nameof(PanelEntity.UpdatedAt));
                    if (changed)
                    {
                        if (isContainer) containersUpdated++; else panelsUpdated++;
                    }
                    else
                    {
                        entry.Property(nameof(PanelEntity.UpdatedAt)).IsModified = false;
                    }
                    break;
            }
        }

        return new SyncChanges(
            containersAdded, containersUpdated, containersRemoved,
            panelsAdded, panelsUpdated, panelsRemoved);
    }

    private sealed record ContainerRow(
        string Id,
        string? ProjectId,
        string? ParentId,
        string? Name,
        string? Color,
        double[]? Transformation,
        int? Position);

    private sealed record PanelRow(
        string Id,
        string ContainerId,
        string? Name,
        double WidthMm,
        double HeightMm,
        double ThicknessMm,
        string FacesJson,
        double XMm,
        double YMm,
        double ZMm,
        double[]? Transformation,
        int? Position);

    /// <summary>Flat rows of container trees, parents before children.</summary>
    private sealed class TreeRows
    {
        public List<ContainerRow> Containers { get; } = [];
        public List<PanelRow> Panels { get; } = [];

        public HashSet<string> ContainerIds => Containers.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        public IEnumerable<string> PanelIds => Panels.Select(row => row.Id);
        public IEnumerable<string> AllIds => Containers.Select(row => row.Id).Concat(PanelIds);

        /// <param name="position">Order among the siblings; null keeps it (appends a new or moved container).</param>
        public void Add(PanelContainer container, string? parentId, string? projectId, int? position)
        {
            Containers.Add(new ContainerRow(
                container.Id, projectId, parentId, container.Name, container.Color,
                container.Transformation?.ToArray(), position));

            for (var index = 0; index < container.Panels.Count; index++)
            {
                var panel = container.Panels[index];
                Panels.Add(new PanelRow(
                    panel.Id, container.Id, panel.Name,
                    panel.WidthMm, panel.HeightMm, panel.ThicknessMm,
                    PanelFaces.Serialize(panel.Faces),
                    panel.XMm, panel.YMm, panel.ZMm,
                    panel.Transformation?.ToArray(), index));
            }

            for (var index = 0; index < container.Containers.Count; index++)
            {
                Add(container.Containers[index], container.Id, projectId: null, index);
            }
        }
    }

    /// <summary>
    /// Writes container and panel rows into one DbContext. All containers of the involved
    /// projects are tracked in memory, so the tree (parents, project of the root, sibling
    /// positions) is resolved without extra queries.
    /// </summary>
    private sealed class TreeWriter
    {
        private readonly SketchupLinkDbContext _db;
        private readonly HashSet<string> _existingProjects;
        private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

        private TreeWriter(
            SketchupLinkDbContext db,
            HashSet<string> existingProjects,
            Dictionary<string, PanelContainerEntity> containers)
        {
            _db = db;
            _existingProjects = existingProjects;
            Containers = containers;
        }

        public Dictionary<string, PanelContainerEntity> Containers { get; }
        public HashSet<string> Affected { get; } = new(StringComparer.Ordinal);
        public List<string> Skipped { get; } = [];
        public HashSet<string> CreatedIds { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Loads all containers of <paramref name="projectIds"/> and of the projects that
        /// currently store any of <paramref name="objectIds"/> (containers or panels).
        /// </summary>
        public static async Task<TreeWriter> LoadAsync(
            SketchupLinkDbContext db,
            IEnumerable<string> projectIds,
            IEnumerable<string> objectIds,
            CancellationToken cancellationToken)
        {
            var ids = objectIds.Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
            var related = ids.Length == 0
                ? []
                : await db.PanelContainers
                    .Where(container => ids.Contains(container.Id))
                    .Select(container => container.ProjectId)
                    .Union(db.Panels
                        .Where(panel => ids.Contains(panel.Id))
                        .Select(panel => panel.Container!.ProjectId))
                    .ToListAsync(cancellationToken);

            var allProjects = projectIds.Concat(related).Distinct(StringComparer.Ordinal).ToArray();
            var existing = await db.Projects
                .Where(project => allProjects.Contains(project.Id))
                .Select(project => project.Id)
                .ToListAsync(cancellationToken);
            var containers = await db.PanelContainers
                .Where(container => allProjects.Contains(container.ProjectId))
                .ToDictionaryAsync(container => container.Id, StringComparer.Ordinal, cancellationToken);

            return new TreeWriter(db, existing.ToHashSet(StringComparer.Ordinal), containers);
        }

        /// <summary>
        /// Upserts the rows, saves them, then deletes <paramref name="deleteContainerIds"/> (with
        /// their content) and <paramref name="deletePanelIds"/>. Returns what changed.
        /// </summary>
        public async Task<SyncChanges> WriteAsync(
            TreeRows rows,
            IReadOnlyCollection<string> deleteContainerIds,
            IReadOnlyCollection<string> deletePanelIds,
            CancellationToken cancellationToken)
        {
            foreach (var row in rows.Containers)
            {
                UpsertContainer(row);
            }
            PropagateProjects();
            await UpsertPanelsAsync(rows.Panels, cancellationToken);

            var changes = CountChanges(_db);
            await _db.SaveChangesAsync(cancellationToken);

            var (removedContainers, removedPanels) = await DeleteAsync(
                deleteContainerIds, deletePanelIds, cancellationToken);
            return changes with
            {
                ContainersRemoved = changes.ContainersRemoved + removedContainers,
                PanelsRemoved = changes.PanelsRemoved + removedPanels
            };
        }

        public IEnumerable<PanelContainerEntity> SelfAndDescendants(PanelContainerEntity root)
        {
            var children = Containers.Values
                .Where(container => container.ParentContainerId is not null)
                .ToLookup(container => container.ParentContainerId!, StringComparer.Ordinal);
            var result = new List<PanelContainerEntity>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var stack = new Stack<PanelContainerEntity>([root]);
            while (stack.Count > 0)
            {
                var container = stack.Pop();
                if (!seen.Add(container.Id))
                {
                    continue;
                }
                result.Add(container);
                foreach (var child in children[container.Id])
                {
                    stack.Push(child);
                }
            }
            return result;
        }

        private void UpsertContainer(ContainerRow row)
        {
            PanelContainerEntity? parent = null;
            string projectId;
            if (row.ParentId is not null)
            {
                // The parent must be stored (or written earlier in this batch); no cycles.
                if (!Containers.TryGetValue(row.ParentId, out parent) || IsSelfOrAncestor(row.Id, parent))
                {
                    Skipped.Add(row.Id);
                    return;
                }
                projectId = RootOf(parent).ProjectId;
            }
            else if (row.ProjectId is not null && _existingProjects.Contains(row.ProjectId))
            {
                projectId = row.ProjectId;
            }
            else
            {
                Skipped.Add(row.Id); // the project was deleted on the server
                return;
            }

            var isNew = !Containers.TryGetValue(row.Id, out var container);
            if (isNew)
            {
                container = new PanelContainerEntity { Id = row.Id, ProjectId = projectId, Name = row.Id };
                _db.PanelContainers.Add(container);
                CreatedIds.Add(row.Id);
            }
            else if (container!.ProjectId != projectId)
            {
                Affected.Add(container.ProjectId);
            }

            var moved = isNew || container!.ParentContainerId != row.ParentId || container.ProjectId != projectId;
            container!.Position = row.Position ?? (moved ? NextPosition(projectId, row.ParentId, row.Id) : container.Position);
            Containers[row.Id] = container;

            container.ProjectId = projectId;
            container.ParentContainerId = row.ParentId;
            container.ParentContainer = parent;
            container.Name = row.Name ?? row.Id;
            container.Color = row.Color;
            container.Transformation = row.Transformation;
            container.UpdatedAt = _now;
            Affected.Add(projectId);
        }

        /// <summary>Nested containers take the project of their outermost container.</summary>
        private void PropagateProjects()
        {
            foreach (var container in Containers.Values.Where(item => item.ParentContainerId is not null))
            {
                var projectId = RootOf(container).ProjectId;
                if (container.ProjectId != projectId)
                {
                    Affected.Add(container.ProjectId);
                    Affected.Add(projectId);
                    container.ProjectId = projectId;
                }
            }
        }

        private async Task UpsertPanelsAsync(IReadOnlyList<PanelRow> rows, CancellationToken cancellationToken)
        {
            if (rows.Count == 0)
            {
                return;
            }

            var ids = rows.Select(row => row.Id).ToArray();
            var panels = await _db.Panels
                .Where(panel => ids.Contains(panel.Id))
                .ToDictionaryAsync(panel => panel.Id, StringComparer.Ordinal, cancellationToken);
            var targetIds = rows.Select(row => row.ContainerId).Distinct().ToArray();
            var nextPosition = await _db.Panels
                .Where(panel => targetIds.Contains(panel.ContainerId))
                .GroupBy(panel => panel.ContainerId)
                .Select(items => new { ContainerId = items.Key, Next = items.Max(panel => panel.Position) + 1 })
                .ToDictionaryAsync(item => item.ContainerId, item => item.Next, StringComparer.Ordinal, cancellationToken);

            foreach (var row in rows)
            {
                if (!Containers.TryGetValue(row.ContainerId, out var container) || Skipped.Contains(row.ContainerId))
                {
                    Skipped.Add(row.Id); // its container is not stored (no project, or skipped above)
                    continue;
                }

                var normalizedName = string.IsNullOrWhiteSpace(row.Name)
                    ? null
                    : row.Name.Trim() is { Length: > SketchupLinkDbContext.NameMaxLength } trimmed
                        ? trimmed[..SketchupLinkDbContext.NameMaxLength]
                        : row.Name.Trim();

                if (!panels.TryGetValue(row.Id, out var panel))
                {
                    var position = row.Position ?? TakePosition(nextPosition, container.Id);
                    panel = new PanelEntity
                    {
                        Id = row.Id,
                        ContainerId = container.Id,
                        Position = position,
                        Name = normalizedName ?? $"Панель {position + 1}"
                    };
                    _db.Panels.Add(panel);
                    panels[row.Id] = panel;
                }
                else if (panel.ContainerId != container.Id)
                {
                    if (Containers.TryGetValue(panel.ContainerId, out var previous))
                    {
                        Affected.Add(previous.ProjectId);
                    }
                    panel.Position = row.Position ?? TakePosition(nextPosition, container.Id);
                }
                else if (row.Position is { } position)
                {
                    panel.Position = position;
                }

                panel.Container = container;
                panel.ContainerId = container.Id;
                if (normalizedName is not null)
                {
                    panel.Name = normalizedName;
                }
                else if (string.IsNullOrWhiteSpace(panel.Name))
                {
                    panel.Name = $"Панель {panel.Position + 1}";
                }
                panel.WidthMm = row.WidthMm;
                panel.HeightMm = row.HeightMm;
                panel.ThicknessMm = row.ThicknessMm;
                panel.FacesJson = row.FacesJson;
                panel.XMm = row.XMm;
                panel.YMm = row.YMm;
                panel.ZMm = row.ZMm;
                panel.Transformation = row.Transformation;
                panel.UpdatedAt = _now;
                Affected.Add(container.ProjectId);
            }
        }

        private async Task<(int Containers, int Panels)> DeleteAsync(
            IReadOnlyCollection<string> containerIds,
            IReadOnlyCollection<string> panelIds,
            CancellationToken cancellationToken)
        {
            // Containers with their nested containers, as the tree is now (after the upserts).
            var containerSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in containerIds)
            {
                if (Containers.TryGetValue(id, out var container) && !CreatedIds.Contains(id))
                {
                    containerSet.UnionWith(SelfAndDescendants(container).Select(item => item.Id));
                    Affected.Add(container.ProjectId);
                }
            }
            var containerArray = containerSet.ToArray();
            var panelArray = panelIds.ToArray();
            if (containerArray.Length == 0 && panelArray.Length == 0)
            {
                return (0, 0);
            }

            foreach (var containerId in await _db.Panels
                         .Where(panel => panelArray.Contains(panel.Id))
                         .Select(panel => panel.ContainerId)
                         .ToListAsync(cancellationToken))
            {
                if (Containers.TryGetValue(containerId, out var container))
                {
                    Affected.Add(container.ProjectId);
                }
            }

            var removedPanels = await _db.Panels
                .Where(panel => panelArray.Contains(panel.Id) || containerArray.Contains(panel.ContainerId))
                .ExecuteDeleteAsync(cancellationToken);
            var removedContainers = containerArray.Length == 0
                ? 0
                : await _db.PanelContainers
                    .Where(container => containerArray.Contains(container.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            return (removedContainers, removedPanels);
        }

        private int NextPosition(string projectId, string? parentId, string id) =>
            Containers.Values
                .Where(container => container.Id != id &&
                    container.ParentContainerId == parentId &&
                    (parentId is not null || container.ProjectId == projectId))
                .Select(container => container.Position)
                .DefaultIfEmpty(-1)
                .Max() + 1;

        private PanelContainerEntity RootOf(PanelContainerEntity container)
        {
            for (var depth = 0; depth <= MaxDepth * 4 && container.ParentContainerId is { } parentId; depth++)
            {
                if (!Containers.TryGetValue(parentId, out var parent))
                {
                    break;
                }
                container = parent;
            }
            return container;
        }

        private bool IsSelfOrAncestor(string id, PanelContainerEntity? container)
        {
            for (var depth = 0; container is not null && depth <= MaxDepth * 4; depth++)
            {
                if (container.Id == id)
                {
                    return true;
                }
                container = container.ParentContainerId is { } parentId
                    ? Containers.GetValueOrDefault(parentId)
                    : null;
            }
            return false;
        }

        private static int TakePosition(Dictionary<string, int> next, string key)
        {
            var position = next.GetValueOrDefault(key);
            next[key] = position + 1;
            return position;
        }
    }

    private static IQueryable<ProjectEntity> QueryProjects(SketchupLinkDbContext db) =>
        db.Projects
            .AsNoTracking()
            .AsSplitQuery()
            .Include(project => project.PanelContainers)
            .ThenInclude(container => container.Panels);

    private static async Task<Dictionary<string, IReadOnlyList<DrillingResponse>>> LoadDrillingsByProjectAsync(
        SketchupLinkDbContext db,
        IReadOnlyList<ProjectEntity> projects,
        CancellationToken cancellationToken)
    {
        var panelInfo = new Dictionary<string, (string ProjectId, IReadOnlyList<PanelFace> Faces)>(StringComparer.Ordinal);
        foreach (var project in projects)
        {
            foreach (var container in project.PanelContainers)
            {
                foreach (var panel in container.Panels)
                {
                    panelInfo[panel.Id] = (project.Id, PanelFaces.Deserialize(panel.FacesJson));
                }
            }
        }

        if (panelInfo.Count == 0)
        {
            return new Dictionary<string, IReadOnlyList<DrillingResponse>>(StringComparer.Ordinal);
        }

        var panelIds = panelInfo.Keys.ToArray();
        var rows = await db.Drillings
            .AsNoTracking()
            .Where(d => panelIds.Contains(d.PanelId))
            .OrderBy(d => d.PanelId)
            .ThenBy(d => d.Position)
            .ThenBy(d => d.Id)
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(d => panelInfo[d.PanelId].ProjectId, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<DrillingResponse>)group
                    .Select(d => MapDrilling(d, panelInfo[d.PanelId].Faces))
                    .ToArray(),
                StringComparer.Ordinal);
    }

    private static DrillingResponse MapDrilling(DrillingEntity entity, IReadOnlyList<PanelFace>? panelFaces = null)
    {
        var holes = JsonSerializer.Deserialize<List<DrillingHole>>(entity.HolesJson, HolesJsonOptions) ?? [];
        var line = new DrillingLine(entity.LineStartUMm, entity.LineStartVMm, entity.LineEndUMm, entity.LineEndVMm);
        var (refEdge, edgeOffset) = panelFaces is not null
            ? PanelFaces.NormalizeFlatDrillingBaseReference(panelFaces, entity.FaceNumber, line)
            : (entity.ReferenceEdge, entity.EdgeOffsetMm);

        return new DrillingResponse(
            entity.Id,
            entity.PanelId,
            entity.Name,
            entity.FaceNumber,
            entity.Preset,
            entity.Applied,
            entity.Position,
            line,
            holes,
            refEdge,
            edgeOffset);
    }

    private static async Task<Dictionary<string, IReadOnlyList<CutoutResponse>>> LoadCutoutsByProjectAsync(
        SketchupLinkDbContext db,
        IReadOnlyList<ProjectEntity> projects,
        CancellationToken cancellationToken)
    {
        var panelToProject = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var project in projects)
        {
            foreach (var container in project.PanelContainers)
            {
                foreach (var panel in container.Panels)
                {
                    panelToProject[panel.Id] = project.Id;
                }
            }
        }

        if (panelToProject.Count == 0)
        {
            return new Dictionary<string, IReadOnlyList<CutoutResponse>>(StringComparer.Ordinal);
        }

        var panelIds = panelToProject.Keys.ToArray();
        var rows = await db.Cutouts
            .AsNoTracking()
            .Where(c => panelIds.Contains(c.PanelId))
            .OrderBy(c => c.PanelId)
            .ThenBy(c => c.Position)
            .ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(c => panelToProject[c.PanelId], StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<CutoutResponse>)group
                    .Select(MapCutout)
                    .ToArray(),
                StringComparer.Ordinal);
    }

    private static CutoutResponse MapCutout(CutoutEntity entity)
    {
        var shapes = JsonSerializer.Deserialize<List<CutoutShape>>(entity.ShapesJson, HolesJsonOptions) ?? [];
        return new CutoutResponse(
            entity.Id,
            entity.PanelId,
            entity.Name,
            entity.FaceNumber,
            entity.ReferenceEdge,
            entity.Preset,
            entity.Applied,
            entity.Position,
            shapes);
    }

    private static ProjectResponse Map(
        ProjectEntity project,
        IReadOnlyList<DrillingResponse> drillings,
        IReadOnlyList<CutoutResponse> cutouts)
    {
        var children = project.PanelContainers
            .ToLookup(container => container.ParentContainerId ?? string.Empty, StringComparer.Ordinal);

        IReadOnlyList<PanelContainerResponse> MapLevel(string parentId, int depth) =>
            depth > MaxDepth
                ? []
                : children[parentId]
                    .OrderBy(container => container.Position)
                    .ThenBy(container => container.Id, StringComparer.Ordinal)
                    .Select(container => new PanelContainerResponse(
                        container.Id,
                        container.Name,
                        container.Color,
                        container.Transformation,
                        container.Panels
                            .OrderBy(panel => panel.Position)
                            .ThenBy(panel => panel.Id, StringComparer.Ordinal)
                            .Select(panel => new PanelResponse(
                                panel.Id,
                                panel.Name,
                                panel.WidthMm,
                                panel.HeightMm,
                                panel.ThicknessMm,
                                PanelFaces.Deserialize(panel.FacesJson),
                                panel.XMm,
                                panel.YMm,
                                panel.ZMm,
                                panel.Transformation))
                            .ToArray(),
                        MapLevel(container.Id, depth + 1)))
                    .ToArray();

        return new ProjectResponse(
            project.Id,
            project.Name,
            project.CreatedAt,
            project.UpdatedAt,
            MapLevel(string.Empty, 1),
            drillings,
            cutouts);
    }

    #endregion
}
