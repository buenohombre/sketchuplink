using SketchupLink.Client.Api;
using SketchupLink.Client.Data;

namespace SketchupLink.Client.Services;

public sealed class ProjectService(
    IProjectRepository repository,
    ProjectStore store,
    ISketchupBridgeClient sketchupBridgeClient,
    SyncStatusService syncStatus,
    SketchupSelectionService selectionService) : IProjectService
{
    public const int MaxPanels = 10_000;
    public const double MaxPanelSizeMm = 100_000;
    public const double MinEdgeThicknessMm = 0.1;
    public const double MaxEdgeThicknessMm = 50;

    // Saves from the web UI and automatic syncs from SketchUp may arrive at the same time;
    // they change the same containers, so they are applied one by one.
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public ProjectListResponse GetAll() => new(store.Summaries);

    public ProjectResponse? GetById(string id) => store.Find(id);

    public async Task<ProjectResponse> CreateAsync(string name, CancellationToken cancellationToken)
    {
        name = name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > SketchupLinkDbContext.NameMaxLength)
        {
            throw new ArgumentException(
                $"Project name must contain 1 through {SketchupLinkDbContext.NameMaxLength} characters.",
                nameof(name));
        }

        var project = await repository.CreateAsync(name, cancellationToken);
        store.AddOrUpdate(project);
        return project;
    }

    public Task<bool> DeleteAsync(string id, CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var deleted = await repository.DeleteAsync(id, cancellationToken);
            store.Remove(id);
            return deleted;
        }, cancellationToken);

    public async Task<SavePanelContainerResult> SaveSelectedPanelContainerAsync(
        string projectId,
        CancellationToken cancellationToken)
    {
        if (store.Find(projectId) is null)
        {
            throw new ProjectNotFoundException(projectId);
        }

        // The outermost container of the selection, with all its content.
        var container = await sketchupBridgeClient.GetSelectedPanelContainerAsync(cancellationToken);
        return await SaveContainerAsync(projectId, container with { ContainerId = null }, "Выбранный контейнер", cancellationToken);
    }

    public async Task<SavePanelContainerResult> CreatePanelContainerAsync(
        string projectId,
        CreatePanelContainerRequest request,
        CancellationToken cancellationToken)
    {
        var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        var name = ValidateName(request.Name);
        var parentId = string.IsNullOrWhiteSpace(request.ParentId) ? null : request.ParentId;
        if (parentId is not null && project.FindContainer(parentId) is null)
        {
            throw new PanelContainerNotFoundException(projectId, parentId);
        }

        var container = await sketchupBridgeClient.CreateProjectPanelContainerAsync(
            project.Id,
            project.Name,
            name,
            parentId,
            cancellationToken);
        return await SaveContainerAsync(
            projectId,
            container with { ContainerId = parentId },
            parentId is null ? "Новый контейнер" : "Новый вложенный контейнер",
            cancellationToken);
    }

    public async Task<SavePanelContainerResult> AddPanelAsync(
        string projectId,
        string containerId,
        AddPanelRequest request,
        CancellationToken cancellationToken)
    {
        var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        var parentId = FindParentId(project, containerId)
            ?? throw new PanelContainerNotFoundException(projectId, containerId);
        foreach (var (value, name) in new[]
                 {
                     (request.WidthMm, "width_mm"),
                     (request.HeightMm, "height_mm"),
                     (request.ThicknessMm, "thickness_mm")
                 })
        {
            if (!IsPositive(value) || value > MaxPanelSizeMm)
            {
                throw new ArgumentException($"{name} must be greater than 0 and at most {MaxPanelSizeMm} mm.");
            }
        }

        var panelName = ValidateName(request.Name, "Panel");
        var container = await sketchupBridgeClient.AddProjectPanelAsync(
            projectId,
            containerId,
            request.WidthMm,
            request.HeightMm,
            request.ThicknessMm,
            panelName,
            cancellationToken);
        return await SaveContainerAsync(
            projectId,
            container with { ContainerId = parentId.Length == 0 ? null : parentId },
            "Новая панель",
            cancellationToken);
    }

    public Task<ProjectResponse> ChangePanelPropertiesAsync(
        string projectId,
        string containerId,
        string panelId,
        string name,
        CancellationToken cancellationToken)
    {
        name = name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > SketchupLinkDbContext.NameMaxLength)
        {
            throw new ArgumentException(
                $"Panel name must contain 1 through {SketchupLinkDbContext.NameMaxLength} characters.",
                nameof(name));
        }

        return WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            var container = project.FindContainer(containerId)
                ?? throw new PanelContainerNotFoundException(projectId, containerId);
            if (!container.Panels.Any(item => item.Id == panelId))
            {
                throw new PanelNotFoundException(projectId, containerId, panelId);
            }

            try
            {
                await sketchupBridgeClient.UpdatePanelNameAsync(panelId, name, cancellationToken);
            }
            catch (SketchupBridgeUnavailableException)
            {
                // SketchUp is not connected; the new name will be applied when the project is loaded.
            }
            catch (InvalidOperationException)
            {
                // The panel is not currently loaded in the active SketchUp model.
            }

            await repository.ChangePanelNameAsync(projectId, containerId, panelId, name, cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            return store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        }, cancellationToken);
    }

    public Task<ProjectResponse> UpdatePanelFacesAsync(
        string projectId,
        string containerId,
        string panelId,
        UpdatePanelFacesRequest request,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            var container = project.FindContainer(containerId)
                ?? throw new PanelContainerNotFoundException(projectId, containerId);
            var panel = container.Panels.FirstOrDefault(item => item.Id == panelId)
                ?? throw new PanelNotFoundException(projectId, containerId, panelId);

            var updatedFaces = PanelFaces.ApplyUpdates(panel.Faces, request.Faces, request.BaseFaces);
            PanelFaces.ValidateEdges(panel.Id, panel.WidthMm, panel.HeightMm, updatedFaces);

            var featuresTransformed = await repository.UpdatePanelFacesAsync(
                projectId, containerId, panelId, updatedFaces, cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            var updatedProject = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);

            try
            {
                await sketchupBridgeClient.UpdatePanelFacesAsync(panelId, updatedFaces, cancellationToken);
            }
            catch (SketchupBridgeUnavailableException)
            {
                // SketchUp is not connected; the face changes will be applied when the project is loaded.
            }
            catch (InvalidOperationException)
            {
                // The panel is not currently loaded in the active SketchUp model.
            }

            if (featuresTransformed)
            {
                await TrySyncPanelDrillingsToSketchupAsync(updatedProject, panelId, cancellationToken);
                await TrySyncPanelCutoutsToSketchupAsync(updatedProject, panelId, cancellationToken);
            }

            return updatedProject;
        }, cancellationToken);

    public Task<ProjectResponse> RotatePanelAsync(
        string projectId,
        string containerId,
        string panelId,
        RotatePanelRequest request,
        CancellationToken cancellationToken)
    {
        var axis = request.Axis?.Trim().ToLowerInvariant();
        if (axis is not ("x" or "y" or "z"))
        {
            throw new ArgumentException("axis must be 'x', 'y' or 'z'.", nameof(request));
        }
        if (!double.IsFinite(request.AngleDeg) || request.AngleDeg == 0)
        {
            throw new ArgumentException("angle_deg must be a non-zero finite number.", nameof(request));
        }

        return WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            var container = project.FindContainer(containerId)
                ?? throw new PanelContainerNotFoundException(projectId, containerId);
            if (!container.Panels.Any(item => item.Id == panelId))
            {
                throw new PanelNotFoundException(projectId, containerId, panelId);
            }

            var rotated = await sketchupBridgeClient.RotatePanelAsync(
                panelId, axis, request.AngleDeg, cancellationToken);
            await repository.UpdatePanelPlacementAsync(
                projectId,
                containerId,
                panelId,
                rotated.XMm,
                rotated.YMm,
                rotated.ZMm,
                rotated.Transformation?.ToArray(),
                cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            return store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        }, cancellationToken);
    }

    public Task<ProjectResponse> MovePanelAsync(
        string projectId,
        string containerId,
        string panelId,
        MovePanelRequest request,
        CancellationToken cancellationToken)
    {
        if (!double.IsFinite(request.XMm) || !double.IsFinite(request.YMm) || !double.IsFinite(request.ZMm))
        {
            throw new ArgumentException("x_mm, y_mm and z_mm must be finite numbers.", nameof(request));
        }

        return WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            var container = project.FindContainer(containerId)
                ?? throw new PanelContainerNotFoundException(projectId, containerId);
            if (!container.Panels.Any(item => item.Id == panelId))
            {
                throw new PanelNotFoundException(projectId, containerId, panelId);
            }

            var moved = await sketchupBridgeClient.UpdatePanelPositionAsync(
                panelId, request.XMm, request.YMm, request.ZMm, cancellationToken);
            await repository.UpdatePanelPlacementAsync(
                projectId,
                containerId,
                panelId,
                moved.XMm,
                moved.YMm,
                moved.ZMm,
                moved.Transformation?.ToArray(),
                cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            return store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        }, cancellationToken);
    }

    public IReadOnlyList<DrillingResponse> GetDrillings(string projectId, string? panelId = null)
    {
        var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        if (string.IsNullOrWhiteSpace(panelId))
        {
            return project.Drillings;
        }
        return project.Drillings
            .Where(d => string.Equals(d.PanelId, panelId, StringComparison.Ordinal))
            .ToArray();
    }

    public Task<CreateDrillingResult> CreateDrillingAsync(
        string projectId,
        CreateDrillingRequest request,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            var found = project.FindPanel(request.PanelId)
                ?? throw new PanelNotFoundException(projectId, "", request.PanelId);

            var generated = DrillingPatternGenerator.Generate(found.Panel, request);
            var created = await repository.AddDrillingsAsync(
                projectId,
                found.Panel.Id,
                generated,
                request.ApplyImmediately == true,
                cancellationToken);

            await RefreshAsync([projectId], cancellationToken);
            var updatedProject = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            if (request.SyncSketchup != false)
            {
                await TrySyncPanelDrillingsToSketchupAsync(updatedProject, found.Panel.Id, cancellationToken);
            }
            return new CreateDrillingResult(updatedProject, created);
        }, cancellationToken);

    public Task<ProjectResponse> UpdateDrillingAsync(
        string projectId,
        string drillingId,
        UpdateDrillingRequest request,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            var existing = project.Drillings.FirstOrDefault(d => d.Id == drillingId)
                ?? throw new DrillingNotFoundException(projectId, drillingId);
            var found = project.FindPanel(existing.PanelId)
                ?? throw new PanelNotFoundException(projectId, "", existing.PanelId);

            var name = string.IsNullOrWhiteSpace(request.Name) ? existing.Name : request.Name.Trim();
            var preset = string.IsNullOrWhiteSpace(request.Preset) ? existing.Preset : request.Preset.Trim().ToLowerInvariant();
            DrillingPatternGenerator.Validate(
                found.Panel.WidthMm,
                found.Panel.HeightMm,
                found.Panel.ThicknessMm,
                request.FaceNumber,
                request.Line,
                request.Holes);

            var (referenceEdge, edgeOffsetMm) = PanelFaces.NormalizeFlatDrillingBaseReference(
                found.Panel.Faces, request.FaceNumber, request.Line);

            await repository.UpdateDrillingAsync(
                projectId,
                drillingId,
                name,
                request.FaceNumber,
                preset,
                request.Line,
                request.Holes,
                referenceEdge,
                edgeOffsetMm,
                cancellationToken);

            await RefreshAsync([projectId], cancellationToken);
            var updatedProject = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            await TrySyncPanelDrillingsToSketchupAsync(updatedProject, existing.PanelId, cancellationToken);
            return updatedProject;
        }, cancellationToken);

    public Task<ProjectResponse> ApplyDrillingAsync(
        string projectId,
        string drillingId,
        bool applied,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            if (!project.Drillings.Any(d => d.Id == drillingId))
            {
                throw new DrillingNotFoundException(projectId, drillingId);
            }

            var panelId = await repository.SetDrillingAppliedAsync(projectId, drillingId, applied, cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            var updatedProject = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            await TrySyncPanelDrillingsToSketchupAsync(updatedProject, panelId, cancellationToken);
            return updatedProject;
        }, cancellationToken);

    public Task<ProjectResponse> ApplyPanelDrillingsAsync(
        string projectId,
        string panelId,
        bool applied,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            if (project.FindPanel(panelId) is null)
            {
                throw new PanelNotFoundException(projectId, "", panelId);
            }

            await repository.SetPanelDrillingsAppliedAsync(projectId, panelId, applied, cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            var updatedProject = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            await TrySyncPanelDrillingsToSketchupAsync(updatedProject, panelId, cancellationToken);
            return updatedProject;
        }, cancellationToken);

    public Task<ProjectResponse> DeleteDrillingAsync(
        string projectId,
        string drillingId,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            if (!project.Drillings.Any(d => d.Id == drillingId))
            {
                throw new DrillingNotFoundException(projectId, drillingId);
            }

            var panelId = await repository.DeleteDrillingAsync(projectId, drillingId, cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            var updatedProject = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            await TrySyncPanelDrillingsToSketchupAsync(updatedProject, panelId, cancellationToken);
            return updatedProject;
        }, cancellationToken);

    private async Task TrySyncPanelDrillingsToSketchupAsync(
        ProjectResponse project,
        string panelId,
        CancellationToken cancellationToken)
    {
        var drillings = project.Drillings
            .Where(d => string.Equals(d.PanelId, panelId, StringComparison.Ordinal))
            .OrderBy(d => d.Position)
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .Select(d => new Drilling(
                d.Id,
                d.PanelId,
                d.Name,
                d.FaceNumber,
                d.Preset,
                d.Applied,
                d.Position,
                d.Line,
                d.Holes,
                d.ReferenceEdge,
                d.EdgeOffsetMm))
            .ToArray();

        try
        {
            await sketchupBridgeClient.SyncPanelDrillingsAsync(panelId, drillings, cancellationToken);
        }
        catch (SketchupBridgeUnavailableException)
        {
            // SketchUp is not connected; drillings will be rendered when the project is loaded.
        }
        catch (InvalidOperationException error)
            when (error.Message.Contains("is not in the SketchUp model", StringComparison.OrdinalIgnoreCase))
        {
            // Panel is not currently loaded in the active SketchUp model.
        }
    }

    public IReadOnlyList<CutoutResponse> GetCutouts(string projectId, string? panelId = null)
    {
        var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        if (string.IsNullOrWhiteSpace(panelId))
        {
            return project.Cutouts;
        }
        return project.Cutouts
            .Where(c => string.Equals(c.PanelId, panelId, StringComparison.Ordinal))
            .ToArray();
    }

    public Task<CreateCutoutResult> CreateCutoutAsync(
        string projectId,
        CreateCutoutRequest request,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            var found = project.FindPanel(request.PanelId)
                ?? throw new PanelNotFoundException(projectId, "", request.PanelId);

            var generated = CutoutPatternGenerator.Generate(found.Panel, request);
            var created = await repository.AddCutoutAsync(
                projectId,
                found.Panel.Id,
                generated,
                request.ApplyImmediately == true,
                cancellationToken);

            await RefreshAsync([projectId], cancellationToken);
            var updatedProject = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            if (request.SyncSketchup != false)
            {
                await TrySyncPanelCutoutsToSketchupAsync(updatedProject, found.Panel.Id, cancellationToken);
            }
            return new CreateCutoutResult(updatedProject, created);
        }, cancellationToken);

    public Task<ProjectResponse> UpdateCutoutAsync(
        string projectId,
        string cutoutId,
        UpdateCutoutRequest request,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            var existing = project.Cutouts.FirstOrDefault(c => c.Id == cutoutId)
                ?? throw new CutoutNotFoundException(projectId, cutoutId);
            var found = project.FindPanel(existing.PanelId)
                ?? throw new PanelNotFoundException(projectId, "", existing.PanelId);

            var name = string.IsNullOrWhiteSpace(request.Name) ? existing.Name : request.Name.Trim();
            var preset = string.IsNullOrWhiteSpace(request.Preset) ? existing.Preset : request.Preset.Trim().ToLowerInvariant();
            var normalizedShapes = CutoutPatternGenerator.NormalizeShapes(request.Shapes);
            CutoutPatternGenerator.Validate(
                found.Panel.WidthMm,
                found.Panel.HeightMm,
                found.Panel.ThicknessMm,
                request.FaceNumber,
                request.ReferenceEdge,
                normalizedShapes);

            await repository.UpdateCutoutAsync(
                projectId,
                cutoutId,
                name,
                request.FaceNumber,
                request.ReferenceEdge,
                preset,
                normalizedShapes,
                cancellationToken);

            await RefreshAsync([projectId], cancellationToken);
            var updatedProject = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            await TrySyncPanelCutoutsToSketchupAsync(updatedProject, existing.PanelId, cancellationToken);
            return updatedProject;
        }, cancellationToken);

    public Task<ProjectResponse> ApplyCutoutAsync(
        string projectId,
        string cutoutId,
        bool applied,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            if (!project.Cutouts.Any(c => c.Id == cutoutId))
            {
                throw new CutoutNotFoundException(projectId, cutoutId);
            }

            var panelId = await repository.SetCutoutAppliedAsync(projectId, cutoutId, applied, cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            var updatedProject = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            await TrySyncPanelCutoutsToSketchupAsync(updatedProject, panelId, cancellationToken);
            return updatedProject;
        }, cancellationToken);

    public Task<ProjectResponse> ApplyPanelCutoutsAsync(
        string projectId,
        string panelId,
        bool applied,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            if (project.FindPanel(panelId) is null)
            {
                throw new PanelNotFoundException(projectId, "", panelId);
            }

            await repository.SetPanelCutoutsAppliedAsync(projectId, panelId, applied, cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            var updatedProject = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            await TrySyncPanelCutoutsToSketchupAsync(updatedProject, panelId, cancellationToken);
            return updatedProject;
        }, cancellationToken);

    public Task<ProjectResponse> DeleteCutoutAsync(
        string projectId,
        string cutoutId,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            if (!project.Cutouts.Any(c => c.Id == cutoutId))
            {
                throw new CutoutNotFoundException(projectId, cutoutId);
            }

            var panelId = await repository.DeleteCutoutAsync(projectId, cutoutId, cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            var updatedProject = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            await TrySyncPanelCutoutsToSketchupAsync(updatedProject, panelId, cancellationToken);
            return updatedProject;
        }, cancellationToken);

    private async Task TrySyncPanelCutoutsToSketchupAsync(
        ProjectResponse project,
        string panelId,
        CancellationToken cancellationToken)
    {
        var cutouts = project.Cutouts
            .Where(c => string.Equals(c.PanelId, panelId, StringComparison.Ordinal))
            .OrderBy(c => c.Position)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .Select(c => new Cutout(
                c.Id,
                c.PanelId,
                c.Name,
                c.FaceNumber,
                c.ReferenceEdge,
                c.Preset,
                c.Applied,
                c.Position,
                c.Shapes))
            .ToArray();

        try
        {
            await sketchupBridgeClient.SyncPanelCutoutsAsync(panelId, cutouts, cancellationToken);
        }
        catch (SketchupBridgeUnavailableException)
        {
            // SketchUp is not connected; cutouts will be rendered when the project is loaded.
        }
        catch (InvalidOperationException error)
            when (error.Message.Contains("is not in the SketchUp model", StringComparison.OrdinalIgnoreCase))
        {
            // Panel is not currently loaded in the active SketchUp model.
        }
    }

    public async Task<SavePanelContainerResult> CopyPanelContainerAsync(
        string projectId,
        string containerId,
        CopyPanelContainerRequest request,
        CancellationToken cancellationToken)
    {
        var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        var parentId = FindParentId(project, containerId)
            ?? throw new PanelContainerNotFoundException(projectId, containerId);
        var name = ValidateName(request.Name);

        // The copy is created in the same parent as the original.
        var sourceContainer = project.FindContainer(containerId);
        var copy = await sketchupBridgeClient.CopyProjectPanelContainerAsync(
            projectId, containerId, name, cancellationToken);
        var savedResult = await SaveContainerAsync(
            projectId,
            copy with { ContainerId = parentId.Length == 0 ? null : parentId },
            "Копия контейнера",
            cancellationToken);

        if (sourceContainer is not null)
        {
            var panelIdMap = BuildCopiedPanelIdMap(sourceContainer, savedResult.PanelContainer);
            if (panelIdMap.Count > 0)
            {
                await WithWriteLockAsync(async () =>
                {
                    await repository.CopyPanelDrillingsAsync(projectId, panelIdMap, cancellationToken);
                    await repository.CopyPanelCutoutsAsync(projectId, panelIdMap, cancellationToken);
                    await RefreshAsync([projectId], cancellationToken);
                    return true;
                }, cancellationToken);
                var updatedProject = store.Find(projectId) ?? savedResult.Project;
                var updatedCopy = updatedProject.FindContainer(savedResult.PanelContainer.Id) ?? savedResult.PanelContainer;
                return new SavePanelContainerResult(updatedProject, updatedCopy, savedResult.Created);
            }
        }

        return savedResult;
    }

    private static Dictionary<string, string> BuildCopiedPanelIdMap(
        PanelContainerResponse source,
        PanelContainerResponse copy)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Walk(PanelContainerResponse src, PanelContainerResponse dst)
        {
            var panelCount = Math.Min(src.Panels.Count, dst.Panels.Count);
            for (var i = 0; i < panelCount; i++)
            {
                map[src.Panels[i].Id] = dst.Panels[i].Id;
            }
            var childCount = Math.Min(src.Containers.Count, dst.Containers.Count);
            for (var i = 0; i < childCount; i++)
            {
                Walk(src.Containers[i], dst.Containers[i]);
            }
        }
        Walk(source, copy);
        return map;
    }

    public Task SelectInSketchupAsync(string id, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > SketchupLinkDbContext.IdMaxLength)
        {
            throw new ArgumentException("id is required.");
        }
        return sketchupBridgeClient.SelectObjectAsync(id, cancellationToken);
    }

    public async Task<SetObjectVisibilityResult> SetVisibilityInSketchupAsync(
        string id,
        bool? visible,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > SketchupLinkDbContext.IdMaxLength)
        {
            throw new ArgumentException("id is required.");
        }
        var isVisible = await sketchupBridgeClient.SetObjectVisibilityAsync(id, visible, cancellationToken);
        return new SetObjectVisibilityResult(id, isVisible);
    }

    public async Task<LayoutDrawingListResponse> GetLayoutDrawingsAsync(
        string projectId,
        CancellationToken cancellationToken)
    {
        if (store.Find(projectId) is null)
        {
            throw new ProjectNotFoundException(projectId);
        }
        var items = await repository.GetLayoutDrawingsAsync(projectId, cancellationToken);
        return new LayoutDrawingListResponse(items);
    }

    public async Task<GenerateLayoutDrawingResult> GenerateLayoutDrawingAsync(
        string projectId,
        GenerateLayoutDrawingRequest? request,
        CancellationToken cancellationToken)
    {
        var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        var cuttingOptions = new LayoutCuttingOptions(
            SheetLengthMm: request?.SheetLengthMm ?? LayoutCuttingOptions.DefaultSheetLengthMm,
            SheetWidthMm: request?.SheetWidthMm ?? LayoutCuttingOptions.DefaultSheetWidthMm,
            KerfMm: request?.KerfMm ?? LayoutCuttingOptions.DefaultKerfMm,
            TrimMm: request?.TrimMm ?? LayoutCuttingOptions.DefaultTrimMm,
            AllowRotation: true);
        var spec = LayoutDrawingSpecBuilder.Build(project, request?.ContainerId, request?.Name, cuttingOptions);
        var renderDocument = Layout.LayoutDocumentComposer.Compose(spec);

        var tempDir = Path.Combine(Path.GetTempPath(), "SketchupLink");
        Directory.CreateDirectory(tempDir);
        var tempPath = Path.Combine(tempDir, $"export_{Guid.NewGuid():N}.layout");

        byte[] content;
        int pageCount;
        bool has3dView;
        try
        {
            var bridgeResult = await sketchupBridgeClient.ExportLayoutDrawingAsync(
                renderDocument,
                tempPath,
                cancellationToken);
            pageCount = bridgeResult.PageCount;
            has3dView = bridgeResult.Has3dView;
            content = await File.ReadAllBytesAsync(bridgeResult.FilePath, cancellationToken);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Best-effort cleanup of temp export file.
            }
        }

        var fileName = LayoutLauncher.SanitizeFileName(spec.DrawingName);
        var saved = await repository.SaveLayoutDrawingAsync(
            projectId,
            spec.DrawingName,
            fileName,
            spec.PageFormat,
            pageCount,
            spec.Summary.UniquePanelCount,
            spec.Summary.TotalPanelCount,
            spec.Summary.TotalHoleCount,
            content,
            cancellationToken);

        string? localFilePath = null;
        var openedInLayout = false;
        if (request?.OpenInLayout ?? true)
        {
            (localFilePath, openedInLayout) = await LayoutLauncher.WriteAndOpenAsync(
                saved.Id,
                saved.FileName,
                content,
                cancellationToken);
        }

        return new GenerateLayoutDrawingResult(saved, has3dView, openedInLayout, localFilePath);
    }

    public async Task<LayoutDrawingBinary> GetLayoutDrawingBinaryAsync(
        string projectId,
        string drawingId,
        CancellationToken cancellationToken)
    {
        if (store.Find(projectId) is null)
        {
            throw new ProjectNotFoundException(projectId);
        }
        return await repository.GetLayoutDrawingContentAsync(projectId, drawingId, cancellationToken)
            ?? throw new LayoutDrawingNotFoundException(projectId, drawingId);
    }

    public async Task<OpenLayoutDrawingResult> OpenLayoutDrawingAsync(
        string projectId,
        string drawingId,
        CancellationToken cancellationToken)
    {
        var binary = await GetLayoutDrawingBinaryAsync(projectId, drawingId, cancellationToken);
        var (filePath, launched) = await LayoutLauncher.WriteAndOpenAsync(
            binary.Id,
            binary.FileName,
            binary.Content,
            cancellationToken);
        return new OpenLayoutDrawingResult(binary.Id, binary.FileName, filePath, launched);
    }

    public async Task<bool> DeleteLayoutDrawingAsync(
        string projectId,
        string drawingId,
        CancellationToken cancellationToken)
    {
        if (store.Find(projectId) is null)
        {
            throw new ProjectNotFoundException(projectId);
        }
        return await repository.DeleteLayoutDrawingAsync(projectId, drawingId, cancellationToken);
    }

    public async Task<ProjectResponse> SaveProjectAsync(string projectId, CancellationToken cancellationToken)
    {
        var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        var containers = await sketchupBridgeClient.SaveProjectAsync(
            project.Id,
            project.Name,
            allowEmpty: project.PanelContainers.Count == 0,
            cancellationToken);
        await ReplaceAsync(projectId, containers, "Сохранение", cancellationToken);
        return store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
    }

    public async Task<ProjectPropertiesResponse> ChangeProjectPropertiesAsync(
        string projectId,
        string name,
        CancellationToken cancellationToken)
    {
        name = name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > SketchupLinkDbContext.NameMaxLength)
        {
            throw new ArgumentException(
                $"Project name must contain 1 through {SketchupLinkDbContext.NameMaxLength} characters.",
                nameof(name));
        }

        var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        var result = await repository.ChangeProjectPropertiesAsync(projectId, name, cancellationToken);
        store.AddOrUpdate(project with { Name = result.Name, UpdatedAt = result.UpdatedAt });
        return result;
    }

    public Task<ProjectResponse> ChangePanelContainerPropertiesAsync(
        string projectId,
        string containerId,
        string name,
        CancellationToken cancellationToken)
    {
        name = name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > SketchupLinkDbContext.NameMaxLength)
        {
            throw new ArgumentException(
                $"PanelContainer name must contain 1 through {SketchupLinkDbContext.NameMaxLength} characters.",
                nameof(name));
        }

        return WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            if (project.FindContainer(containerId) is null)
            {
                throw new PanelContainerNotFoundException(projectId, containerId);
            }

            try
            {
                await sketchupBridgeClient.UpdatePanelContainerAsync(containerId, name, color: null, cancellationToken);
            }
            catch (SketchupBridgeUnavailableException)
            {
                // SketchUp is not connected; the new name will be applied when the project is loaded.
            }
            catch (InvalidOperationException)
            {
                // The container is not currently loaded in the active SketchUp model.
            }

            await repository.ChangePanelContainerNameAsync(projectId, containerId, name, cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            return store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        }, cancellationToken);
    }

    public Task<ProjectResponse> DeletePanelContainerAsync(
        string projectId,
        string containerId,
        CancellationToken cancellationToken) =>
        WithWriteLockAsync(async () =>
        {
            var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
            if (project.FindContainer(containerId) is null)
            {
                throw new PanelContainerNotFoundException(projectId, containerId);
            }

            try
            {
                await sketchupBridgeClient.DeleteObjectAsync(containerId, cancellationToken);
            }
            catch (SketchupBridgeUnavailableException)
            {
                // SketchUp is not connected; the container is still removed from PostgreSQL.
            }
            catch (InvalidOperationException)
            {
                // The container is not currently loaded in the active SketchUp model.
            }

            await repository.DeletePanelContainerAsync(projectId, containerId, cancellationToken);
            await RefreshAsync([projectId], cancellationToken);
            return store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        }, cancellationToken);

    public async Task<LoadProjectResult> LoadProjectAsync(string projectId, CancellationToken cancellationToken)
    {
        var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        var loaded = await sketchupBridgeClient.LoadProjectAsync(project, cancellationToken);
        var all = loaded.SelectMany(container => container.SelfAndDescendants()).ToArray();
        return new LoadProjectResult(project.Id, all.Length, all.Sum(container => container.Panels.Count));
    }

    public async Task<UnloadProjectResult> UnloadProjectAsync(string projectId, CancellationToken cancellationToken)
    {
        var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        var result = await sketchupBridgeClient.UnloadProjectAsync(project.Id, project.Name, cancellationToken);
        if (string.Equals(selectionService.Current.ProjectId, projectId, StringComparison.Ordinal))
        {
            selectionService.Update(null, null);
        }
        return result;
    }

    public async Task<SketchupChangesResponse> ApplySketchupChangesAsync(
        IReadOnlyList<SketchupChange> changes,
        CancellationToken cancellationToken)
    {
        var (containers, panels, deleted) = SplitChanges(changes);
        if (containers.Count + panels.Count + deleted.Count == 0)
        {
            return new SketchupChangesResponse(0, [], SyncChanges.None);
        }

        var what = string.Join(", ", new[]
        {
            containers.Count > 0 ? Plural(containers.Count, "контейнер", "контейнера", "контейнеров") : null,
            panels.Count > 0 ? Plural(panels.Count, "панель", "панели", "панелей") : null,
            deleted.Count > 0 ? $"удалений: {deleted.Count}" : null
        }.Where(part => part is not null));

        return await WithWriteLockAsync(async () =>
        {
            var projectIds = containers.Concat(panels).Select(change => change.ProjectId)
                .OfType<string>().Distinct().ToArray();
            var projectName = projectIds.Length == 1 ? store.Find(projectIds[0])?.Name : null;
            syncStatus.Syncing(projectIds.FirstOrDefault() ?? "", projectName, $"изменения из SketchUp — {what}");
            try
            {
                var result = await repository.ApplyChangesAsync(containers, panels, deleted, cancellationToken);
                var affected = result.Change.AffectedProjectIds;
                await RefreshAsync(affected, cancellationToken);

                var savedProjectId = affected.FirstOrDefault() ?? "";
                var savedName = affected.Count == 1 ? store.Find(savedProjectId)?.Name : null;
                syncStatus.Saved(savedProjectId, savedName, result.Change.Changes, "Автосохранение");
                return new SketchupChangesResponse(changes.Count, result.SkippedIds, result.Change.Changes);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                syncStatus.Failed(null, projectName, error.Message);
                throw;
            }
        }, cancellationToken);
    }

    #region private methods

    /// <summary>Saves a container snapshot from SketchUp (with its content) into the project.</summary>
    private async Task<SavePanelContainerResult> SaveContainerAsync(
        string projectId,
        PanelContainer source,
        string sourceLabel,
        CancellationToken cancellationToken)
    {
        var container = Normalize([source])[0];
        var projectName = store.Find(projectId)?.Name;
        var all = container.SelfAndDescendants().ToArray();
        var what = $"контейнер «{container.Name ?? container.Id}»" +
            (all.Length > 1 ? $" (+{all.Length - 1} вложенных)" : "") +
            $", {Plural(all.Sum(item => item.Panels.Count), "панель", "панели", "панелей")}";
        var change = await WithWriteLockAsync(() => TrackAsync(projectId, projectName, what, sourceLabel, async () =>
        {
            var result = await repository.SavePanelContainerAsync(projectId, container, cancellationToken);
            await RefreshAsync(result.AffectedProjectIds, cancellationToken);
            return (result, result.Changes);
        }), cancellationToken);

        var project = store.Find(projectId) ?? throw new ProjectNotFoundException(projectId);
        var saved = project.FindContainer(container.Id)
            ?? throw new PanelContainerNotFoundException(projectId, container.Id);
        return new SavePanelContainerResult(project, saved, change.Created);
    }

    /// <summary>The parent of a stored container: "" for a top-level one, null when it is not in the project.</summary>
    private static string? FindParentId(ProjectResponse project, string containerId)
    {
        foreach (var root in project.PanelContainers)
        {
            if (root.Id == containerId)
            {
                return string.Empty;
            }
            foreach (var parent in root.SelfAndDescendants())
            {
                if (parent.Containers.Any(child => child.Id == containerId))
                {
                    return parent.Id;
                }
            }
        }
        return null;
    }

    private static string? ValidateName(string? value, string entityLabel = "PanelContainer")
    {
        var name = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (name is { Length: > SketchupLinkDbContext.NameMaxLength })
        {
            throw new ArgumentException(
                $"{entityLabel} name must contain at most {SketchupLinkDbContext.NameMaxLength} characters.");
        }
        return name;
    }

    /// <summary>Validates a batch from the sync queue and splits it by change type.</summary>
    private static (List<SketchupChange> Containers, List<SketchupChange> Panels, List<string> Deleted) SplitChanges(
        IReadOnlyList<SketchupChange>? changes)
    {
        if (changes is null)
        {
            throw new ArgumentException("changes is required.");
        }
        if (changes.Count > MaxPanels)
        {
            throw new ArgumentException($"A batch cannot contain more than {MaxPanels} changes.");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var containers = new List<SketchupChange>();
        var panels = new List<SketchupChange>();
        var deleted = new List<string>();

        foreach (var change in changes)
        {
            if (change is null)
            {
                throw new ArgumentException("changes must not contain null items.");
            }
            ValidateId(change.Id, ids, change.Type ?? "change");

            switch (change.Type)
            {
                case SketchupChange.PanelContainerType:
                    if (change.ContainerId is null)
                    {
                        ValidateReference(change.ProjectId, change.Id, "project_id");
                    }
                    else
                    {
                        ValidateReference(change.ContainerId, change.Id, "container_id");
                    }
                    ValidateTransformation(change.Transformation, change.Id);
                    if (change.Color is { Length: > 16 })
                    {
                        throw new ArgumentException($"PanelContainer {change.Id}: color is too long.");
                    }
                    containers.Add(change.Name is { Length: > SketchupLinkDbContext.NameMaxLength }
                        ? change with { Name = change.Name[..SketchupLinkDbContext.NameMaxLength] }
                        : change);
                    break;

                case SketchupChange.PanelType:
                    ValidateReference(change.ContainerId, change.Id, "container_id");
                    ValidateTransformation(change.Transformation, change.Id);
                    if (!IsPositive(change.WidthMm ?? 0) || !IsPositive(change.HeightMm ?? 0) ||
                        !IsPositive(change.ThicknessMm ?? 0) ||
                        !double.IsFinite(change.XMm ?? 0) || !double.IsFinite(change.YMm ?? 0) ||
                        !double.IsFinite(change.ZMm ?? 0))
                    {
                        throw new ArgumentException($"Panel {change.Id}: sizes must be positive and coordinates finite.");
                    }
                    var normalizedChangeFaces = PanelFaces.NormalizeFaces(change.Faces);
                    PanelFaces.ValidateEdges(
                        change.Id,
                        change.WidthMm!.Value,
                        change.HeightMm!.Value,
                        normalizedChangeFaces);
                    var normalizedPanelChangeName = change.Name is { Length: > SketchupLinkDbContext.NameMaxLength }
                        ? change.Name[..SketchupLinkDbContext.NameMaxLength]
                        : change.Name;
                    panels.Add(change with { Name = normalizedPanelChangeName, Faces = normalizedChangeFaces });
                    break;

                case SketchupChange.DeletedType:
                    deleted.Add(change.Id);
                    break;

                default:
                    throw new ArgumentException($"Unsupported change type: {change.Type}.");
            }
        }

        return (containers, panels, deleted);
    }

    private static void ValidateReference(string? id, string ownerId, string name)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > SketchupLinkDbContext.IdMaxLength)
        {
            throw new ArgumentException($"{ownerId}: {name} is required.");
        }
    }

    private Task ReplaceAsync(
        string projectId,
        IReadOnlyList<PanelContainer> panelContainers,
        string sourceLabel,
        CancellationToken cancellationToken)
    {
        var projectName = store.Find(projectId)?.Name;
        IReadOnlyList<PanelContainer> containers;
        try
        {
            containers = Normalize(panelContainers);
        }
        catch (ArgumentException error)
        {
            syncStatus.Failed(projectId, projectName, error.Message);
            throw;
        }

        var all = containers.SelectMany(container => container.SelfAndDescendants()).ToArray();
        var what = $"{Plural(all.Length, "контейнер", "контейнера", "контейнеров")}, " +
            Plural(all.Sum(container => container.Panels.Count), "панель", "панели", "панелей");
        return WithWriteLockAsync(() => TrackAsync(projectId, projectName, what, sourceLabel, async () =>
        {
            var change = await repository.ReplacePanelContainersAsync(projectId, containers, cancellationToken);
            await RefreshAsync(change.AffectedProjectIds, cancellationToken);
            return (true, change.Changes);
        }), cancellationToken);
    }

    /// <summary>Reports a write to the sync status: syncing → saved (with changes) or error.</summary>
    private async Task<T> TrackAsync<T>(
        string projectId,
        string? projectName,
        string what,
        string sourceLabel,
        Func<Task<(T Result, SyncChanges Changes)>> write)
    {
        syncStatus.Syncing(projectId, projectName, what);
        try
        {
            var (result, changes) = await write();
            syncStatus.Saved(projectId, store.Find(projectId)?.Name ?? projectName, changes, sourceLabel);
            return result;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            syncStatus.Failed(projectId, projectName, error.Message);
            throw;
        }
    }

    private static string Plural(int count, string one, string few, string many)
    {
        var lastTwo = count % 100;
        var last = count % 10;
        var word = lastTwo is >= 11 and <= 14 ? many : last == 1 ? one : last is >= 2 and <= 4 ? few : many;
        return $"{count} {word}";
    }

    private async Task<T> WithWriteLockAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            return await action();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task RefreshAsync(IReadOnlyCollection<string> projectIds, CancellationToken cancellationToken)
    {
        if (projectIds.Count == 0)
        {
            return;
        }

        var loaded = await repository.GetAsync(projectIds, cancellationToken);
        store.Refresh(projectIds, loaded);
    }

    /// <summary>
    /// Validates PanelContainer trees received from SketchUp and fits them into the database limits.
    /// </summary>
    private static IReadOnlyList<PanelContainer> Normalize(IReadOnlyList<PanelContainer>? panelContainers)
    {
        if (panelContainers is null)
        {
            throw new ArgumentException("panel_containers is required.");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var panelCount = 0;
        return panelContainers.Select(container => NormalizeContainer(container, 1)).ToArray();

        PanelContainer NormalizeContainer(PanelContainer? container, int depth)
        {
            if (container is null)
            {
                throw new ArgumentException("PanelContainers must not contain null items.");
            }
            if (depth > ProjectRepository.MaxDepth)
            {
                throw new ArgumentException(
                    $"PanelContainers cannot be nested deeper than {ProjectRepository.MaxDepth} levels.");
            }

            ValidateId(container.Id, ids, "PanelContainer");
            ValidateTransformation(container.Transformation, container.Id);
            if (container.Color is { Length: > 16 })
            {
                throw new ArgumentException($"PanelContainer {container.Id}: color is too long.");
            }

            var panels = container.Panels ?? [];
            var normalizedPanels = new List<Panel>(panels.Count);
            foreach (var panel in panels)
            {
                if (panel is null)
                {
                    throw new ArgumentException($"PanelContainer {container.Id}: panels must not contain null items.");
                }

                ValidateId(panel.Id, ids, "Panel");
                ValidateTransformation(panel.Transformation, panel.Id);
                if (!IsPositive(panel.WidthMm) || !IsPositive(panel.HeightMm) || !IsPositive(panel.ThicknessMm) ||
                    !double.IsFinite(panel.XMm) || !double.IsFinite(panel.YMm) || !double.IsFinite(panel.ZMm))
                {
                    throw new ArgumentException($"Panel {panel.Id}: sizes must be positive and coordinates finite.");
                }
                var normalizedFaces = PanelFaces.NormalizeFaces(panel.Faces);
                PanelFaces.ValidateEdges(panel.Id, panel.WidthMm, panel.HeightMm, normalizedFaces);
                var panelName = panel.Name is { Length: > SketchupLinkDbContext.NameMaxLength }
                    ? panel.Name[..SketchupLinkDbContext.NameMaxLength]
                    : panel.Name;
                normalizedPanels.Add(panel with { Name = panelName, Faces = normalizedFaces });
            }

            panelCount += normalizedPanels.Count;
            if (panelCount > MaxPanels)
            {
                throw new ArgumentException($"A project cannot contain more than {MaxPanels} panels.");
            }

            var name = container.Name is { Length: > SketchupLinkDbContext.NameMaxLength }
                ? container.Name[..SketchupLinkDbContext.NameMaxLength]
                : container.Name;
            var children = (container.Containers ?? [])
                .Select(child => NormalizeContainer(child, depth + 1))
                .ToList();
            return container with { Name = name, Panels = normalizedPanels, Containers = children };
        }
    }

    private static bool IsPositive(double value) => double.IsFinite(value) && value > 0;

    private static void ValidateId(string? id, HashSet<string> ids, string type)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > SketchupLinkDbContext.IdMaxLength)
        {
            throw new ArgumentException(
                $"{type} id must contain 1 through {SketchupLinkDbContext.IdMaxLength} characters.");
        }
        if (!ids.Add(id))
        {
            throw new ArgumentException($"Duplicate id: {id}.");
        }
    }

    private static void ValidateTransformation(IReadOnlyList<double>? values, string ownerId)
    {
        if (values is not null && (values.Count != 16 || !values.All(double.IsFinite)))
        {
            throw new ArgumentException($"{ownerId}: transformation must contain 16 finite numbers.");
        }
    }

    #endregion
}
