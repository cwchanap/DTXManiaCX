using System.Collections.Concurrent;

namespace DTXMania.Test.Helpers;

/// <summary>Best-effort cleanup for unique temp files/directories created by test fixtures.</summary>
internal static class TestTempArtifactTracker
{
    private static readonly ConcurrentQueue<string> _directories = new();
    private static readonly ConcurrentQueue<string> _files = new();

    static TestTempArtifactTracker()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            while (_files.TryDequeue(out var file))
            {
                try { File.Delete(file); } catch { /* best-effort test cleanup */ }
                try { File.Delete(file + "-wal"); } catch { /* best-effort test cleanup */ }
                try { File.Delete(file + "-shm"); } catch { /* best-effort test cleanup */ }
            }
            while (_directories.TryDequeue(out var directory))
            {
                try { Directory.Delete(directory, recursive: true); } catch { /* best-effort test cleanup */ }
            }
        };
    }

    internal static void RegisterDirectory(string path) => _directories.Enqueue(path);
    internal static void RegisterFile(string path) => _files.Enqueue(path);
}
