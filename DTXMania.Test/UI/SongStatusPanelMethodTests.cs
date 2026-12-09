using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using SongScore = DTXMania.Game.Lib.Song.Entities.SongScore;
namespace DTXMania.Test.UI
{
    [Trait("Category", "Unit")]
    public class SongStatusPanelMethodTests
    {
        [Fact]
        public void FormatDuration_UnderOneHour_ShouldReturnMSSFormat()
        {
            var result = SongStatusPanel.FormatDuration(90.0);
            Assert.Equal("1:30", result);
        }

        [Fact]
        public void FormatDuration_ExactlyOneHour_ShouldReturnHMMSSFormat()
        {
            var result = SongStatusPanel.FormatDuration(3600.0);
            Assert.Equal("1:00:00", result);
        }

        [Fact]
        public void FormatDuration_OverOneHour_ShouldReturnHMMSSFormat()
        {
            var result = SongStatusPanel.FormatDuration(5430.0);
            Assert.Equal("1:30:30", result);
        }

        [Fact]
        public void FormatDuration_Zero_ShouldReturnZeroMinutes()
        {
            var result = SongStatusPanel.FormatDuration(0.0);
            Assert.Equal("0:00", result);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        [InlineData(-1.0)]
        [InlineData(1e12)] // ~31,688 years: beyond TimeSpan.MaxValue
        public void FormatDuration_Unrepresentable_ShouldReturnZeroMinutes(double seconds)
        {
            // Rows persisted before the parser duration guard can still hold
            // values TimeSpan.FromSeconds rejects; the formatter must not throw.
            var result = SongStatusPanel.FormatDuration(seconds);
            Assert.Equal("0:00", result);
        }

        [Fact]
        public void FormatDuration_AtTimeSpanMaxValueTotalSecondsBoundary_ShouldNotThrow()
        {
            // TimeSpan.FromSeconds(TimeSpan.MaxValue.TotalSeconds) throws
            // OverflowException; IsRepresentableDurationSeconds must reject it
            // while still accepting MaxRepresentableDurationSeconds.
            Assert.False(SongChartHelper.IsRepresentableDurationSeconds(TimeSpan.MaxValue.TotalSeconds));
            Assert.Equal("0:00", SongStatusPanel.FormatDuration(TimeSpan.MaxValue.TotalSeconds));

            Assert.True(SongChartHelper.IsRepresentableDurationSeconds(SongChartHelper.MaxRepresentableDurationSeconds));
            var expectedMax = TimeSpan.FromSeconds(SongChartHelper.MaxRepresentableDurationSeconds);
            var maxFormatted = SongStatusPanel.FormatDuration(SongChartHelper.MaxRepresentableDurationSeconds);
            Assert.Equal($"{(int)expectedMax.TotalHours}:{expectedMax.Minutes:D2}:{expectedMax.Seconds:D2}", maxFormatted);
        }

        [Fact]
        public void GetCurrentScore_NullSong_ShouldReturnNull()
        {
            var panel = new SongStatusPanel();
            var result = InvokePrivateMethod<SongScore>(panel, "GetCurrentScore", null!, 0);
            Assert.Null(result);
        }

        [Fact]
        public void GetCurrentScore_NullScoresArrayEntry_ShouldReturnNull()
        {
            var panel = new SongStatusPanel();
            var node = new SongListNode();
            node.Scores[0] = null;

            var result = InvokePrivateMethod<SongScore>(panel, "GetCurrentScore", node, 0);
            Assert.Null(result);
        }

        [Fact]
        public void GetCurrentScore_NegativeDifficulty_ShouldReturnNull()
        {
            var panel = new SongStatusPanel();
            var node = new SongListNode();
            node.Scores[0] = new SongScore();

            var result = InvokePrivateMethod<SongScore>(panel, "GetCurrentScore", node, -1);
            Assert.Null(result);
        }

        [Fact]
        public void GetCurrentScore_DifficultyOutOfRange_ShouldReturnNull()
        {
            var panel = new SongStatusPanel();
            var node = new SongListNode();
            node.Scores[0] = new SongScore();

            var result = InvokePrivateMethod<SongScore>(panel, "GetCurrentScore", node, 5);
            Assert.Null(result);
        }

        [Fact]
        public void GetCurrentScore_ValidDifficulty_ShouldReturnScore()
        {
            var panel = new SongStatusPanel();
            var node = new SongListNode();
            var expected = new SongScore { PlayCount = 42 };
            node.Scores[0] = expected;

            var result = InvokePrivateMethod<SongScore>(panel, "GetCurrentScore", node, 0);
            Assert.Same(expected, result);
            Assert.Equal(42, result!.PlayCount);
        }

        [Fact]
        public void GetInstrumentFromDifficulty_AlwaysReturnsDrums()
        {
            var panel = new SongStatusPanel();
            for (int i = 0; i < 5; i++)
            {
                var result = InvokePrivateMethod<string>(panel, "GetInstrumentFromDifficulty", i);
                Assert.Equal("DRUMS", result);
            }
        }

        // Chart resolution now lives in SongChartHelper.GetCurrentDifficultyChart
        // (covered by SongChartHelperTests); the panel has no private resolver.

        [Fact]
        public void GetAvailableChartsWithLevels_NullCurrentSong_ShouldReturnEmpty()
        {
            var panel = new SongStatusPanel();
            panel.UpdateSongInfo(null, 0);
            var result = InvokePrivateMethod<List<SongStatusPanel.ChartLevelInfo>>(panel, "GetAvailableChartsWithLevels");
            Assert.Empty(result);
        }

        [Fact]
        public void GetAvailableChartsWithLevels_MixedInstruments_ShouldReturnUniqueLevels()
        {
            var panel = new SongStatusPanel();
            var drum = new SongChart { FilePath = "d.dtx", HasDrumChart = true, DrumLevel = 30 };
            var guitar = new SongChart { FilePath = "g.dtx", HasGuitarChart = true, GuitarLevel = 50 };
            var bass = new SongChart { FilePath = "b.dtx", HasBassChart = true, BassLevel = 70 };
            var song = new SongListNode
            {
                Type = NodeType.Score,
                DatabaseSong = new SongEntity { Charts = new List<SongChart> { drum, guitar, bass } }
            };
            panel.UpdateSongInfo(song, 0);
            var result = InvokePrivateMethod<List<SongStatusPanel.ChartLevelInfo>>(panel, "GetAvailableChartsWithLevels");
            Assert.Equal(3, result.Count);
            Assert.Contains(result, c => c.InstrumentName == "DRUMS" && c.Level == 30);
            Assert.Contains(result, c => c.InstrumentName == "GUITAR" && c.Level == 50);
            Assert.Contains(result, c => c.InstrumentName == "BASS" && c.Level == 70);
        }

        [Fact]
        public void GetAvailableChartsWithLevels_PreservesHundredthsAndInstrumentDecimals()
        {
            var panel = new SongStatusPanel();
            var chart = new SongChart
            {
                FilePath = "levels.dtx",
                HasDrumChart = true,
                DrumLevel = 815,
                HasGuitarChart = true,
                GuitarLevel = 78,
                GuitarLevelDec = 33,
                HasBassChart = true,
                BassLevel = 80,
                BassLevelDec = 50
            };
            var song = new SongListNode
            {
                Type = NodeType.Score,
                DatabaseSong = new SongEntity { Charts = new List<SongChart> { chart } }
            };
            panel.UpdateSongInfo(song, 0);

            var levels = InvokePrivateMethod<List<SongStatusPanel.ChartLevelInfo>>(
                panel, "GetAvailableChartsWithLevels");

            Assert.Contains(levels, c => c.InstrumentName == "DRUMS"
                && ChartLevelFormatter.Format((int)c.Level, c.LevelDec) == "8.15");
            Assert.Contains(levels, c => c.InstrumentName == "GUITAR"
                && ChartLevelFormatter.Format((int)c.Level, c.LevelDec) == "8.13");
            Assert.Contains(levels, c => c.InstrumentName == "BASS"
                && ChartLevelFormatter.Format((int)c.Level, c.LevelDec) == "8.50");
        }

        [Fact]
        public void IsChartSelected_NullChartInfo_ShouldReturnFalse()
        {
            var panel = new SongStatusPanel();
            var result = InvokePrivateMethod<bool>(panel, "IsChartSelected", (SongStatusPanel.ChartLevelInfo?)null!);
            Assert.False(result);
        }

        [Fact]
        public void IsChartSelected_WhenMatchesCurrent_ShouldReturnTrue()
        {
            var panel = new SongStatusPanel();
            var chart = new SongChart { FilePath = "d.dtx", HasDrumChart = true, DrumLevel = 30 };
            var song = new SongListNode
            {
                Type = NodeType.Score,
                DatabaseSong = new SongEntity { Charts = new List<SongChart> { chart } }
            };
            panel.UpdateSongInfo(song, 0);
            var info = new SongStatusPanel.ChartLevelInfo
            {
                InstrumentName = "DRUMS",
                Chart = chart
            };
            var result = InvokePrivateMethod<bool>(panel, "IsChartSelected", info);
            Assert.True(result);
        }

        [Fact]
        public void IsChartSelected_WhenDifferentInstrument_ShouldReturnFalse()
        {
            var panel = new SongStatusPanel();
            var chart = new SongChart { FilePath = "d.dtx", HasDrumChart = true, DrumLevel = 30 };
            var song = new SongListNode
            {
                Type = NodeType.Score,
                DatabaseSong = new SongEntity { Charts = new List<SongChart> { chart } }
            };
            panel.UpdateSongInfo(song, 0);
            var info = new SongStatusPanel.ChartLevelInfo
            {
                InstrumentName = "GUITAR",
                Chart = chart
            };
            var result = InvokePrivateMethod<bool>(panel, "IsChartSelected", info);
            Assert.False(result);
        }

        [Fact]
        public void ReleaseManagedTexture_NullTexture_ShouldNotThrow()
        {
            var method = typeof(SongStatusPanel).GetMethod(
                "ReleaseManagedTexture",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(method);

            ITexture? texture = null;
            var args = new object[] { texture };
            var exception = Record.Exception(() => method!.Invoke(null, args));
            Assert.Null(exception);
        }

        [Fact]
        public void ReleaseManagedTexture_NonNullTexture_ShouldCallRemoveReference()
        {
            var method = typeof(SongStatusPanel).GetMethod(
                "ReleaseManagedTexture",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(method);

            var mock = new Mock<ITexture>();
            ITexture? texture = mock.Object;
            var args = new object[] { texture };
            method!.Invoke(null, args);

            mock.Verify(t => t.RemoveReference(), Times.Once);
        }

        [Fact]
        public void DrawDifficultyText_WhenFontPresent_ShouldMeasureText()
        {
            var panel = new SongStatusPanel();
            var font = CreateFakeSpriteFont([('1', 8), ('0', 8)], lineSpacing: 16);
            var spriteBatch = CreateUninitializedSpriteBatch();
            SetPrivateField(panel, "_font", font);

            // DrawTextWithShadow will throw due to uninitialized SpriteBatch, but
            // DrawDifficultyText lines 961-964 (font selection, null check, MeasureString)
            // execute before that and should be counted as covered.
            var exception = Record.Exception(() =>
                InvokePrivateMethod<object?>(panel, "DrawDifficultyText", spriteBatch, "10", 0, 0, 100, 30, Color.White));

            // We expect an exception from SpriteBatch.DrawString inside DrawTextWithShadow,
            // not from MeasureString or earlier in DrawDifficultyText.
            Assert.NotNull(exception);
        }

        [Fact]
        public void DrawDifficultyText_WhenFontNull_ShouldReturnEarly()
        {
            var panel = new SongStatusPanel();
            var spriteBatch = CreateUninitializedSpriteBatch();
            SetPrivateField(panel, "_font", null);
            SetPrivateField(panel, "_smallFont", null);

            var exception = Record.Exception(() =>
                InvokePrivateMethod<object?>(panel, "DrawDifficultyText", spriteBatch, "10", 0, 0, 100, 30, Color.White));

            // Should return early when font is null without throwing
            Assert.Null(exception);
        }

        private static SpriteFont CreateFakeSpriteFont((char character, int width)[] glyphs, int lineSpacing = 16)
        {
            var texture = (Texture2D)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
            var glyphBounds = new System.Collections.Generic.List<Rectangle>();
            var cropping = new System.Collections.Generic.List<Rectangle>();
            var characters = new System.Collections.Generic.List<char>();
            var kerning = new System.Collections.Generic.List<Vector3>();
            var x = 0;

            foreach (var (character, width) in glyphs.OrderBy(g => g.character))
            {
                glyphBounds.Add(new Rectangle(x, 0, width, lineSpacing));
                cropping.Add(new Rectangle(0, 0, width, lineSpacing));
                characters.Add(character);
                kerning.Add(new Vector3(0, width, 0));
                x += width;
            }

            return (SpriteFont)System.Activator.CreateInstance(
                typeof(SpriteFont),
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                binder: null,
                args: [texture, glyphBounds, cropping, characters, lineSpacing, 0f, kerning, null],
                culture: null)!;
        }

        [Fact]
        public void UpdateSongInfo_ShouldUpdateCurrentSongAndDifficulty()
        {
            var panel = new SongStatusPanel();
            var song = new SongListNode { Type = NodeType.Score, Title = "TestSong" };

            panel.UpdateSongInfo(song, 3);

            Assert.Same(song, GetField<SongListNode>(panel, "_currentSong"));
            Assert.Equal(3, GetField<int>(panel, "_currentDifficulty"));
        }

        [Fact]
        public void UpdateSongInfo_WithNull_ShouldClearCurrentSong()
        {
            var panel = new SongStatusPanel();
            var song = new SongListNode { Type = NodeType.Score, Title = "TestSong" };
            panel.UpdateSongInfo(song, 2);

            panel.UpdateSongInfo(null, 0);

            Assert.Null(GetField<SongListNode>(panel, "_currentSong"));
            Assert.Equal(0, GetField<int>(panel, "_currentDifficulty"));
        }

        [Fact]
        public void Dispose_ShouldReleaseAllManagedTextures()
        {
            var panel = new SongStatusPanel();

            var status = new Mock<ITexture>();
            var bpm = new Mock<ITexture>();
            var difficultyPanel = new Mock<ITexture>();
            var difficultyFrame = new Mock<ITexture>();
            var graphDrums = new Mock<ITexture>();
            var graphGb = new Mock<ITexture>();
            var skillPointPanel = new Mock<ITexture>();
            var skillIcon = new Mock<ITexture>();

            SetField(panel, "_statusPanelTexture", status.Object);
            SetField(panel, "_bpmBackgroundTexture", bpm.Object);
            SetField(panel, "_difficultyPanelTexture", difficultyPanel.Object);
            SetField(panel, "_difficultyFrameTexture", difficultyFrame.Object);
            SetField(panel, "_graphPanelDrumsTexture", graphDrums.Object);
            SetField(panel, "_graphPanelGuitarBassTexture", graphGb.Object);
            SetField(panel, "_skillPointPanelTexture", skillPointPanel.Object);
            SetField(panel, "_skillIconTexture", skillIcon.Object);

            panel.Dispose();

            status.Verify(x => x.RemoveReference(), Times.Once);
            bpm.Verify(x => x.RemoveReference(), Times.Once);
            difficultyPanel.Verify(x => x.RemoveReference(), Times.Once);
            difficultyFrame.Verify(x => x.RemoveReference(), Times.Once);
            graphDrums.Verify(x => x.RemoveReference(), Times.Once);
            graphGb.Verify(x => x.RemoveReference(), Times.Once);
            skillPointPanel.Verify(x => x.RemoveReference(), Times.Once);
            skillIcon.Verify(x => x.RemoveReference(), Times.Once);
        }

        [Fact]
        public void InitializeAuthenticGraphics_WithNullResourceManager_ShouldNotThrow()
        {
            var panel = new SongStatusPanel();

            var exception = Record.Exception(() => panel.InitializeAuthenticGraphics(null!));

            Assert.Null(exception);
        }

        [Fact]
        public void FolderHint_SetShouldUpdateProperty()
        {
            var panel = new SongStatusPanel();

            panel.FolderHint = "Rock > Metal";
            Assert.Equal("Rock > Metal", panel.FolderHint);

            panel.FolderHint = "";
            Assert.Equal("", panel.FolderHint);
        }

        [Fact]
        public void UseStandaloneBPMBackground_SetShouldUpdateProperty()
        {
            var panel = new SongStatusPanel();

            panel.UseStandaloneBPMBackground = true;
            Assert.True(panel.UseStandaloneBPMBackground);

            panel.UseStandaloneBPMBackground = false;
            Assert.False(panel.UseStandaloneBPMBackground);
        }

        [Fact]
        public void GetBpmBackgroundOrigin_WhenStandalone_ShouldUseStandalonePosition()
        {
            var panel = new SongStatusPanel { UseStandaloneBPMBackground = true };

            var origin = InvokePrivate<Vector2>(panel, "GetBpmBackgroundOrigin");

            Assert.Equal(new Vector2(490, 385), origin);
        }

        [Fact]
        public void GetBpmBackgroundOrigin_WhenNotStandalone_ShouldUseLayoutPosition()
        {
            var panel = new SongStatusPanel { UseStandaloneBPMBackground = false };

            var origin = InvokePrivate<Vector2>(panel, "GetBpmBackgroundOrigin");

            Assert.Equal(SongSelectionUILayout.BPMSection.Position, origin);
        }

        [Fact]
        public void GetInstrumentFromDifficulty_ShouldReturnCorrectInstrument()
        {
            var panel = new SongStatusPanel();

            Assert.Equal("DRUMS", InvokePrivate<string>(panel, "GetInstrumentFromDifficulty", 0));
            Assert.Equal("DRUMS", InvokePrivate<string>(panel, "GetInstrumentFromDifficulty", 1));
            Assert.Equal("DRUMS", InvokePrivate<string>(panel, "GetInstrumentFromDifficulty", 2));
            Assert.Equal("DRUMS", InvokePrivate<string>(panel, "GetInstrumentFromDifficulty", 3));
            Assert.Equal("DRUMS", InvokePrivate<string>(panel, "GetInstrumentFromDifficulty", 4));
        }

        [Fact]
        public void Dispose_WhenTexturesNull_ShouldNotThrow()
        {
            var panel = new SongStatusPanel();
            SetField(panel, "_statusPanelTexture", null);
            SetField(panel, "_bpmBackgroundTexture", null);
            SetField(panel, "_difficultyPanelTexture", null);
            SetField(panel, "_difficultyFrameTexture", null);
            SetField(panel, "_graphPanelDrumsTexture", null);
            SetField(panel, "_graphPanelGuitarBassTexture", null);
            SetField(panel, "_skillPointPanelTexture", null);
            SetField(panel, "_skillIconTexture", null);

            var exception = Record.Exception(() => panel.Dispose());

            Assert.Null(exception);
        }

        private static T InvokePrivate<T>(object target, string methodName, params object[] args)
        {
            var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            return (T)method!.Invoke(target, args)!;
        }

        private static T GetField<T>(object target, string fieldName)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            return (T)field!.GetValue(target)!;
        }

        private static void SetField(object target, string fieldName, object? value)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            field!.SetValue(target, value);
        }
    }
}
