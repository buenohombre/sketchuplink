using System.Text.Json.Serialization;

namespace SketchupLink.Client.Commands;

/// <summary>
/// Creates an empty PanelContainer of a project (at the model origin, or at the origin of the
/// parent container) and makes the project active in the model. Returns the container.
/// </summary>
public sealed class CreateProjectPanelContainerCommand(
    string projectId,
    string projectName,
    string? name,
    string? parentId)
{
    public async Task<PanelContainer> ExecuteAsync(SketchUpSession session, CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<CreateProjectPanelContainerResponse>(
            new Request("create_project_panel_container", projectId, projectName, name, parentId),
            cancellationToken);
        response.EnsureSuccess();
        return response.Object
            ?? throw new InvalidOperationException("SketchUp did not return the PanelContainer.");
    }

    private sealed record Request(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("project_id")] string ProjectId,
        [property: JsonPropertyName("project_name")] string ProjectName,
        [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
        [property: JsonPropertyName("container_id"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ContainerId);
}

/// <summary>
/// Adds a panel of the given size to a PanelContainer of a project, next to its existing panels.
/// Returns the container with its content.
/// </summary>
public sealed class AddProjectPanelCommand(
    string projectId,
    string containerId,
    double widthMm,
    double heightMm,
    double thicknessMm,
    string? name = null)
{
    public async Task<PanelContainer> ExecuteAsync(SketchUpSession session, CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<AddProjectPanelResponse>(
            new Request("add_project_panel", projectId, containerId, widthMm, heightMm, thicknessMm, name),
            cancellationToken);
        response.EnsureSuccess();
        return response.Object
            ?? throw new InvalidOperationException("SketchUp did not return the PanelContainer.");
    }

    private sealed record Request(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("project_id")] string ProjectId,
        [property: JsonPropertyName("container_id")] string ContainerId,
        [property: JsonPropertyName("width_mm")] double WidthMm,
        [property: JsonPropertyName("height_mm")] double HeightMm,
        [property: JsonPropertyName("thickness_mm")] double ThicknessMm,
        [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name);
}

/// <summary>
/// Deep-copies a PanelContainer of a project (template): new IDs, the same colors, sizes and
/// layout, in the same parent next to the original. Returns the copy with its content.
/// </summary>
public sealed class CopyProjectPanelContainerCommand(string projectId, string containerId, string? name)
{
    public async Task<PanelContainer> ExecuteAsync(SketchUpSession session, CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<CopyProjectPanelContainerResponse>(
            new Request("copy_project_panel_container", projectId, containerId, name),
            cancellationToken);
        response.EnsureSuccess();
        return response.Object
            ?? throw new InvalidOperationException("SketchUp did not return the PanelContainer.");
    }

    private sealed record Request(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("project_id")] string ProjectId,
        [property: JsonPropertyName("container_id")] string ContainerId,
        [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name);
}

/// <summary>The outermost PanelContainer of the SketchUp selection with its content.</summary>
public sealed class GetSelectedPanelContainerCommand
{
    public async Task<PanelContainer> ExecuteAsync(SketchUpSession session, CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<GetSelectedPanelContainerResponse>(
            new { command = "get_selected_panel_container" },
            cancellationToken);
        response.EnsureSuccess();
        return response.Object
            ?? throw new InvalidOperationException("SketchUp did not return the PanelContainer.");
    }
}

/// <summary>Selects a PanelContainer or a panel in SketchUp (its containers are opened for editing).</summary>
public sealed class SelectObjectCommand(string id)
{
    public async Task ExecuteAsync(SketchUpSession session, CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<SelectObjectResponse>(
            new { command = "select_object", id },
            cancellationToken);
        response.EnsureSuccess();
    }
}

/// <summary>Hides or shows a PanelContainer or a panel group in SketchUp (toggles when <paramref name="visible"/> is null).</summary>
public sealed class SetObjectVisibilityCommand(string id, bool? visible = null)
{
    public async Task<bool> ExecuteAsync(SketchUpSession session, CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<SetObjectVisibilityResponse>(
            new Request("set_object_visibility", id, visible),
            cancellationToken);
        response.EnsureSuccess();
        return response.Visible
            ?? throw new InvalidOperationException("SketchUp did not return the object visibility.");
    }

    private sealed record Request(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("visible"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Visible);
}
