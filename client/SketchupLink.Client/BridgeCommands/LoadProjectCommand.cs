using System.Text.Json.Serialization;
using SketchupLink.Client.Api;

namespace SketchupLink.Client.Commands;

/// <summary>
/// Creates a saved project in SketchUp: the PanelContainer tree and panels keep their IDs and
/// placement. Objects with the same IDs already in the model are replaced.
/// </summary>
public sealed class LoadProjectCommand(ProjectResponse project)
{
    public const int MaxPanels = 10_000;

    public async Task<IReadOnlyList<PanelContainer>> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var panelCount = project.AllContainers().Sum(container => container.Panels.Count);
        if (panelCount > MaxPanels)
        {
            throw new ArgumentException($"A project cannot contain more than {MaxPanels} panels.");
        }

        var payload = new ProjectPayload(
            project.Id,
            project.Name,
            project.PanelContainers.Select(ToPayload).ToArray(),
            project.Drillings.Select(ToDrilling).ToArray(),
            project.Cutouts.Select(ToCutout).ToArray());

        var response = await session.SendRequestAsync<LoadProjectResponse>(
            new LoadProjectRequest("load_project", payload),
            cancellationToken);

        response.EnsureSuccess("SketchUp could not load the project.");
        return response.Objects;
    }

    private static ContainerPayload ToPayload(PanelContainerResponse container) =>
        new(
            container.Id,
            container.Name,
            container.Color,
            container.Transformation,
            container.Panels.Select(panel => new PanelPayload(
                panel.Id,
                panel.Name,
                panel.WidthMm,
                panel.HeightMm,
                panel.ThicknessMm,
                panel.Faces,
                panel.XMm,
                panel.YMm,
                panel.ZMm,
                panel.Transformation)).ToArray(),
            container.Containers.Select(ToPayload).ToArray());

    private static Drilling ToDrilling(DrillingResponse drilling) =>
        new(
            drilling.Id,
            drilling.PanelId,
            drilling.Name,
            drilling.FaceNumber,
            drilling.Preset,
            drilling.Applied,
            drilling.Position,
            drilling.Line,
            drilling.Holes,
            drilling.ReferenceEdge,
            drilling.EdgeOffsetMm);

    private static Cutout ToCutout(CutoutResponse cutout) =>
        new(
            cutout.Id,
            cutout.PanelId,
            cutout.Name,
            cutout.FaceNumber,
            cutout.ReferenceEdge,
            cutout.Preset,
            cutout.Applied,
            cutout.Position,
            cutout.Shapes);

    private sealed record LoadProjectRequest(
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("project")] ProjectPayload Project);

    private sealed record ProjectPayload(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("panel_containers")] IReadOnlyList<ContainerPayload> PanelContainers,
        [property: JsonPropertyName("drillings")] IReadOnlyList<Drilling> Drillings,
        [property: JsonPropertyName("cutouts")] IReadOnlyList<Cutout> Cutouts);

    private sealed record ContainerPayload(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("color")] string? Color,
        [property: JsonPropertyName("transformation")] IReadOnlyList<double>? Transformation,
        [property: JsonPropertyName("panels")] IReadOnlyList<PanelPayload> Panels,
        [property: JsonPropertyName("containers")] IReadOnlyList<ContainerPayload> Containers);

    private sealed record PanelPayload(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("width_mm")] double WidthMm,
        [property: JsonPropertyName("height_mm")] double HeightMm,
        [property: JsonPropertyName("thickness_mm")] double ThicknessMm,
        [property: JsonPropertyName("faces")] IReadOnlyList<PanelFace> Faces,
        [property: JsonPropertyName("x_mm")] double XMm,
        [property: JsonPropertyName("y_mm")] double YMm,
        [property: JsonPropertyName("z_mm")] double ZMm,
        [property: JsonPropertyName("transformation")] IReadOnlyList<double>? Transformation);
}
