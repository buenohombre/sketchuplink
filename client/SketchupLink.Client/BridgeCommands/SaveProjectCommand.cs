using System.Text.Json.Serialization;

namespace SketchupLink.Client.Commands;

/// <summary>
/// Makes the project the active project of the SketchUp model and reads its top-level
/// PanelContainers with their content. After that the plugin's sync queue sends changes of the project.
/// </summary>
public sealed class SaveProjectCommand(string projectId, string projectName, bool allowEmpty)
{
    public async Task<IReadOnlyList<PanelContainer>> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<SaveProjectResponse>(
            new SaveProjectRequest("save_project", projectId, projectName, allowEmpty),
            cancellationToken);

        response.EnsureSuccess("SketchUp could not save the project.");
        return response.PanelContainers;
    }

    private sealed record SaveProjectRequest(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("project_id")] string ProjectId,
        [property: JsonPropertyName("project_name")] string ProjectName,
        [property: JsonPropertyName("allow_empty")] bool AllowEmpty);
}
