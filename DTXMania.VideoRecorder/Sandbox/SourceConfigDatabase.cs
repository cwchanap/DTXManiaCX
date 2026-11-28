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
    /// <remarks>
    /// WAL-mode sources are rejected before opening. Empirically (verified
    /// with a live WAL writer and a cleanly closed WAL database): opening a
    /// WAL-mode database at all — even with SQLite read-only mode — either
    /// writes reader marks into an existing -shm through mmap or physically
    /// creates -wal/-shm sidecars that did not exist. That would violate the
    /// recorder's guarantee to never modify the source config.db/-wal/-shm.
    /// Rollback-journal databases — the only kind the game's ConfigManager
    /// ever writes, since nothing sets journal_mode — never gain sidecars
    /// from a read-only open, so the guarantee holds for every in-contract
    /// source. A WAL-mode config.db can only exist after out-of-band manual
    /// conversion, so rejecting it affects no game-produced database.
    /// </remarks>
    internal static IReadOnlyDictionary<string, string> Load(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        RejectWalModeSource(databasePath);
        return new SqliteConfigStore(databasePath).Load();
    }

    /// <summary>
    /// Detects the journal mode from the database header's file-format
    /// read/write version bytes (offsets 18/19: 1 = rollback journal,
    /// 2 = WAL — stable since SQLite 3.7.0) using plain file I/O, so the
    /// check itself never opens the database and cannot create or modify
    /// sidecars. Files too short to hold a header pass through: the SQLite
    /// open below reports them as invalid with better detail.
    /// </summary>
    private static void RejectWalModeSource(string databasePath)
    {
        const int WalFormatVersion = 2;
        byte[] header = new byte[20];
        int read;
        using (var stream = new FileStream(
                   databasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            read = stream.Read(header, 0, header.Length);
        }

        if (read >= header.Length &&
            (header[18] == WalFormatVersion || header[19] == WalFormatVersion))
        {
            throw new InvalidOperationException(
                $"Source config database '{databasePath}' is in WAL journal mode, which the game never writes. " +
                "Reading a WAL-mode database would create or modify its -wal/-shm sidecar files, " +
                "violating the recorder's read-only source guarantee. " +
                "Convert it back with: sqlite3 config.db \"PRAGMA journal_mode=DELETE;\" then retry dtx-video.");
        }
    }
}
