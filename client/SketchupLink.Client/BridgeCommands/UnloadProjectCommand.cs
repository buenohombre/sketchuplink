using System.Text.Json.Serialization;
using SketchupLink.Client.Api;

namespace SketchupLink.Client.Commands;

/// <summary>
/// Removes a project's PanelContainers and panels from the active SketchUp model without
/// deleting them from PostgreSQL.
/// </summary>
public sealed class UnloadProjectCommand(string projectId, string? projectName = null)
{
    public async Task<UnloadProjectResult> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<UnloadProjectResponse>(
            new Request("unload_project", projectId, projectName),
            cancellationToken);

        response.EnsureSuccess("SketchUp could not unload the project.");
        return new UnloadProjectResult(
            response.ProjectId ?? projectId,
            response.ContainerCount,
            response.PanelCount);
    }

    private sealed record Request(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("project_id")] string ProjectId,
        [property: JsonPropertyName("project_name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProjectName);
}
