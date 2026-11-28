namespace DTXMania.E2E.Fixtures;

/// <param name="ConfigDatabasePath">
/// Authoritative SQLite config database seeded by the builder before launch
/// with the fixture's canonical v1 rows. Post-run persistence assertions must
/// prove the game changed a value away from its seeded state — the preseeded
/// database's existence alone is not evidence the game saved anything.
/// </param>
public sealed record E2EFixture(
    string RunRoot,
    string AppDataRoot,
    string SkinRoot,
    string DtxRoot,
    string SongDirectory,
    string ConfigDatabasePath,
    string ChartPath,
    string AudioPath,
    string ArtifactRoot,
    int ApiPort,
    string ApiKey)
{
    public Uri ApiBaseUri => new($"http://127.0.0.1:{ApiPort}/");
    public Uri JsonRpcUri => new($"http://127.0.0.1:{ApiPort}/jsonrpc");
}
