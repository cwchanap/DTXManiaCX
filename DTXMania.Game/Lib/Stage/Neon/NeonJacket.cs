#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using Microsoft.Extensions.Logging;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>The jacket picture of the results and gameplay screens: its path and its texture.</summary>
    internal static class NeonJacket
    {
        /// <summary>
        /// The chart's preview picture, taken from the chart's folder unless it is rooted;
        /// the default picture when the chart names none.
        /// </summary>
        public static string ResolvePath(SongChart? chart)
        {
            if (chart == null || string.IsNullOrWhiteSpace(chart.PreviewImage))
                return TexturePath.ResultDefaultPreview;

            var path = chart.PreviewImage.Replace('\\', Path.DirectorySeparatorChar);

            if (Path.IsPathRooted(path) || IsWindowsAbsolutePath(path))
                return path;

            var chartDirectory = string.IsNullOrWhiteSpace(chart.FilePath)
                ? null
                : Path.GetDirectoryName(chart.FilePath);

            return string.IsNullOrWhiteSpace(chartDirectory)
                ? path
                : Path.Combine(chartDirectory, path);
        }

        /// <summary>
        /// The chart's own picture, or the default one when the chart names none or it cannot be
        /// read. Null without either.
        /// </summary>
        public static (ITexture? Picture, bool IsOwn) LoadFor(
            IResourceManager resources, SongChart? chart, ILogger? logger)
        {
            var path = ResolvePath(chart);
            if (path != TexturePath.ResultDefaultPreview && Load(resources, new[] { path }, logger) is { } own)
                return (own, true);
            return (Load(resources, new[] { TexturePath.ResultDefaultPreview }, logger), false);
        }

        /// <summary>The first of <paramref name="paths"/> that loads, or null.</summary>
        public static ITexture? Load(IResourceManager resources, IReadOnlyList<string> paths, ILogger? logger)
        {
            foreach (var path in paths)
            {
                try
                {
                    if (resources.LoadOptionalTexture(path) is { } picture)
                        return picture;
                }
                catch (Exception ex)
                {
                    logger?.LogDebug(ex, "Loading the jacket {File} failed", path);
                }
            }
            return null;
        }

        private static bool IsWindowsAbsolutePath(string path) =>
            path.Length >= 3
            && char.IsLetter(path[0])
            && path[1] == ':'
            && (path[2] == '/' || path[2] == '\\');
    }
}
