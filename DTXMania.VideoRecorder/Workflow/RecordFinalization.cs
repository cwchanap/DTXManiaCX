using DTXMania.VideoRecorder.Media;

namespace DTXMania.VideoRecorder.Workflow;

/// <summary>
/// Owns the narrow post-verification success boundary. Cancellation is checked
/// after verification returns and before any completion or sandbox deletion so
/// a late Ctrl+C cannot turn a copy in progress into a successful run. The
/// rollback-protected region starts immediately after publication returns —
/// before either cancellation check — so a failure or cancellation at any
/// later step (checks, diagnostics, sandbox deletion) removes the published
/// file and a nonzero exit never leaves a published MP4.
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
            await callbacks.WriteDiagnostics().ConfigureAwait(false);
            // WriteDiagnostics runs on CancellationToken.None (its
            // File.WriteAllTextAsync must finish evidence even when
            // cancelled), so a Ctrl+C landing during it is only observed
            // here — still inside the rollback region.
            cancellationToken.ThrowIfCancellationRequested();
            await callbacks.DeleteSandbox().ConfigureAwait(false);
        }
        catch
        {
            // A nonzero exit must never leave a published MP4: the artifact
            // passed verification, but a later step (cancellation check,
            // completion evidence, sandbox deletion) failed, so the run did
            // not succeed. Remove the just-published file best-effort and
            // propagate the original failure. Missing files are tolerated
            // (a fake or concurrent callback may name one). When removal
            // itself is refused (e.g. a Windows reader holds the file
            // without delete sharing), say so with the remaining path
            // instead of silently claiming a rollback that did not happen;
            // the original failure stays the reported error.
            if (!TryDeletePublished(artifact.PublishedPath, out var rollbackError)
                && File.Exists(artifact.PublishedPath))
            {
                Console.Error.WriteLine(
                    $"Warning: rollback could not remove published file '{artifact.PublishedPath}': {rollbackError}");
            }

            throw;
        }

        return artifact;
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
