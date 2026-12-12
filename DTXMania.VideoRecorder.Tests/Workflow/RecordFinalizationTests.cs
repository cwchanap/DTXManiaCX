using DTXMania.VideoRecorder.Media;
using DTXMania.VideoRecorder.Workflow;

namespace DTXMania.VideoRecorder.Tests.Workflow;

public sealed class RecordFinalizationTests
{
    [Fact]
    public async Task CompleteAsync_WhenCanceledAfterVerification_ShouldNotMarkCompleteOrDeleteSandboxOrLeavePublishedFile()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-recorder-finalization-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var published = Path.Combine(root, "capture.mp4");
            await File.WriteAllBytesAsync(published, new byte[] { 1, 2, 3, 4 });
            using var cancellation = new CancellationTokenSource();
            var artifact = new RecordingArtifactVerification(
                "raw.mp4",
                published,
                Warning: null);
            var recorded = false;
            var completed = false;
            var diagnosticsWritten = false;
            var sandboxDeleted = false;

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                RecordFinalization.CompleteAsync(
                    new FinalizationCallbacks
                    {
                        VerifyAndPublish = _ =>
                        {
                            cancellation.Cancel();
                            return Task.FromResult(artifact);
                        },
                        RecordArtifact = _ => recorded = true,
                        MarkCompleted = () => completed = true,
                        WriteDiagnostics = () =>
                        {
                            diagnosticsWritten = true;
                            return Task.CompletedTask;
                        },
                        DeleteSandbox = () =>
                        {
                            sandboxDeleted = true;
                            return Task.CompletedTask;
                        }
                    },
                    cancellation.Token));

            Assert.False(recorded);
            Assert.False(completed);
            Assert.False(diagnosticsWritten);
            Assert.False(sandboxDeleted);
            // Cancellation lands after publication returned: rollback
            // protection (try/catch) must already be armed, so the real
            // published file is gone even though no later callback ran.
            Assert.False(File.Exists(published));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task CompleteAsync_WhenNotCanceled_ShouldRunCallbacksInOrder()
    {
        var order = new List<string>();
        var artifact = new RecordingArtifactVerification(
            "raw.mp4",
            "published.mp4",
            Warning: null);

        var result = await RecordFinalization.CompleteAsync(
            new FinalizationCallbacks
            {
                VerifyAndPublish = _ =>
                {
                    order.Add("verifyAndPublish");
                    return Task.FromResult(artifact);
                },
                RecordArtifact = _ => order.Add("recordArtifact"),
                MarkCompleted = () => order.Add("markCompleted"),
                WriteDiagnostics = () =>
                {
                    order.Add("writeDiagnostics");
                    return Task.CompletedTask;
                },
                DeleteSandbox = () =>
                {
                    order.Add("deleteSandbox");
                    return Task.CompletedTask;
                }
            },
            CancellationToken.None);

        Assert.Same(artifact, result);
        Assert.Equal(
            new[]
            {
                "verifyAndPublish",
                "recordArtifact",
                "markCompleted",
                "writeDiagnostics",
                "deleteSandbox"
            },
            order);
    }

    [Fact]
    public async Task CompleteAsync_WhenWriteDiagnosticsFails_ShouldKeepPublishedAndPropagate()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-recorder-finalization-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var published = Path.Combine(root, "capture.mp4");
            await File.WriteAllBytesAsync(published, new byte[] { 1, 2, 3, 4 });
            var artifact = new RecordingArtifactVerification(
                "raw.mp4",
                published,
                Warning: null);
            var diagnosticsFailure = new IOException("diagnostics disk full");
            var sandboxDeleted = false;

            var exception = await Assert.ThrowsAsync<IOException>(() =>
                RecordFinalization.CompleteAsync(
                    new FinalizationCallbacks
                    {
                        VerifyAndPublish = _ => Task.FromResult(artifact),
                        RecordArtifact = _ => { },
                        MarkCompleted = () => { },
                        WriteDiagnostics = () => Task.FromException(diagnosticsFailure),
                        DeleteSandbox = () =>
                        {
                            sandboxDeleted = true;
                            return Task.CompletedTask;
                        }
                    },
                    CancellationToken.None));

            Assert.Same(diagnosticsFailure, exception);
            // Diagnostics are evidence, not the artifact: the verified,
            // published recording survives a diagnostics failure.
            Assert.True(File.Exists(published));
            Assert.False(sandboxDeleted);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task CompleteAsync_WhenCanceledDuringWriteDiagnostics_ShouldNotDeleteSandboxOrLeavePublishedFile()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-recorder-finalization-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var published = Path.Combine(root, "capture.mp4");
            await File.WriteAllBytesAsync(published, new byte[] { 1, 2, 3, 4 });
            using var cancellation = new CancellationTokenSource();
            var artifact = new RecordingArtifactVerification(
                "raw.mp4",
                published,
                Warning: null);
            var sandboxDeleted = false;

            // WriteDiagnostics runs on CancellationToken.None in
            // production, so a Ctrl+C landing during it is only observed
            // by the post-diagnostics check, still inside rollback.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                RecordFinalization.CompleteAsync(
                    new FinalizationCallbacks
                    {
                        VerifyAndPublish = _ => Task.FromResult(artifact),
                        RecordArtifact = _ => { },
                        MarkCompleted = () => { },
                        WriteDiagnostics = () =>
                        {
                            cancellation.Cancel();
                            return Task.CompletedTask;
                        },
                        DeleteSandbox = () =>
                        {
                            sandboxDeleted = true;
                            return Task.CompletedTask;
                        }
                    },
                    cancellation.Token));

            Assert.False(File.Exists(published));
            Assert.False(sandboxDeleted);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task CompleteAsync_WhenDeleteSandboxFails_ShouldKeepPublishedAndSucceed()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-recorder-finalization-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var published = Path.Combine(root, "capture.mp4");
            await File.WriteAllBytesAsync(published, new byte[] { 1, 2, 3, 4 });
            var artifact = new RecordingArtifactVerification(
                "raw.mp4",
                published,
                Warning: null);
            var sandboxFailure = new IOException("sandbox locked");
            var diagnosticsWritten = false;

            // Cleanup is best-effort: a locked sandbox warns but neither
            // fails the run nor destroys the verified published file.
            var result = await RecordFinalization.CompleteAsync(
                new FinalizationCallbacks
                {
                    VerifyAndPublish = _ => Task.FromResult(artifact),
                    RecordArtifact = _ => { },
                    MarkCompleted = () => { },
                    WriteDiagnostics = () =>
                    {
                        diagnosticsWritten = true;
                        return Task.CompletedTask;
                    },
                    DeleteSandbox = () => Task.FromException(sandboxFailure)
                },
                CancellationToken.None);

            Assert.Same(artifact, result);
            Assert.True(diagnosticsWritten);
            Assert.True(File.Exists(published));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task CompleteAsync_WhenRollbackCannotRemovePublished_ShouldPropagateOriginalAndKeepFile()
    {
        // Removal refused: on Unix a read-only parent directory makes
        // File.Delete throw; on Windows the equivalent refused-delete is a
        // sharing violation, which is not reproducible portably here, so
        // this case is exercised on Unix runners only.
        if (OperatingSystem.IsWindows())
            return;

        var root = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-recorder-finalization-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var published = Path.Combine(root, "capture.mp4");
        try
        {
            await File.WriteAllBytesAsync(published, new byte[] { 1, 2, 3, 4 });
            var artifact = new RecordingArtifactVerification(
                "raw.mp4",
                published,
                Warning: null);
            using var cancellation = new CancellationTokenSource();

            // Probe file created before restricting the directory: if the
            // restrictive mode still allows deletion (root / CAP_DAC_OVERRIDE
            // bypasses mode bits), this case cannot inject the rollback
            // failure and is skipped instead of false-failing.
            var probe = Path.Combine(root, "probe.tmp");
            await File.WriteAllBytesAsync(probe, new byte[] { 1 });

            File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try
            {
                try
                {
                    File.Delete(probe);
                }
                catch (Exception)
                {
                }

                if (!File.Exists(probe))
                    return;

                // Cancellation after publication arms rollback; removal is
                // refused by the read-only directory.
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    RecordFinalization.CompleteAsync(
                        new FinalizationCallbacks
                        {
                            VerifyAndPublish = _ =>
                            {
                                cancellation.Cancel();
                                return Task.FromResult(artifact);
                            },
                            RecordArtifact = _ => { },
                            MarkCompleted = () => { },
                            WriteDiagnostics = () => Task.CompletedTask,
                            DeleteSandbox = () => Task.CompletedTask
                        },
                        cancellation.Token));

                // The original failure propagates; the published file
                // remains (and is reported on stderr by the rollback path)
                // instead of being silently claimed removed.
                Assert.True(File.Exists(published));
            }
            finally
            {
                File.SetUnixFileMode(
                    root,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
