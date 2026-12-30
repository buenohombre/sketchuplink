using System.Diagnostics;
using System.Globalization;
using SketchupLink.Client.Commands;

namespace SketchupLink.Client;

public static class SketchUpCommandLine
{
    public static async Task RunAsync(CancellationToken cancellationToken)
    {
        SketchUpSession? session = null;
        while (session is null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                session = await SketchUpSession.CreateAsync();
                Console.WriteLine("Connected to SketchUp. Session token is kept inside the client.");
            }
            catch (Exception error)
            {
                Console.WriteLine($"Waiting for SketchUp bridge: {error.Message}");
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }

        await using var activeSession = session;
        const string usage = "Usage: add-panel <w> <h> <t> [x y z] [container-id] | " +
            "add-panel-container [name=<name>] [color=<#RRGGBB>] [parent=<container-id>] [id ...] | list-objects | " +
            "get-object <id> | move-to-container <id> <container-id|root> | " +
            "set-panel <id> <property> <value> | " +
            "delete-object <id>";
        Console.WriteLine(usage);

        while (!cancellationToken.IsCancellationRequested)
        {
            Console.Write("SU> ");
            var input = Console.ReadLine();
            if (input is null)
            {
                break;
            }

            var parts = input.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                continue;
            }

            if (string.Equals(parts[0], "exit", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (string.Equals(parts[0], "add-panel", StringComparison.OrdinalIgnoreCase))
            {
                await RunAddPanelAsync(session, parts);
                continue;
            }

            if (string.Equals(parts[0], "add-panel-container", StringComparison.OrdinalIgnoreCase))
            {
                string? name = null;
                string? color = null;
                string? parentId = null;
                var ids = new List<string>();
                foreach (var part in parts.Skip(1))
                {
                    if (part.StartsWith("name=", StringComparison.OrdinalIgnoreCase))
                    {
                        name = part["name=".Length..];
                    }
                    else if (part.StartsWith("color=", StringComparison.OrdinalIgnoreCase))
                    {
                        color = part["color=".Length..];
                    }
                    else if (part.StartsWith("parent=", StringComparison.OrdinalIgnoreCase))
                    {
                        parentId = part["parent=".Length..];
                    }
                    else
                    {
                        ids.Add(part);
                    }
                }
                await RunAddPanelContainerAsync(session, name, color, parentId, ids);
                continue;
            }

            if (string.Equals(parts[0], "move-to-container", StringComparison.OrdinalIgnoreCase) &&
                parts.Length == 3)
            {
                await RunMoveToContainerAsync(
                    session,
                    parts[1],
                    string.Equals(parts[2], "root", StringComparison.OrdinalIgnoreCase) ? null : parts[2]);
                continue;
            }

            if (string.Equals(parts[0], "list-objects", StringComparison.OrdinalIgnoreCase) &&
                parts.Length == 1)
            {
                await RunListObjectsAsync(session);
                continue;
            }

            if (string.Equals(parts[0], "get-object", StringComparison.OrdinalIgnoreCase) &&
                parts.Length == 2)
            {
                await RunGetObjectAsync(session, parts[1]);
                continue;
            }

            if (string.Equals(parts[0], "set-panel", StringComparison.OrdinalIgnoreCase) &&
                parts.Length >= 4)
            {
                if (string.Equals(parts[2], "name", StringComparison.OrdinalIgnoreCase))
                {
                    await RunUpdatePanelNameAsync(session, parts[1], string.Join(' ', parts.Skip(3)));
                    continue;
                }
                if (parts.Length == 4 && TryParseDimension(parts[3], out var updateValue))
                {
                    await RunUpdatePanelAsync(session, parts[1], parts[2], updateValue);
                    continue;
                }
            }

            if (string.Equals(parts[0], "delete-object", StringComparison.OrdinalIgnoreCase) &&
                parts.Length == 2)
            {
                await RunDeleteObjectAsync(session, parts[1]);
                continue;
            }

            if (string.Equals(parts[0], "delete-all", StringComparison.OrdinalIgnoreCase) &&
                parts.Length == 1)
            {
                await RunDeleteAllAsync(session);
                continue;
            }

            if (string.Equals(parts[0], "benchmark-panels", StringComparison.OrdinalIgnoreCase) &&
                parts.Length is 1 or 2)
            {
                var count = parts.Length == 2 && int.TryParse(parts[1], out var parsed)
                    ? parsed
                    : 100;
                await RunBenchmarkAsync(session, count);
                continue;
            }

            Console.WriteLine(usage);
        }
    }

    private static async Task RunDeleteAllAsync(SketchUpSession session)
    {
        try
        {
            var deleted = await new DeleteAllObjectsCommand().ExecuteAsync(session);
            Console.WriteLine($"Deleted {deleted} object(s).");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Command failed: {error.Message}");
        }
    }

    private static async Task RunBenchmarkAsync(SketchUpSession session, int count)
    {
        if (count <= 0 || count > 1000)
        {
            Console.WriteLine("Usage: benchmark-panels [count], where count is 1 through 1000.");
            return;
        }

        try
        {
            await new DeleteAllObjectsCommand().ExecuteAsync(session);

            var panels = Enumerable.Range(0, count)
                .Select(index => new PanelSpec(
                    100,
                    100,
                    18,
                    (index % 10) * 110,
                    (index / 10) * 110,
                    0))
                .ToArray();

            var stopwatch = Stopwatch.StartNew();
            var created = await new AddPanelsBatchCommand(panels).ExecuteAsync(session);
            stopwatch.Stop();

            Console.WriteLine(
                $"Created {created.Count} panels in batch in " +
                $"{stopwatch.Elapsed.TotalMilliseconds:N0} ms " +
                $"({stopwatch.Elapsed.TotalSeconds:N3} s).");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Benchmark failed: {error.Message}");
        }
    }

    private static bool TryParseDimension(string text, out double value)
    {
        return double.TryParse(
            text,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out value);
    }

    private static async Task RunAddPanelAsync(SketchUpSession session, string[] parts)
    {
        if (parts.Length is not (4 or 5 or 7 or 8) ||
            !TryParseDimension(parts[1], out var widthMm) ||
            !TryParseDimension(parts[2], out var heightMm) ||
            !TryParseDimension(parts[3], out var thicknessMm))
        {
            Console.WriteLine("Usage: add-panel <w> <h> <t> [x y z] [container-id]");
            return;
        }

        var containerId = parts.Length is 5 or 8 ? (parts.Length == 5 ? parts[4] : parts[7]) : null;

        var xMm = 0d;
        var yMm = 0d;
        var zMm = 0d;
        if (parts.Length >= 7 &&
            (!TryParseDimension(parts[4], out xMm) ||
             !TryParseDimension(parts[5], out yMm) ||
             !TryParseDimension(parts[6], out zMm)))
        {
            Console.WriteLine("Usage: add-panel <w> <h> <t> [x y z] [container-id]");
            return;
        }

        try
        {
            var result = await new AddPanelCommand(
                widthMm,
                heightMm,
                thicknessMm,
                xMm,
                yMm,
                zMm,
                containerId).ExecuteAsync(session);

            Console.WriteLine(
                $"Created {result.ObjectType} {result.Id}; entity ID {result.EntityId}.");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Command failed: {error.Message}");
        }
    }

    // IDs starting with "panel-container-" are PanelContainers, the rest are panels.
    private static async Task RunAddPanelContainerAsync(
        SketchUpSession session,
        string? name,
        string? color,
        string? parentId,
        IReadOnlyList<string> ids)
    {
        try
        {
            var containerIds = ids.Where(id => id.StartsWith("panel-container-", StringComparison.Ordinal)).ToArray();
            var panelIds = ids.Except(containerIds).ToArray();
            var result = await new AddPanelContainerCommand(panelIds, containerIds, name, color, parentId)
                .ExecuteAsync(session);
            Console.WriteLine(
                $"Created {result.ObjectType} {result.Id} with {result.PanelIds.Count} panel(s) " +
                $"and {result.ContainerIds.Count} container(s).");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Command failed: {error.Message}");
        }
    }

    private static async Task RunMoveToContainerAsync(
        SketchUpSession session,
        string id,
        string? containerId)
    {
        try
        {
            var item = await new MoveToContainerCommand(id, containerId).ExecuteAsync(session);
            Console.WriteLine($"Moved {item.ObjectType} {item.Id} to {containerId ?? "the model root"}.");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Command failed: {error.Message}");
        }
    }

    private static async Task RunListObjectsAsync(SketchUpSession session)
    {
        try
        {
            var objects = await new ListObjectsCommand().ExecuteAsync(session);
            if (objects.Count == 0)
            {
                Console.WriteLine("No objects.");
                return;
            }

            foreach (var item in objects)
            {
                if (item is Panel panel)
                {
                    Console.WriteLine(
                        $"{panel.Id} {panel.ObjectType} " +
                        $"\"{panel.Name}\" " +
                        $"({panel.XMm},{panel.YMm},{panel.ZMm}) " +
                        $"{panel.WidthMm}x{panel.HeightMm}x{panel.ThicknessMm} mm");
                }
                else if (item is PanelContainer container)
                {
                    Console.WriteLine(
                        $"{container.Id} {container.ObjectType} " +
                        $"\"{container.Name}\" color={container.Color} parent={container.ContainerId ?? "-"} " +
                        $"panels={container.PanelIds.Count} containers={container.ContainerIds.Count}");
                }
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Command failed: {error.Message}");
        }
    }

    private static async Task RunGetObjectAsync(SketchUpSession session, string id)
    {
        try
        {
            var item = await new GetObjectCommand(id).ExecuteAsync(session);
            if (item is Panel panel)
            {
                Console.WriteLine(
                    $"{panel.Id} {panel.ObjectType}: " +
                    $"name={panel.Name}, " +
                    $"x={panel.XMm}, y={panel.YMm}, z={panel.ZMm}, " +
                    $"width={panel.WidthMm}, height={panel.HeightMm}, thickness={panel.ThicknessMm}, " +
                    $"container={panel.ContainerId}");
            }
            else if (item is PanelContainer container)
            {
                Console.WriteLine(
                    $"{container.Id} {container.ObjectType}: " +
                    $"name={container.Name}, color={container.Color}, parent={container.ContainerId ?? "-"}, " +
                    $"panels={string.Join(", ", container.PanelIds)}, " +
                    $"containers={string.Join(", ", container.ContainerIds)}");
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Command failed: {error.Message}");
        }
    }

    private static async Task RunUpdatePanelNameAsync(
        SketchUpSession session,
        string id,
        string name)
    {
        try
        {
            var item = await new UpdatePanelCommand(id)
                .SetName(name)
                .ExecuteAsync(session);

            Console.WriteLine($"Updated {item.Id} (\"{item.Name}\"); entity ID {item.EntityId}.");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Command failed: {error.Message}");
        }
    }

    private static async Task RunUpdatePanelAsync(
        SketchUpSession session,
        string id,
        string propertyName,
        double value)
    {
        try
        {
            var item = await new UpdatePanelCommand(id)
                .Set(propertyName, value)
                .ExecuteAsync(session);

            Console.WriteLine($"Updated {item.Id}; entity ID {item.EntityId}.");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Command failed: {error.Message}");
        }
    }

    private static async Task RunDeleteObjectAsync(SketchUpSession session, string id)
    {
        try
        {
            var result = await new DeleteObjectCommand(id).ExecuteAsync(session);
            Console.WriteLine($"Deleted {result.Id}.");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Command failed: {error.Message}");
        }
    }
}
