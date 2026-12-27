using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI.Layout;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// What the left side shows for its content (HPA-1107). <paramref name="Featured"/> is the
    /// jacket and title. <paramref name="SongDetails"/> is what only a song has: its own
    /// jacket, the artist bars, the plate behind the facts, facts, graph, cards and record.
    /// </summary>
    internal readonly record struct NeonLeftParts(
        bool Featured, bool SongDetails, string Title, string Subtitle, int TitleMaxWidth)
    {
        public static NeonLeftParts For(NeonSongSelectContent content)
        {
            if (content.Kind == NeonContentKind.None)
                return new(false, false, "", "", 0);
            if (content.Kind == NeonContentKind.Song)
            {
                return new(
                    true, true, content.Title, content.Artist,
                    SongSelectionNeonLayout.Featured.TitleMaxWidth);
            }

            var (title, subtitle) = content.Kind switch
            {
                NeonContentKind.Folder when content.Folder is { } folder => (content.Title, folder.Subtitle),
                NeonContentKind.Folder =>
                    (SongBarRenderer.GetBoxDisplayTitle(content.Title), content.FolderSummary),
                NeonContentKind.Back => (SongBarRenderer.BackBoxDisplayText, ""),
                _ => (SongBarRenderer.RandomDisplayText, "")
            };
            return new(
                true, false, title, subtitle,
                content.Folder == null
                    ? SongSelectionNeonLayout.Featured.PlainTitleMaxWidth
                    : SongSelectionNeonLayout.Featured.TitleMaxWidth);
        }
    }
}
