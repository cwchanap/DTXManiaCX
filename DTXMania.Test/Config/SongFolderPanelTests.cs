#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Config;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
namespace DTXMania.Test.Config;

[Trait("Category", "Unit")]
public sealed class SongFolderPanelTests
{
    [Fact]
    public void Activate_ShouldCopyConfiguredRootsIntoAnIsolatedDraft()
    {
        using var root = TemporaryDirectory.Create();
        var configuredRoots = new List<string> { root.Path };
        var panel = CreatePanel(configuredRoots);

        panel.Activate();
        configuredRoots[0] = "changed-after-activation";

        Assert.Equal(new[] { root.Path }, panel.DraftRoots);
        Assert.DoesNotContain(typeof(SongFolderPanel).GetFields(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic),
            field => typeof(IConfigManager).IsAssignableFrom(field.FieldType));
    }

    [Fact]
    public void AddFolder_WhenPickerSelectsValidFolder_ShouldAppendItToDraft()
    {
        using var first = TemporaryDirectory.Create();
        using var second = TemporaryDirectory.Create();
        var picker = new QueuedFolderPicker(FolderPickerResult.Selected(second.Path));
        var panel = CreatePanel(new[] { first.Path }, picker);
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        DrainPicker(panel);

        Assert.Equal(new[] { first.Path, second.Path }, panel.DraftRoots);
        Assert.Equal(first.Path, picker.InitialDirectories.Single());
        Assert.True(panel.IsActive);
    }

    [Fact]
    public void Remove_WhenOnlyOneDraftRootRemains_ShouldKeepTheRequiredRoot()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path });
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 1);

        Assert.Equal(new[] { root.Path }, panel.DraftRoots);
        Assert.True(panel.IsActive);
        Assert.False(string.IsNullOrWhiteSpace(panel.StatusMessage));
    }

    [Fact]
    public void MoveActions_ShouldReorderTheSelectedDraftRoot()
    {
        using var first = TemporaryDirectory.Create();
        using var second = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { first.Path, second.Path });
        panel.Activate();

        Press(panel, Keys.Down);
        Press(panel, Keys.Enter); // select the second root
        ActivateActionFromCurrent(panel, pressesToAction: 3); // Move Up
        Assert.Equal(new[] { second.Path, first.Path }, panel.DraftRoots);

        Press(panel, Keys.Down); // Move Down
        Press(panel, Keys.Enter);
        Assert.Equal(new[] { first.Path, second.Path }, panel.DraftRoots);
    }

    [Fact]
    public void Remove_WhenMiddleRootSelectedWithEnter_ShouldRemoveThatRootAfterNavigatingPastLaterRoots()
    {
        using var first = TemporaryDirectory.Create();
        using var second = TemporaryDirectory.Create();
        using var third = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { first.Path, second.Path, third.Path });
        panel.Activate();

        Press(panel, Keys.Down);
        Press(panel, Keys.Enter); // select the second root
        // Walking down to Remove crosses the third root; that must not retarget it.
        ActivateActionFromCurrent(panel, pressesToAction: 3);

        Assert.Equal(new[] { first.Path, third.Path }, panel.DraftRoots);
        Assert.True(panel.IsActive);
    }

    [Fact]
    public void Remove_WhenFirstRootIsDefaultSelection_ShouldRemoveFirstRoot()
    {
        using var first = TemporaryDirectory.Create();
        using var second = TemporaryDirectory.Create();
        using var third = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { first.Path, second.Path, third.Path });
        panel.Activate();

        ActivateAction(panel, rootCount: 3, actionOffset: 1);

        Assert.Equal(new[] { second.Path, third.Path }, panel.DraftRoots);
    }

    [Fact]
    public void Draw_WhenRootsShareALongPrefix_ShouldFitEachRowAndKeepFolderNamesVisible()
    {
        var sharedPrefix = Path.Combine(Path.GetTempPath(), new string('p', 90), "nested", "run");
        var firstRoot = Path.Combine(sharedPrefix, "SongsA");
        var secondRoot = Path.Combine(sharedPrefix, "SongsB");
        var panel = CreatePanel(new[] { firstRoot, secondRoot });
        panel.Activate();

        var font = new Mock<IFont>();
        font.Setup(value => value.MeasureString(It.IsAny<string>()))
            .Returns<string>(value => new Vector2(value.Length * 8f, 27f));
        font.SetupGet(value => value.LineSpacing).Returns(27f);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);

            var labels = font.Invocations
                .Where(invocation => invocation.Method.Name == nameof(IFont.DrawString))
                .Select(invocation => (string)invocation.Arguments[1])
                .ToArray();
            var firstLabel = Assert.Single(labels, label => label.StartsWith("1. ", StringComparison.Ordinal));
            var secondLabel = Assert.Single(labels, label => label.StartsWith("2. ", StringComparison.Ordinal));

            // Rows span 720px with a 36px text indent and 16px right inset.
            Assert.All(new[] { firstLabel, secondLabel }, label => Assert.True(
                label.Length * 8f <= 688f, $"Root label overflows its row: {label}"));
            Assert.EndsWith(Path.DirectorySeparatorChar + "SongsA", firstLabel, StringComparison.Ordinal);
            Assert.EndsWith(Path.DirectorySeparatorChar + "SongsB", secondLabel, StringComparison.Ordinal);
            Assert.Contains("...", firstLabel, StringComparison.Ordinal);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void Draw_ShouldLabelRootTargetedActionsWithTheSelectedRootNumber()
    {
        using var first = TemporaryDirectory.Create();
        using var second = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { first.Path, second.Path });
        panel.Activate();
        Press(panel, Keys.Down);
        Press(panel, Keys.Enter); // select the second root

        var font = new Mock<IFont>();
        font.Setup(value => value.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);

            var labels = font.Invocations
                .Where(invocation => invocation.Method.Name == nameof(IFont.DrawString))
                .Select(invocation => (string)invocation.Arguments[1])
                .ToArray();
            Assert.Contains("Remove (#2)", labels);
            Assert.Contains("Move Up (#2)", labels);
            Assert.Contains("Move Down (#2)", labels);
            Assert.Contains("Add Folder", labels);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    // HPA-736: panel text prefers the stage's themed body face per string and
    // keeps the NotoSerifJP pair as the per-string fallback.

    private static Mock<IFont> PanelFontCovering(bool covers)
    {
        var font = new Mock<IFont>();
        font.Setup(value => value.SupportsCharacter(It.IsAny<char>())).Returns(covers);
        font.Setup(value => value.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
        font.SetupGet(value => value.LineSpacing).Returns(27f);
        return font;
    }

    [Fact]
    public void Draw_WhenPreferredFontCovers_ShouldDrawOnPreferredFont()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path });
        panel.Activate();

        var preferred = PanelFontCovering(covers: true);
        var fallback = PanelFontCovering(covers: true);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, preferred.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720,
                fallbackFont: fallback.Object);

            preferred.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.AtLeastOnce);
            fallback.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void Draw_WhenPreferredFontCannotCover_ShouldDrawOnFallbackFont()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path });
        panel.Activate();

        // The preferred face lacks every glyph the rows need (e.g. a folder
        // path outside its cmap): the whole panel moves to the serif pair.
        var preferred = PanelFontCovering(covers: false);
        var fallback = PanelFontCovering(covers: true);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, preferred.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720,
                fallbackFont: fallback.Object);

            fallback.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.AtLeastOnce);
            preferred.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void Draw_WhenOnlyBoldFallbackSurvives_ShouldFloorPanelTextOnIt()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path });
        panel.Activate();

        // The regular serif failed to acquire but the bold one survived:
        // plain rows must still move off the non-covering preferred face —
        // the fallback is a chain, same as the parent stage's policy.
        var preferred = PanelFontCovering(covers: false);
        var fallbackBold = PanelFontCovering(covers: true);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, preferred.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720,
                fallbackBoldFont: fallbackBold.Object);

            fallbackBold.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.AtLeastOnce);
            preferred.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void Draw_WhenOnlyRegularFallbackSurvives_ShouldFloorBoldTextOnIt()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path });
        panel.Activate();

        // The bold serif failed to acquire: the title (bold slot) must still
        // move off the non-covering preferred face onto the regular serif.
        var preferred = PanelFontCovering(covers: false);
        var boldPreferred = PanelFontCovering(covers: false);
        var fallback = PanelFontCovering(covers: true);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, preferred.Object, boldFont: boldPreferred.Object,
                whitePixel: null, virtualWidth: 1280, virtualHeight: 720,
                fallbackFont: fallback.Object);

            fallback.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.AtLeastOnce);
            preferred.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
            boldPreferred.Verify(value => value.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void MoveSelectedRoot_WhenAvailabilityWarningsChangeOrder_ShouldRefreshCachedStatusAndSeverity()
    {
        var firstMissingPath = Path.Combine(Path.GetTempPath(),
            $"dtxmania-panel-first-missing-{Guid.NewGuid():N}");
        var secondMissingPath = Path.Combine(Path.GetTempPath(),
            $"dtxmania-panel-second-missing-{Guid.NewGuid():N}");
        var panel = CreatePanel(new[] { firstMissingPath, secondMissingPath });
        panel.Activate();

        Assert.Contains(firstMissingPath, panel.StatusMessage);

        Press(panel, Keys.Down);
        Press(panel, Keys.Enter); // select the second root
        ActivateActionFromCurrent(panel, pressesToAction: 3); // Move Up

        Assert.Equal(new[] { secondMissingPath, firstMissingPath }, panel.DraftRoots);
        var statusMessage = Assert.IsType<string>(panel.StatusMessage);
        Assert.Contains(secondMissingPath, statusMessage);

        var font = new Mock<IFont>();
        font.Setup(value => value.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);

            font.Verify(value => value.DrawString(
                    spriteBatch,
                    statusMessage,
                    It.IsAny<Vector2>(),
                    It.Is<Color>(color => color == new Color(255, 196, 96))),
                Times.Once);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void CancelAction_ShouldDiscardDraftWithoutApplying()
    {
        using var first = TemporaryDirectory.Create();
        using var second = TemporaryDirectory.Create();
        var picker = new QueuedFolderPicker(FolderPickerResult.Selected(second.Path));
        var applyCalls = 0;
        var panel = CreatePanel(
            new[] { first.Path },
            picker,
            _ =>
            {
                applyCalls++;
                return ApplyResult(SongFolderApplyStatus.Updated, new[] { first.Path, second.Path });
            });
        var closed = false;
        panel.Closed += (_, _) => closed = true;
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        DrainPicker(panel);
        ActivateActionFromCurrent(panel, pressesToAction: 6);

        Assert.True(closed);
        Assert.False(panel.IsActive);
        Assert.Equal(0, applyCalls);

        panel.Activate();
        Assert.Equal(new[] { first.Path }, panel.DraftRoots);
    }

    [Fact]
    public void BackKey_ShouldDiscardDraftWithoutApplying()
    {
        using var root = TemporaryDirectory.Create();
        var applyCalls = 0;
        var panel = CreatePanel(
            new[] { root.Path },
            apply: _ =>
            {
                applyCalls++;
                return ApplyResult(SongFolderApplyStatus.Updated, new[] { root.Path });
            });
        panel.Activate();

        Press(panel, Keys.Escape);

        Assert.False(panel.IsActive);
        Assert.Equal(0, applyCalls);
    }

    [Fact]
    public void AddFolder_WhenSelectedFolderDuplicatesDraft_ShouldKeepPanelOpenWithStructuralError()
    {
        using var root = TemporaryDirectory.Create();
        var picker = new QueuedFolderPicker(FolderPickerResult.Selected(root.Path));
        var panel = CreatePanel(new[] { root.Path }, picker);
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        DrainPicker(panel);

        Assert.Equal(new[] { root.Path }, panel.DraftRoots);
        Assert.True(panel.IsActive);
        Assert.False(string.IsNullOrWhiteSpace(panel.StatusMessage));
    }

    [Fact]
    public void AddFolder_WhenSelectedFolderOverlapsDraft_ShouldKeepPanelOpenWithStructuralError()
    {
        using var parent = TemporaryDirectory.Create();
        var childPath = Path.Combine(parent.Path, "child");
        Directory.CreateDirectory(childPath);
        var picker = new QueuedFolderPicker(FolderPickerResult.Selected(childPath));
        var panel = CreatePanel(new[] { parent.Path }, picker);
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        DrainPicker(panel);

        Assert.Equal(new[] { parent.Path }, panel.DraftRoots);
        Assert.True(panel.IsActive);
        Assert.False(string.IsNullOrWhiteSpace(panel.StatusMessage));
    }

    [Fact]
    public void Apply_WhenOnlyAvailabilityWarningsExist_ShouldDelegateAndClose()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), $"dtxmania-missing-{Guid.NewGuid():N}");
        var capturedRoots = Array.Empty<string>();
        var panel = CreatePanel(
            new[] { missingPath },
            apply: roots =>
            {
                capturedRoots = roots.ToArray();
                return ApplyResult(SongFolderApplyStatus.Updated, roots);
            });
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 4);

        Assert.Equal(new[] { Path.GetFullPath(missingPath) }, capturedRoots);
        Assert.False(panel.IsActive);
    }

    [Fact]
    public void Draw_WhenAvailabilityChangesAfterActivation_ShouldUseCachedWarningAcrossRepeatedFrames()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), $"dtxmania-panel-cache-{Guid.NewGuid():N}");
        var panel = CreatePanel(new[] { missingPath });
        panel.Activate();
        var statusMessage = Assert.IsType<string>(panel.StatusMessage);
        var font = new Mock<IFont>();
        font.Setup(value => value.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            // The panel already captured the missing-root warning. If Draw validates again,
            // this newly created directory changes that warning into a non-warning frame.
            Directory.CreateDirectory(missingPath);

            panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);
            panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);

            font.Verify(value => value.DrawString(
                    spriteBatch,
                    statusMessage,
                    It.IsAny<Vector2>(),
                    It.Is<Color>(color => color == new Color(255, 196, 96))),
                Times.Exactly(2));
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
            if (Directory.Exists(missingPath))
                Directory.Delete(missingPath, recursive: true);
        }
    }

    [Fact]
    public void Draw_WhenWarningExceedsStatusWidth_ShouldWrapAndEllipsizeSecondLine()
    {
        var missingPath = Path.Combine(
            Path.GetTempPath(),
            $"dtxmania-panel-long-root-{Guid.NewGuid():N}",
            new string('r', 120));
        var panel = CreatePanel(new[] { missingPath });
        panel.Activate();

        var font = new Mock<IFont>();
        font.Setup(value => value.MeasureString(It.IsAny<string>()))
            .Returns<string>(value => new Vector2(value.Length * 8f, 27f));
        font.SetupGet(value => value.LineSpacing).Returns(27f);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);

            var drawCalls = font.Invocations
                .Where(invocation => invocation.Method.Name == nameof(IFont.DrawString))
                .Select(invocation => (
                    Text: (string)invocation.Arguments[1],
                    Position: (Vector2)invocation.Arguments[2],
                    Color: (Color)invocation.Arguments[3]))
                .ToArray();

            var statusColor = new Color(255, 196, 96);
            var statusLines = drawCalls.Where(call => call.Color == statusColor).ToArray();
            Assert.Equal(2, statusLines.Length);
            Assert.EndsWith("...", statusLines[1].Text, StringComparison.Ordinal);
            Assert.All(statusLines, line => Assert.True(
                font.Object.MeasureString(line.Text).X <= 720f,
                $"Status line exceeds the panel width: {line.Text}"));

            var instruction = Assert.Single(drawCalls, call =>
                call.Text == "UP/DOWN: Navigate | ENTER: Select | ESC: Cancel");
            var statusBottom = statusLines.Max(line =>
                line.Position.Y + font.Object.MeasureString(line.Text).Y);
            Assert.True(statusBottom <= instruction.Position.Y,
                $"Status block bottom ({statusBottom}) must not overlap instruction top ({instruction.Position.Y})");
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void Draw_WhenStatusMessageIsSingleOverwideToken_ShouldTruncateFirstLineToFit()
    {
        using var root = TemporaryDirectory.Create();
        // An exception message that is a single unbroken token longer than the status area
        // exercises the first-token truncation path (no spaces to wrap on).
        var overwideToken = new string('x', 200);
        var panel = CreatePanel(
            new[] { root.Path },
            apply: _ => throw new InvalidOperationException(overwideToken));
        panel.Activate();
        ActivateAction(panel, rootCount: 1, actionOffset: 4);

        Assert.Equal(overwideToken, panel.StatusMessage);

        var font = new Mock<IFont>();
        font.Setup(value => value.MeasureString(It.IsAny<string>()))
            .Returns<string>(value => new Vector2(value.Length * 8f, 27f));
        font.SetupGet(value => value.LineSpacing).Returns(27f);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);

            var drawCalls = font.Invocations
                .Where(invocation => invocation.Method.Name == nameof(IFont.DrawString))
                .Select(invocation => (
                    Text: (string)invocation.Arguments[1],
                    Position: (Vector2)invocation.Arguments[2],
                    Color: (Color)invocation.Arguments[3]))
                .ToArray();

            // Apply persistence failures render as error text, not a warning.
            var errorColor = new Color(255, 96, 96);
            var statusLines = drawCalls.Where(call => call.Color == errorColor).ToArray();

            var statusLine = Assert.Single(statusLines);
            Assert.True(font.Object.MeasureString(statusLine.Text).X <= 720f,
                $"Status line exceeds the panel width: {statusLine.Text}");
            // The unbroken token must be ellipsized, not drawn verbatim.
            Assert.NotEqual(overwideToken, statusLine.Text);
            Assert.True(statusLine.Text.Length < overwideToken.Length,
                "Single overwide token should be truncated, not drawn in full.");
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void Draw_WhenInaccessibleRootWarningHasLongPath_ShouldKeepReasonVisibleOnFirstLine()
    {
        using var root = TemporaryDirectory.Create();
        // Mirrors the SongRootPolicy Inaccessible warning shape with a long unbroken
        // root path. The path token is wide enough to force a second rendered line,
        // which SongFolderPanel ellipsizes. The classified reason must stay on line 1
        // so the user can still see *why* the root is inaccessible. The status is
        // driven through the apply-throw path (error color); the wrap/ellipsization
        // logic under test is color-agnostic, so this exercises the same rendering
        // as a real inaccessible-root warning.
        var longPath = "/Songs/" + new string('r', 120);
        var statusMessage =
            $"Cannot read configured song root (permission denied): {longPath}";
        var panel = CreatePanel(
            new[] { root.Path },
            apply: _ => throw new InvalidOperationException(statusMessage));
        panel.Activate();
        ActivateAction(panel, rootCount: 1, actionOffset: 4);

        Assert.Equal(statusMessage, panel.StatusMessage);

        var font = new Mock<IFont>();
        font.Setup(value => value.MeasureString(It.IsAny<string>()))
            .Returns<string>(value => new Vector2(value.Length * 8f, 27f));
        font.SetupGet(value => value.LineSpacing).Returns(27f);
        var spriteBatch = CreateUninitializedSpriteBatch();

        try
        {
            panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);

            var drawCalls = font.Invocations
                .Where(invocation => invocation.Method.Name == nameof(IFont.DrawString))
                .Select(invocation => (
                    Text: (string)invocation.Arguments[1],
                    Position: (Vector2)invocation.Arguments[2],
                    Color: (Color)invocation.Arguments[3]))
                .ToArray();

            var errorColor = new Color(255, 96, 96);
            var statusLines = drawCalls.Where(call => call.Color == errorColor).ToArray();
            Assert.Equal(2, statusLines.Length);
            Assert.All(statusLines, line => Assert.True(
                font.Object.MeasureString(line.Text).X <= 720f,
                $"Status line exceeds the panel width: {line.Text}"));

            // The classified reason must survive on the first rendered line.
            Assert.Contains("permission denied", statusLines[0].Text, StringComparison.Ordinal);
            // The long path spills onto the second line and is ellipsized, never
            // drawn verbatim, so it cannot crowd out the reason.
            Assert.EndsWith("...", statusLines[1].Text, StringComparison.Ordinal);
            Assert.DoesNotContain(longPath, statusLines[1].Text, StringComparison.Ordinal);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void AddFolder_WhenPickerIsCancelled_ShouldLeaveDraftAndPanelUnchanged()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path }, new QueuedFolderPicker(FolderPickerResult.Cancelled()));
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        DrainPicker(panel);

        Assert.Equal(new[] { root.Path }, panel.DraftRoots);
        Assert.True(panel.IsActive);
        Assert.True(string.IsNullOrWhiteSpace(panel.StatusMessage));
    }

    [Theory]
    [InlineData(FolderPickerStatus.Unavailable)]
    [InlineData(FolderPickerStatus.Failed)]
    public void AddFolder_WhenPickerCannotProvideAFolder_ShouldKeepPanelOpen(FolderPickerStatus status)
    {
        using var root = TemporaryDirectory.Create();
        var picker = new QueuedFolderPicker(new FolderPickerResult(status, message: "picker failure"));
        var panel = CreatePanel(new[] { root.Path }, picker);
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        DrainPicker(panel);

        Assert.Equal(new[] { root.Path }, panel.DraftRoots);
        Assert.True(panel.IsActive);
        Assert.Contains("picker failure", panel.StatusMessage);
    }

    [Fact]
    public async Task AddFolder_WhenAnOldPickerCompletesAfterReactivation_ShouldIgnoreItsResult()
    {
        using var root = TemporaryDirectory.Create();
        using var staleSelection = TemporaryDirectory.Create();
        var picker = new DelayedFolderPicker();
        var panel = CreatePanel(new[] { root.Path }, picker);
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        panel.Deactivate();
        panel.Activate();

        picker.Completion.TrySetResult(FolderPickerResult.Selected(staleSelection.Path));
        await WaitForPendingPickerCompletionAsync(panel);
        DrainPicker(panel);

        Assert.Equal(new[] { root.Path }, panel.DraftRoots);
        Assert.True(panel.IsActive);
    }

    [Fact]
    public async Task AddFolder_WhenPickerRestartsAfterCloseAndReopen_ShouldApplyOnlyTheNewPick()
    {
        using var root = TemporaryDirectory.Create();
        using var staleFolder = TemporaryDirectory.Create();
        using var freshFolder = TemporaryDirectory.Create();
        var picker = new SequentialDelayedFolderPicker();
        var panel = CreatePanel(new[] { root.Path }, picker);
        panel.Activate();

        // First pick, then close (cancel) and reopen the panel within the same
        // activation; the second pick must be the only one that can apply.
        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        var firstCancellation = GetPrivateField<CancellationTokenSource>(panel, "_pickerCancellation");
        // Worker execution does not follow scheduling order: wait for the first
        // invocation to be captured before close/reopen, and again before the
        // second completion, so invocation index always matches scheduling order.
        Assert.True(
            SpinWait.SpinUntil(
                () => picker.InvocationCount >= 1,
                TimeSpan.FromSeconds(5)),
            "the first picker invocation never started");
        panel.Deactivate();
        panel.Activate();
        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        var secondCancellation = GetPrivateField<CancellationTokenSource>(panel, "_pickerCancellation");

        Assert.NotSame(firstCancellation, secondCancellation);
        Assert.True(
            SpinWait.SpinUntil(
                () => picker.InvocationCount >= 2,
                TimeSpan.FromSeconds(5)),
            "the second picker invocation never started");

        picker.Complete(0, FolderPickerResult.Selected(staleFolder.Path));
        picker.Complete(1, FolderPickerResult.Selected(freshFolder.Path));
        await WaitForPendingPickerCompletionAsync(panel, expectedQueueCount: 2);
        DrainPicker(panel);

        Assert.Equal(new[] { root.Path, freshFolder.Path }, panel.DraftRoots);
        Assert.True(panel.IsActive);
        Assert.Null(GetPrivateField<CancellationTokenSource>(panel, "_pickerCancellation"));

        // Both picker CTS are disposed on the completed path.
        Assert.True(IsDisposed(firstCancellation!));
        Assert.True(IsDisposed(secondCancellation!));
    }

    [Fact]
    public async Task AddFolder_WhenScopeRetiresBeforeCompletion_ShouldDisposePickerCtsViaDrop()
    {
        using var root = TemporaryDirectory.Create();
        using var selectedFolder = TemporaryDirectory.Create();
        var picker = new DelayedFolderPicker();
        var panel = CreatePanel(new[] { root.Path }, picker);
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        var cancellation = GetPrivateField<CancellationTokenSource>(panel, "_pickerCancellation");
        var scope = GetPanelScope(panel);

        // The stage deactivates before the pick completes: the queued/late result
        // drops and the owned CTS must still be disposed exactly once.
        scope.Retire();
        picker.Completion.TrySetResult(FolderPickerResult.Selected(selectedFolder.Path));

        var disposed = SpinWait.SpinUntil(
            () => IsDisposed(cancellation!),
            TimeSpan.FromSeconds(5));
        Assert.True(disposed, "the dropped picker CTS was not disposed");
        Assert.True(panel.IsActive);
        Assert.Equal(new[] { root.Path }, panel.DraftRoots);

        await Task.Yield();
        DrainPicker(panel);
        Assert.Equal(new[] { root.Path }, panel.DraftRoots);
    }

    [Fact]
    public void Apply_WhenUpdated_ShouldRaiseSavedBeforeClosed()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(
            new[] { root.Path },
            apply: roots => ApplyResult(SongFolderApplyStatus.Updated, roots));
        var events = new List<string>();
        panel.Saved += (_, _) => events.Add("Saved");
        panel.Closed += (_, _) => events.Add("Closed");
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 4);

        Assert.Equal(new[] { "Saved", "Closed" }, events);
        Assert.False(panel.IsActive);
    }

    [Fact]
    public void Apply_WhenUpdated_ShouldUseTheSavedRootsWhenReopened()
    {
        using var first = TemporaryDirectory.Create();
        using var second = TemporaryDirectory.Create();
        var picker = new QueuedFolderPicker(FolderPickerResult.Selected(second.Path));
        var panel = CreatePanel(
            new[] { first.Path },
            picker,
            roots => ApplyResult(SongFolderApplyStatus.Updated, roots));
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        DrainPicker(panel);
        ActivateActionFromCurrent(panel, pressesToAction: 5);

        panel.Activate();

        Assert.Equal(new[] { first.Path, second.Path }, panel.DraftRoots);
    }

    [Fact]
    public void NavigateLongDraft_ShouldScrollAndKeepActionsReachable()
    {
        var roots = Enumerable.Range(0, 7)
            .Select(_ => TemporaryDirectory.Create())
            .ToArray();
        try
        {
            var applyCalls = 0;
            var panel = CreatePanel(
                roots.Select(root => root.Path).ToArray(),
                apply: draft =>
                {
                    applyCalls++;
                    return new SongFolderApplyResult(
                        SongFolderApplyStatus.Busy,
                        draft,
                        new[] { new SongRootDiagnostic(string.Empty, "busy", IsWarning: false) });
                });
            panel.Activate();

            Assert.Equal(0, panel.FirstVisibleRowIndex);
            Assert.True(panel.TotalRowCount > panel.VisibleRowCapacity);

            for (var index = 0; index < roots.Length + 4; index++)
                Press(panel, Keys.Down);

            Assert.Equal(roots.Length + 4, panel.SelectedRowIndex); // Apply
            Assert.True(panel.FirstVisibleRowIndex > 0);
            Assert.InRange(panel.SelectedRowIndex,
                panel.FirstVisibleRowIndex,
                panel.FirstVisibleRowIndex + panel.VisibleRowCapacity - 1);

            Press(panel, Keys.Enter);
            Assert.Equal(1, applyCalls);
            Assert.True(panel.IsActive);

            Press(panel, Keys.Down);
            Assert.Equal(roots.Length + 5, panel.SelectedRowIndex); // Cancel
            Assert.InRange(panel.SelectedRowIndex,
                panel.FirstVisibleRowIndex,
                panel.FirstVisibleRowIndex + panel.VisibleRowCapacity - 1);

            Press(panel, Keys.Enter);
            Assert.False(panel.IsActive);
        }
        finally
        {
            foreach (var root in roots)
                root.Dispose();
        }
    }

    [Fact]
    public void Apply_WhenUnchanged_ShouldCloseSilently()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(
            new[] { root.Path },
            apply: roots => ApplyResult(SongFolderApplyStatus.Unchanged, roots));
        var saved = false;
        var closed = false;
        panel.Saved += (_, _) => saved = true;
        panel.Closed += (_, _) => closed = true;
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 4);

        Assert.False(saved);
        Assert.True(closed);
        Assert.False(panel.IsActive);
    }

    [Fact]
    public void Apply_WhenConfigOwnedDelegateReportsFailure_ShouldKeepPanelOpen()
    {
        using var root = TemporaryDirectory.Create();
        // SongFolderApplyStatus is internal, so it cannot be exposed on a public
        // Theory parameter. The loop preserves per-status diagnostic clarity via
        // explicit assertion messages instead.
        var failureStatuses = new[]
        {
            SongFolderApplyStatus.Busy,
            SongFolderApplyStatus.ValidationFailed,
            SongFolderApplyStatus.PersistenceFailed,
        };
        foreach (var status in failureStatuses)
        {
            var panel = CreatePanel(
                new[] { root.Path },
                apply: roots => new SongFolderApplyResult(
                    status,
                    roots,
                    new[] { new SongRootDiagnostic(root.Path, "apply failed", IsWarning: false) }));
            panel.Activate();

            ActivateAction(panel, rootCount: 1, actionOffset: 4);

            Assert.True(panel.IsActive,
                $"Status {status} should keep the panel open.");
            Assert.True(panel.StatusMessage.Contains("apply failed", StringComparison.Ordinal),
                $"Status {status} should surface the diagnostic message.");
        }
    }

    [Fact]
    public void Apply_WhenStarted_ShouldCommitRootsRaiseSavedBeforeClosedAndClosePanel()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(
            new[] { root.Path },
            apply: roots => ApplyResult(SongFolderApplyStatus.Started, roots));
        var events = new List<string>();
        panel.Saved += (_, _) => events.Add("Saved");
        panel.Closed += (_, _) => events.Add("Closed");
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 4);

        Assert.Equal(SongFolderApplyStatus.Started, panel.LastApplyStatus);
        Assert.Equal(new[] { "Saved", "Closed" }, events);
        Assert.False(panel.IsActive);
    }

    [Fact]
    public async Task AddFolder_WhenPickerReturnsNull_ShouldReportFailureWithoutCrashing()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path }, new NullFolderPicker());
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        await WaitForPendingPickerCompletionAsync(panel);
        DrainPicker(panel);

        Assert.True(panel.IsActive);
        Assert.Contains("returned no result", panel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AddFolder_WhenPickerThrowsUnexpectedException_ShouldReportFailure()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path }, new ThrowingFolderPicker());
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        await WaitForPendingPickerCompletionAsync(panel);
        DrainPicker(panel);

        Assert.True(panel.IsActive);
        Assert.Contains("picker blew up", panel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void AddFolder_WhenPickerReportsAnUnknownStatus_ShouldReportUnknownResult()
    {
        using var root = TemporaryDirectory.Create();
        var unknown = new FolderPickerResult((FolderPickerStatus)999);
        var panel = CreatePanel(new[] { root.Path }, new QueuedFolderPicker(unknown));
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        DrainPicker(panel);

        Assert.True(panel.IsActive);
        Assert.Contains("unknown result", panel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_WhenConfigDelegateThrows_ShouldKeepPanelOpenWithPersistenceFailureStatus()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(
            new[] { root.Path },
            apply: _ => throw new InvalidOperationException("apply blew up"));
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 4);

        Assert.True(panel.IsActive);
        Assert.Equal(SongFolderApplyStatus.PersistenceFailed, panel.LastApplyStatus);
        Assert.Contains("apply blew up", panel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_WhenConfigDelegateReportsUnknownStatus_ShouldKeepPanelOpenWithGenericMessage()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(
            new[] { root.Path },
            apply: roots => new SongFolderApplyResult(
                (SongFolderApplyStatus)999,
                roots,
                Array.Empty<SongRootDiagnostic>()));
        panel.Activate();

        ActivateAction(panel, rootCount: 1, actionOffset: 4);

        Assert.True(panel.IsActive);
        Assert.Contains("Could not save song folders.", panel.StatusMessage, StringComparison.Ordinal);
    }

    private static SongFolderPanel CreatePanel(
        IReadOnlyList<string> configuredRoots,
        IFolderPickerService? picker = null,
        Func<IReadOnlyList<string>, SongFolderApplyResult>? apply = null)
    {
        // HPA-799: the panel completes pending folder picks through the parent
        // stage's background-work scope instead of owning a queue.
        return new SongFolderPanel(
            configuredRoots,
            picker ?? new QueuedFolderPicker(),
            new SongRootPolicy(SongRootPolicy.CreateComparer(ignoreCase: false)),
            apply ?? (roots => ApplyResult(SongFolderApplyStatus.Updated, roots)),
            new StageBackgroundWorkScope());
    }

    private static SongFolderApplyResult ApplyResult(
        SongFolderApplyStatus status,
        IReadOnlyList<string> roots)
    {
        return new SongFolderApplyResult(status, roots, Array.Empty<SongRootDiagnostic>());
    }

    private static void ActivateAction(SongFolderPanel panel, int rootCount, int actionOffset)
    {
        for (var index = 0; index < rootCount + actionOffset; index++)
            Press(panel, Keys.Down);

        Press(panel, Keys.Enter);
    }

    private static void ActivateActionFromCurrent(SongFolderPanel panel, int pressesToAction)
    {
        for (var index = 0; index < pressesToAction; index++)
            Press(panel, Keys.Down);

        Press(panel, Keys.Enter);
    }

    private static StageBackgroundWorkScope GetPanelScope(SongFolderPanel panel) =>
        GetPrivateField<StageBackgroundWorkScope>(panel, "_backgroundWork");

    /// <summary>
    /// Drains the panel's parent scope until the pending pick settles: the pick
    /// runs on the scope's worker, so every completion (matched or stale) settles
    /// the captured CTS by nulling or disposing it.
    /// </summary>
    private static void DrainPicker(SongFolderPanel panel)
    {
        var scope = GetPanelScope(panel);
        var settled = SpinWait.SpinUntil(
            () =>
            {
                scope.Drain();
                var cancellation = GetPrivateField<CancellationTokenSource?>(panel, "_pickerCancellation");
                return cancellation == null || IsDisposed(cancellation);
            },
            TimeSpan.FromSeconds(5));
        Assert.True(settled, "the pending folder pick did not settle");
        scope.Drain();
    }

    private static int PendingPickerCompletionCount(SongFolderPanel panel)
    {
        var scope = GetPanelScope(panel);
        var queue = typeof(StageBackgroundWorkScope)
            .GetField("_queue", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.GetValue(scope) as System.Collections.ICollection;
        return queue?.Count ?? 0;
    }

    private static bool IsDisposed(CancellationTokenSource cancellation)
    {
        try
        {
            _ = cancellation.Token;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    private static async Task WaitForPendingPickerCompletionAsync(
        SongFolderPanel panel,
        int expectedQueueCount = 1,
        int timeoutMs = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (PendingPickerCompletionCount(panel) < expectedQueueCount)
        {
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException(
                    "A picker completion was not enqueued within the timeout.");
            await Task.Yield();
        }
    }

    private static void Press(SongFolderPanel panel, Keys key) =>
        panel.Update(0, new KeyboardState(key), new KeyboardState());

    private sealed class QueuedFolderPicker : IFolderPickerService
    {
        private readonly Queue<FolderPickerResult> _results;

        public QueuedFolderPicker(params FolderPickerResult[] results)
        {
            _results = new Queue<FolderPickerResult>(results);
        }

        public List<string?> InitialDirectories { get; } = new();

        public Task<FolderPickerResult> PickFolderAsync(
            string? initialDirectory,
            CancellationToken cancellationToken)
        {
            InitialDirectories.Add(initialDirectory);
            return Task.FromResult(_results.Count > 0
                ? _results.Dequeue()
                : FolderPickerResult.Cancelled());
        }
    }

    private sealed class DelayedFolderPicker : IFolderPickerService
    {
        public TaskCompletionSource<FolderPickerResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CallCount { get; private set; }

        public Task<FolderPickerResult> PickFolderAsync(
            string? initialDirectory,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Completion.Task;
        }
    }

    private sealed class SequentialDelayedFolderPicker : IFolderPickerService
    {
        private readonly object _gate = new();
        private readonly List<TaskCompletionSource<FolderPickerResult>> _completions = new();

        /// <summary>How many invocations have been captured (workers may race).</summary>
        public int InvocationCount
        {
            get
            {
                lock (_gate)
                {
                    return _completions.Count;
                }
            }
        }

        /// <summary>
        /// Completes the invocation captured at <paramref name="index"/>
        /// (capture order), not whichever worker happens to arrive first.
        /// </summary>
        public void Complete(int index, FolderPickerResult result)
        {
            TaskCompletionSource<FolderPickerResult> completion;
            lock (_gate)
            {
                completion = _completions[index];
            }

            completion.TrySetResult(result);
        }

        public Task<FolderPickerResult> PickFolderAsync(
            string? initialDirectory,
            CancellationToken cancellationToken)
        {
            var completion = new TaskCompletionSource<FolderPickerResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                _completions.Add(completion);
            }

            return completion.Task;
        }
    }

    private sealed class NullFolderPicker : IFolderPickerService
    {
        public Task<FolderPickerResult> PickFolderAsync(
            string? initialDirectory,
            CancellationToken cancellationToken) =>
            Task.FromResult<FolderPickerResult>(null!);
    }

    private sealed class ThrowingFolderPicker : IFolderPickerService
    {
        public Task<FolderPickerResult> PickFolderAsync(
            string? initialDirectory,
            CancellationToken cancellationToken) =>
            Task.FromException<FolderPickerResult>(new InvalidOperationException("picker blew up"));
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        private TemporaryDirectory(string path)
        {
            Path = path;
        }

        public string Path { get; }

        public static TemporaryDirectory Create()
        {
            var path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"dtxmania-song-folder-panel-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return new TemporaryDirectory(path);
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }

    [Fact]
    public void Constructor_WhenConfiguredRootsIsNull_ShouldThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => CreatePanel(null!));
    }

    [Fact]
    public void Constructor_WhenFolderPickerIsNull_ShouldThrowArgumentNullException()
    {
        using var root = TemporaryDirectory.Create();
        Assert.Throws<ArgumentNullException>(() => new SongFolderPanel(
            new[] { root.Path },
            folderPicker: null!,
            new SongRootPolicy(SongRootPolicy.CreateComparer(false)),
            _ => ApplyResult(SongFolderApplyStatus.Updated, _),
            new StageBackgroundWorkScope()));
    }

    [Fact]
    public void Constructor_WhenRootPolicyIsNull_ShouldThrowArgumentNullException()
    {
        using var root = TemporaryDirectory.Create();
        Assert.Throws<ArgumentNullException>(() => new SongFolderPanel(
            new[] { root.Path },
            new Mock<IFolderPickerService>().Object,
            rootPolicy: null!,
            _ => ApplyResult(SongFolderApplyStatus.Updated, _),
            new StageBackgroundWorkScope()));
    }

    [Fact]
    public void Constructor_WhenApplyDelegateIsNull_ShouldThrowArgumentNullException()
    {
        using var root = TemporaryDirectory.Create();
        Assert.Throws<ArgumentNullException>(() => new SongFolderPanel(
            new[] { root.Path },
            new Mock<IFolderPickerService>().Object,
            new SongRootPolicy(SongRootPolicy.CreateComparer(false)),
            apply: null!,
            new StageBackgroundWorkScope()));
    }

    [Fact]
    public void Constructor_WhenBackgroundWorkScopeIsNull_ShouldThrowArgumentNullException()
    {
        using var root = TemporaryDirectory.Create();
        Assert.Throws<ArgumentNullException>(() => new SongFolderPanel(
            new[] { root.Path },
            new Mock<IFolderPickerService>().Object,
            new SongRootPolicy(SongRootPolicy.CreateComparer(false)),
            _ => ApplyResult(SongFolderApplyStatus.Updated, _),
            backgroundWork: null!));
    }

    [Fact]
    public void Constructor_WhenConfiguredRootsIsEmpty_ShouldThrowArgumentException()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            CreatePanel(Array.Empty<string>()));
        Assert.Contains("At least one configured song folder", exception.Message);
    }

    [Fact]
    public void Deactivate_WhenPanelIsNotActive_ShouldBeANoOp()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path });

        panel.Deactivate();

        Assert.False(panel.IsActive);
    }

    [Fact]
    public void Update_WhenNotActive_ShouldIgnoreKeysWithoutNavigating()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path });

        // Pressing keys while inactive must not navigate or activate rows.
        // Picker completions are drained by the parent scope, not by panel.Update.
        panel.Update(0, new KeyboardState(Keys.Down), new KeyboardState());

        Assert.False(panel.IsActive);
        Assert.Equal(0, panel.SelectedRowIndex);
    }

    [Fact]
    public void Draw_WhenNotActive_ShouldBeANoOp()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path });
        var font = new Mock<IFont>();
        font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
        var spriteBatch = CreateUninitializedSpriteBatch();
        try
        {
            panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);

            font.Verify(f => f.DrawString(
                It.IsAny<SpriteBatch>(),
                It.IsAny<string>(),
                It.IsAny<Vector2>(),
                It.IsAny<Color>()), Times.Never);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void Draw_WhenSpriteBatchIsNull_ShouldBeANoOpEvenWhenActive()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path });
        panel.Activate();

        panel.Draw(spriteBatch: null, font: null, boldFont: null, whitePixel: null,
            virtualWidth: 1280, virtualHeight: 720);

        Assert.True(panel.IsActive);
    }

    [Fact]
    public void BackKey_WhenBackKeyIsPressed_ShouldClosePanel()
    {
        using var root = TemporaryDirectory.Create();
        var applyCalls = 0;
        var panel = CreatePanel(
            new[] { root.Path },
            apply: _ =>
            {
                applyCalls++;
                return ApplyResult(SongFolderApplyStatus.Updated, _);
            });
        panel.Activate();

        Press(panel, Keys.Back);

        Assert.False(panel.IsActive);
        Assert.Equal(0, applyCalls);
    }

    [Fact]
    public void ActivateSelectedRow_WhenARootRowIsSelected_ShouldUpdateSelectedRootIndexOnly()
    {
        using var first = TemporaryDirectory.Create();
        using var second = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { first.Path, second.Path });
        panel.Activate();

        // Select the second root row (index 1) and press Enter. Activating a root
        // row only records the selected root index; it must not close the panel.
        Press(panel, Keys.Down);
        Press(panel, Keys.Enter);

        Assert.True(panel.IsActive);
        Assert.Equal(1, panel.SelectedRowIndex);
    }

    [Fact]
    public void MoveSelectedRoot_WhenMovingFirstRootUp_ShouldRemainInPlace()
    {
        using var first = TemporaryDirectory.Create();
        using var second = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { first.Path, second.Path });
        panel.Activate();

        // The first root (index 0) is selected by default; Move Up is row 2 + 2.
        ActivateActionFromCurrent(panel, pressesToAction: 4);

        Assert.Equal(new[] { first.Path, second.Path }, panel.DraftRoots);
        Assert.True(panel.IsActive);
    }

    [Fact]
    public void MoveSelectedRoot_WhenMovingLastRootDown_ShouldRemainInPlace()
    {
        using var first = TemporaryDirectory.Create();
        using var second = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { first.Path, second.Path });
        panel.Activate();

        // Select the second root (index 1), then navigate to Move Down (action
        // index 3 -> row index 2 + 3 = 5, so 4 Down presses from index 1).
        Press(panel, Keys.Down);
        Press(panel, Keys.Enter);
        ActivateActionFromCurrent(panel, pressesToAction: 4);

        Assert.Equal(new[] { first.Path, second.Path }, panel.DraftRoots);
        Assert.True(panel.IsActive);
    }

    [Fact]
    public void RemoveSelectedRoot_WhenSelectedRootIndexExceedsBounds_ShouldClampToRemoveLast()
    {
        using var first = TemporaryDirectory.Create();
        using var second = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { first.Path, second.Path });
        panel.Activate();

        // Force the selected root index beyond the draft count via reflection so
        // RemoveSelectedRoot exercises its Math.Clamp guard.
        SetPrivateField(panel, "_selectedRootIndex", 99);
        // Select the Remove action row (action offset 1 from root count 2 -> 3 downs).
        ActivateAction(panel, rootCount: 2, actionOffset: 1);

        Assert.Equal(new[] { first.Path }, panel.DraftRoots);
        Assert.True(panel.IsActive);
    }

    [Fact]
    public void BeginFolderPicker_WhenAlreadyPending_ShouldIgnoreSecondRequest()
    {
        using var root = TemporaryDirectory.Create();
        var picker = new DelayedFolderPicker();
        var panel = CreatePanel(new[] { root.Path }, picker);
        panel.Activate();

        // Start the first picker (the pick itself runs on the scope worker).
        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        Assert.True(SpinWait.SpinUntil(() => picker.CallCount == 1, TimeSpan.FromSeconds(5)),
            "the first pick was not started");
        var firstCancellation = GetPrivateField<CancellationTokenSource>(panel, "_pickerCancellation");
        Assert.NotNull(firstCancellation);

        // A second activation of Add Folder while the first is pending must not
        // replace the active cancellation or start a new picker.
        ActivateActionFromCurrent(panel, pressesToAction: 0);
        var secondCancellation = GetPrivateField<CancellationTokenSource>(panel, "_pickerCancellation");

        Assert.Same(firstCancellation, secondCancellation);
        Assert.Equal(1, picker.CallCount);

        // Clean up the pending picker.
        picker.Completion.TrySetResult(FolderPickerResult.Cancelled());
    }

    [Fact]
    public void Draw_WhenViewportScrollsDown_ShouldRenderMoreAboveIndicator()
    {
        var roots = Enumerable.Range(0, 7)
            .Select(_ => TemporaryDirectory.Create())
            .ToArray();
        try
        {
            var panel = CreatePanel(roots.Select(r => r.Path).ToArray());
            panel.Activate();
            // Scroll past the viewport capacity (9 rows) so the first visible row
            // advances and the "More above" indicator is rendered.
            for (var i = 0; i < panel.VisibleRowCapacity; i++)
                Press(panel, Keys.Down);
            Assert.True(panel.FirstVisibleRowIndex > 0);

            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
            var spriteBatch = CreateUninitializedSpriteBatch();
            try
            {
                panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                    virtualWidth: 1280, virtualHeight: 720);

                font.Verify(f => f.DrawString(
                    It.IsAny<SpriteBatch>(),
                    It.Is<string>(s => s.Contains("More above", StringComparison.Ordinal)),
                    It.IsAny<Vector2>(),
                    It.IsAny<Color>()), Times.Once);
            }
            finally
            {
                GC.SuppressFinalize(spriteBatch);
            }
        }
        finally
        {
            foreach (var r in roots)
                r.Dispose();
        }
    }

    [Fact]
    public void Draw_WhenViewportCannotShowAllRows_ShouldRenderMoreBelowIndicator()
    {
        var roots = Enumerable.Range(0, 7)
            .Select(_ => TemporaryDirectory.Create())
            .ToArray();
        try
        {
            var panel = CreatePanel(roots.Select(r => r.Path).ToArray());
            panel.Activate();
            // Stay at the top so rows below the viewport exist.
            Assert.Equal(0, panel.FirstVisibleRowIndex);
            Assert.True(panel.TotalRowCount > panel.VisibleRowCapacity);

            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
            var spriteBatch = CreateUninitializedSpriteBatch();
            try
            {
                panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                    virtualWidth: 1280, virtualHeight: 720);

                font.Verify(f => f.DrawString(
                    It.IsAny<SpriteBatch>(),
                    It.Is<string>(s => s.Contains("More below", StringComparison.Ordinal)),
                    It.IsAny<Vector2>(),
                    It.IsAny<Color>()), Times.Once);
            }
            finally
            {
                GC.SuppressFinalize(spriteBatch);
            }
        }
        finally
        {
            foreach (var r in roots)
                r.Dispose();
        }
    }

    [Fact]
    public void Draw_WhenStatusIsAnError_ShouldUseErrorColor()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(
            new[] { root.Path },
            apply: _ => throw new InvalidOperationException("apply blew up"));
        panel.Activate();
        // Trigger an apply that throws -> PersistenceFailed with an error (not warning).
        ActivateAction(panel, rootCount: 1, actionOffset: 4);
        Assert.True(panel.IsActive);
        Assert.Contains("apply blew up", panel.StatusMessage, StringComparison.Ordinal);

        var font = new Mock<IFont>();
        font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
        var spriteBatch = CreateUninitializedSpriteBatch();
        try
        {
            panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);

            font.Verify(f => f.DrawString(
                It.IsAny<SpriteBatch>(),
                It.Is<string>(s => s.Contains("apply blew up", StringComparison.Ordinal)),
                It.IsAny<Vector2>(),
                It.Is<Color>(c => c == new Color(255, 96, 96))), Times.Once);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    [Fact]
    public void Draw_WhenFolderPickerIsPending_ShouldRenderWaitingInstruction()
    {
        using var root = TemporaryDirectory.Create();
        var picker = new DelayedFolderPicker();
        var panel = CreatePanel(new[] { root.Path }, picker);
        panel.Activate();
        ActivateAction(panel, rootCount: 1, actionOffset: 0);
        Assert.NotNull(GetPrivateField<CancellationTokenSource>(panel, "_pickerCancellation"));

        var font = new Mock<IFont>();
        font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
        var spriteBatch = CreateUninitializedSpriteBatch();
        try
        {
            panel.Draw(spriteBatch, font.Object, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);

            font.Verify(f => f.DrawString(
                It.IsAny<SpriteBatch>(),
                It.Is<string>(s => s.Contains("Waiting for folder picker", StringComparison.Ordinal)),
                It.IsAny<Vector2>(),
                It.IsAny<Color>()), Times.Once);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
            picker.Completion.TrySetResult(FolderPickerResult.Cancelled());
        }
    }

    [Fact]
    public void Draw_WithNullFont_ShouldNotThrow()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path });
        panel.Activate();
        var spriteBatch = CreateUninitializedSpriteBatch();
        try
        {
            // A null font must not crash the draw path.
            panel.Draw(spriteBatch, font: null, boldFont: null, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
        Assert.True(panel.IsActive);
    }

    [Fact]
    public void Draw_WithBoldFont_ShouldUseBoldFontForSelectedRow()
    {
        using var root = TemporaryDirectory.Create();
        var panel = CreatePanel(new[] { root.Path });
        panel.Activate();
        var font = new Mock<IFont>();
        font.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
        var boldFont = new Mock<IFont>();
        boldFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(Vector2.One);
        var spriteBatch = CreateUninitializedSpriteBatch();
        try
        {
            panel.Draw(spriteBatch, font.Object, boldFont.Object, whitePixel: null,
                virtualWidth: 1280, virtualHeight: 720);

            // The selected row (index 0, a root) should use the bold font.
            boldFont.Verify(f => f.DrawString(
                It.IsAny<SpriteBatch>(),
                It.Is<string>(s => s.Contains("1.", StringComparison.Ordinal)),
                It.IsAny<Vector2>(),
                It.IsAny<Color>()), Times.Once);
        }
        finally
        {
            GC.SuppressFinalize(spriteBatch);
        }
    }

    #region Helpers

    private static void SetPrivateField(object target, string name, object? value) =>
        typeof(SongFolderPanel)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(target, value);

    private static T GetPrivateField<T>(object target, string name) =>
        (T)typeof(SongFolderPanel)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(target)!;

    #endregion
}
