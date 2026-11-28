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
/// SQLite's read-only path for WAL-mode sources may create or update the -shm
/// wal-index and may create an empty -wal if none exists; SQLite may remove
/// these sidecars on close. A read-only connection does not write existing
/// database or WAL content, and reads committed rows still resident in the WAL.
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
