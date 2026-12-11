using DTXMania.VideoRecorder.Media;

namespace DTXMania.VideoRecorder.Workflow;

/// <summary>
/// Owns the narrow post-verification success boundary. Cancellation is checked
/// after verification returns and before any completion or sandbox deletion so
/// a late Ctrl+C cannot turn a copy in progress into a successful run, and a
/// post-commit failure (diagnostics, sandbox deletion) removes the published
/// file so a nonzero exit never leaves a published MP4.
/// </summary>
internal static class RecordFinalization
{
    internal static async Task<RecordingArtifactVerification> CompleteAsync(
        FinalizationCallbacks callbacks,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(callbacks);
        ArgumentNullException.ThrowIfNull(callbacks.VerifyAndPublish);
        ArgumentNullException.ThrowIfNull(callbacks.RecordArtifact);
        ArgumentNullException.ThrowIfNull(callbacks.MarkCompleted);
        ArgumentNullException.ThrowIfNull(callbacks.WriteDiagnostics);
        ArgumentNullException.ThrowIfNull(callbacks.DeleteSandbox);

        var artifact = await callbacks.VerifyAndPublish(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        callbacks.RecordArtifact(artifact);
        cancellationToken.ThrowIfCancellationRequested();
        callbacks.MarkCompleted();
        try
        {
            await callbacks.WriteDiagnostics().ConfigureAwait(false);
            await callbacks.DeleteSandbox().ConfigureAwait(false);
        }
        catch
        {
            // A nonzero exit must never leave a published MP4: the artifact
            // passed verification, but completion evidence (diagnostics) or
            // sandbox deletion failed, so the run did not succeed. Remove the
            // just-published file best-effort and propagate the original
            // failure. Missing files are tolerated (a fake or concurrent
            // callback may name one).
            TryDeletePublished(artifact.PublishedPath);
            throw;
        }
        return artifact;
    }

    private static void TryDeletePublished(string publishedPath)
    {
        try
        {
            if (File.Exists(publishedPath))
                File.Delete(publishedPath);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>
/// The finalization callbacks invoked by <see cref="RecordFinalization.CompleteAsync"/>
/// in a fixed order: verifyAndPublish -> recordArtifact -> markCompleted ->
/// writeDiagnostics -> deleteSandbox.
/// </summary>
internal sealed record FinalizationCallbacks
{
    public required Func<CancellationToken, Task<RecordingArtifactVerification>> VerifyAndPublish { get; init; }
    public required Action<RecordingArtifactVerification> RecordArtifact { get; init; }
    public required Action MarkCompleted { get; init; }
    public required Func<Task> WriteDiagnostics { get; init; }
    public required Func<Task> DeleteSandbox { get; init; }
}
