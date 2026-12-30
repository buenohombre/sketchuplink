using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SketchupLink.Client;
using SketchupLink.Client.Api;
using SketchupLink.Client.Data;
using SketchupLink.Client.Middleware;
using SketchupLink.Client.Services;

var webRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    WebRootPath = webRootPath
});
var serverAddress = builder.Configuration["urls"] ?? "http://127.0.0.1:43126";
var connectionString = builder.Configuration.GetConnectionString("SketchupLink")
    ?? "Host=127.0.0.1;Port=5434;Database=sketchuplink;Username=sketchuplink;Password=sketchuplink";
builder.WebHost.UseUrls(serverAddress);
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddDbContextFactory<SketchupLinkDbContext>(options => options
    .UseNpgsql(connectionString)
    .UseSnakeCaseNamingConvention());
builder.Services.AddSingleton<IProjectRepository, ProjectRepository>();
builder.Services.AddSingleton<ProjectStore>();
builder.Services.AddSingleton<SyncStatusService>();
builder.Services.AddSingleton<SketchupSelectionService>();
builder.Services.AddHostedService<ProjectStoreInitializer>();
builder.Services.AddSingleton<ISketchupBridgeClient, SketchupBridgeClient>();
builder.Services.AddSingleton<IProjectService, ProjectService>();

await using var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        // Prevent SketchUp HtmlDialog (CEF) from serving a stale cached index.html after rebuilds.
        if (context.File.Name.Equals("index.html", StringComparison.OrdinalIgnoreCase))
        {
            context.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
            context.Context.Response.Headers.Pragma = "no-cache";
            context.Context.Response.Headers.Expires = "0";
        }
    }
});
app.MapOpenApi();
app.MapProjectEndpoints();
app.MapSketchupEventEndpoints();

try
{
    await app.StartAsync();
    Console.WriteLine($"SketchUp Link web server: {serverAddress}/");

    if (args.Contains("--web-only", StringComparer.OrdinalIgnoreCase))
    {
        await app.WaitForShutdownAsync();
        return 0;
    }

    await SketchUpCommandLine.RunAsync(app.Lifetime.ApplicationStopping);
}
catch (OperationCanceledException)
{
    Console.WriteLine("SketchUp Link canceled.");
}
catch (Exception error)
{
    Console.Error.WriteLine($"SketchUp Link failed: {error.Message}");
    return 1;
}
finally
{
    await app.StopAsync();
}

return 0;
