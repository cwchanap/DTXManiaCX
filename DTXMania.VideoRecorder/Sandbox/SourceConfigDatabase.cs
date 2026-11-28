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
    /// <para>
    /// WAL-mode sources are rejected before opening. Empirically (verified
    /// with a live WAL writer and a cleanly closed WAL database) and per the
    /// authoritative SQLite WAL documentation ("The opening process must have
    /// write privileges for the -shm wal-index shared memory file ... or else
    /// write access on the directory containing the database file"):
    /// opening a WAL-mode database at all — even with SQLite read-only mode —
    /// either writes reader marks into an existing -shm through mmap or
    /// physically creates -wal/-shm sidecars. That would violate the
    /// recorder's guarantee to never modify the source config.db/-wal/-shm.
    /// Rollback-journal databases — the only kind the game's ConfigManager
    /// ever writes, since nothing sets journal_mode — never gain sidecars
    /// from a read-only open, so the guarantee holds for every in-contract
    /// source. A WAL-mode config.db can only exist after out-of-band manual
    /// conversion, so rejecting it affects no game-produced database.
    /// </para>
    /// <para>
    /// Residual race, documented rather than silently ignored: the header
    /// sniff and the SQLite open are separate operations, so a source
    /// converted to WAL or replaced in between could still acquire sidecars
    /// from the open. No application-level mechanism closes that window
    /// without either copying the database (prohibited), silently misreading
    /// live content (immutable=1 skips locking AND ignores WAL content), or
    /// platform-fragile filesystem links — see the task report for the full
    /// analysis. The game never performs such a conversion or replacement
    /// (no journal_mode is ever set; the store writes in place through
    /// SQLite), so the race requires manual interference inside a microsecond
    /// window. The post-open verification below ensures even that failure is
    /// LOUD: the load fails instead of silently returning rows after a
    /// physical violation.
    /// </para>
    /// </remarks>
    internal static IReadOnlyDictionary<string, string> Load(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        RejectWalModeSource(databasePath);
        var walPath = databasePath + "-wal";
        var shmPath = databasePath + "-shm";
        var walExistedBefore = File.Exists(walPath);
        var shmExistedBefore = File.Exists(shmPath);

        var rows = new SqliteConfigStore(databasePath).Load();

        // Never-silent verification: if the source was converted to WAL or
        // replaced between the sniff and the open, the open may have created
        // or modified sidecars. That cannot be prevented at this API level,
        // but it must not pass silently — fail the load and discard the rows.
        if (IsWalModeHeader(databasePath)
            || (!walExistedBefore && File.Exists(walPath))
            || (!shmExistedBefore && File.Exists(shmPath)))
        {
            throw new InvalidOperationException(
                $"Source config database '{databasePath}' changed to WAL journal mode or gained -wal/-shm " +
                "sidecar files while it was being read. The read results are discarded because the open may " +
                "have created or modified source sidecars, which the recorder's read-only guarantee forbids. " +
                "Do not convert or replace the database while dtx-video is loading it.");
        }

        return rows;
    }

    /// <summary>
    /// Detects the journal mode from the database header's file-format
    /// read/write version bytes (offsets 18/19 within the 100-byte header
    /// prefix: 1 = rollback journal, 2 = WAL — stable since SQLite 3.7.0)
    /// using plain file I/O, so the check itself never opens the database and
    /// cannot create or modify sidecars. The WAL test applies only when the
    /// full prefix carries the SQLite magic string; anything else passes
    /// through so the SQLite open reports it as invalid with better detail.
    /// </summary>
    private static void RejectWalModeSource(string databasePath)
    {
        if (!IsWalModeHeader(databasePath))
        {
            return;
        }

        throw new InvalidOperationException(
            $"Source config database '{databasePath}' is in WAL journal mode, which the game never writes. " +
            "Reading a WAL-mode database would create or modify its -wal/-shm sidecar files, " +
            "violating the recorder's read-only source guarantee. " +
            "Convert it back with: sqlite3 config.db \"PRAGMA journal_mode=DELETE;\" then retry dtx-video.");
    }

    private static bool IsWalModeHeader(string databasePath)
    {
        const int WalFormatVersion = 2;
        const int HeaderPrefixLength = 100;
        // "SQLite format 3\0" — the magic every valid SQLite database header starts with.
        byte[] magic = { 0x53, 0x51, 0x4C, 0x69, 0x74, 0x65, 0x20, 0x66, 0x6F, 0x72, 0x6D, 0x61, 0x74, 0x20, 0x33, 0x00 };
        byte[] header = new byte[HeaderPrefixLength];
        int total = 0;
        using (var stream = new FileStream(
                   databasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            // Loop to fill the full prefix: a single Read may legally return
            // fewer bytes than requested even when the file is long enough.
            while (total < header.Length)
            {
                int read = stream.Read(header, total, header.Length - total);
                if (read == 0)
                {
                    break;
                }
                total += read;
            }
        }

        if (total < HeaderPrefixLength)
        {
            return false;
        }

        for (var i = 0; i < magic.Length; i++)
        {
            if (header[i] != magic[i])
            {
                return false;
            }
        }

        return header[18] == WalFormatVersion || header[19] == WalFormatVersion;
    }
}
