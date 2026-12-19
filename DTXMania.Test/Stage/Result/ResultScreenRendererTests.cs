#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Stage.Result;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage.Result;

[Trait("Category", "Unit")]
public class ResultScreenRendererTests
{
    [Fact]
    public void DrawModelText_ShouldPlacePlaybackAndSavePresentationInDedicatedRegion()
    {
        var resources = new Mock<IResourceManager>();
        var smallFont = new Mock<IFont>();
        var renderer = new ResultScreenRenderer(resources.Object, smallFont.Object, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary
            {
                PlaySpeedPercent = 75,
                PitchSemitones = 3
            },
            null,
            0,
            null,
            null,
            new ResultSavePresentation(ResultSaveState.Failed, "database busy"));
        var drawModelText = typeof(ResultScreenRenderer).GetMethod(
            "DrawModelText",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        drawModelText!.Invoke(renderer, new object?[] { null, model, 1.0f });

        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            "PLAY 0.75x · PITCH +3 st",
            ResultScreenRenderer.ResolvePlaybackProfilePosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.ProfileColor),
            Times.Once);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            "SCORE BUCKET: 0.75x · ALL PITCHES",
            ResultScreenRenderer.ResolvePlaybackScoreBucketPosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.ScoreBucketColor),
            Times.Once);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            "SCORE SAVE: FAILED · database busy",
            ResultScreenRenderer.ResolvePlaybackSaveStatusPosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.FailedColor),
            Times.Once);
        smallFont.Verify(x => x.DrawStringWrapped(
            It.IsAny<SpriteBatch>(),
                "PRESS ENTER TO RETRY · BACK TO LEAVE WITHOUT SAVING",
            ResultScreenRenderer.ResolvePlaybackSaveGuidanceBounds(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.GuidanceColor,
            TextAlignment.Left),
            Times.Once);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void DrawModelText_HitTiming_ShouldDrawBelowSaveStatusUnlessGuidanceTakesTheSlot(
        bool saveFailed, int expectedDraws)
    {
        var smallFont = new Mock<IFont>();
        var renderer = new ResultScreenRenderer(new Mock<IResourceManager>().Object, smallFont.Object, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary { AverageHitTimingMs = 12, FastCount = 1, SlowCount = 7 },
            null,
            0,
            null,
            null,
            saveFailed ? new ResultSavePresentation(ResultSaveState.Failed, "database busy") : null);
        var drawModelText = typeof(ResultScreenRenderer).GetMethod(
            "DrawModelText",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        drawModelText!.Invoke(renderer, new object?[] { null, model, 1.0f });

        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            "TIMING: AVG +12 ms (FAST 1 / SLOW 7)",
            ResultScreenRenderer.ResolvePlaybackHitTimingPosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.HitTimingColor),
            Times.Exactly(expectedDraws));
    }

    [Fact]
    public void DrawModelText_WithThemedPlaybackOrigin_ShouldPlaceWholeGroupAtThemedCoordinates()
    {
        var resources = new Mock<IResourceManager>();
        resources
            .Setup(r => r.CurrentTheme)
            .Returns(SkinTheme.Parse(new[]
            {
                "Result.PlaybackInfoX=830", "Result.PlaybackInfoY=310", "Result.ShowDefaultPlaybackProfile=true"
            }));
        var smallFont = new Mock<IFont>();
        var renderer = new ResultScreenRenderer(resources.Object, smallFont.Object, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary(),
            null,
            0,
            null,
            null);
        var drawModelText = typeof(ResultScreenRenderer).GetMethod(
            "DrawModelText",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        drawModelText!.Invoke(renderer, new object?[] { null, model, 1.0f });

        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            It.IsAny<string>(),
            new Vector2(830f, 310f),
            ResultUILayout.PlaybackPresentation.ProfileColor),
            Times.Once);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            It.IsAny<string>(),
            new Vector2(830f, 336f),
            ResultUILayout.PlaybackPresentation.ScoreBucketColor),
            Times.Once);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            It.IsAny<string>(),
            new Vector2(830f, 370f),
            ResultUILayout.PlaybackPresentation.NotStartedColor),
            Times.Once);
    }

    [Fact]
    public void DrawModelText_DefaultSpeedRun_ShouldHideProfileCaptionsButKeepSaveStatus()
    {
        var resources = new Mock<IResourceManager>();
        resources
            .Setup(r => r.CurrentTheme)
            .Returns(SkinTheme.Parse(new[] { "Result.PlaybackInfoX=830", "Result.PlaybackInfoY=310" }));
        var smallFont = new Mock<IFont>();
        var renderer = new ResultScreenRenderer(resources.Object, smallFont.Object, null, null);
        var model = ResultScreenModel.Create(new PerformanceSummary(), null, 0, null, null);
        var drawModelText = typeof(ResultScreenRenderer).GetMethod(
            "DrawModelText",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        drawModelText!.Invoke(renderer, new object?[] { null, model, 1.0f });

        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), It.IsAny<string>(), new Vector2(830f, 310f),
            It.IsAny<Color>()), Times.Never);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), It.IsAny<string>(), new Vector2(830f, 336f),
            It.IsAny<Color>()), Times.Never);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), It.IsAny<string>(), new Vector2(830f, 370f),
            ResultUILayout.PlaybackPresentation.NotStartedColor), Times.Once);
    }

    [Fact]
    public void Dispose_WithBorrowedPlaybackBackdropTexture_ShouldNotDisposeIt()
    {
        var resources = new Mock<IResourceManager>();
#pragma warning disable SYSLIB0050
        var pixel = (TrackingTexture2D)FormatterServices.GetUninitializedObject(typeof(TrackingTexture2D));
#pragma warning restore SYSLIB0050
        var renderer = new ResultScreenRenderer(resources.Object, null, null, null, null, null, pixel);
        var model = ResultScreenModel.Create(
            new PerformanceSummary { ClearFlag = true, TotalNotes = 1 },
            null,
            0,
            null,
            null);

        renderer.Load(model);
        renderer.Dispose();

        // The pixel is borrowed from ResultStage: loading and disposing the
        // renderer must not dispose it (the stage still owns its lifetime).
        Assert.False(pixel.WasDisposed);
    }

    private sealed class TrackingTexture2D : Texture2D
    {
        public TrackingTexture2D() : base(null!, 1, 1)
        {
        }

        public bool WasDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
        }
    }

    [Theory]
    [InlineData(ResultSaveState.NotStarted)]
    [InlineData(ResultSaveState.Saving)]
    [InlineData(ResultSaveState.Saved)]
    [InlineData(ResultSaveState.Failed)]
    public void ResolveSaveStatusColor_ShouldReturnConfiguredColor(ResultSaveState state)
    {
        var color = ResultScreenRenderer.ResolveSaveStatusColor(state);

        Assert.NotEqual(default, color);
    }

    [Fact]
    public void CreateViewportTransform_ExactNXSize_ShouldUseIdentityScale()
    {
        var matrix = ResultScreenRenderer.CreateViewportTransform(new Viewport(0, 0, 1280, 720));

        Assert.Equal(1.0f, matrix.M11, 3);
        Assert.Equal(1.0f, matrix.M22, 3);
        Assert.Equal(0.0f, matrix.M41, 3);
        Assert.Equal(0.0f, matrix.M42, 3);
    }

    [Fact]
    public void CreateViewportTransform_FourByThreeViewport_ShouldLetterboxVertically()
    {
        var matrix = ResultScreenRenderer.CreateViewportTransform(new Viewport(0, 0, 1024, 768));

        Assert.Equal(0.8f, matrix.M11, 3);
        Assert.Equal(0.8f, matrix.M22, 3);
        Assert.Equal(0.0f, matrix.M41, 3);
        Assert.Equal(96.0f, matrix.M42, 3);
    }

    [Fact]
    public void CreateViewportTransform_UltrawideViewport_ShouldPillarboxHorizontally()
    {
        var matrix = ResultScreenRenderer.CreateViewportTransform(new Viewport(0, 0, 1920, 720));

        Assert.Equal(1.0f, matrix.M11, 3);
        Assert.Equal(1.0f, matrix.M22, 3);
        Assert.Equal(320.0f, matrix.M41, 3);
        Assert.Equal(0.0f, matrix.M42, 3);
    }

    [Fact]
    public void Load_ExcellentSSModel_ShouldLoadNXStructuralPaths()
    {
        var resources = new Mock<IResourceManager>();
        var loadedPaths = new List<string>();
        var texture = new Mock<ITexture>();
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
        resources
            .Setup(r => r.LoadTexture(It.IsAny<string>()))
            .Callback<string>(loadedPaths.Add)
            .Returns(texture.Object);
        var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary
            {
                RunId = Guid.NewGuid(),
                CompletionReason = CompletionReason.SongComplete,
                ClearFlag = true,
                PerfectCount = 100,
                TotalNotes = 100,
                PlayingSkill = 100.0,
                Score = 1
            },
            null,
            0,
            null,
            new SongScore { PlayCount = 1, BestScore = 0, HighSkill = 0.0 });

        renderer.Load(model);

        Assert.Contains(TexturePath.ResultBackground, loadedPaths);
        Assert.Contains(TexturePath.ResultBackgroundRankSS, loadedPaths);
        Assert.Contains(TexturePath.ResultRankSS, loadedPaths);
        Assert.Contains(TexturePath.ResultPlateExcellent, loadedPaths);
        Assert.Contains(TexturePath.ResultJacketPanel, loadedPaths);
        Assert.Contains(TexturePath.ResultSkillPanel, loadedPaths);
        Assert.Contains(TexturePath.ResultDefaultPreview, loadedPaths);
        Assert.Contains(TexturePath.ResultNewRecord, loadedPaths);
    }

    [Fact]
    public void Load_BitmapSheetThatFailsToLoad_ShouldReleaseTheFailureTextureAndKeepLoadedOnes()
    {
        var resources = new Mock<IResourceManager>();
        var texture = new Mock<ITexture>();
        var loadedSheet = new Mock<ITexture>();
        var failureTexture = new Mock<ITexture>();
        var failed = failureTexture.Object;
        var loaded = loadedSheet.Object;
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
        resources.Setup(r => r.LoadTexture(It.IsAny<string>())).Returns(texture.Object);
        resources.Setup(r => r.TryLoadTexture(It.IsAny<string>(), out failed)).Returns(false);
        resources.Setup(r => r.TryLoadTexture(TexturePath.ScoreNumbers, out loaded)).Returns(true);
        var renderer = new ResultScreenRenderer(resources.Object, null, null, null);

        renderer.Load(ResultScreenModel.Create(new PerformanceSummary(), null, 0, null, null));

        resources.Verify(r => r.LoadTexture(TexturePath.ScoreNumbers), Times.Never);
        // Eight sheets failed; each caller-owned failure texture was disposed, never cached.
        failureTexture.Verify(t => t.Dispose(), Times.Exactly(8));
        failureTexture.Verify(t => t.RemoveReference(), Times.Never);
        renderer.Dispose();
        loadedSheet.Verify(t => t.RemoveReference(), Times.Once);
        loadedSheet.Verify(t => t.Dispose(), Times.Never);
    }

    [Fact]
    public void Load_FailedPlate_ShouldNotLoadClearPlateTextures()
    {
        var resources = new Mock<IResourceManager>();
        var texture = new Mock<ITexture>();
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
        resources.Setup(r => r.LoadTexture(It.IsAny<string>())).Returns(texture.Object);
        var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary { ClearFlag = false, MissCount = 1, TotalNotes = 1 },
            null,
            0,
            null,
            null);

        renderer.Load(model);

        resources.Verify(r => r.LoadTexture(TexturePath.ResultPlateExcellent), Times.Never);
        resources.Verify(r => r.LoadTexture(TexturePath.ResultPlateFullCombo), Times.Never);
        resources.Verify(r => r.LoadTexture(TexturePath.ResultPlateStageCleared), Times.Never);
    }

    [Fact]
    public void Load_MissingOptionalAssets_ShouldNotThrowOrLoadMissingPaths()
    {
        var resources = new Mock<IResourceManager>();
        var texture = new Mock<ITexture>();
        resources
            .Setup(r => r.ResourceExists(It.IsAny<string>()))
            .Returns<string>(path => path != TexturePath.ResultBackgroundRankS
                && path != TexturePath.ResultNewRecord);
        resources.Setup(r => r.LoadTexture(It.IsAny<string>())).Returns(texture.Object);
        var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary
            {
                ClearFlag = true,
                PerfectCount = 80,
                GreatCount = 20,
                TotalNotes = 100,
                PlayingSkill = 90.0,
                Score = 1
            },
            null,
            0,
            null,
            new SongScore { PlayCount = 1, BestScore = 0, HighSkill = 0.0 });

        var exception = CaptureException(() => renderer.Load(model));

        Assert.Null(exception);
        resources.Verify(r => r.LoadTexture(TexturePath.ResultBackgroundRankS), Times.Never);
        resources.Verify(r => r.LoadTexture(TexturePath.ResultNewRecord), Times.Never);
        resources.Verify(r => r.LoadTexture(TexturePath.ResultRankS), Times.Once);
        resources.Verify(r => r.LoadTexture(TexturePath.ResultPlateFullCombo), Times.Once);
    }

    [Fact]
    public void Load_FRankModel_ShouldLoadFBadgeAndEBackground()
    {
        var resources = new Mock<IResourceManager>();
        var loadedPaths = new List<string>();
        var texture = new Mock<ITexture>();
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
        resources
            .Setup(r => r.LoadTexture(It.IsAny<string>()))
            .Callback<string>(loadedPaths.Add)
            .Returns(texture.Object);
        var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary
            {
                ClearFlag = true,
                TotalNotes = 100,
                PlayingSkill = 30.0,
                Score = 1
            },
            null,
            0,
            null,
            null);

        renderer.Load(model);

        Assert.Equal(ResultRank.F, model.Rank);
        resources.Verify(r => r.LoadTexture(TexturePath.ResultRankF), Times.Once);
        resources.Verify(r => r.LoadTexture(TexturePath.ResultRankE), Times.Never);
        Assert.Single(loadedPaths, path => path.Contains("8_rank"));
        Assert.Contains(TexturePath.ResultBackgroundRankE, loadedPaths);
    }

    [Theory]
    [InlineData(95.0, TexturePath.ResultRankSS)]
    [InlineData(90.0, TexturePath.ResultRankS)]
    [InlineData(80.0, TexturePath.ResultRankA)]
    [InlineData(70.0, TexturePath.ResultRankB)]
    [InlineData(60.0, TexturePath.ResultRankC)]
    [InlineData(50.0, TexturePath.ResultRankD)]
    [InlineData(40.0, TexturePath.ResultRankE)]
    [InlineData(0.0, TexturePath.ResultRankF)]
    [InlineData(90.0, TexturePath.ArcadeRankS, true)]
    [InlineData(95.0, TexturePath.ResultRankSS, true)]
    public void Load_EachRank_ShouldLoadItsBadge(double skill, string expectedPath, bool arcade = false)
    {
        var resources = new Mock<IResourceManager>();
        resources.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[] { $"Arcade.Artwork={arcade}" }));
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
        resources.Setup(r => r.LoadTexture(It.IsAny<string>())).Returns(new Mock<ITexture>().Object);
        using var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(new PerformanceSummary { PlayingSkill = skill }, null, 0, null, null);

        renderer.Load(model);

        resources.Verify(r => r.LoadTexture(expectedPath), Times.Once);
    }

    [Fact]
    public void Load_ArcadeSWithMissingArcadeBadge_ShouldFallBackToLegacyS()
    {
        var resources = new Mock<IResourceManager>();
        resources.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[] { "Arcade.Artwork=true" }));
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
        resources.Setup(r => r.ResourceExists(TexturePath.ArcadeRankS)).Returns(false);
        resources.Setup(r => r.LoadTexture(It.IsAny<string>())).Returns(new Mock<ITexture>().Object);
        using var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(new PerformanceSummary { PlayingSkill = 90.0 }, null, 0, null, null);

        renderer.Load(model);

        resources.Verify(r => r.LoadTexture(TexturePath.ArcadeRankS), Times.Never);
        resources.Verify(r => r.LoadTexture(TexturePath.ResultRankS), Times.Once);
    }

    [Fact]
    public void Load_ArcadeSWithUndecodableArcadeBadge_ShouldFallBackToLegacyS()
    {
        var resources = new Mock<IResourceManager>();
        var fallback = new Mock<ITexture>();
        fallback.SetupGet(t => t.Width).Returns(1);
        fallback.SetupGet(t => t.Height).Returns(1);
        var legacy = new Mock<ITexture>();
        legacy.SetupGet(t => t.Width).Returns(128);
        legacy.SetupGet(t => t.Height).Returns(128);
        resources.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[] { "Arcade.Artwork=true" }));
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
        resources.Setup(r => r.LoadTexture(TexturePath.ArcadeRankS)).Returns(fallback.Object);
        resources.Setup(r => r.LoadTexture(TexturePath.ResultRankS)).Returns(legacy.Object);
        resources.Setup(r => r.LoadTexture(It.Is<string>(path => path != TexturePath.ArcadeRankS && path != TexturePath.ResultRankS)))
            .Returns(new Mock<ITexture>().Object);
        using var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(new PerformanceSummary { PlayingSkill = 90.0 }, null, 0, null, null);

        renderer.Load(model);

        resources.Verify(r => r.LoadTexture(TexturePath.ArcadeRankS), Times.Once);
        resources.Verify(r => r.LoadTexture(TexturePath.ResultRankS), Times.Once);
        fallback.Verify(t => t.Dispose(), Times.Once);
        fallback.Verify(t => t.RemoveReference(), Times.Never);
    }

    [Fact]
    public void RankPathHelpers_ShouldReturnNoPathForUnknownRank()
    {
        var getRankTexturePath = typeof(ResultScreenRenderer).GetMethod(
            "GetRankTexturePath",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var getRankBackgroundPath = typeof(ResultScreenRenderer).GetMethod(
            "GetRankBackgroundPath",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        Assert.Null(getRankTexturePath!.Invoke(null, new object[] { (ResultRank)99 }));
        Assert.Null(getRankBackgroundPath!.Invoke(null, new object[] { (ResultRank)99 }));
    }

    [Fact]
    public void Load_LoadTextureFailure_ShouldNotThrow()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
        resources
            .Setup(r => r.LoadTexture(TexturePath.ResultBackgroundRankA))
            .Throws(new InvalidOperationException("missing optional rank background"));
        resources
            .Setup(r => r.LoadTexture(It.Is<string>(path => path != TexturePath.ResultBackgroundRankA)))
            .Returns(new Mock<ITexture>().Object);
        var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary
            {
                ClearFlag = true,
                PerfectCount = 73,
                GreatCount = 27,
                TotalNotes = 100,
                PlayingSkill = 80.0
            },
            null,
            0,
            null,
            null);

        var exception = CaptureException(() => renderer.Load(model));

        Assert.Null(exception);
    }

    [Fact]
    public void Load_MissingPreview_ShouldLoadDefaultPreviewFallback()
    {
        var chartDirectory = Path.Combine(Path.GetTempPath(), "dtx-result-renderer");
        var previewPath = Path.Combine(chartDirectory, "custom.png");
        var resources = new Mock<IResourceManager>();
        var texture = new Mock<ITexture>();
        resources
            .Setup(r => r.ResourceExists(It.IsAny<string>()))
            .Returns<string>(path => path != previewPath);
        resources.Setup(r => r.LoadTexture(It.IsAny<string>())).Returns(texture.Object);
        var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary { ClearFlag = true, TotalNotes = 10 },
            null,
            0,
            new SongChart
            {
                FilePath = Path.Combine(chartDirectory, "chart.dtx"),
                PreviewImage = "custom.png"
            },
            null);

        renderer.Load(model);

        resources.Verify(r => r.LoadTexture(previewPath), Times.Never);
        resources.Verify(r => r.LoadTexture(TexturePath.ResultDefaultPreview), Times.Once);
    }

    [Fact]
    public void Load_ReloadAndDispose_ShouldReleaseLoadedTextures()
    {
        var resources = new Mock<IResourceManager>();
        var firstTexture = new Mock<ITexture>(MockBehavior.Strict);
        var secondTexture = new Mock<ITexture>(MockBehavior.Strict);
        firstTexture.SetupGet(t => t.Width).Returns(2);
        firstTexture.SetupGet(t => t.Height).Returns(2);
        secondTexture.SetupGet(t => t.Width).Returns(2);
        secondTexture.SetupGet(t => t.Height).Returns(2);
        firstTexture.Setup(t => t.RemoveReference());
        secondTexture.Setup(t => t.RemoveReference());
        var loadCount = 0;
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);
        resources
            .Setup(r => r.LoadTexture(It.IsAny<string>()))
            .Returns(() => loadCount++ == 0 ? firstTexture.Object : secondTexture.Object);
        var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary { ClearFlag = true, PerfectCount = 10, TotalNotes = 10 },
            null,
            0,
            null,
            null);

        renderer.Load(model);
        renderer.Load(model);
        renderer.Dispose();

        firstTexture.Verify(t => t.RemoveReference(), Times.Once);
        secondTexture.Verify(t => t.RemoveReference(), Times.AtLeastOnce);
    }

    [Fact]
    public void ApplyPanelTransparency_ShouldScaleAndRestoreTransparency()
    {
        // Use distinct mock textures to simulate production behavior where
        // each texture slot holds a different object.
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);

        // Track per-path textures so we can verify the panel-specific ones
        var pathToTexture = new Dictionary<string, Mock<ITexture>>();
        resources
            .Setup(r => r.LoadTexture(It.IsAny<string>()))
            .Returns<string>(path =>
            {
                var tex = new Mock<ITexture>();
                tex.SetupProperty(t => t.Transparency, 255);
                pathToTexture[path] = tex;
                return tex.Object;
            });

        var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary
            {
                ClearFlag = true,
                PerfectCount = 100,
                TotalNotes = 100,
                PlayingSkill = 100.0,
                Score = 1
            },
            null,
            0,
            null,
            new SongScore { PlayCount = 1, BestScore = 0, HighSkill = 0.0 });
        renderer.Load(model);

        var applyMethod = typeof(ResultScreenRenderer).GetMethod(
            "ApplyPanelTransparency", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var restoreMethod = typeof(ResultScreenRenderer).GetMethod(
            "RestorePanelTransparency", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Apply 50% alpha
        applyMethod!.Invoke(renderer, new object[] { 128 });

        // Panel textures should have transparency scaled to ~128
        var panelPaths = new[]
        {
            TexturePath.ResultPlateExcellent, // SS → Excellent plate
            TexturePath.ResultJacketPanel,
            TexturePath.ResultDefaultPreview,
            TexturePath.ResultSkillPanel,
            TexturePath.ResultNewRecord,
        };
        foreach (var path in panelPaths)
        {
            if (pathToTexture.TryGetValue(path, out var tex))
            {
                Assert.InRange(tex.Object.Transparency, 120, 136);
            }
        }

        restoreMethod!.Invoke(renderer, null);

        // All panel textures should be restored to 255
        foreach (var path in panelPaths)
        {
            if (pathToTexture.TryGetValue(path, out var tex))
            {
                Assert.Equal(255, tex.Object.Transparency);
            }
        }

        renderer.Dispose();
    }

    [Fact]
    public void ApplyPanelTransparency_ZeroAlpha_ShouldSetZeroTransparency()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.ResourceExists(It.IsAny<string>())).Returns(true);

        var pathToTexture = new Dictionary<string, Mock<ITexture>>();
        resources
            .Setup(r => r.LoadTexture(It.IsAny<string>()))
            .Returns<string>(path =>
            {
                var tex = new Mock<ITexture>();
                tex.SetupProperty(t => t.Transparency, 255);
                pathToTexture[path] = tex;
                return tex.Object;
            });

        var renderer = new ResultScreenRenderer(resources.Object, null, null, null);
        var model = ResultScreenModel.Create(
            new PerformanceSummary { ClearFlag = true, TotalNotes = 10 },
            null,
            0,
            null,
            null);
        renderer.Load(model);

        var applyMethod = typeof(ResultScreenRenderer).GetMethod(
            "ApplyPanelTransparency", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var restoreMethod = typeof(ResultScreenRenderer).GetMethod(
            "RestorePanelTransparency", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Apply zero alpha
        applyMethod!.Invoke(renderer, new object[] { 0 });

        // Plate texture (FullCombo) should be at transparency 0
        Assert.True(pathToTexture.ContainsKey(TexturePath.ResultPlateFullCombo),
            $"Expected plate path not found. Actual paths: {string.Join(", ", pathToTexture.Keys)}");
        Assert.Equal(0, pathToTexture[TexturePath.ResultPlateFullCombo].Object.Transparency);

        restoreMethod!.Invoke(renderer, null);

        // Should be restored to 255
        Assert.Equal(255, pathToTexture[TexturePath.ResultPlateFullCombo].Object.Transparency);

        renderer.Dispose();
    }

    [Fact]
    public void RestorePanelTransparency_WithoutApply_ShouldNotThrow()
    {
        var resources = new Mock<IResourceManager>();
        var renderer = new ResultScreenRenderer(resources.Object, null, null, null);

        var restoreMethod = typeof(ResultScreenRenderer).GetMethod(
            "RestorePanelTransparency", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        var exception = CaptureException(() => restoreMethod!.Invoke(renderer, null));

        Assert.Null(exception);
    }

    // HPA-736: title/artist/playback rows each prefer their themed role face
    // only when the acquired font covers the whole string; measure, centering
    // and ink stay on the chosen face.

    private static Mock<IFont> FontCovering(Func<char, bool> supports)
    {
        var font = new Mock<IFont>();
        font.Setup(f => f.SupportsCharacter(It.IsAny<char>()))
            .Returns((char c) => supports(c));
        return font;
    }

    private static void InvokeDrawModelText(ResultScreenRenderer renderer, ResultScreenModel model)
    {
        var drawModelText = typeof(ResultScreenRenderer).GetMethod(
            "DrawModelText",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        drawModelText!.Invoke(renderer, new object?[] { null, model, 1.0f });
    }

    private static ResultScreenModel CreateMetadataModel(ResultSavePresentation? save = null)
    {
        var song = new SongListNode
        {
            Title = "Node Title",
            DatabaseSong = new SongEntity { Artist = "APEX" }
        };
        return ResultScreenModel.Create(
            new PerformanceSummary { PlaySpeedPercent = 75, PitchSemitones = 3 },
            song,
            0,
            null,
            null,
            save);
    }

    [Fact]
    public void DrawModelText_WhenRoleFontsCover_ShouldDrawRowsOnThemedFaces()
    {
        var resources = new Mock<IResourceManager>();
        var smallFont = new Mock<IFont>();
        var normalFont = FontCovering(_ => true);
        var titleFont = FontCovering(_ => true);
        var artistFont = FontCovering(_ => true);
        var playbackFont = FontCovering(_ => true);
        var renderer = new ResultScreenRenderer(
            resources.Object, smallFont.Object, normalFont.Object, null,
            titleFont: titleFont.Object,
            artistFont: artistFont.Object,
            playbackFont: playbackFont.Object);
        var model = CreateMetadataModel(
            new ResultSavePresentation(ResultSaveState.Failed, "database busy"));

        InvokeDrawModelText(renderer, model);

        // The title face is baked at its own size: scale 1.0 keeps the 4-arg
        // DrawString overload rather than the scaled 9-arg one.
        titleFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "Node Title",
            ResultScreenRenderer.ResolveTitlePosition(SkinTheme.Empty),
            ResultScreenRenderer.ResolveTitleColor(SkinTheme.Empty)),
            Times.Once);
        artistFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "APEX",
            ResultScreenRenderer.ResolveArtistPosition(SkinTheme.Empty),
            ResultScreenRenderer.ResolveArtistColor(SkinTheme.Empty)),
            Times.Once);
        // Every playback row — profile, score bucket, save status and the
        // wrapped guidance — takes the mono caption face.
        playbackFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), model.PlaybackProfileText,
            ResultScreenRenderer.ResolvePlaybackProfilePosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.ProfileColor),
            Times.Once);
        playbackFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), model.ScoreBucketText,
            ResultScreenRenderer.ResolvePlaybackScoreBucketPosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.ScoreBucketColor),
            Times.Once);
        playbackFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            $"{model.SaveStatusText} · database busy",
            ResultScreenRenderer.ResolvePlaybackSaveStatusPosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.FailedColor),
            Times.Once);
        playbackFont.Verify(x => x.DrawStringWrapped(
            It.IsAny<SpriteBatch>(), model.SaveGuidanceText,
            ResultScreenRenderer.ResolvePlaybackSaveGuidanceBounds(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.GuidanceColor,
            TextAlignment.Left),
            Times.Once);
        // The shared faces never drew a string a role face covered.
        normalFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "Node Title",
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            It.Is<string>(text => text == model.PlaybackProfileText
                || text == model.ScoreBucketText
                || text.StartsWith("SCORE SAVE", StringComparison.Ordinal)),
            It.IsAny<Vector2>(), It.IsAny<Color>()),
            Times.Never);
    }

    [Fact]
    public void DrawModelText_WhenTitleFontCannotCover_ShouldKeepSerifAtAuthoredScale()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.CurrentTheme).Returns(
            SkinTheme.Parse(new[] { "Result.FontNormalScale=75" }));
        var normalFont = FontCovering(_ => true);
        var titleFont = FontCovering(_ => false);
        var renderer = new ResultScreenRenderer(
            resources.Object, null, normalFont.Object, null,
            titleFont: titleFont.Object);
        var model = CreateMetadataModel();

        InvokeDrawModelText(renderer, model);

        // Fallback keeps the NX FontNormalScale shrink: 0.75 != 1.0 routes to
        // the scaled 9-arg DrawString overload.
        normalFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "Node Title",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            0f, Vector2.Zero, new Vector2(0.75f, 0.75f), SpriteEffects.None, 0f),
            Times.Once);
        titleFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), It.IsAny<string>(),
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        titleFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), It.IsAny<string>(),
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void DrawModelText_WhenPlaybackFontCannotCover_ShouldKeepSerifSmallFont()
    {
        var resources = new Mock<IResourceManager>();
        var smallFont = new Mock<IFont>();
        var playbackFont = FontCovering(_ => false);
        var renderer = new ResultScreenRenderer(
            resources.Object, smallFont.Object, null, null,
            playbackFont: playbackFont.Object);
        var model = CreateMetadataModel();

        InvokeDrawModelText(renderer, model);

        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), model.PlaybackProfileText,
            ResultScreenRenderer.ResolvePlaybackProfilePosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.ProfileColor),
            Times.Once);
        playbackFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), It.IsAny<string>(),
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        playbackFont.Verify(x => x.DrawStringWrapped(
            It.IsAny<SpriteBatch>(), It.IsAny<string>(),
            It.IsAny<Rectangle>(), It.IsAny<Color>(), It.IsAny<TextAlignment>()),
            Times.Never);
    }

    // HPA-736 merge review: the song-title family fonts may resolve to BIZ
    // UDPGothic, so "the serif" is no longer a coverage guarantee — the
    // explicit NotoSerifJP faces sit between the themed roles and the
    // family fonts for the title, artist and every playback row.

    [Fact]
    public void DrawModelText_WhenNoPreferredFaceCovers_ShouldRouteThroughSerifTier()
    {
        var resources = new Mock<IResourceManager>();
        var smallFont = FontCovering(_ => false);
        var normalFont = FontCovering(_ => false);
        var serifNormalFont = FontCovering(_ => true);
        var serifSmallFont = FontCovering(_ => true);
        var renderer = new ResultScreenRenderer(
            resources.Object, smallFont.Object, normalFont.Object, null,
            serifNormalFont: serifNormalFont.Object,
            serifSmallFont: serifSmallFont.Object);
        var model = CreateMetadataModel();

        InvokeDrawModelText(renderer, model);

        serifNormalFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "Node Title",
            ResultScreenRenderer.ResolveTitlePosition(SkinTheme.Empty),
            ResultScreenRenderer.ResolveTitleColor(SkinTheme.Empty)),
            Times.Once);
        serifSmallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "APEX",
            ResultScreenRenderer.ResolveArtistPosition(SkinTheme.Empty),
            ResultScreenRenderer.ResolveArtistColor(SkinTheme.Empty)),
            Times.Once);
        serifSmallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), model.PlaybackProfileText,
            ResultScreenRenderer.ResolvePlaybackProfilePosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.ProfileColor),
            Times.Once);
        // The family fonts never drew a string the serif tier took — without
        // the middle tier they would have rendered it unchecked.
        normalFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "Node Title",
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), model.PlaybackProfileText,
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
    }

    [Fact]
    public void DrawNxSongInfo_WhenNormalFontCannotCover_ShouldDrawOnSerifFaces()
    {
        // The bitmap song-info panel keeps NX's single family face per
        // string; a string it cannot cover moves to the explicit serif.
        var resources = new Mock<IResourceManager>();
        var normalFont = FontCovering(_ => false);
        var serifNormalFont = FontCovering(_ => true);
        var serifSmallFont = FontCovering(_ => true);
        var renderer = new ResultScreenRenderer(
            resources.Object, null, normalFont.Object, null,
            serifNormalFont: serifNormalFont.Object,
            serifSmallFont: serifSmallFont.Object);
        var model = CreateMetadataModel();

        var drawNxSongInfo = typeof(ResultScreenRenderer).GetMethod(
            "DrawNxSongInfo",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        drawNxSongInfo!.Invoke(renderer, new object?[] { null, model, 1.0f });

        // EdgeText.Draw emits the scaled 9-arg overload for the ring and fill.
        serifNormalFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "Node Title",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.AtLeastOnce);
        serifSmallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.AtLeastOnce);
        normalFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), It.IsAny<string>(),
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void DrawModelText_WhenSaveErrorHasUncoveredChar_ShouldPickSerifForWholeRow()
    {
        // The mono face covers ASCII + the middle dot but not CJK: the save
        // row's face is chosen from the UNTRUNCATED status+error probe, so an
        // error character the face lacks forces the serif even though the
        // profile and bucket rows still take the mono face.
        var resources = new Mock<IResourceManager>();
        var smallFont = new Mock<IFont>();
        smallFont.Setup(f => f.MeasureString(It.IsAny<string>()))
            .Returns((string text) => new Vector2(text.Length, 16));
        var playbackFont = FontCovering(c => c == '·' || c < 128);
        var renderer = new ResultScreenRenderer(
            resources.Object, smallFont.Object, null, null,
            playbackFont: playbackFont.Object);
        var model = CreateMetadataModel(
            new ResultSavePresentation(ResultSaveState.Failed, "disk 日 error"));

        InvokeDrawModelText(renderer, model);

        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            $"{model.SaveStatusText} · disk 日 error",
            ResultScreenRenderer.ResolvePlaybackSaveStatusPosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.FailedColor),
            Times.Once);
        // The covered profile row still takes the mono face.
        playbackFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), model.PlaybackProfileText,
            ResultScreenRenderer.ResolvePlaybackProfilePosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.ProfileColor),
            Times.Once);
        playbackFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            It.Is<string>(text => text.StartsWith("SCORE SAVE", StringComparison.Ordinal)),
            It.IsAny<Vector2>(), It.IsAny<Color>()),
            Times.Never);
    }

    // HPA-736 fix: measure, truncation and ink stay on the face each row
    // selected — the save error and hit-timing rows truncate against budgets
    // measured on the role face, and the guidance block picks its own face.

    [Fact]
    public void DrawModelText_WhenSaveErrorOverflows_ShouldTruncateOnRoleFace()
    {
        var resources = new Mock<IResourceManager>();
        var smallFont = new Mock<IFont>();
        // 80 chars trips FormatSaveErrorText's 64-char cap, leaving a
        // 67-char error the row cannot fit at the advance chosen below.
        var model = CreateMetadataModel(
            new ResultSavePresentation(ResultSaveState.Failed, new string('e', 80)));
        var statusPosition = ResultScreenRenderer.ResolvePlaybackSaveStatusPosition(SkinTheme.Empty);
        var backdropRight = ResultScreenRenderer.ResolvePlaybackBackdropBounds(
            SkinTheme.Empty, hasGuidance: true, 0f, model.PlateKind).Right;
        var rowBudget = backdropRight
            - ResultUILayout.PlaybackPresentation.BackdropPadding
            - statusPosition.X;
        // Advance picked so the capped error overruns the row while a
        // ~25-char prefix still fits — the binary search must find it.
        var advance = rowBudget / 50f;
        var playbackFont = FontCovering(_ => true);
        playbackFont.Setup(f => f.MeasureString(It.IsAny<string>()))
            .Returns((string text) => new Vector2(text.Length * advance, 16));
        var renderer = new ResultScreenRenderer(
            resources.Object, smallFont.Object, null, null,
            playbackFont: playbackFont.Object);

        InvokeDrawModelText(renderer, model);

        // The truncation binary search probed error candidates on the role
        // face (the status text and separator contain no lowercase 'e').
        playbackFont.Verify(f => f.MeasureString(
            It.Is<string>(text => text.Contains('e'))), Times.AtLeastOnce);
        var fullLength = model.SaveStatusText.Length + 3 + model.SaveErrorText.Length;
        playbackFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            It.Is<string>(text =>
                text.StartsWith($"{model.SaveStatusText} · ", StringComparison.Ordinal)
                && text.EndsWith("...", StringComparison.Ordinal)
                && text.Length < fullLength),
            ResultScreenRenderer.ResolvePlaybackSaveStatusPosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.FailedColor),
            Times.Once);
    }

    [Fact]
    public void DrawModelText_WhenUncoveredCharIsTruncatedAway_ShouldStillForceSerif()
    {
        // The save row's face is probed on the UNTRUNCATED status + error, so
        // an unsupported character past the truncation point still forces the
        // serif — and the serif, not the mono face, owns the row's measure
        // budget and ink.
        var resources = new Mock<IResourceManager>();
        var smallFont = new Mock<IFont>();
        var model = CreateMetadataModel(
            new ResultSavePresentation(ResultSaveState.Failed, new string('e', 40) + '日'));
        var statusPosition = ResultScreenRenderer.ResolvePlaybackSaveStatusPosition(SkinTheme.Empty);
        var backdropRight = ResultScreenRenderer.ResolvePlaybackBackdropBounds(
            SkinTheme.Empty, hasGuidance: true, 0f, model.PlateKind).Right;
        var rowBudget = backdropRight
            - ResultUILayout.PlaybackPresentation.BackdropPadding
            - statusPosition.X;
        // Advance picked so only ~a fifth of the 41-char error fits: the
        // trailing '日' is truncated away, yet it already decided the face.
        var advance = rowBudget / 45f;
        smallFont.Setup(f => f.MeasureString(It.IsAny<string>()))
            .Returns((string text) => new Vector2(text.Length * advance, 16));
        var playbackFont = FontCovering(c => c == '·' || c < 128);
        var renderer = new ResultScreenRenderer(
            resources.Object, smallFont.Object, null, null,
            playbackFont: playbackFont.Object);

        InvokeDrawModelText(renderer, model);

        // The truncation budget was measured on the selected serif face:
        // status text and separator subtracted with serif metrics, error
        // candidates probed against it.
        smallFont.Verify(f => f.MeasureString(model.SaveStatusText), Times.AtLeastOnce);
        smallFont.Verify(f => f.MeasureString(" · "), Times.AtLeastOnce);
        smallFont.Verify(f => f.MeasureString(
            It.Is<string>(text => text.Contains('e'))), Times.AtLeastOnce);
        // Ink: the drawn row is a truncated serif string — '日' never
        // survived, but the serif still owns the row.
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            It.Is<string>(text =>
                text.StartsWith($"{model.SaveStatusText} · ", StringComparison.Ordinal)
                && text.EndsWith("...", StringComparison.Ordinal)
                && !text.Contains('日')),
            ResultScreenRenderer.ResolvePlaybackSaveStatusPosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.FailedColor),
            Times.Once);
        playbackFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            It.Is<string>(text => text.StartsWith(model.SaveStatusText, StringComparison.Ordinal)),
            It.IsAny<Vector2>(), It.IsAny<Color>()),
            Times.Never);
    }

    [Fact]
    public void DrawModelText_WhenGuidanceUncovered_ShouldKeepSerifForGuidanceOnly()
    {
        // The mono face covers the status row but not 'P', which only the
        // guidance block (and the profile/bucket rows) contain: the save
        // row keeps the mono face while the wrapped guidance falls back.
        var resources = new Mock<IResourceManager>();
        var smallFont = new Mock<IFont>();
        var playbackFont = FontCovering(c => c != 'P');
        var renderer = new ResultScreenRenderer(
            resources.Object, smallFont.Object, null, null,
            playbackFont: playbackFont.Object);
        var model = CreateMetadataModel(
            new ResultSavePresentation(ResultSaveState.Failed, "io error"));

        InvokeDrawModelText(renderer, model);

        playbackFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            $"{model.SaveStatusText} · io error",
            ResultScreenRenderer.ResolvePlaybackSaveStatusPosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.FailedColor),
            Times.Once);
        smallFont.Verify(x => x.DrawStringWrapped(
            It.IsAny<SpriteBatch>(), model.SaveGuidanceText,
            ResultScreenRenderer.ResolvePlaybackSaveGuidanceBounds(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.GuidanceColor,
            TextAlignment.Left),
            Times.Once);
        playbackFont.Verify(x => x.DrawStringWrapped(
            It.IsAny<SpriteBatch>(), It.IsAny<string>(),
            It.IsAny<Rectangle>(), It.IsAny<Color>(), It.IsAny<TextAlignment>()),
            Times.Never);
    }

    [Fact]
    public void DrawModelText_WhenHitTimingShown_ShouldTruncateOnRoleFace()
    {
        var resources = new Mock<IResourceManager>();
        var smallFont = new Mock<IFont>();
        var model = ResultScreenModel.Create(
            new PerformanceSummary
            {
                PlaySpeedPercent = 75,
                PitchSemitones = 3,
                AverageHitTimingMs = 12,
                FastCount = 1,
                SlowCount = 7
            },
            null,
            0,
            null,
            null);
        Assert.NotEmpty(model.HitTimingText);
        Assert.Empty(model.SaveGuidanceText);
        var timingPosition = ResultScreenRenderer.ResolvePlaybackHitTimingPosition(SkinTheme.Empty);
        var backdropRight = ResultScreenRenderer.ResolvePlaybackBackdropBounds(
            SkinTheme.Empty, hasGuidance: false, 0f, model.PlateKind, hasHitTiming: true).Right;
        var timingBudget = backdropRight
            - ResultUILayout.PlaybackPresentation.BackdropPadding
            - timingPosition.X;
        // Advance picked so the ~38-char timing line overruns its budget
        // while a prefix still fits.
        var advance = timingBudget / 30f;
        var playbackFont = FontCovering(_ => true);
        playbackFont.Setup(f => f.MeasureString(It.IsAny<string>()))
            .Returns((string text) => new Vector2(text.Length * advance, 16));
        var renderer = new ResultScreenRenderer(
            resources.Object, smallFont.Object, null, null,
            playbackFont: playbackFont.Object);

        InvokeDrawModelText(renderer, model);

        playbackFont.Verify(f => f.MeasureString(
            It.Is<string>(text => text.StartsWith("TIMING:", StringComparison.Ordinal))),
            Times.AtLeastOnce);
        playbackFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            It.Is<string>(text =>
                text.StartsWith("TIMING:", StringComparison.Ordinal)
                && text.EndsWith("...", StringComparison.Ordinal)
                && text.Length < model.HitTimingText.Length),
            ResultScreenRenderer.ResolvePlaybackHitTimingPosition(SkinTheme.Empty),
            ResultUILayout.PlaybackPresentation.HitTimingColor),
            Times.Once);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(),
            It.Is<string>(text => text.StartsWith("TIMING:", StringComparison.Ordinal)),
            It.IsAny<Vector2>(), It.IsAny<Color>()),
            Times.Never);
    }

    // HPA-736 merge review round 6: centered song-info captions (title and
    // artist share the axis) compress horizontally inside the envelope
    // between the skill panel's value column — the PLAY value's right edge —
    // and the jacket panel's right edge, so a wider baked face can neither
    // overlap the PLAY value nor spill past the panel scrim. The fonts below
    // are the real built XNB assets so measure, centering and ink stay on
    // baked metrics.

    private const string CaptionWideTitle = "Somewhere Over the Rainbow 2026";
    private const string CaptionLongArtist =
        "An Exceptionally Long Artist Credit Line For Layout Tests";

    private static readonly SkinTheme CxNeonCaptionTheme = SkinTheme.Parse(new[]
    {
        "Result.ValueRightX=421",
        "Result.TitleCenterX=640",
        "Result.TitleY=566",
        "Result.ArtistCenterX=640",
        "Result.ArtistY=600",
        "Result.FontNormalScale=75"
    });

    private static Mock<IFont> BakedFont(string assetName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Content", assetName + ".xnb");
        var spriteFont = SpriteFontXnb.ReadSpriteFont(path);
        var metrics = SpriteFontXnb.ReadMetrics(path);
        var font = new Mock<IFont>();
        font.SetupGet(f => f.LineSpacing).Returns(spriteFont.LineSpacing);
        font.SetupGet(f => f.IsDefaultFontFallback).Returns(false);
        font.Setup(f => f.SupportsCharacter(It.IsAny<char>()))
            .Returns((char c) => metrics.Advances.ContainsKey(c));
        font.Setup(f => f.MeasureString(It.IsAny<string>()))
            .Returns((string text) => spriteFont.MeasureString(text));
        return font;
    }

    private static List<(string Text, Vector2 Position, Vector2? Scale)> DrawCalls(Mock<IFont> font)
    {
        var calls = new List<(string, Vector2, Vector2?)>();
        foreach (var invocation in font.Invocations)
        {
            if (invocation.Method.Name != nameof(IFont.DrawString))
                continue;
            calls.Add(((string)invocation.Arguments[1],
                (Vector2)invocation.Arguments[2],
                invocation.Arguments.Count == 9
                    ? (Vector2?)((Vector2)invocation.Arguments[6])
                    : null));
        }
        return calls;
    }

    private static ResultScreenModel CreateCaptionModel(string title, string artist)
    {
        var song = new SongListNode
        {
            Title = title,
            DatabaseSong = new SongEntity { Title = title, Artist = artist }
        };
        return ResultScreenModel.Create(
            new PerformanceSummary { PlayingSkill = 100.0, GameSkill = 50.0 },
            song, 0, null, null);
    }

    private static ResultScreenRenderer CreateCaptionRenderer(
        Mock<IResourceManager> resources,
        Mock<IFont> titleFont,
        Mock<IFont> artistFont,
        Mock<IFont> valueFont,
        Mock<IFont>? normalFont = null,
        Mock<IFont>? serifNormalFont = null)
    {
        return new ResultScreenRenderer(
            resources.Object, new Mock<IFont>().Object,
            normalFont?.Object ?? BakedFont("NotoSerifJP-24").Object, null,
            valueFont: valueFont.Object,
            titleFont: titleFont.Object,
            artistFont: artistFont.Object,
            serifNormalFont: serifNormalFont?.Object);
    }

    [Fact]
    public void DrawModelText_CenteredTitle_WhenWiderThanEnvelope_ShouldCompressHorizontallyAndClearPlayValue()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.CurrentTheme).Returns(CxNeonCaptionTheme);
        var titleFont = BakedFont("Orbitron-18");
        var artistFont = BakedFont("ShareTechMono-14");
        var valueFont = BakedFont("Orbitron-18");
        var renderer = CreateCaptionRenderer(resources, titleFont, artistFont, valueFont);
        var model = CreateCaptionModel(CaptionWideTitle, "APEX");

        InvokeDrawModelText(renderer, model);

        var envelope = ResultScreenRenderer.ResolveCenteredCaptionMaxWidth(
            CxNeonCaptionTheme, 640, 816);
        var nativeTitleWidth = titleFont.Object.MeasureString(model.Title).X;
        Assert.True(nativeTitleWidth > envelope,
            "test premise: the Orbitron-18 title must exceed the CX Neon envelope");

        var titleCall = DrawCalls(titleFont).Find(c => c.Text == model.Title);
        Assert.False(titleCall.Text == null, "title was not drawn on the title face");
        Assert.True(titleCall.Scale.HasValue, "compressed title must take the scaled draw");
        var scale = titleCall.Scale.Value;
        Assert.Equal(envelope / nativeTitleWidth, scale.X, 3);
        Assert.Equal(1f, scale.Y, 3); // X-only compression: Y stays native
        Assert.Equal(640f - envelope / 2f, titleCall.Position.X, 2);
        Assert.Equal(566f, titleCall.Position.Y, 2);

        // The PLAY value right-aligns to Result.ValueRightX=421; the
        // compressed caption's left edge must stay clear of it.
        var playCall = DrawCalls(valueFont).Find(c => c.Text == model.PlayingSkillText);
        Assert.False(playCall.Text == null, "PLAY value was not drawn");
        var playRight = playCall.Position.X
            + valueFont.Object.MeasureString(model.PlayingSkillText).X;
        Assert.True(titleCall.Position.X > playRight,
            $"title ink left {titleCall.Position.X} must clear PLAY value right edge {playRight}");
    }

    [Fact]
    public void DrawModelText_CenteredArtist_WhenWiderThanEnvelope_ShouldCompressHorizontallyOnly()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.CurrentTheme).Returns(CxNeonCaptionTheme);
        var titleFont = BakedFont("Orbitron-18");
        var artistFont = BakedFont("ShareTechMono-14");
        var valueFont = BakedFont("Orbitron-18");
        var renderer = CreateCaptionRenderer(resources, titleFont, artistFont, valueFont);
        var model = CreateCaptionModel("ABC", CaptionLongArtist);

        InvokeDrawModelText(renderer, model);

        var envelope = ResultScreenRenderer.ResolveCenteredCaptionMaxWidth(
            CxNeonCaptionTheme, 640, 816);
        var nativeArtistWidth = artistFont.Object.MeasureString(model.Artist).X;
        Assert.True(nativeArtistWidth > envelope,
            "test premise: the long artist credit must exceed the CX Neon envelope");

        var artistCall = DrawCalls(artistFont).Find(c => c.Text == model.Artist);
        Assert.False(artistCall.Text == null, "artist was not drawn on the artist face");
        Assert.True(artistCall.Scale.HasValue, "compressed artist must take the scaled draw");
        var scale = artistCall.Scale.Value;
        Assert.Equal(envelope / nativeArtistWidth, scale.X, 3);
        Assert.Equal(1f, scale.Y, 3);
        Assert.Equal(640f - envelope / 2f, artistCall.Position.X, 2);
        Assert.Equal(600f, artistCall.Position.Y, 2);
    }

    [Fact]
    public void DrawModelText_ShortCaptions_WhenTheyFit_ShouldDrawUncompressed()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.CurrentTheme).Returns(CxNeonCaptionTheme);
        var titleFont = BakedFont("Orbitron-18");
        var artistFont = BakedFont("ShareTechMono-14");
        var valueFont = BakedFont("Orbitron-18");
        var renderer = CreateCaptionRenderer(resources, titleFont, artistFont, valueFont);
        var model = CreateCaptionModel("ABC", "APEX");

        InvokeDrawModelText(renderer, model);

        // Fitting captions keep the plain 4-arg draw and centered position —
        // the envelope only engages when the measured width exceeds it.
        var titleCall = DrawCalls(titleFont).Find(c => c.Text == "ABC");
        Assert.False(titleCall.Text == null, "title was not drawn on the title face");
        Assert.False(titleCall.Scale.HasValue, "fitting title must keep the plain draw");
        var titleWidth = titleFont.Object.MeasureString("ABC").X;
        Assert.Equal(640f - titleWidth / 2f, titleCall.Position.X, 2);

        var artistCall = DrawCalls(artistFont).Find(c => c.Text == "APEX");
        Assert.False(artistCall.Text == null, "artist was not drawn on the artist face");
        Assert.False(artistCall.Scale.HasValue, "fitting artist must keep the plain draw");
        var artistWidth = artistFont.Object.MeasureString("APEX").X;
        Assert.Equal(640f - artistWidth / 2f, artistCall.Position.X, 2);
    }

    // HPA-736 round 7: the caption envelope trusted _jacketPanelTexture.Width,
    // but LoadTexture's decode failure returns a cached 1x1 texture — the
    // right edge collapsed to panelX+1 and every centered caption scaled to
    // zero width. The authored 349px panel width now bounds the envelope in
    // that case, and a degenerate custom axis falls back to an uncompressed
    // draw rather than invisible text.

    [Fact]
    public void DrawModelText_Caption_WhenJacketPanelIsFallbackTexture_ShouldUseAuthoredPanelWidth()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.CurrentTheme).Returns(CxNeonCaptionTheme);
        var titleFont = BakedFont("Orbitron-18");
        var artistFont = BakedFont("ShareTechMono-14");
        var valueFont = BakedFont("Orbitron-18");
        var renderer = CreateCaptionRenderer(resources, titleFont, artistFont, valueFont);
        var fallbackPanel = new Mock<ITexture>();
        fallbackPanel.SetupGet(t => t.Width).Returns(1);
        fallbackPanel.SetupGet(t => t.Height).Returns(1);
        ReflectionHelpers.SetPrivateField(renderer, "_jacketPanelTexture", fallbackPanel.Object);
        var model = CreateCaptionModel(CaptionWideTitle, "APEX");

        InvokeDrawModelText(renderer, model);

        // The authored 349px panel keeps the right edge at 816 → the same
        // 352px envelope the real CX Neon panel produces, not a collapse.
        var envelope = ResultScreenRenderer.ResolveCenteredCaptionMaxWidth(
            CxNeonCaptionTheme, 640, 816);
        var nativeTitleWidth = titleFont.Object.MeasureString(model.Title).X;
        var titleCall = DrawCalls(titleFont).Find(c => c.Text == model.Title);
        Assert.False(titleCall.Text == null, "title was not drawn on the title face");
        Assert.True(titleCall.Scale.HasValue,
            "a 1x1 fallback panel must not collapse the caption envelope");
        Assert.True(titleCall.Scale.Value.X > 0f, "compressed caption must stay drawable");
        Assert.Equal(envelope / nativeTitleWidth, titleCall.Scale.Value.X, 3);
        Assert.Equal(640f - envelope / 2f, titleCall.Position.X, 2);
    }

    [Fact]
    public void DrawModelText_Caption_WhenCenterAxisOutsideEnvelope_ShouldDrawUncompressed()
    {
        var degenerateTheme = SkinTheme.Parse(new[]
        {
            "Result.ValueRightX=421",
            "Result.TitleCenterX=300",
            "Result.TitleY=566",
            "Result.ArtistCenterX=300",
            "Result.ArtistY=600",
            "Result.FontNormalScale=75"
        });
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.CurrentTheme).Returns(degenerateTheme);
        var titleFont = BakedFont("Orbitron-18");
        var artistFont = BakedFont("ShareTechMono-14");
        var valueFont = BakedFont("Orbitron-18");
        var renderer = CreateCaptionRenderer(resources, titleFont, artistFont, valueFont);
        var model = CreateCaptionModel(CaptionWideTitle, CaptionLongArtist);

        InvokeDrawModelText(renderer, model);

        // Center axis left of the value column leaves no envelope: the
        // captions draw uncompressed on their axis — visible overflow beats
        // an invisible zero-width draw.
        var titleCall = DrawCalls(titleFont).Find(c => c.Text == model.Title);
        Assert.False(titleCall.Text == null, "title was not drawn on the title face");
        Assert.False(titleCall.Scale.HasValue,
            "a collapsed envelope must not compress the caption to zero width");
        var titleWidth = titleFont.Object.MeasureString(model.Title).X;
        Assert.Equal(300f - titleWidth / 2f, titleCall.Position.X, 2);

        var artistCall = DrawCalls(artistFont).Find(c => c.Text == model.Artist);
        Assert.False(artistCall.Text == null, "artist was not drawn on the artist face");
        Assert.False(artistCall.Scale.HasValue,
            "a collapsed envelope must not compress the artist to zero width");
        var artistWidth = artistFont.Object.MeasureString(model.Artist).X;
        Assert.Equal(300f - artistWidth / 2f, artistCall.Position.X, 2);
    }

    [Fact]
    public void DrawModelText_TitleOutsideDisplayFace_ShouldCompressOnCoveringFallback()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.CurrentTheme).Returns(CxNeonCaptionTheme);
        var titleFont = BakedFont("Orbitron-18");       // '·' is outside its cmap
        var normalFont = BakedFont("NotoSerifJP-24");   // covers the whole string
        var serifNormalFont = BakedFont("NotoSerifJP"); // distinct unchecked serif tier
        var artistFont = BakedFont("ShareTechMono-14");
        var valueFont = BakedFont("Orbitron-18");
        var renderer = CreateCaptionRenderer(
            resources, titleFont, artistFont, valueFont,
            normalFont: normalFont, serifNormalFont: serifNormalFont);
        var model = CreateCaptionModel(
            "CX export spike · *mix* éüß—’“”•…", "APEX");

        InvokeDrawModelText(renderer, model);

        var envelope = ResultScreenRenderer.ResolveCenteredCaptionMaxWidth(
            CxNeonCaptionTheme, 640, 816);
        // The covering family face draws at FontNormalScale, then the same
        // envelope compresses the scaled width.
        var measuredWidth = normalFont.Object.MeasureString(model.Title).X * 0.75f;
        Assert.True(measuredWidth > envelope,
            "test premise: the serif-measured title must exceed the envelope");

        var titleCall = DrawCalls(normalFont).Find(c => c.Text == model.Title);
        Assert.False(titleCall.Text == null,
            "uncovered title must draw on the covering family face");
        Assert.True(titleCall.Scale.HasValue, "compressed title must take the scaled draw");
        var scale = titleCall.Scale.Value;
        Assert.Equal(envelope / measuredWidth * 0.75f, scale.X, 3);
        Assert.Equal(0.75f, scale.Y, 3);
        Assert.Equal(640f - envelope / 2f, titleCall.Position.X, 2);
        Assert.DoesNotContain(DrawCalls(titleFont), c => c.Text == model.Title);
        Assert.DoesNotContain(DrawCalls(serifNormalFont), c => c.Text == model.Title);
    }

    [Fact]
    public void RoleFontResolvers_WithTheme_ShouldReturnConfiguredValues()
    {
        var theme = SkinTheme.Parse(new[]
        {
            "Result.TitleFontFamily=Orbitron",
            "Result.TitleFontSize=18",
            "Result.ArtistFontFamily=ShareTechMono",
            "Result.ArtistFontSize=14",
            "Result.PlaybackFontFamily=ShareTechMono",
            "Result.PlaybackFontSize=14"
        });

        Assert.Equal("Orbitron", ResultScreenRenderer.ResolveTitleFontFamily(theme));
        Assert.Equal(18, ResultScreenRenderer.ResolveTitleFontSize(theme));
        Assert.Equal("ShareTechMono", ResultScreenRenderer.ResolveArtistFontFamily(theme));
        Assert.Equal(14, ResultScreenRenderer.ResolveArtistFontSize(theme));
        Assert.Equal("ShareTechMono", ResultScreenRenderer.ResolvePlaybackFontFamily(theme));
        Assert.Equal(14, ResultScreenRenderer.ResolvePlaybackFontSize(theme));
    }

    [Fact]
    public void RoleFontResolvers_WithEmptyTheme_ShouldDisableRolesAndKeepNxDefaults()
    {
        Assert.Equal(string.Empty, ResultScreenRenderer.ResolveTitleFontFamily(SkinTheme.Empty));
        Assert.Equal(ResultUILayout.Fonts.Normal, ResultScreenRenderer.ResolveTitleFontSize(SkinTheme.Empty));
        Assert.Equal(string.Empty, ResultScreenRenderer.ResolveArtistFontFamily(SkinTheme.Empty));
        Assert.Equal(ResultUILayout.Fonts.Small, ResultScreenRenderer.ResolveArtistFontSize(SkinTheme.Empty));
        Assert.Equal(string.Empty, ResultScreenRenderer.ResolvePlaybackFontFamily(SkinTheme.Empty));
        Assert.Equal(ResultUILayout.Fonts.Small, ResultScreenRenderer.ResolvePlaybackFontSize(SkinTheme.Empty));
    }

    private static Exception? CaptureException(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}
