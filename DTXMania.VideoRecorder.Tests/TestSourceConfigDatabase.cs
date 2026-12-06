using Microsoft.Data.Sqlite;

namespace DTXMania.VideoRecorder.Tests;

/// <summary>
/// Test-only writer that plants v1 (or deliberately malformed) source
/// config databases for recorder tests. This is NOT a production writer:
/// production always builds config.db through the game's ConfigManager,
/// and the recorder itself only ever opens the source database read-only.
/// </summary>
internal static class TestSourceConfigDatabase
{
    public const string DatabaseFileName = "config.db";

    /// <summary>
    /// Best-effort cleanup of a temp directory that held config.db files. A pooled
    /// SQLite handle (or a scanner) can keep config.db locked on Windows for a moment
    /// after the connection disposes, so clear the pools and retry briefly; a handle
    /// that outlives the retries must never fail a test over leftover temp files.
    /// </summary>
    internal static void DeleteDirectory(string path)
    {
        const int maxAttempts = 5;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            SqliteConnection.ClearAllPools();
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == maxAttempts)
                    return;
                Thread.Sleep(100);
            }
        }
    }

    internal static string Create(
        string sourceRoot,
        IReadOnlyDictionary<string, string> rows,
        int userVersion = 1,
        bool createConfigEntriesTable = true)
    {
        Directory.CreateDirectory(sourceRoot);
        var databasePath = Path.Combine(sourceRoot, DatabaseFileName);

        if (userVersion == 1 && createConfigEntriesTable)
        {
            // Ordinary valid v1 fixtures are seeded through the shared linked
            // store — the same schema/writer shape production uses — instead of
            // hand-rolled SQL.
            new VideoRecorder.Config.SqliteConfigStore(databasePath).Save(rows);
            return databasePath;
        }

        // Raw SQL below exists only to plant deliberately malformed fixtures
        // (missing ConfigEntries table, unsupported user_version) that the
        // shared store can never produce.
        // The builder escapes path-hostile characters (';', '"') and Pooling=false
        // guarantees disposing the connection releases the config.db handle, so
        // callers can delete the source root right after Create.
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false,
            }.ToString());
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (createConfigEntriesTable)
        {
            ExecuteNonQuery(
                connection,
                transaction,
                "CREATE TABLE ConfigEntries (" +
                "Key TEXT PRIMARY KEY NOT NULL, " +
                "Value TEXT NOT NULL)");
        }

        ExecuteNonQuery(connection, transaction, $"PRAGMA user_version = {userVersion};");

        if (createConfigEntriesTable)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO ConfigEntries (Key, Value) VALUES ($key, $value)";
            var keyParameter = insert.Parameters.AddWithValue("$key", string.Empty);
            var valueParameter = insert.Parameters.AddWithValue("$value", string.Empty);
            foreach (var pair in rows)
            {
                keyParameter.Value = pair.Key;
                valueParameter.Value = pair.Value;
                insert.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        return databasePath;
    }

    /// <summary>
    /// Canonical valid v1 row set: absolute SongRoot.N/SystemSkinRoot under
    /// <paramref name="pathRoot"/>, default skin token, recorder-owned keys
    /// in their non-recording state, plus representative user rows.
    /// </summary>
    internal static Dictionary<string, string> BuildValidRows(
        string pathRoot,
        params string[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SkinPath"] = "Default",
            ["SongRoot.0"] = Path.Combine(pathRoot, "Songs"),
            ["SystemSkinRoot"] = Path.Combine(pathRoot, "System"),
            ["ScreenWidth"] = "1920",
            ["ScreenHeight"] = "1080",
            ["FullScreen"] = "True",
            ["ScrollSpeed"] = "50",
            ["PlaySpeedPercent"] = "100",
            ["PitchSemitones"] = "0",
            ["EnableGameApi"] = "False",
            ["GameApiPort"] = "8080",
            ["GameApiKey"] = "source-key",
            // No AutoPlay row: a source database without AutoPlay.{lane} rows means
            // manual play, and the recorder owns the full-lane rows it patches in.
            ["NoFail"] = "False"
        };

        foreach (var item in overrides)
        {
            var parts = item.Split('=', 2);
            values[parts[0]] = parts[1];
        }

        return values;
    }

    private static void ExecuteNonQuery(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string commandText)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = commandText;
        command.ExecuteNonQuery();
    }
}
