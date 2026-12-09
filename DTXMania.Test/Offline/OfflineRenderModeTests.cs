using System;
using System.IO;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Offline;

namespace DTXMania.Test.Offline;

[Trait("Category", "Unit")]
public sealed class OfflineRenderModeTests : IDisposable
{
    private static readonly string EnvironmentVariable =
        GameConstants.OfflineCapture.RenderDirectoryEnvironmentVariable;

    private readonly string? _originalValue = Environment.GetEnvironmentVariable(EnvironmentVariable);

    [Fact]
    public void ResolveOutputDirectory_WhenUnset_ShouldDisableFeature()
    {
        Environment.SetEnvironmentVariable(EnvironmentVariable, null);

        Assert.Null(OfflineRenderMode.ResolveOutputDirectory());
    }

    [Fact]
    public void ResolveOutputDirectory_WhenValueIsWhitespace_ShouldFailClearly()
    {
        Environment.SetEnvironmentVariable(EnvironmentVariable, "   ");

        var exception = Assert.Throws<InvalidOperationException>(
            () => OfflineRenderMode.ResolveOutputDirectory());

        Assert.Contains(EnvironmentVariable, exception.Message, StringComparison.Ordinal);
        Assert.Contains("blank", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unset", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResolveOutputDirectory_WhenValueIsRelative_ShouldFailClearly()
    {
        Environment.SetEnvironmentVariable(EnvironmentVariable, "relative/render");

        var exception = Assert.Throws<InvalidOperationException>(
            () => OfflineRenderMode.ResolveOutputDirectory());

        Assert.Contains(EnvironmentVariable, exception.Message, StringComparison.Ordinal);
        Assert.Contains("absolute", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResolveOutputDirectory_WhenAbsolute_ShouldCreateAndNormalizeDirectory()
    {
        var target = Path.Combine(
            Path.GetTempPath(),
            "hpa1019-render-dir-" + Guid.NewGuid().ToString("N"),
            "nested");
        Environment.SetEnvironmentVariable(EnvironmentVariable, target);

        var resolved = OfflineRenderMode.ResolveOutputDirectory();

        Assert.NotNull(resolved);
        Assert.Equal(Path.GetFullPath(target), resolved);
        Assert.True(Directory.Exists(resolved));
        Directory.Delete(Path.GetDirectoryName(resolved)!, recursive: true);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(EnvironmentVariable, _originalValue);
    }
}
