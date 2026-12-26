using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.JsonRpc;
using DTXMania.Game.Lib.Offline;
using Microsoft.Xna.Framework.Graphics;
using Moq;

namespace DTXMania.Test.JsonRpc;

/// <summary>
/// Real-Kestrel JSON-RPC coverage for the offline capture HTTP contract (HPA-1019
/// finding: HTTP aborts must not abandon post-dispatch finalization, and the
/// server-owned finalize deadline must kill a real encoder child and clean up).
/// </summary>
[Trait("Category", "Integration")]
public sealed class JsonRpcCaptureHttpTests : IAsyncDisposable
{
    private JsonRpcServer? _server;
    private GameApiImplementation? _api;
    private readonly ConcurrentQueue<Action> _queuedActions = new();

    private static int ResolveFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public async ValueTask DisposeAsync()
    {
        if (_server != null)
        {
            await _server.DisposeAsync();
            _server = null;
        }
    }

    [Fact]
    public async Task StartCapture_WhenHttpRequestAbortsBeforeDispatch_ShouldNotExecuteOrChangeState()
    {
        var root = CreateRoot("abort-before");
        var clock = new FixedFrameClock();
        var encoderCreated = false;
        var encoder = new GatedEncoder();
        using var session = new OfflineCaptureSession(
            clock,
            root,
            _ =>
            {
                encoderCreated = true;
                return encoder;
            });

        using var client = await StartServerAsync(session);
        using var abort = new CancellationTokenSource();
        var startTask = client.PostAsync("/jsonrpc", RpcBody("startCapture"), abort.Token);

        // The command is queued but not yet drained by the game thread.
        Assert.True(
            SpinWait.SpinUntil(() => !_queuedActions.IsEmpty, TimeSpan.FromSeconds(5)),
            "The start command never reached the main-thread queue.");
        abort.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => startTask);

        // The server-side cancellation completes the queued command before the game
        // thread claims it (observable through the pending-command count).
        Assert.True(
            SpinWait.SpinUntil(() => _api!.PendingCommandCount == 0, TimeSpan.FromSeconds(5)),
            "The aborted command was not canceled before dispatch.");
        Assert.True(_queuedActions.TryDequeue(out var startAction));
        startAction();

        Assert.Equal(OfflineCaptureState.Ready, session.GetSnapshot().State);
        Assert.False(encoderCreated, "The encoder must not be created for a canceled command.");
        Assert.False(encoder.FinalizeStarted.Task.IsCompleted);

        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task StopCapture_WhenHttpClientAbortsAfterDispatch_ShouldStillFinalizeServerSide()
    {
        var root = CreateRoot("abort");
        var encoder = new GatedEncoder();
        var clock = new FixedFrameClock();
        using var session = new OfflineCaptureSession(clock, root, _ => encoder);
        Assert.True(session.StartCapture().Success);
        CompleteCapturedFrame(clock, session);

        using var client = await StartServerAsync(session);
        using var abort = new CancellationTokenSource();
        var stopTask = client.PostAsync(
            "/jsonrpc",
            RpcBody("stopCapture"),
            abort.Token);

        Assert.True(
            SpinWait.SpinUntil(() => !_queuedActions.IsEmpty, TimeSpan.FromSeconds(5)),
            "The stop command never reached the main-thread queue.");
        Assert.True(_queuedActions.TryDequeue(out var stopAction));
        stopAction();
        await encoder.FinalizeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // The request is aborted while the encoder finalization is still running.
        abort.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopTask);
        Assert.False(encoder.ReceivedToken.IsCancellationRequested,
            "HTTP abort must not cancel the server-owned finalization token.");
        Assert.Equal(OfflineCaptureState.Finalizing, session.GetSnapshot().State);

        encoder.Complete(new OfflineCaptureFinalizeResult(true, null, Path.Combine(root, "final.mp4"), 1));

        Assert.True(
            SpinWait.SpinUntil(
                () => session.GetSnapshot().State == OfflineCaptureState.Done,
                TimeSpan.FromSeconds(5)),
            $"Finalization did not complete after the client aborted (state {session.GetSnapshot().State}).");
        Assert.Equal(1, session.GetSnapshot().CapturedFrameCount);

        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task StopCapture_WhenFinalizeExceedsServerDeadline_ShouldFailAndCleanUpRealChild()
    {
        var root = CreateRoot("deadline");
        var process = StartNonReadingChild();
        var temporaryPath = Path.Combine(root, "capture.mp4.partial.mp4");
        var outputPath = Path.Combine(root, "capture.mp4");
        File.WriteAllBytes(temporaryPath, new byte[] { 1, 2, 3 });

        var innerEncoder = FfmpegVideoFrameEncoder.AttachForTesting(process, temporaryPath, outputPath);
        var deadlineEncoder = new AttachedProcessEncoder(innerEncoder);
        var clock = new FixedFrameClock();
        using var session = new OfflineCaptureSession(clock, root, _ => deadlineEncoder);
        Assert.True(session.StartCapture().Success);
        CompleteCapturedFrame(clock, session);

        using var client = await StartServerAsync(
            session,
            captureFinalizeTimeout: TimeSpan.FromMilliseconds(250));
        var stopTask = client.PostAsync("/jsonrpc", RpcBody("stopCapture"));

        // Simulate the game thread draining the queued stop command.
        Assert.True(
            SpinWait.SpinUntil(() => !_queuedActions.IsEmpty, TimeSpan.FromSeconds(5)),
            "The stop command never reached the main-thread queue.");
        Assert.True(_queuedActions.TryDequeue(out var stopAction));
        stopAction();

        using var response = await stopTask;
        var body = await response.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(body);
        var result = document.RootElement.GetProperty("result");
        Assert.False(result.GetProperty("success").GetBoolean());
        Assert.Contains(
            "timed out",
            result.GetProperty("error").GetString() ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Failed", result.GetProperty("state").GetString(), StringComparison.Ordinal);
        Assert.Equal(OfflineCaptureState.Failed, session.GetSnapshot().State);

        Assert.True(process.WaitForExit(5_000), "The encoder child process was not killed.");
        Assert.False(File.Exists(temporaryPath), "The failed capture's temporary output was not deleted.");
        Assert.False(File.Exists(outputPath), "A failed capture must not publish an output.");

        TryKill(process);
        process.Dispose();
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task WarmUpClient_WhenPingStatusFails_ShouldDisposeClient()
    {
        var handler = new WarmUpHandler(statusCode: HttpStatusCode.InternalServerError);
        var client = CreateWarmUpClient(handler);

        await Assert.ThrowsAsync<HttpRequestException>(() => WarmUpClientAsync(client));

        Assert.Equal(1, handler.DisposeCount);
    }

    [Fact]
    public async Task WarmUpClient_WhenPingReturnsRpcError_ShouldFailAndDisposeClient()
    {
        var handler = new WarmUpHandler("{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32603,\"message\":\"Internal server error\"}}");
        var client = CreateWarmUpClient(handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() => WarmUpClientAsync(client));

        Assert.Equal(1, handler.DisposeCount);
    }

    [Fact]
    public async Task WarmUpClient_WhenPingSucceeds_ShouldTransferOwnership()
    {
        var handler = new WarmUpHandler("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"pong\":true,\"timestamp\":\"2026-12-26T00:00:00Z\"}}");
        var client = CreateWarmUpClient(handler);

        await WarmUpClientAsync(client);

        Assert.Equal(0, handler.DisposeCount);
        client.Dispose();
        Assert.Equal(1, handler.DisposeCount);
    }

    private async Task<HttpClient> StartServerAsync(
        IOfflineCaptureControl capture,
        TimeSpan? captureFinalizeTimeout = null)
    {
        var configManager = new Mock<IConfigManager>();
        configManager.SetupGet(manager => manager.Config).Returns(new ConfigData());
        var context = new Mock<IGameContext>();
        context.SetupGet(game => game.OfflineCapture).Returns(capture);
        context.SetupGet(game => game.ConfigManager).Returns(configManager.Object);
        context
            .Setup(game => game.QueueMainThreadAction(It.IsAny<Action>()))
            .Callback<Action>(_queuedActions.Enqueue);
        var api = new GameApiImplementation(
            context.Object,
            logger: null,
            captureFinalizeTimeout: captureFinalizeTimeout);
        _api = api;

        // Bind an OS-assigned port instead of a shared test range: other JSON-RPC
        // test classes run in parallel with their own fixed ports.
        for (var attempt = 0; ; attempt++)
        {
            var port = ResolveFreePort();
            var server = new JsonRpcServer(api, port: port);
            try
            {
                await server.StartAsync();
                _server = server;
                var client = new HttpClient(new SocketsHttpHandler { UseCookies = false })
                {
                    BaseAddress = new Uri($"http://127.0.0.1:{port}"),
                    Timeout = TimeSpan.FromSeconds(30)
                };

                // Keep first-request HTTP pipeline warm-up outside the abort tests'
                // queueing window, using the same IPv4 loopback address Kestrel binds.
                await WarmUpClientAsync(client);

                return client;
            }
            catch (IOException) when (attempt < 5)
            {
                await server.DisposeAsync();
            }
        }
    }

    private static async Task WarmUpClientAsync(HttpClient client)
    {
        try
        {
            using var warmup = await client.PostAsync("/jsonrpc", RpcBody("ping"));
            warmup.EnsureSuccessStatusCode();
            var body = await warmup.Content.ReadAsStringAsync();
            using var document = JsonDocument.Parse(body);
            var pong =
                document.RootElement.TryGetProperty("result", out var result) &&
                result.ValueKind == JsonValueKind.Object &&
                result.TryGetProperty("pong", out var pongValue) &&
                pongValue.ValueKind == JsonValueKind.True;
            if (!pong)
            {
                throw new InvalidOperationException("The JSON-RPC ping warm-up did not return pong.");
            }
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static HttpClient CreateWarmUpClient(WarmUpHandler handler) =>
        new(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:1")
        };

    private static void CompleteCapturedFrame(FixedFrameClock clock, OfflineCaptureSession session)
    {
        Assert.True(clock.BeginUpdate());
        session.CaptureFrame(renderTarget: null!);
        session.CommitCapturedFrame();
        Assert.True(clock.CompleteDraw());
    }

    private static StringContent RpcBody(string method) =>
        new(
            $"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\",\"params\":null}}",
            Encoding.UTF8,
            "application/json");

    private static string CreateRoot(string name)
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"hpa1019-http-{name}-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static Process StartNonReadingChild()
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        if (OperatingSystem.IsWindows())
        {
            startInfo.FileName = "cmd.exe";
            startInfo.ArgumentList.Add("/c");
            startInfo.ArgumentList.Add("ping -n 60 127.0.0.1 > nul");
        }
        else
        {
            startInfo.FileName = "/bin/sh";
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add("sleep 60");
        }

        var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Could not start the non-reading test child process.");
        }

        return process;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    private sealed class WarmUpHandler : HttpMessageHandler
    {
        private readonly string _responseBody;
        private readonly HttpStatusCode _statusCode;

        public WarmUpHandler(string responseBody = "{}", HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            _responseBody = responseBody;
            _statusCode = statusCode;
        }

        public int DisposeCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_responseBody, Encoding.UTF8, "application/json")
            });

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeCount++;
            }

            base.Dispose(disposing);
        }
    }

    private sealed class GatedEncoder : IVideoFrameEncoder
    {
        private readonly TaskCompletionSource<OfflineCaptureFinalizeResult> _gate =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<object?> FinalizeStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken ReceivedToken { get; private set; }

        public void WriteFrame(RenderTarget2D renderTarget)
        {
        }

        public Task FinalizeAsync(TimeSpan timeout, CancellationToken cancellationToken, IOfflineAudioTrack? audioTrack = null, long frameCount = 0)
        {
            ReceivedToken = cancellationToken;
            FinalizeStarted.TrySetResult(null);
            return _gate.Task;
        }

        public void Complete(OfflineCaptureFinalizeResult result) => _gate.TrySetResult(result);

        public void Abort()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class AttachedProcessEncoder : IVideoFrameEncoder
    {
        private readonly IVideoFrameEncoder _inner;

        public AttachedProcessEncoder(IVideoFrameEncoder inner) => _inner = inner;

        public void WriteFrame(RenderTarget2D renderTarget)
        {
        }

        public Task FinalizeAsync(TimeSpan timeout, CancellationToken cancellationToken, IOfflineAudioTrack? audioTrack = null, long frameCount = 0) =>
            _inner.FinalizeAsync(timeout, cancellationToken);

        public void Abort() => _inner.Abort();

        // The inner encoder owns and disposes the Process; this test wrapper only
        // aborts so the test can still observe the child's exit and temp cleanup.
        public void Dispose() => _inner.Abort();
    }
}
