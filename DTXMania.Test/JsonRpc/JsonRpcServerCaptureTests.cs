using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.JsonRpc;
using DTXMania.Test.TestData;
using Moq;

namespace DTXMania.Test.JsonRpc;

[Trait("Category", "Unit")]
public sealed class JsonRpcServerCaptureTests
{
    [Fact]
    public async Task HandleStartCapture_ShouldReturnSessionMetadata()
    {
        var gameApi = CreateGameApi();
        gameApi
            .Setup(api => api.StartCaptureAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CaptureStartCommandResult(
                true,
                null,
                "Capturing",
                0,
                "/render/capture.mp4"));
        var server = new JsonRpcServer(gameApi.Object);

        var response = await ReflectionHelpers.InvokePrivateMethodAsync<JsonRpcResponse>(
            server,
            "HandleStartCapture",
            new JsonRpcRequest { Id = 11, Method = "startCapture" });

        Assert.Null(response!.Error);
        Assert.Equal(11, response.Id);
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(response.Result));
        var result = document.RootElement;
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal("Capturing", result.GetProperty("state").GetString());
        Assert.Equal(0, result.GetProperty("capturedFrameCount").GetInt64());
        Assert.Equal("/render/capture.mp4", result.GetProperty("outputPath").GetString());
    }

    [Fact]
    public async Task HandleStopCapture_ShouldReturnPublishedPathAndFrameCount()
    {
        var gameApi = CreateGameApi();
        gameApi
            .Setup(api => api.StopCaptureAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CaptureStopCommandResult(
                true,
                null,
                "/render/final.mp4",
                1234,
                "Done"));
        var server = new JsonRpcServer(gameApi.Object);

        var response = await ReflectionHelpers.InvokePrivateMethodAsync<JsonRpcResponse>(
            server,
            "HandleStopCapture",
            new JsonRpcRequest { Id = 12, Method = "stopCapture" });

        Assert.Null(response!.Error);
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(response.Result));
        var result = document.RootElement;
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal("/render/final.mp4", result.GetProperty("outputPath").GetString());
        Assert.Equal(1234, result.GetProperty("frameCount").GetInt64());
        Assert.Equal("Done", result.GetProperty("state").GetString());
    }

    [Fact]
    public async Task HandleStopCapture_WhenGameIsNotRunning_ShouldReturnGameNotRunning()
    {
        var gameApi = CreateGameApi();
        gameApi.Setup(api => api.IsRunning).Returns(false);
        var server = new JsonRpcServer(gameApi.Object);

        var response = await ReflectionHelpers.InvokePrivateMethodAsync<JsonRpcResponse>(
            server,
            "HandleStopCapture",
            new JsonRpcRequest { Id = 13, Method = "stopCapture" });

        Assert.Equal(JsonRpcErrorCodes.GameNotRunning, response!.Error!.Code);
        gameApi.Verify(api => api.StopCaptureAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static Mock<IGameApi> CreateGameApi()
    {
        var gameApi = new Mock<IGameApi>();
        gameApi.Setup(api => api.IsRunning).Returns(true);
        return gameApi;
    }
}
