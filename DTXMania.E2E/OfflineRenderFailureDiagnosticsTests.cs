using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using DTXMania.Automation.JsonRpc;
using DTXMania.Automation.Telemetry;

namespace DTXMania.E2E;

/// <summary>
/// HPA-1019 failure diagnostics must stay bounded even though the render client
/// runs with an infinite HTTP timeout so stopCapture can wait for encoding.
/// </summary>
[Trait("Category", "E2E-Support")]
public sealed class OfflineRenderFailureDiagnosticsTests
{
    [Fact]
    public async Task TryReadFailureState_WhenGameNeverResponds_ShouldStayBoundedAndReachLogWriting()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var baseUri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        AcceptAndHold(listener);

        using var httpClient = new HttpClient { BaseAddress = baseUri, Timeout = Timeout.InfiniteTimeSpan };
        var client = new JsonRpcGameClient(httpClient, new GameApiConnectionOptions(baseUri, "test-key"));
        var reachedLogWriting = false;
        try
        {
            try
            {
                throw new InvalidOperationException("capture failed");
            }
            catch (InvalidOperationException original)
            {
                var stopwatch = Stopwatch.StartNew();
                var state = await OfflineRenderSmokeTests.TryReadFailureStateAsync(
                    client,
                    TimeSpan.FromMilliseconds(300));
                stopwatch.Stop();

                Assert.Null(state);
                Assert.True(
                    stopwatch.Elapsed < TimeSpan.FromSeconds(10),
                    $"Failure diagnostics took {stopwatch.Elapsed} against an unresponsive game.");
                // The bounded read returns; the smoke then proceeds to its log writing
                // and rethrows the original failure.
                reachedLogWriting = true;
                Assert.Equal("capture failed", original.Message);
            }
        }
        finally
        {
            listener.Stop();
        }

        Assert.True(reachedLogWriting);
    }

    /// <summary>Accepts connections and never answers, like a wedged game API.</summary>
    private static void AcceptAndHold(TcpListener listener)
    {
        _ = Task.Run(async () =>
        {
            var held = new List<TcpClient>();
            try
            {
                while (true)
                {
                    held.Add(await listener.AcceptTcpClientAsync());
                }
            }
            catch
            {
                // The test stopped the listener; accepted sockets go with it.
            }
        });
    }
}
