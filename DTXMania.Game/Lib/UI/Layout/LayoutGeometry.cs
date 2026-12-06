using System;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.UI.Layout
{
    /// <summary>
    /// Pure geometry helpers shared by layout constants and HUD components.
    /// </summary>
    public static class LayoutGeometry
    {
        /// <summary>Aspect-fit geometry: largest centered fit, no overscan.</summary>
        public static Rectangle ComputeAspectFit(Rectangle bounds, int contentWidth, int contentHeight)
        {
            if (contentWidth <= 0 || contentHeight <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
            {
                return Rectangle.Empty;
            }

            var scale = Math.Min(
                bounds.Width / (double)contentWidth,
                bounds.Height / (double)contentHeight);
            var width = (int)Math.Round(contentWidth * scale);
            var height = (int)Math.Round(contentHeight * scale);
            return new Rectangle(
                bounds.X + (bounds.Width - width) / 2,
                bounds.Y + (bounds.Height - height) / 2,
                width,
                height);
        }
    }
}
