using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;
using FFMpegCore;
using FFMpegCore.Pipes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// A decoded RGBA video frame stamped from media zero:
    /// <c>TimestampMs = frameIndex * frameIntervalMs</c>.
    /// </summary>
    internal sealed class VideoFrame
    {
        public VideoFrame(double timestampMs, byte[] rgba)
        {
            TimestampMs = timestampMs;
            Rgba = rgba;
        }

        public double TimestampMs { get; }

        public byte[] Rgba { get; }
    }

    /// <summary>Usable chart-video metadata from a successful probe.
    /// <paramref name="VideoStreamIndex"/> is the probed stream's ordinal among
    /// video streams (the <c>0:v:n</c> map index), so decode reads the same
    /// stream the probe measured rather than always the first video track.</summary>
    internal sealed record ChartVideoStream(
        int Width, int Height, double FrameIntervalMs, int VideoStreamIndex = 0);

    /// <summary>
    /// Probe and rawvideo decode for one chart-video generation. Test seam:
    /// player tests inject a fake to drive startup failure, slow delivery, EOF,
    /// gaps and decoder failure without any generated video fixture.
    /// </summary>
    internal interface IChartVideoDecoder
    {
        /// <summary>Probes usable video metadata, or null when the file has no usable stream.</summary>
        Task<ChartVideoStream?> ProbeAsync(string videoFilePath, CancellationToken cancellationToken);

        /// <summary>Streams RGBA frames into <paramref name="frames"/> until EOF; throws on failure.</summary>
        Task DecodeAsync(
            string videoFilePath,
            ChartVideoStream stream,
            ChannelWriter<VideoFrame> frames,
            CancellationToken cancellationToken);
    }

    /// <summary>Production decoder backed by the shared FFMpegCore runtime.</summary>
    internal sealed class FfmpegChartVideoDecoder : IChartVideoDecoder
    {
        private readonly Action<string>? _log;

        public FfmpegChartVideoDecoder(Action<string>? log)
        {
            _log = log;
        }

        public async Task<ChartVideoStream?> ProbeAsync(
            string videoFilePath,
            CancellationToken cancellationToken)
        {
            var media = await FFProbe.AnalyseAsync(videoFilePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            var video = media.PrimaryVideoStream;
            if (video == null || video.Width is not > 0 || video.Height is not > 0 || video.RealFrameRate <= 0)
            {
                return null;
            }

            // Per-type ordinal of the probed stream for the 0:v:n decode map.
            var videoStreamIndex = 0;
            for (var i = 0; i < media.VideoStreams.Count; i++)
            {
                if (media.VideoStreams[i].Index == video.Index)
                {
                    videoStreamIndex = i;
                    break;
                }
            }

            return new ChartVideoStream(
                video.Width.Value,
                video.Height.Value,
                1000.0 / video.RealFrameRate,
                videoStreamIndex);
        }

        public async Task DecodeAsync(
            string videoFilePath,
            ChartVideoStream stream,
            ChannelWriter<VideoFrame> frames,
            CancellationToken cancellationToken)
        {
            var sink = new VideoFramePipeSink(
                stream.Width, stream.Height, stream.FrameIntervalMs, frames, cancellationToken);

            var processor = FFMpegArguments
                .FromFileInput(videoFilePath)
                .OutputToPipe(sink, options => options
                    // v6: SelectStream/DisableChannel were replaced by
                    // WithMap/DisableAudio with identical ffmpeg args. The map
                    // index is the probed stream's per-type ordinal.
                    .WithMap(0, FFMpegCore.Enums.StreamType.Video, stream.VideoStreamIndex)
                    .DisableAudio()
                    .WithVideoCodec("rawvideo")
                    .WithPixelFormat("rgba")
                    .ForceFormat("rawvideo"))
                .CancellableThrough(out var cancel);

            // Drive FFMpegCore's shutdown callback through our own token
            // registration instead of CancellableThrough(token): the callback
            // writes "q" to process stdin and can hit an IOException when the
            // process closed the pipe first. The player's static helper keeps it
            // out of Cancel's AggregateException, narrows the catch to the one
            // expected failure, and logs it instead of dropping it silently.
            // Mirror the original pre-registration guard: a token cancelled
            // before the process spawns must surface as expected cancellation,
            // not as an unstarted-process shutdown callback failure.
            cancellationToken.ThrowIfCancellationRequested();
            using var registration = cancellationToken.Register(
                () => FfmpegChartVideoPlayer.InvokeFfmpegShutdown(cancel, _log));

            var completed = await processor
                .ProcessAsynchronously(throwOnError: false)
                .ConfigureAwait(false);

            if (!completed.Success && !cancellationToken.IsCancellationRequested)
            {
                throw new InvalidOperationException("The chart video decoder exited with a failure.");
            }
        }
    }

    /// <summary>
    /// HPA-11 <see cref="IPipeSink"/> that reads complete RGBA frame buffers
    /// from the ffmpeg rawvideo pipe and writes them into the bounded frame
    /// queue. When the queue is full the producer waits on the generation
    /// token; Stop/retrigger cancels the token, waking the producer and letting
    /// FFMpegCore end the process generation.
    /// </summary>
    internal sealed class VideoFramePipeSink : IPipeSink
    {
        private readonly int _frameBytes;
        private readonly double _frameIntervalMs;
        private readonly ChannelWriter<VideoFrame> _queue;
        private readonly CancellationToken _generationToken;
        private int _nextFrameIndex;

        public VideoFramePipeSink(
            int frameWidth,
            int frameHeight,
            double frameIntervalMs,
            ChannelWriter<VideoFrame> queue,
            CancellationToken generationToken)
        {
            _frameBytes = frameWidth * frameHeight * 4;
            _frameIntervalMs = frameIntervalMs;
            _queue = queue;
            _generationToken = generationToken;
        }

        // v6 renamed GetFormat -> GetStreamArguments (used verbatim before the pipe
        // target). Empty keeps the 5.x command line: ForceFormat("rawvideo") in the
        // output options already supplies the format argument.
        public string GetStreamArguments() => string.Empty;

        public async Task ReadAsync(Stream inputStream, CancellationToken cancellationToken)
        {
            // Deliberately ignore FFMpegCore's token: it cancels when the ffmpeg
            // process exits (including exit 0) and the library swallows the
            // resulting cancellation, so a frame still blocked on the full
            // queue would be dropped yet reported as clean EOF. Draining to
            // pipe EOF keeps every read frame; only the generation token
            // (Stop/retrigger) interrupts the drain.
            _ = cancellationToken;
            var buffer = new byte[_frameBytes];
            while (true)
            {
                try
                {
                    await inputStream.ReadExactlyAsync(buffer, _generationToken).ConfigureAwait(false);
                }
                catch (EndOfStreamException)
                {
                    // Clean end of the rawvideo stream; keep frames already queued.
                    return;
                }

                var frame = new VideoFrame(_nextFrameIndex * _frameIntervalMs, (byte[])buffer.Clone());
                _nextFrameIndex++;
                await _queue.WriteAsync(frame, _generationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Game-thread texture surface for decoded frames. Implementations must
    /// only be used from the game thread.
    /// </summary>
    internal interface IVideoFrameSurface : IDisposable
    {
        Texture2D? Texture { get; }

        /// <summary>Uploads a frame, recreating the texture when dimensions change.</summary>
        void Present(byte[] rgba, int width, int height);

        /// <summary>Drops the texture (Stop or generation dimension change).</summary>
        void Reset();
    }

    [ExcludeFromCodeCoverage]
    internal sealed class Texture2DVideoFrameSurface : IVideoFrameSurface
    {
        private readonly GraphicsDevice _graphicsDevice;
        private Texture2D? _texture;

        public Texture2DVideoFrameSurface(GraphicsDevice graphicsDevice)
        {
            _graphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
        }

        public Texture2D? Texture => _texture;

        public void Present(byte[] rgba, int width, int height)
        {
            if (_texture == null || _texture.Width != width || _texture.Height != height)
            {
                _texture?.Dispose();
                _texture = new Texture2D(_graphicsDevice, width, height);
            }

            _texture.SetData(rgba);
        }

        public void Reset()
        {
            _texture?.Dispose();
            _texture = null;
        }

        public void Dispose() => Reset();
    }

    /// <summary>
    /// Non-blocking game-owned AVI/rawvideo chart background video player.
    ///
    /// Generation flow: EnsureConfigured -> probe -> FFMpegArguments
    /// FromFileInput -> OutputToPipe(VideoFramePipeSink) -> CancellableThrough(out
    /// cancel) -> our own generation-token registration drives cancel ->
    /// ProcessAsynchronously. No seek: every generation starts at media zero and
    /// frames are stamped <c>frameIndex * frameIntervalMs</c>.
    ///
    /// Live play keeps the original non-blocking update: async startup is absorbed
    /// by decode catch-up plus consumer skipping while Draw renders nothing.
    /// Offline render mode opts into a bounded wait: Update blocks (with a
    /// timeout) until the decoder published its first generation and queued a
    /// frame past the target time, so the captured video shows every decoded
    /// frame instead of skipping under async startup. The decoder still owns
    /// the async work; the game thread only blocks on the channel/startup
    /// signal, never on a game-thread continuation.
    /// </summary>
    public sealed class FfmpegChartVideoPlayer : IChartVideoPlayer
    {
        /// <summary>Maximum queued frames; caps raw queue memory at
        /// 3 * width * height * 4 bytes (~10.5 MiB at 1280x720).</summary>
        public const int QueueCapacity = 3;

        /// <summary>
        /// Default bound on the offline startup/frame wait. A decoder that has
        /// not published or produced a lookahead frame within this wall-clock
        /// window is reported to the capture owner as a failure.
        /// </summary>
        internal static readonly TimeSpan DefaultFrameWaitTimeout = TimeSpan.FromSeconds(10);

        private readonly Func<Func<Task>, Task> _startupScheduler;
        private readonly Action<string>? _log;
        private readonly IVideoFrameSurface? _surface;
        private readonly IChartVideoDecoder _decoder;
        private readonly Action<string>? _captureFailureReporter;
        private readonly TimeSpan _frameWaitTimeout;
        private readonly Action? _failureHandoffGate;
        private readonly object _stateLock = new();

        private bool _disposed;
        private CancellationTokenSource? _generationCts;
        private Task? _generationTask;
        private GenerationState? _generation;
        private GenerationHandle? _generationHandle;
        private GenerationState? _textureFailureLoggedGeneration;
        private GenerationState? _timedOutGeneration;
        private double? _currentTimestampMs;
        private bool _hasCurrentFrame;

        /// <summary>Published decode-generation state: the frame queue plus
        /// the geometry Update needs for frame selection and upload.</summary>
        internal sealed record GenerationState(
            ChannelReader<VideoFrame> Queue,
            int Width,
            int Height,
            double FrameIntervalMs);

        /// <summary>Per-generation startup signal and ownership token.</summary>
        private sealed class GenerationHandle
        {
            public GenerationHandle(CancellationTokenSource cts)
            {
                Cts = cts;
                Token = cts.Token;
            }

            public CancellationTokenSource Cts { get; }

            public CancellationToken Token { get; }

            /// <summary>Completes true on publication, false on any pre-publication
            /// failure or cancellation. Never faults, so live mode never holds an
            /// unobserved task exception.</summary>
            public TaskCompletionSource<bool> Startup { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            /// <summary>Game-thread flag: the offline wait already reported this
            /// generation, so a later observation must not duplicate it.</summary>
            public bool FailureReported { get; set; }

            /// <summary>Game-thread flag: the startup wait timed out; stop waiting.</summary>
            public bool WaitAbandoned { get; set; }
        }

        /// <summary>Creates the player for the game thread.</summary>
        [ExcludeFromCodeCoverage]
        public FfmpegChartVideoPlayer(GraphicsDevice graphicsDevice, Action<string>? log)
            : this(work => Task.Run(work), new Texture2DVideoFrameSurface(graphicsDevice), log)
        {
        }

        /// <summary>
        /// Creates the player for the game thread with the offline capture
        /// failure sink. A non-null <paramref name="captureFailureReporter"/>
        /// opts into the bounded frame wait and routes active-generation startup,
        /// decode, timeout and texture-upload failures to the capture owner.
        /// Live play keeps the default constructor (non-blocking, no reporting).
        /// </summary>
        [ExcludeFromCodeCoverage]
        public FfmpegChartVideoPlayer(
            GraphicsDevice graphicsDevice,
            Action<string>? log,
            Action<string>? captureFailureReporter)
            : this(
                work => Task.Run(work),
                new Texture2DVideoFrameSurface(graphicsDevice),
                log,
                captureFailureReporter,
                frameWaitTimeout: null,
                decoder: null)
        {
        }

        /// <summary>Test seam: injectable startup dispatch, texture surface, logger,
        /// capture failure reporter, wait timeout, generation decoder and the
        /// between-validation-and-handoff failure gate.</summary>
        internal FfmpegChartVideoPlayer(
            Func<Func<Task>, Task> startupScheduler,
            IVideoFrameSurface? surface,
            Action<string>? log,
            Action<string>? captureFailureReporter = null,
            TimeSpan? frameWaitTimeout = null,
            IChartVideoDecoder? decoder = null,
            Action? failureHandoffGate = null)
        {
            _startupScheduler = startupScheduler ?? throw new ArgumentNullException(nameof(startupScheduler));
            _surface = surface;
            _log = log;
            _captureFailureReporter = captureFailureReporter;
            _frameWaitTimeout = frameWaitTimeout ?? DefaultFrameWaitTimeout;
            _decoder = decoder ?? new FfmpegChartVideoDecoder(log);
            _failureHandoffGate = failureHandoffGate;
        }

        /// <summary>Task observing the current generation, or null before Start.</summary>
        internal Task? GenerationTask => _generationTask;

        /// <summary>Cancellation source of the active generation, or null when stopped.</summary>
        internal CancellationTokenSource? GenerationCts => _generationCts;

        /// <summary>Per-generation startup signal, or null before Start/after Stop.</summary>
        internal Task<bool>? GenerationStartupTask => _generationHandle?.Startup.Task;

        /// <summary>Published generation state; settable for test injection.</summary>
        internal GenerationState? ActiveGeneration
        {
            get => _generation;
            set => _generation = value;
        }

        /// <summary>Frames queued for the active generation.</summary>
        internal int QueuedFrameCount
        {
            get
            {
                lock (_stateLock)
                {
                    return _generation?.Queue.Count ?? 0;
                }
            }
        }

        internal double? CurrentFrameTimestampMs => _currentTimestampMs;

        internal bool HasCurrentFrame => _hasCurrentFrame;

        /// <summary>
        /// Schedules a decode generation and returns before probe/process
        /// startup completes. Retriggering cancels the previous generation and
        /// completes its startup signal without touching the capture owner.
        /// </summary>
        public void Start(string videoFilePath)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(FfmpegChartVideoPlayer));
            if (string.IsNullOrEmpty(videoFilePath))
                throw new ArgumentException("Video file path is required", nameof(videoFilePath));

            Stop();

            var cts = new CancellationTokenSource();
            // Capture the token before scheduling: the startup scheduler may
            // defer the callback, and Stop() cancels + disposes the CTS before
            // the deferred work can read generationCts.Token. The cached
            // CancellationToken (a struct) stays safe to observe after the
            // source is disposed; the CTS reference is passed only for the
            // active-generation ownership check.
            var handle = new GenerationHandle(cts);
            lock (_stateLock)
            {
                _generationCts = cts;
                _generationHandle = handle;
            }

            _generationTask = _startupScheduler(() => RunGenerationAsync(videoFilePath, handle));
        }

        /// <summary>Game-thread update: selects and uploads the due frame.</summary>
        public void Update(double mediaTimeMs)
        {
            if (_disposed)
                return;

            GenerationState? generation;
            GenerationHandle? handle;
            lock (_stateLock)
            {
                generation = _generation;
                handle = _generationHandle;
            }

            if (_captureFailureReporter != null)
            {
                UpdateOffline(mediaTimeMs, handle, generation);
                return;
            }

            if (generation == null)
            {
                _hasCurrentFrame = false;
                return;
            }

            var (dueCount, newestDueFrame) = DrainDueFrames(generation, mediaTimeMs);
            ApplySelection(generation, mediaTimeMs, dueCount, newestDueFrame);
        }

        /// <summary>
        /// Offline render update: bounded-wait until the generation published and
        /// the queue holds a frame past <paramref name="mediaTimeMs"/> (lookahead),
        /// draining due frames incrementally so the capacity-3 queue keeps the
        /// decoder unblocked. Never consumes a future frame just to unblock, and
        /// stops at clean EOF/decoder failure so the existing selector can fall
        /// back to NoFrame/static background after its one-frame tolerance.
        /// </summary>
        private void UpdateOffline(
            double mediaTimeMs,
            GenerationHandle? handle,
            GenerationState? generation)
        {
            if (handle == null)
            {
                _hasCurrentFrame = false;
                return;
            }

            if (handle.WaitAbandoned)
            {
                UpdateWithoutWait(mediaTimeMs, generation);
                return;
            }

            var elapsed = Stopwatch.StartNew();
            if (generation == null)
            {
                if (!TryWaitForStartup(handle, elapsed))
                {
                    _hasCurrentFrame = false;
                    return;
                }

                lock (_stateLock)
                {
                    if (!ReferenceEquals(_generationHandle, handle))
                    {
                        // Stop/retrigger retired this generation while starting.
                        _hasCurrentFrame = false;
                        return;
                    }

                    generation = _generation;
                }

                if (generation == null)
                {
                    // Startup completed without publishing (failure or cancel);
                    // the decoder path already logged/reported the root cause.
                    _hasCurrentFrame = false;
                    return;
                }
            }

            if (ReferenceEquals(_timedOutGeneration, generation))
            {
                // A previous wait already failed the capture; never block again
                // on the same stalled generation.
                UpdateWithoutWait(mediaTimeMs, generation);
                return;
            }

            var (dueCount, newestDueFrame) = DrainWithLookahead(
                handle, generation, mediaTimeMs, elapsed);

            if (!IsActiveGeneration(handle, generation))
            {
                _hasCurrentFrame = false;
                return;
            }

            ApplySelection(generation, mediaTimeMs, dueCount, newestDueFrame);
        }

        private void UpdateWithoutWait(double mediaTimeMs, GenerationState? generation)
        {
            if (generation == null)
            {
                _hasCurrentFrame = false;
                return;
            }

            var (dueCount, newestDueFrame) = DrainDueFrames(generation, mediaTimeMs);
            ApplySelection(generation, mediaTimeMs, dueCount, newestDueFrame);
        }

        /// <summary>
        /// Waits (bounded) for the generation's publication signal. The signal is
        /// completed on every success/failure/cancel path, so a missing video
        /// runtime or probe failure can never leave Update waiting on a null
        /// generation indefinitely.
        /// </summary>
        private bool TryWaitForStartup(GenerationHandle handle, Stopwatch elapsed)
        {
            var startup = handle.Startup.Task;
            if (!TryWaitBounded(startup, elapsed))
            {
                handle.WaitAbandoned = true;
                ReportWaitTimeout(
                    handle,
                    $"Chart video startup wait timed out after {_frameWaitTimeout.TotalSeconds:0.###}s.");
                return false;
            }

            return startup.Status == TaskStatus.RanToCompletion && startup.Result;
        }

        /// <summary>
        /// Drains frames timestamped at or before the target into the newest-due
        /// slot until the queue has lookahead past the target or the decoder
        /// completed. Reads/wait never observe a future timestamp as consumed.
        /// </summary>
        private (int DueCount, VideoFrame? NewestDueFrame) DrainWithLookahead(
            GenerationHandle handle,
            GenerationState generation,
            double mediaTimeMs,
            Stopwatch elapsed)
        {
            var dueCount = 0;
            VideoFrame? newestDueFrame = null;

            while (true)
            {
                if (!IsActiveGeneration(handle, generation))
                {
                    return (dueCount, newestDueFrame);
                }

                // The deadline applies even when lookahead is already queued:
                // a wait that woke just before the deadline must not finish
                // successfully when processing resumes after it.
                if (elapsed.Elapsed > _frameWaitTimeout)
                {
                    _timedOutGeneration = generation;
                    ReportWaitTimeout(
                        handle,
                        $"Chart video frame wait timed out after {_frameWaitTimeout.TotalSeconds:0.###}s.");
                    return (dueCount, newestDueFrame);
                }

                if (generation.Queue.TryPeek(out var head))
                {
                    if (head.TimestampMs > mediaTimeMs)
                    {
                        // Lookahead achieved: every due frame is now displayed.
                        return (dueCount, newestDueFrame);
                    }

                    if (generation.Queue.TryRead(out var frame))
                    {
                        dueCount++;
                        newestDueFrame = frame;
                    }

                    continue;
                }

                var wait = generation.Queue.WaitToReadAsync(handle.Token);
                var waitTask = wait.AsTask();
                if (!TryWaitBounded(waitTask, elapsed))
                {
                    _timedOutGeneration = generation;
                    ReportWaitTimeout(
                        handle,
                        $"Chart video frame wait timed out after {_frameWaitTimeout.TotalSeconds:0.###}s.");
                    return (dueCount, newestDueFrame);
                }

                if (waitTask.IsFaulted || waitTask.IsCanceled)
                {
                    // The decoder failed (reported by its generation task) or the
                    // generation was cancelled; let the selector fall back.
                    return (dueCount, newestDueFrame);
                }

                if (!waitTask.Result)
                {
                    // Clean EOF: keep the frames already drained; the selector
                    // holds only within its one-frame tolerance.
                    return (dueCount, newestDueFrame);
                }
            }
        }

        /// <summary>True when <paramref name="task"/> completed within the
        /// remaining wait budget; false on timeout. Fault/cancel count as
        /// completion and are inspected by the caller.</summary>
        private bool TryWaitBounded(Task task, Stopwatch elapsed)
        {
            var remaining = _frameWaitTimeout - elapsed.Elapsed;
            if (remaining < TimeSpan.Zero)
            {
                remaining = TimeSpan.Zero;
            }

            try
            {
                return task.Wait(remaining);
            }
            catch (AggregateException)
            {
                return true;
            }
        }

        private void ReportWaitTimeout(GenerationHandle handle, string message)
        {
            _log?.Invoke(message);
            ReportActiveFailure(handle, message);
        }

        private bool IsActiveGeneration(GenerationHandle handle, GenerationState generation)
        {
            lock (_stateLock)
            {
                return ReferenceEquals(_generationHandle, handle)
                    && ReferenceEquals(_generation, generation);
            }
        }

        /// <summary>
        /// Routes a failure of the still-active generation to the capture owner.
        /// A replaced/retired generation and a duplicate observation are ignored,
        /// so Stop/retrigger can never fail an unrelated capture.
        /// </summary>
        /// <remarks>
        /// Ownership validation and the capture-owner handoff are one critical
        /// section of <see cref="_stateLock"/>. <see cref="Start"/> and
        /// <see cref="Stop"/> retire a generation by clearing
        /// <see cref="_generationHandle"/> under the same lock, so retirement
        /// cannot interleave between the check and the handoff: either the
        /// failure is handed off while the generation is still active, or the
        /// generation is already retired and the failure is dropped.
        ///
        /// Lock order: <see cref="_stateLock"/> → capture session report lock
        /// (<c>OfflineCaptureSession.ReportFatalFailure</c> only queues; the
        /// session never calls back into the player). No code may hold the
        /// capture session lock and then take <see cref="_stateLock"/>.
        /// </remarks>
        private void ReportActiveFailure(GenerationHandle handle, string message)
        {
            if (_captureFailureReporter == null)
            {
                return;
            }

            lock (_stateLock)
            {
                if (handle.FailureReported || !ReferenceEquals(_generationHandle, handle))
                {
                    return;
                }

                handle.FailureReported = true;

                // Test-only seam: pauses between validation and handoff while the
                // ownership lock is held, so the retrigger test can prove
                // retirement is serialized behind the handoff.
                _failureHandoffGate?.Invoke();

                _captureFailureReporter(message);
            }
        }

        /// <summary>
        /// Test-only: true when another thread currently owns <see cref="_stateLock"/>.
        /// Used by the deterministic failure-handoff/retrigger race test to prove
        /// the handoff critical section blocks retirement.
        /// </summary>
        internal bool IsStateLockHeldByAnotherThreadForTest()
        {
            if (!Monitor.TryEnter(_stateLock))
            {
                return true;
            }

            Monitor.Exit(_stateLock);
            return false;
        }

        /// <summary>
        /// Test-only: true when the calling thread currently owns
        /// <see cref="_stateLock"/>. The race test calls this from inside the
        /// failure-handoff gate to prove the gate runs under the same critical
        /// section that validates ownership and hands the failure off.
        /// </summary>
        internal bool IsStateLockEnteredByCurrentThreadForTest() => Monitor.IsEntered(_stateLock);

        private static (int DueCount, VideoFrame? NewestDueFrame) DrainDueFrames(
            GenerationState generation,
            double mediaTimeMs)
        {
            // One bounded pass over the queue: consume-and-discard obsolete
            // frames via the selector contract, keeping only the newest due
            // frame. Total held frames never exceed the capacity-3 queue plus
            // this single in-flight frame; no pending list is accumulated.
            var dueCount = 0;
            VideoFrame? newestDueFrame = null;
            while (generation.Queue.TryPeek(out var head) && head.TimestampMs <= mediaTimeMs)
            {
                if (!generation.Queue.TryRead(out var frame))
                {
                    break;
                }

                dueCount++;
                newestDueFrame = frame;
            }

            return (dueCount, newestDueFrame);
        }

        private void ApplySelection(
            GenerationState generation,
            double mediaTimeMs,
            int dueCount,
            VideoFrame? newestDueFrame)
        {
            var selection = VideoFrameSelector.Select(
                mediaTimeMs,
                generation.FrameIntervalMs,
                _currentTimestampMs,
                dueCount,
                newestDueFrame?.TimestampMs);

            switch (selection.Kind)
            {
                case VideoFrameSelectionKind.Advance:
                    PresentFrame(generation, newestDueFrame!);
                    break;

                case VideoFrameSelectionKind.NoFrame:
                    // Nothing timely exists (async-start catch-up, decoder
                    // behind by more than one frame interval, EOF, or empty
                    // queue): Draw renders nothing so the static background
                    // shows.
                    _hasCurrentFrame = false;
                    break;
            }
        }

        /// <summary>
        /// Uploads a frame to the texture surface. Texture upload failure is
        /// non-fatal per the spec: it is contained, logged once per generation,
        /// and falls back to the static background while the decode generation
        /// stays alive. In offline render mode the active generation's failure
        /// is also routed to the capture owner.
        /// </summary>
        private void PresentFrame(GenerationState generation, VideoFrame frame)
        {
            try
            {
                _surface?.Present(frame.Rgba, generation.Width, generation.Height);
                _currentTimestampMs = frame.TimestampMs;
                _hasCurrentFrame = true;
            }
            catch (Exception ex)
            {
                if (!ReferenceEquals(_textureFailureLoggedGeneration, generation))
                {
                    _textureFailureLoggedGeneration = generation;
                    var message = $"Chart video texture upload failed: {ex.GetType().Name}: {ex.Message}";
                    _log?.Invoke(message);
                    var handle = _generationHandle;
                    if (handle != null)
                    {
                        ReportActiveFailure(handle, message);
                    }
                }

                _hasCurrentFrame = false;
            }
        }

        /// <summary>
        /// Draws the current frame aspect-fit inside the destination bounds.
        /// Renders nothing until a timely frame exists.
        /// </summary>
        public void Draw(SpriteBatch spriteBatch, Rectangle destinationBounds, float layerDepth)
        {
            if (_disposed || !_hasCurrentFrame)
                return;

            var texture = _surface?.Texture;
            if (texture == null)
                return;

            DrawChartVideoFrame(spriteBatch, destinationBounds, layerDepth, texture);
        }

        /// <summary>GPU draw call extracted so the headless-testable guard logic in
        /// <see cref="Draw"/> stays measurable.</summary>
        [ExcludeFromCodeCoverage]
        private void DrawChartVideoFrame(
            SpriteBatch spriteBatch, Rectangle destinationBounds, float layerDepth, Texture2D texture)
        {
            var destination = LayoutGeometry.ComputeAspectFit(destinationBounds, texture.Width, texture.Height);
            spriteBatch.Draw(
                texture,
                destination,
                null,
                Color.White,
                0f,
                Vector2.Zero,
                SpriteEffects.None,
                layerDepth);
        }

        /// <summary>Cancels the current generation; a blocked producer wakes and the process ends.</summary>
        public void Stop()
        {
            if (_disposed)
                return;

            CancellationTokenSource? cts;
            GenerationHandle? handle;
            lock (_stateLock)
            {
                cts = _generationCts;
                handle = _generationHandle;
                _generationCts = null;
                _generationHandle = null;
                _generation = null;
            }

            // Complete the per-generation startup signal on the cancel path even
            // when the startup scheduler never ran the decode work.
            handle?.Startup.TrySetResult(false);

            try
            {
                cts?.Cancel();
            }
            catch (Exception ex)
            {
                // CancellationTokenSource.Cancel runs every registered
                // callback and rethrows their failures as an AggregateException.
                // FFMpegCore's stdin shutdown callback is already contained at
                // registration in RunGenerationAsync; anything landing here is
                // a foreign callback that must not skip cleanup or escape to
                // Stop's unguarded callers (ReturnToSongSelect via
                // StopGameplayAudioInstances, ProcessVideoEvents, Start).
                _log?.Invoke($"Chart video shutdown callback failed: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                cts?.Dispose();
                _currentTimestampMs = null;
                _hasCurrentFrame = false;
                _surface?.Reset();
            }
        }

        /// <summary>Stops the generation and disposes the surface. A cleanup
        /// failure propagates but leaves <c>_disposed</c> unset, so a later
        /// call can retry instead of leaking the texture.</summary>
        public void Dispose()
        {
            if (_disposed)
                return;

            // Stop() contains token-callback failures; a throwing surface
            // dispose still propagates, but _disposed stays false so a later
            // Dispose() can retry instead of returning early and leaking the
            // texture.
            Stop();
            _surface?.Dispose();
            _disposed = true;
        }

        /// <summary>
        /// Drives FFMpegCore's shutdown callback, which writes "q" to process
        /// stdin and can hit an <see cref="IOException"/> when the process
        /// closed the pipe first. Containing and logging it here keeps it out
        /// of Cancel's AggregateException.
        /// </summary>
        internal void InvokeFfmpegShutdown(Action cancel) => InvokeFfmpegShutdown(cancel, _log);

        /// <summary>Static form used by the production decoder's token registration.</summary>
        internal static void InvokeFfmpegShutdown(Action cancel, Action<string>? log)
        {
            try
            {
                cancel();
            }
            catch (IOException ex)
            {
                log?.Invoke($"Chart video shutdown request failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Probes the input, publishes the generation state, and runs the
        /// rawvideo pipe decode until EOF or cancellation. Startup completion and
        /// the channel writer are completed on every exit: <c>true</c> +
        /// TryComplete() on clean EOF, <c>false</c> + TryComplete(error) on a
        /// non-cancel failure or nonzero decoder exit, and a clean TryComplete()
        /// for expected cancellation. Active-generation failures reach the
        /// capture owner; retired/cancelled generations never do.
        /// </summary>
        private async Task RunGenerationAsync(string videoFilePath, GenerationHandle handle)
        {
            var token = handle.Token;
            ChannelWriter<VideoFrame>? writer = null;
            Exception? failure = null;
            var published = false;

            try
            {
                var runtime = FfmpegRuntime.EnsureConfigured();
                if (!runtime.IsAvailable)
                {
                    throw new InvalidOperationException(
                        $"Chart video runtime unavailable: {runtime.DiagnosticReason}");
                }

                var stream = await _decoder.ProbeAsync(videoFilePath, token).ConfigureAwait(false);
                if (stream == null)
                {
                    throw new InvalidOperationException(
                        $"Chart video has no usable video stream: {videoFilePath}");
                }

                var queue = Channel.CreateBounded<VideoFrame>(
                    new BoundedChannelOptions(QueueCapacity)
                    {
                        FullMode = BoundedChannelFullMode.Wait,
                        SingleReader = true,
                        SingleWriter = true,
                    });
                writer = queue.Writer;

                // Publish only if this startup still owns the current
                // generation. Stop() clears _generationCts under the lock and
                // only cancels the token after releasing it, so a probe that
                // completes in that gap would otherwise see a non-cancelled
                // token and republish a generation Stop() just cleared. The
                // ownership check closes that window without a lifecycle
                // abstraction: a cleared/replaced _generationCts fails the
                // reference check and leaves _generation null.
                lock (_stateLock)
                {
                    if (!token.IsCancellationRequested && ReferenceEquals(_generationCts, handle.Cts))
                    {
                        _generation = new GenerationState(
                            queue.Reader, stream.Width, stream.Height, stream.FrameIntervalMs);
                        published = true;
                    }
                }

                if (!published)
                {
                    // Retired before publication (Stop/retrigger). Expected;
                    // the finally completes the startup signal and writer.
                    return;
                }

                handle.Startup.TrySetResult(true);
                await _decoder.DecodeAsync(videoFilePath, stream, queue.Writer, token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Stop/retrigger cancelled this generation; expected and silent.
            }
            catch (Exception ex)
            {
                failure = ex;
                var message = published
                    ? $"Chart video decode failed: {videoFilePath}"
                    : $"Chart video startup failed: {ex.GetType().Name}: {ex.Message}";
                _log?.Invoke(message);
                ReportActiveFailure(handle, message);
            }
            finally
            {
                if (writer != null)
                {
                    if (failure != null)
                    {
                        writer.TryComplete(failure);
                    }
                    else
                    {
                        writer.TryComplete();
                    }
                }

                // Every pre-publication exit (failure, cancellation, retirement,
                // or a scheduler that never ran the work and was then stopped)
                // must leave no waiter pending.
                handle.Startup.TrySetResult(false);
            }
        }
    }
}
