using DTXMania.E2E.Fixtures;
using DTXMania.Game.Lib.Config;

namespace DTXMania.E2E.Support;

/// <summary>
/// Post-run persistence reader for a finished E2E run. Loads the fixture's
/// authoritative SQLite config database through the production
/// <see cref="ConfigManager"/> explicit-path constructor — no process-global
/// <c>DTXMANIA_APPDATA_ROOT</c> mutation.
/// </summary>
/// <remarks>
/// The builder preseeds this database before launch, so its existence proves
/// nothing: a persistence test must edit a value away from its seed during
/// the run and assert the stored value diverged (or that a seeded row was
/// removed). Callers that only need row-level evidence can read the raw rows
/// through <see cref="SqliteConfigStore"/> instead.
/// </remarks>
public static class E2EConfigPersistence
{
    public static ConfigManager LoadPersistedConfig(E2EFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        var manager = new ConfigManager(
            fixture.ConfigDatabasePath,
            Path.Combine(fixture.AppDataRoot, "Config.ini"));
        manager.LoadConfig();
        return manager;
    }

    /// <summary>
    /// Overlays additional rows onto the fixture's seeded config.db before
    /// launch (or between runs). The store's snapshot semantics replace the
    /// complete row set, so the existing rows are read, overlaid and written
    /// back in one transaction.
    /// </summary>
    public static void SeedRows(E2EFixture fixture, IReadOnlyDictionary<string, string> rows)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        ArgumentNullException.ThrowIfNull(rows);

        var store = new SqliteConfigStore(fixture.ConfigDatabasePath);
        var merged = new Dictionary<string, string>(store.Load(), StringComparer.Ordinal);
        foreach (var pair in rows)
        {
            merged[pair.Key] = pair.Value;
        }
        store.Save(merged);
    }

    /// <summary>Reads the raw persisted rows without any config parsing.</summary>
    public static IReadOnlyDictionary<string, string> LoadRows(E2EFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        return new SqliteConfigStore(fixture.ConfigDatabasePath).Load();
    }
}
