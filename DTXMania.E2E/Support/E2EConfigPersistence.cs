using DTXMania.E2E.Fixtures;
using DTXMania.Game.Lib.Config;

namespace DTXMania.E2E.Support;

/// <summary>
/// Post-run persistence helpers for a finished E2E run. Persistence proofs
/// read the raw rows through <see cref="SqliteConfigStore"/> — a
/// ConfigManager load can rewrite the database when migrations fire,
/// manufacturing the very state under test.
/// </summary>
/// <remarks>
/// The builder preseeds this database before launch, so its existence proves
/// nothing: a persistence test must edit a value away from its seed during
/// the run and assert the stored value diverged (or that a seeded row was
/// removed).
/// </remarks>
public static class E2EConfigPersistence
{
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
