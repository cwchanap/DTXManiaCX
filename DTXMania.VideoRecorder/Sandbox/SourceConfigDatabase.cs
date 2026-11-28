using DTXMania.VideoRecorder.Config;

namespace DTXMania.VideoRecorder.Sandbox;

/// <summary>
/// Read-only access to the authoritative v1 source configuration database
/// (<c>&lt;source-app-data&gt;/config.db</c>) written by the game's
/// ConfigManager. Loading delegates to the shared <see cref="SqliteConfigStore"/>
/// (linked source from the game project), so both sides validate the schema
/// identically. The recorder never writes source data itself: rows are only
/// loaded into memory to seed the sandbox's own config.db, and no recorder
/// code copies, writes, or moves config.db/-wal/-shm.
/// </summary>
/// <remarks>
/// WAL-mode sources are read through SQLite's normal read-only path. Per the
/// design ruling ("allow WAL coordination"), opening a WAL database read-only
/// may create or update the -shm wal-index purely as reader coordination —
/// that is mmap coordination memory, not source data. The source config.db
/// and -wal content stays byte-read-only: SQLite never writes database or WAL
/// content from a read-only connection. This preserves live WAL support: a
/// committed row still resident only in the WAL is part of the logical
/// snapshot the sandbox receives (covered by a live-writer regression test).
/// </remarks>
internal static class SourceConfigDatabase
{
    internal const string DatabaseFileName = "config.db";

    internal static string GetDatabasePath(string sourceRoot) =>
        Path.Combine(sourceRoot, DatabaseFileName);

    /// <summary>
    /// Loads the complete key/value snapshot from an existing v1 database,
    /// opened READ-ONLY through the shared store. Fails loudly when the
    /// database is unreadable, has an unsupported schema version, or is
    /// missing the <c>ConfigEntries</c> table.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> Load(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        return new SqliteConfigStore(databasePath).Load();
    }
}
