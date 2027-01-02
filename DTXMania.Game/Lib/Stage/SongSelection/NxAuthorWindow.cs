using System;
using System.Globalization;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Utilities;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Layout = DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>The Chart author window on NX skins (DTXCX-87), in the look of Search &amp; Filter.</summary>
    internal sealed class NxAuthorWindow : UIElement
    {
        private static readonly Color Shade = new(0, 0, 0, 160);
        private static readonly Color PanelFill = new(28, 28, 32);
        private static readonly Color RowFill = new(40, 40, 50);
        private static readonly Color LitFill = new(60, 60, 80);
        private static readonly Color Dimmed = new(150, 150, 150);

        private readonly Texture2D? _whitePixel;
        private readonly IFont? _font;
        private readonly IFont? _fallbackFont;
        private readonly DisplayText.CanRenderCache _canRender = new();
        private readonly bool _ownsIcons;
        private ITexture? _icons;

        /// <param name="fallbackFont">Draws what <paramref name="font"/> has no letters for.</param>
        /// <param name="icons">Sheet with the check mark, or null.</param>
        /// <param name="ownsIcons">False when the stage shares its loaded sheet (DTXCX-85).</param>
        public NxAuthorWindow(
            Texture2D? whitePixel, IFont? font, IFont? fallbackFont, ITexture? icons, bool ownsIcons = true)
        {
            _whitePixel = whitePixel;
            _font = font;
            _fallbackFont = fallbackFont;
            _icons = icons;
            _ownsIcons = ownsIcons;
        }

        /// <summary>What it shows; null while it is closed.</summary>
        public ChartAuthorWindow? Window { get; set; }

        /// <summary>Swallows UI input while open, so clicks never reach the song list behind.</summary>
        public override bool HandleInput(IInputState inputState) => Window != null;

        protected override void OnDraw(SpriteBatch spriteBatch, double deltaTime)
        {
            if (Window is not { } window || _whitePixel == null || _font == null)
                return;

            var areas = Layout.AuthorWindow.GetAreas(window.VisibleRowCount, window.HasSeveralTargets);
            Fill(spriteBatch, new Rectangle(Point.Zero, Layout.SongListDisplay.Size.ToPoint()), Shade);
            Fill(spriteBatch, areas.Panel, PanelFill);
            const string heading = "CHART AUTHOR";
            _font.DrawString(
                spriteBatch, heading,
                Layout.AuthorWindow.Heading - new Vector2(MathF.Round(_font.MeasureString(heading).X / 2f), 0f),
                Color.White);

            DrawTarget(spriteBatch, window, areas);

            var field = Layout.AuthorWindow.Field;
            Write(spriteBatch, "Search:", Layout.AuthorWindow.LabelLeft, field, Color.LightGray);
            Fill(spriteBatch, field, RowFill);
            bool isEmpty = window.Text.Length == 0;
            Write(
                spriteBatch, isEmpty ? "Find or add an author" : window.Text, Layout.AuthorWindow.TextLeft, field,
                isEmpty ? Dimmed : Color.White, Layout.AuthorWindow.NameMaxWidth, truncateStart: true);

            for (int i = 0; i < areas.Rows.Count; i++)
                DrawRow(spriteBatch, window, window.FirstVisibleRow + i, areas.Rows[i]);

            if (window.Message != null)
            {
                Write(
                    spriteBatch, window.Message, Layout.AuthorWindow.LabelLeft, Layout.AuthorWindow.MessageLine,
                    Color.Yellow, Layout.AuthorWindow.MessageMaxWidth);
            }
        }

        private void DrawTarget(SpriteBatch spriteBatch, ChartAuthorWindow window, ChartAuthorWindowAreas areas)
        {
            var line = Layout.AuthorWindow.TargetLine;
            Write(
                spriteBatch, window.Target.Folder != null ? "Folder:" : "Song:", Layout.AuthorWindow.LabelLeft, line,
                Color.LightGray);
            if (areas.PreviousTarget is { } previous)
                Write(spriteBatch, "<", previous.X + 6, previous, window.HasPreviousTarget ? Color.White : Color.DimGray);
            if (areas.NextTarget is { } next)
                Write(spriteBatch, ">", next.X + 8, next, window.HasNextTarget ? Color.White : Color.DimGray);

            // One pick sets the author of the whole folder, so its size is never cut.
            int right = Layout.AuthorWindow.TargetTextRight;
            if (window.Target.Folder != null)
                right = WriteCount(spriteBatch, window.Target.SongCountText, right, line);
            Write(
                spriteBatch, window.Target.Title, Layout.AuthorWindow.TextLeft, line, Color.White,
                right - Layout.AuthorWindow.TextLeft);
        }

        private void DrawRow(SpriteBatch spriteBatch, ChartAuthorWindow window, int index, Rectangle bounds)
        {
            var row = window.Rows[index];
            Fill(spriteBatch, bounds, index == window.HighlightedIndex ? LitFill : RowFill);
            if (row.IsCurrent)
            {
                _icons?.Draw(
                    spriteBatch, Layout.AuthorWindow.CheckMark(bounds), NeonIconCells.IconSource(NeonIcon.Confirm),
                    Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0f);
            }

            int right = bounds.Right - 10;
            if (row.Kind == ChartAuthorRowKind.Author)
            {
                right = WriteCount(
                    spriteBatch, row.SongCount.ToString("N0", CultureInfo.InvariantCulture), right, bounds);
            }
            Write(
                spriteBatch, row.Label, Layout.AuthorWindow.TextLeft, bounds,
                row.Kind == ChartAuthorRowKind.NoAuthor ? Dimmed : Color.White, right - Layout.AuthorWindow.TextLeft);
        }

        /// <summary>A count that ends at <paramref name="right"/>. Returns where the name before it has to end.</summary>
        private int WriteCount(SpriteBatch spriteBatch, string count, int right, Rectangle line)
        {
            int left = right - (int)_font!.MeasureString(count).X;
            Write(spriteBatch, count, left, line, Color.LightGray);
            return left - 12;
        }

        private void Fill(SpriteBatch spriteBatch, Rectangle area, Color color) =>
            spriteBatch.Draw(_whitePixel, area, color);

        /// <summary>Text centred on the height of <paramref name="line"/>.</summary>
        private void Write(
            SpriteBatch spriteBatch, string text, int left, Rectangle line, Color color, int maxWidth = 0,
            bool truncateStart = false)
        {
            var font = DisplayText.SelectFont(text, _font, _fallbackFont, _canRender)!;
            if (maxWidth > 0)
                text = TextHelper.TruncateToWidth(text, maxWidth, font, truncateStart);
            float top = line.Center.Y - 1 - font.MeasureString(text).Y / 2f;
            font.DrawString(spriteBatch, text, new Vector2(left, MathF.Round(top)), color);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_ownsIcons)
                    _icons?.RemoveReference();
                _icons = null;
            }
            base.Dispose(disposing);
        }
    }
}
