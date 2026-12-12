using DTXMania.VideoRecorder.Media;

namespace DTXMania.VideoRecorder.Workflow;

/// <summary>
/// Owns the narrow post-verification success boundary. Cancellation is checked
/// after verification returns and before any completion or sandbox deletion so
/// a late Ctrl+C cannot turn a copy in progress into a successful run. The
/// rollback-protected region covers the cancellation checks around
/// publication/completion evidence: cancellation there removes the published
/// file so an aborted run never looks successful. Diagnostics and sandbox
/// cleanup are different: both are secondary to an already verified,
/// published artifact, so their failures warn (diagnostics also propagates)
/// without deleting the recording.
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
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            callbacks.RecordArtifact(artifact);
            cancellationToken.ThrowIfCancellationRequested();
            callbacks.MarkCompleted();
        }
        catch
        {
            RollbackPublished(artifact);
            throw;
        }

        // Diagnostics are evidence about the artifact, not the artifact: a
        // failed write propagates (the caller marks the run failed and
        // retries the write best-effort) but must not delete the verified
        // recording that was just published.
        try
        {
            await callbacks.WriteDiagnostics().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Console.Error.WriteLine(
                $"Warning: recorder diagnostics could not be written: {exception.Message} " +
                $"Published file kept at '{artifact.PublishedPath}'.");
            throw;
        }

        // WriteDiagnostics runs on CancellationToken.None (its
        // File.WriteAllTextAsync must finish evidence even when cancelled),
        // so a Ctrl+C landing during it is only observed here — an explicit
        // abort still rolls back the publication.
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            RollbackPublished(artifact);
            throw;
        }

        // Sandbox cleanup is best-effort: a temp file still locked briefly
        // after the game exits must not fail the run or destroy the
        // verified recording (the sandbox itself also deletes best-effort).
        try
        {
            await callbacks.DeleteSandbox().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(
                $"Warning: recorder sandbox cleanup failed: {exception.Message} " +
                $"Published file kept at '{artifact.PublishedPath}'.");
        }

        return artifact;
    }

    // Rollback for an aborted run: remove the just-published file
    // best-effort and let the original failure propagate. Missing files
    // are tolerated (a fake or concurrent callback may name one). When
    // removal itself is refused (e.g. a Windows reader holds the file
    // without delete sharing), say so with the remaining path instead of
    // silently claiming a rollback that did not happen.
    private static void RollbackPublished(RecordingArtifactVerification artifact)
    {
        if (!TryDeletePublished(artifact.PublishedPath, out var rollbackError)
            && File.Exists(artifact.PublishedPath))
        {
            Console.Error.WriteLine(
                $"Warning: rollback could not remove published file '{artifact.PublishedPath}': {rollbackError}");
        }
    }

    private static bool TryDeletePublished(string publishedPath, out string? error)
    {
        error = null;
        try
        {
            if (!File.Exists(publishedPath))
                return true;

            File.Delete(publishedPath);
            return !File.Exists(publishedPath);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            error = exception.Message;
            return false;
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
