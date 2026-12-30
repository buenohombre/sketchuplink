namespace SketchupLink.Client.Commands;

public sealed class AddPanelCommand
{
    public AddPanelCommand(
        double widthMm,
        double heightMm,
        double thicknessMm,
        double xMm = 0,
        double yMm = 0,
        double zMm = 0,
        string? containerId = null,
        string? name = null)
    {
        ValidateDimension(widthMm, nameof(widthMm));
        ValidateDimension(heightMm, nameof(heightMm));
        ValidateDimension(thicknessMm, nameof(thicknessMm));
        ValidateCoordinate(xMm, nameof(xMm));
        ValidateCoordinate(yMm, nameof(yMm));
        ValidateCoordinate(zMm, nameof(zMm));

        WidthMm = widthMm;
        HeightMm = heightMm;
        ThicknessMm = thicknessMm;
        XMm = xMm;
        YMm = yMm;
        ZMm = zMm;
        ContainerId = containerId;
        Name = name;
    }

    public double WidthMm { get; }
    public double HeightMm { get; }
    public double ThicknessMm { get; }
    public double XMm { get; }
    public double YMm { get; }
    public double ZMm { get; }
    public string? ContainerId { get; }
    public string? Name { get; }

    public async Task<Panel> ExecuteAsync(
        SketchUpSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await session.SendRequestAsync<AddPanelResponse>(
            new
            {
                command = "add_panel",
                width_mm = WidthMm,
                height_mm = HeightMm,
                thickness_mm = ThicknessMm,
                x_mm = XMm,
                y_mm = YMm,
                z_mm = ZMm,
                container_id = ContainerId,
                name = Name
            },
            cancellationToken);

        response.EnsureSuccess();
        return response.Object
            ?? throw new InvalidOperationException("SketchUp did not return the created Panel.");
    }

    private static void ValidateDimension(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(name, value, "Dimension must be positive and finite.");
        }
    }

    private static void ValidateCoordinate(double value, string name)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(name, value, "Coordinate must be finite.");
        }
    }
}
