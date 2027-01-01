#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Test.Helpers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage;

/// <summary>
/// The Latest songs tab's library request on each visit and the NX tab name
/// (DTXCX-85 spec sections 2 and 5).
/// </summary>
[Trait("Category", "Unit")]
public sealed class SongSelectionStageOnlineTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "DTXManiaCX_Tests", "SongSelectionStageOnlineTests", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = new();

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            try { disposable.Dispose(); } catch { /* best effort */ }
        }

        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    [Fact]
    public async Task Activate_ShouldRequestTheListEveryVisitAndShareARunningRequest()
    {
        var first = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = new Queue<TaskCompletionSource<HttpResponseMessage>>(new[] { first, second });
        var handler = new FakeHttpHandler
        {
            Respond = (_, _, _) => queue.Dequeue().Task
        };
        var online = new OnlineLibrary(
            new OnlineLibraryClient(new HttpClient(handler)),
            () => "http://library.test",
            Path.Combine(_root, "previews"));
        _disposables.Add(online);
        var stage = CreateHeadlessStage(online);

        stage.Activate();
        Assert.True(SpinWait.SpinUntil(() => handler.RequestCount >= 1, TimeSpan.FromSeconds(5)));
        var firstTask = GetPrivateField<Task?>(online, "_listRequest");
        Assert.NotNull(firstTask);
        Assert.False(firstTask!.IsCompleted);

        // A visit while the request still runs shares it instead of sending another.
        stage.Deactivate();
        stage.Activate();
        Assert.Equal(1, handler.RequestCount);

        first.SetResult(JsonResponse("{\"songs\":[]}"));
        await firstTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(online.Current);
        stage.Deactivate();

        // The next visit asks again.
        stage.Activate();
        Assert.True(SpinWait.SpinUntil(() => handler.RequestCount >= 2, TimeSpan.FromSeconds(5)));
        var secondTask = GetPrivateField<Task?>(online, "_listRequest");
        Assert.NotNull(secondTask);
        second.SetResult(JsonResponse("{\"songs\":[]}"));
        await secondTask!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(online.Current);
        stage.Deactivate();
        stage.Dispose();
    }

    [Fact]
    public void DrawTabBar_OnTheTextStrip_ShouldShowLatestOnlyWhileTheTabIsThere()
    {
        var (stage, tabs) = SongSelectionStageTestFactory.CreateStageWithTabs();
        var drawn = new List<string>();
        var font = new Mock<IFont>();
        font.Setup(x => x.MeasureString(It.IsAny<string>())).Returns(new Vector2(40f, 16f));
        font.Setup(x => x.DrawString(
                It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>()))
            .Callback<SpriteBatch, string, Vector2, Color>((_, text, _, _) => drawn.Add(text));
        SetPrivateField(stage, "_font", font.Object);
        SetPrivateField(stage, "_spriteBatch", (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)));

        InvokePrivateMethod(stage, "DrawTabBar", (SpriteBatch)null!);
        Assert.DoesNotContain("Latest", drawn);
        Assert.Equal(6, drawn.Count);

        drawn.Clear();
        tabs.SetLatestSongsAvailable(true);
        InvokePrivateMethod(stage, "DrawTabBar", (SpriteBatch)null!);
        Assert.Equal("Latest", drawn[^1]);
        Assert.Equal(7, drawn.Count);
    }


    [Fact]
    public void Activate_ShouldGiveTheOnlineLibraryToTheRowListAndBigPicture()
    {
        var handler = new FakeHttpHandler
        {
            Respond = (_, _, _) => Task.FromResult(JsonResponse("{\"songs\":[]}"))
        };
        var online = new OnlineLibrary(
            new OnlineLibraryClient(new HttpClient(handler)),
            () => "http://library.test",
            Path.Combine(_root, "previews"));
        _disposables.Add(online);
        var stage = CreateHeadlessStage(online);

        stage.Activate();
        Assert.Same(online, GetPrivateField<SongListDisplay>(stage, "_songListDisplay")!.OnlineLibrary);
        Assert.Same(online, GetPrivateField<PreviewImagePanel>(stage, "_previewImagePanel")!.OnlineLibrary);
        stage.Deactivate();
        stage.Dispose();
    }

    private SongSelectionStage CreateHeadlessStage(OnlineLibrary online)
    {
        var library = new SongLibrary(new SongDatabase(Path.Combine(_root, $"{Guid.NewGuid():N}.db")));
        _disposables.Add(library);
        var resources = new Mock<IResourceManager>();
        var config = new Mock<IConfigManager>();
        config.SetupGet(c => c.Config).Returns(new ConfigData());
        var game = new Mock<IStageGame>();
        game.Setup(g => g.InputManager).Returns(new FakeInputManager());
        game.Setup(g => g.ConfigManager).Returns(config.Object);
        game.Setup(g => g.ResourceManager).Returns(resources.Object);
        game.Setup(g => g.SongLibrary).Returns(library);
        game.Setup(g => g.OnlineLibrary).Returns(online);
        game.Setup(g => g.LoggerFactory).Returns(NullLoggerFactory.Instance);
        game.Setup(g => g.CanPerformStageTransition()).Returns(true);
        game.Setup(g => g.MapMouseToVirtual(It.IsAny<Point>())).Returns<Point>(point => point);

        var stage = new HeadlessStage(game.Object);
        stage.StageManager = new Mock<IStageManager>().Object;
        SetPrivateField(stage, "_resourceManager", resources.Object);
        return stage;
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class HeadlessStage : SongSelectionStage
    {
        public HeadlessStage(IStageGame game)
            : base(game, createPreviewInstance: null, mouseStateProvider: () => new Microsoft.Xna.Framework.Input.MouseState())
        {
        }

        protected override void InitializeGraphicsResources()
        {
        }

        protected override void InitializeStageRenderTargets()
        {
        }
    }
}
