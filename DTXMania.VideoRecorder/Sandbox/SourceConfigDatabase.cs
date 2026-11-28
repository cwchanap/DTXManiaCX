using DTXMania.VideoRecorder.Config;

namespace DTXMania.VideoRecorder.Sandbox;

/// <summary>
/// Read-only access to the authoritative v1 source configuration database
/// (<c>&lt;source-app-data&gt;/config.db</c>) written by the game's
/// ConfigManager. Loading delegates to the shared <see cref="SqliteConfigStore"/>
/// (linked source from the game project), so both sides validate the schema
/// identically. The recorder never writes or copies the source database (no
/// config.db, -wal, or -shm writes anywhere in recorder code) — rows are only
/// loaded into memory to seed the sandbox's own config.db.
/// </summary>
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
