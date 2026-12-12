using System;
using System.IO;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace DTXMania.Test.Resources
{
    /// <summary>
    /// GPU-opt-in tests for the shipped baked SpriteFont assets (HPA-736 fix
    /// round): real XNB metrics prove the playback-profile caption fits its
    /// band at the pinned 11px cut, and the font factory's silent family
    /// substitution is detectable through <see cref="ManagedFont.ResolvedFamily"/>
    /// provenance — the signal every optional-role loader now rejects on.
    /// </summary>
    [Trait("Category", "Unit")]
    [Collection("GraphicsTests")]
    public class ManagedFontBakedMetricsGraphicsTests
    {
        /// <summary>
        /// Minimal game that owns a real GraphicsDevice and acts as the
        /// ContentManager's service provider (same pattern as
        /// TestGraphicsDeviceService, kept local so the Game — and its
        /// IGraphicsDeviceService — stays reachable for content loads).
        /// </summary>
        private sealed class FontTestGame : Microsoft.Xna.Framework.Game
        {
            public FontTestGame()
            {
                _ = new GraphicsDeviceManager(this);
            }
        }

        private static FontTestGame CreateReadyGame()
        {
            var game = new FontTestGame();
            game.RunOneFrame();
            return game;
        }

        private static ContentManager CreateContentManager(Microsoft.Xna.Framework.Game game)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "Content");
            return new ContentManager(game.Services, root);
        }

        [GraphicsFact]
        public void PlaybackProfileCaption_AtPinnedElevenPx_ShouldFitSongSelectBand()
        {
            using var game = CreateReadyGame();
            using var content = CreateContentManager(game);
            ManagedFont.ResetFontFactoryForTesting();
            ManagedFont.InitializeFontFactory(content);
            try
            {
                // The role pins the smallest baked ShareTechMono cut; the
                // longest profile string ("PLAY 1.50x · PITCH +12 st") must
                // fit the 224px caption band unscaled — the 14px cut does not.
                using var font = ManagedFont.CreateFont(game.GraphicsDevice, "ShareTechMono", 11);
                var widest = PlaybackProfileFormatter.Format(PlaySpeedRange.Max, PitchRange.Max);
                var width = font.MeasureString(widest).X;

                Assert.True(width <= SongSelectionUILayout.UILabels.PlaybackProfile.Width,
                    $"'{widest}' measures {width:0.0}px at 11px, exceeding the " +
                    $"{SongSelectionUILayout.UILabels.PlaybackProfile.Width}px band");
            }
            finally
            {
                ManagedFont.ResetFontFactoryForTesting();
            }
        }

        [GraphicsFact]
        public void PlaybackProfileCaption_AtFourteenPx_ShouldMeasureWiderThanElevenPx()
        {
            using var game = CreateReadyGame();
            using var content = CreateContentManager(game);
            ManagedFont.ResetFontFactoryForTesting();
            ManagedFont.InitializeFontFactory(content);
            try
            {
                using var font11 = ManagedFont.CreateFont(game.GraphicsDevice, "ShareTechMono", 11);
                using var font14 = ManagedFont.CreateFont(game.GraphicsDevice, "ShareTechMono", 14);
                var widest = PlaybackProfileFormatter.Format(PlaySpeedRange.Max, PitchRange.Max);

                Assert.True(font14.MeasureString(widest).X > font11.MeasureString(widest).X,
                    "The 14px cut must measure wider than the pinned 11px cut — " +
                    "that is why the role pins 11.");
            }
            finally
            {
                ManagedFont.ResetFontFactoryForTesting();
            }
        }

        [GraphicsFact]
        public void CreateFont_WhenFamilyUnknown_ShouldResolveToNotoSerifJPWithProvenance()
        {
            using var game = CreateReadyGame();
            using var content = CreateContentManager(game);
            ManagedFont.ResetFontFactoryForTesting();
            ManagedFont.InitializeFontFactory(content);
            try
            {
                // An unrecognized family silently substitutes the NotoSerifJP
                // assets; ResolvedFamily records what was actually baked so
                // role loaders can reject the substitution.
                using var font = ManagedFont.CreateFont(game.GraphicsDevice, "MissingFamily", 14);

                Assert.Equal("NotoSerifJP", font.ResolvedFamily);
                Assert.False(font.IsDefaultFontFallback);
                Assert.True(DisplayText.IsSubstitutedFontFamily(font, "MissingFamily"));
                Assert.True(DisplayText.IsSubstitutedFontFamily(font, "fonts/MissingFamily.ttf"));
                Assert.False(DisplayText.IsSubstitutedFontFamily(font, "NotoSerifJP"));
            }
            finally
            {
                ManagedFont.ResetFontFactoryForTesting();
            }
        }

        [GraphicsFact]
        public void CreateFont_WhenFamilyIsShareTechMono_ShouldKeepProvenanceAndCoverMiddleDot()
        {
            using var game = CreateReadyGame();
            using var content = CreateContentManager(game);
            ManagedFont.ResetFontFactoryForTesting();
            ManagedFont.InitializeFontFactory(content);
            try
            {
                using var font = ManagedFont.CreateFont(game.GraphicsDevice, "ShareTechMono", 14);

                Assert.Equal("ShareTechMono", font.ResolvedFamily);
                Assert.False(DisplayText.IsSubstitutedFontFamily(font, "ShareTechMono"));
                Assert.False(DisplayText.IsSubstitutedFontFamily(font, "fonts/ShareTechMono.ttf"));
                // The playback caption's fixed middle dot is baked into the
                // mono set — that coverage is why the role can use it.
                Assert.True(font.SupportsCharacter('·'));
            }
            finally
            {
                ManagedFont.ResetFontFactoryForTesting();
            }
        }
    }
}
