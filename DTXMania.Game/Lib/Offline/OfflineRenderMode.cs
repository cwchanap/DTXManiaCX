using System;
using System.IO;
using DTXMania.Game.Lib.Config;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// Launch-only switch for offline render capture (HPA-1019). The environment
/// variable is read exactly once during startup; an unset value keeps the entire
/// feature inactive with the existing live clock, pacing and graphics behavior.
/// </summary>
public static class OfflineRenderMode
{
    /// <summary>
    /// Resolves the configured output directory, creating it when necessary.
    /// Returns null when the feature is disabled. Throws
    /// <see cref="InvalidOperationException"/> with an actionable message when the
    /// variable is set but invalid, so startup fails clearly instead of silently
    /// running without capture.
    /// </summary>
    public static string? ResolveOutputDirectory()
    {
        var raw = Environment.GetEnvironmentVariable(
            GameConstants.OfflineCapture.RenderDirectoryEnvironmentVariable);
        if (raw is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException(
                $"{GameConstants.OfflineCapture.RenderDirectoryEnvironmentVariable} is set to a "
                + "blank value; set it to an absolute directory path or unset it to disable "
                + "offline render mode.");
        }

        if (!Path.IsPathFullyQualified(raw))
        {
            throw new InvalidOperationException(
                $"{GameConstants.OfflineCapture.RenderDirectoryEnvironmentVariable} must be an "
                + $"absolute directory path (configured value: '{raw}').");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidOperationException(
                $"{GameConstants.OfflineCapture.RenderDirectoryEnvironmentVariable} value '{raw}' "
                + $"is not a usable directory path: {ex.Message}",
                ex);
        }

        try
        {
            Directory.CreateDirectory(fullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException or PathTooLongException)
        {
            throw new InvalidOperationException(
                $"Cannot create the offline render output directory '{fullPath}' from "
                + $"{GameConstants.OfflineCapture.RenderDirectoryEnvironmentVariable}: {ex.Message}",
                ex);
        }

        // CreateDirectory accepts an existing read-only directory without
        // testing writability, so prove a file can be created before capture.
        try
        {
            var probePath = Path.Combine(
                fullPath,
                ".dtxmania-render-write-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllBytes(probePath, Array.Empty<byte>());
            File.Delete(probePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException or PathTooLongException)
        {
            throw new InvalidOperationException(
                $"The offline render output directory '{fullPath}' from "
                + $"{GameConstants.OfflineCapture.RenderDirectoryEnvironmentVariable} "
                + $"is not writable: {ex.Message}",
                ex);
        }

        return fullPath;
    }
}
