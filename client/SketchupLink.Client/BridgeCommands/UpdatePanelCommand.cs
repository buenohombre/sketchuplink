namespace SketchupLink.Client.Commands;

public sealed class UpdatePanelCommand(string id)
{
    private readonly Dictionary<string, double?> _properties = new(StringComparer.Ordinal);

    public string Id { get; } = id;

    public UpdatePanelCommand Set(string propertyName, double? value)
    {
        if (!IsValidProperty(propertyName))
        {
            throw new ArgumentException($"Unsupported panel property: {propertyName}", nameof(propertyName));
        }
        if (value is null && !IsEdgeProperty(propertyName))
        {
            throw new ArgumentException($"Property {propertyName} cannot be null.", nameof(value));
        }
        _properties[propertyName] = value;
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

    private static bool IsValidProperty(string name)
    {
        return name is "x_mm" or "y_mm" or "z_mm"
            or "width_mm" or "height_mm" or "thickness_mm"
            || IsEdgeProperty(name);
    }

    private static bool IsEdgeProperty(string name)
    {
        return name is "edge_front_mm" or "edge_back_mm" or "edge_left_mm" or "edge_right_mm";
    }
}
