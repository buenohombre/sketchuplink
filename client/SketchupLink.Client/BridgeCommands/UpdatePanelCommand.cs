namespace SketchupLink.Client.Commands;

public sealed class UpdatePanelCommand(string id)
{
    private readonly Dictionary<string, object?> _properties = new(StringComparer.Ordinal);

    public string Id { get; } = id;

    public UpdatePanelCommand Set(string propertyName, double value)
    {
        if (!IsValidNumericProperty(propertyName))
        {
            throw new ArgumentException($"Unsupported panel property: {propertyName}", nameof(propertyName));
        }
        _properties[propertyName] = value;
        return this;
    }

    public UpdatePanelCommand SetName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Panel name is required.", nameof(name));
        }
        _properties["name"] = name.Trim();
        return this;
    }

    public UpdatePanelCommand SetFaces(IReadOnlyList<PanelFace> faces)
    {
        ArgumentNullException.ThrowIfNull(faces);
        _properties["faces"] = PanelFaces.NormalizeFaces(faces);
        return this;
    }

    public async Task<Panel> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        if (_properties.Count == 0)
        {
            throw new InvalidOperationException("No properties were provided for update.");
        }

        var response = await session.SendRequestAsync<UpdateObjectResponse>(
            new
            {
                command = "update_object",
                id = Id,
                properties = _properties
            },
            cancellationToken);

        response.EnsureSuccess();

        return response.Object as Panel
            ?? throw new InvalidOperationException("SketchUp did not return the updated Panel.");
    }

    private static bool IsValidNumericProperty(string name) =>
        name is "x_mm" or "y_mm" or "z_mm"
            or "width_mm" or "height_mm" or "thickness_mm";
}
