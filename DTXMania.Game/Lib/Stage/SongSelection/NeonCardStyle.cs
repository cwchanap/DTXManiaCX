using System;
using DTXMania.Game.Lib.Resources;
using Microsoft.Xna.Framework;
using DTXMania.Game.Lib.Stage.Neon;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// How one difficulty card looks (HPA-1107): its art, faces and colours. A
    /// <paramref name="Raised"/> card shows the chart that will start;
    /// <paramref name="SingleInterior"/> is the lone card's own face over it.
    /// </summary>
    internal sealed record NeonCardStyle(
        bool Raised,
        bool SingleInterior,
        string Art,
        int Slice,
        NeonFace NameFace,
        NeonFace WholeFace,
        NeonFace DecimalsFace,
        NeonFace RateFace,
        Color NameColor,
        Color? NameShadow,
        Color RateColor,
        (float At, Color Color)[] LevelStops,
        Color LevelGlow,
        (Vector2 Offset, Color Color) LevelShadow)
    {
        private static readonly (string Plain, string Raised)[] TierArt =
        {
            (TexturePath.NeonCardBasic, TexturePath.NeonCardBasicSelected),
            (TexturePath.NeonCardAdvanced, TexturePath.NeonCardAdvancedSelected),
            (TexturePath.NeonCardExtreme, TexturePath.NeonCardExtremeSelected),
            (TexturePath.NeonCardMaster, TexturePath.NeonCardMasterSelected),
            (TexturePath.NeonCardEncore, TexturePath.NeonCardEncoreSelected)
        };

        /// <param name="chosen">Whether this card's chart is the one that will start.</param>
        public static NeonCardStyle For(int tier, int cardCount, bool chosen, bool played)
        {
            bool single = cardCount == 1;
            bool five = cardCount == 5;
            // A lone card is always the whole strip.
            bool raised = single || chosen;
            // Dark letters on the raised card's bright head; the lone card's face is dark.
            bool brightHead = raised && !single;
            var color = NeonPalette.Tier(tier);
            var art = TierArt[Math.Clamp(tier, 0, TierArt.Length - 1)];

            var nameFace = single
                ? NeonFace.Bold18
                : raised
                    ? five ? NeonFace.Black12 : NeonFace.Black17
                    : five ? NeonFace.Bold12 : NeonFace.Bold15;

            return new NeonCardStyle(
                raised,
                single,
                raised ? art.Raised : art.Plain,
                raised ? 48 : 32,
                nameFace,
                raised
                    ? five ? NeonFace.Oxanium38 : NeonFace.Oxanium47
                    : five ? NeonFace.Oxanium33 : NeonFace.Oxanium38,
                raised
                    ? five ? NeonFace.Oxanium31 : NeonFace.Oxanium38
                    : five ? NeonFace.Oxanium26 : NeonFace.Oxanium31,
                raised ? NeonFace.Bold15 : NeonFace.Bold13,
                brightHead
                    ? NeonPalette.SelectedCardName
                    : single ? Color.White : NeonPalette.Mix(color, Color.White, 0.79f),
                brightHead ? NeonPalette.SelectedCardNameShadow : null,
                raised ? Color.White : played ? NeonPalette.CardRate : NeonPalette.CardDash,
                raised
                    ? new[] { (0.45f, Color.White), (0.55f, NeonPalette.SelectedLevelBand), (1f, Color.White) }
                    : new[]
                    {
                        (0.3f, Color.White),
                        (0.55f, NeonPalette.Mix(color, Color.White, 0.28f)),
                        (1f, NeonPalette.Mix(color, Color.White, 0.72f))
                    },
                raised ? NeonPalette.SelectedLevelGlow * 0.35f : color * 0.1f,
                raised
                    ? (new Vector2(1f, 3f), NeonPalette.SelectedLevelShadow)
                    : (new Vector2(1f, 2f), NeonPalette.LevelShadow));
        }
    }
}
