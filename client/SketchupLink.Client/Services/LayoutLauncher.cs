using System.Diagnostics;
using System.Text;

namespace SketchupLink.Client.Services;

/// <summary>
/// Extracts a PostgreSQL-stored .layout binary to a local cache directory and opens it in SketchUp LayOut.
/// </summary>
public static class LayoutLauncher
{
    private static readonly string CacheDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SketchupLink",
        "Drawings");

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length + 10);
        foreach (var ch in name.Trim())
        {
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        }

        var cleaned = sb.ToString().Trim().Trim('.');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = "drawing";
        }
        if (cleaned.Length > 120)
        {
            cleaned = cleaned[..120].TrimEnd();
        }
        return cleaned.EndsWith(".layout", StringComparison.OrdinalIgnoreCase)
            ? cleaned
            : $"{cleaned}.layout";
    }

    public static async Task<(string FilePath, bool Launched)> WriteAndOpenAsync(
        string drawingId,
        string fileName,
        byte[] content,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(CacheDirectory);
        var safeName = SanitizeFileName(fileName);
        var baseName = Path.GetFileNameWithoutExtension(safeName);
        var targetPath = Path.Combine(CacheDirectory, $"{baseName}_{drawingId}.layout");

        try
        {
            await File.WriteAllBytesAsync(targetPath, content, cancellationToken);
        }
        catch (IOException)
        {
            // If LayOut already holds a lock on the previous copy, write a fresh timestamped copy.
            var stamp = DateTime.Now.ToString("HHmmss");
            targetPath = Path.Combine(CacheDirectory, $"{baseName}_{drawingId}_{stamp}.layout");
            await File.WriteAllBytesAsync(targetPath, content, cancellationToken);
        }

        var launched = TryLaunchLayout(targetPath);
        return (targetPath, launched);
    }

    private static bool TryLaunchLayout(string layoutFilePath)
    {
        var layoutExe = FindLayoutExecutable();
        try
        {
            if (layoutExe is not null)
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = layoutExe,
                    UseShellExecute = false
                };
                startInfo.ArgumentList.Add(layoutFilePath);
                Process.Start(startInfo);
                return true;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = layoutFilePath,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindLayoutExecutable()
    {
        const string preferred = @"C:\Program Files\SketchUp\SketchUp 2023\LayOut\LayOut.exe";
        if (File.Exists(preferred))
        {
            return preferred;
        }

        const string root = @"C:\Program Files\SketchUp";
        if (!Directory.Exists(root))
        {
            return null;
        }

        return Directory.EnumerateDirectories(root, "SketchUp*")
            .OrderByDescending(dir => dir, StringComparer.OrdinalIgnoreCase)
            .Select(dir => Path.Combine(dir, "LayOut", "LayOut.exe"))
            .FirstOrDefault(File.Exists);
    }
}
