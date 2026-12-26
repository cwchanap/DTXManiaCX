using System;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>The play speed a Recent song carries in its title.</summary>
    internal static class NeonRecentTitle
    {
        /// <summary>
        /// <paramref name="title"/> without the bracketed speed of <paramref name="node"/>'s
        /// last play, and that speed text. The title is left alone when the suffix is not
        /// the song's own speed.
        /// </summary>
        public static (string Title, string? Speed) TakePlaySpeed(SongListNode node, string title)
        {
            if (node.RecentPlaySpeedPercent is not { } percent)
                return (title, null);

            var speed = $"[{PlaySpeedRange.Format(percent)}]";
            return title.EndsWith(" " + speed, StringComparison.Ordinal)
                ? (title[..^(speed.Length + 1)], speed)
                : (title, null);
        }
    }
}
