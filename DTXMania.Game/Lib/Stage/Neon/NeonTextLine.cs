#nullable enable

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>One text in its slot, fitted again only when the text changes.</summary>
    internal sealed class NeonTextLine
    {
        private readonly NeonFontSet _fonts;
        private string? _text;

        public NeonTextLine(NeonFontSet fonts, NeonTextSlot slot, string? text = null)
        {
            _fonts = fonts;
            Slot = slot;
            if (text != null)
                Set(text);
        }

        public NeonTextSlot Slot { get; set; }
        public NeonLabel? Label { get; private set; }

        public void Set(string text)
        {
            if (text == _text)
                return;
            _text = text;
            Label = Slot.Fit(_fonts, text);
        }

        public void Draw(NeonCanvas canvas) => canvas.Text(Label, Slot);
    }
}
