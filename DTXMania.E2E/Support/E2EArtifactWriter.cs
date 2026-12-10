using System.Text;
using System.Text.Json;
using DTXMania.E2E.Fixtures;

namespace DTXMania.E2E.Support;

public static class E2EArtifactWriter
{
    public static async Task WriteTextAsync(E2EFixture fixture, string fileName, string content)
    {
        var path = GetArtifactPath(fixture, fileName);
        await File.WriteAllTextAsync(path, content, Encoding.UTF8);
    }

    public static async Task WriteJsonAsync(E2EFixture fixture, string fileName, object value)
    {
        var path = GetArtifactPath(fixture, fileName);
        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, value, new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// Copies fixture chart/audio inputs as evidence. The seeded config.db is
    /// deliberately NOT copied here (callers invoke this from <c>finally</c>
    /// while the game process bundle may still be alive); persistence is proven
    /// by explicitly loading the database via <see cref="E2EConfigPersistence"/>
    /// or reading raw rows, so no config artifact is required.
    /// </summary>
    public static void CopyFixtureFiles(E2EFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        Directory.CreateDirectory(fixture.ArtifactRoot);
        // A test may swap the generated .dtx for another chart format (HPA-693 tab import).
        if (File.Exists(fixture.ChartPath))
            File.Copy(fixture.ChartPath, Path.Combine(fixture.ArtifactRoot, "autoplay-smoke.dtx"), overwrite: true);
        File.Copy(fixture.AudioPath, Path.Combine(fixture.ArtifactRoot, E2EFixtureBuilder.AudioFileName), overwrite: true);

        // Render fixture (HPA-1019): also copy the chart and its three WAVs
        // under their original names so the artifact can reproduce the render.
        // Live fixtures have none of these files and keep the layout above.
        var audioDirectory = Path.GetDirectoryName(fixture.AudioPath);
        if (audioDirectory != null
            && File.Exists(Path.Combine(audioDirectory, E2EFixtureBuilder.RenderChipFileName)))
        {
            File.Copy(
                fixture.ChartPath,
                Path.Combine(fixture.ArtifactRoot, Path.GetFileName(fixture.ChartPath)),
                overwrite: true);
            foreach (var name in new[]
                     {
                         E2EFixtureBuilder.RenderChipFileName,
                         E2EFixtureBuilder.RenderBgmFileName,
                         E2EFixtureBuilder.RenderPreviewFileName
                     })
            {
                var source = Path.Combine(audioDirectory, name);
                if (File.Exists(source))
                {
                    File.Copy(source, Path.Combine(fixture.ArtifactRoot, name), overwrite: true);
                }
            }
        }
    }

    private static string GetArtifactPath(E2EFixture fixture, string fileName)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        Directory.CreateDirectory(fixture.ArtifactRoot);
        return Path.Combine(fixture.ArtifactRoot, fileName);
    }
}
