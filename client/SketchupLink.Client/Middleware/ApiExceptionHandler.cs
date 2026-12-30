using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using SketchupLink.Client.Services;

namespace SketchupLink.Client.Middleware;

public sealed class ApiExceptionHandler(
    ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (status, title, detail) = exception switch
        {
            SketchupBridgeUnavailableException =>
                (StatusCodes.Status503ServiceUnavailable,
                    "SketchUp bridge unavailable",
                    "Start the SketchUp command bridge, then retry."),
            ProjectNotFoundException notFound =>
                (StatusCodes.Status404NotFound,
                    "Project not found",
                    notFound.Message),
            PanelContainerNotFoundException containerNotFound =>
                (StatusCodes.Status404NotFound,
                    "PanelContainer not found",
                    containerNotFound.Message),
            PanelNotFoundException panelNotFound =>
                (StatusCodes.Status404NotFound,
                    "Panel not found",
                    panelNotFound.Message),
            DrillingNotFoundException drillingNotFound =>
                (StatusCodes.Status404NotFound,
                    "Drilling not found",
                    drillingNotFound.Message),
            CutoutNotFoundException cutoutNotFound =>
                (StatusCodes.Status404NotFound,
                    "Cutout not found",
                    cutoutNotFound.Message),
            LayoutDrawingNotFoundException drawingNotFound =>
                (StatusCodes.Status404NotFound,
                    "LayOut drawing not found",
                    drawingNotFound.Message),
            // Errors returned by the Ruby bridge, e.g. "Select a PanelContainer or an object inside one."
            InvalidOperationException or InvalidDataException =>
                (StatusCodes.Status400BadRequest,
                    "SketchUp rejected the request",
                    exception.Message),
            ArgumentException =>
                (StatusCodes.Status400BadRequest,
                    "Invalid request",
                    exception.Message),
            _ => (0, string.Empty, string.Empty)
        };

        if (status == 0)
        {
            return false;
        }

        logger.LogWarning(exception, "Handled API error: {Title}", title);
        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(
            new ProblemDetails
            {
                Status = status,
                Title = title,
                Detail = detail,
                Instance = httpContext.Request.Path
            },
            cancellationToken);
        return true;
    }
}
