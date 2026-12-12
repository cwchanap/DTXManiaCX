using DTXMania.Automation.Process;
using DTXMania.VideoRecorder.Sandbox;
using DTXMania.VideoRecorder.Workflow;

namespace DTXMania.VideoRecorder.Tests.Workflow;

[Collection("Environment Mutation Tests")]
public sealed class RecorderGameLaunchPolicyTests
{
    [Fact]
    public void ResolveTarget_FromRepositoryRoot()
    {
        var repo = CreateFakeRepo();
        try
        {
            var resolved = RecorderGameLaunchPolicy.ResolveTarget(repo);

            Assert.Equal(Path.GetFullPath(repo), resolved.RepositoryRoot);
            Assert.Equal(resolved.RepositoryRoot, resolved.WorkingDirectory);
            Assert.Equal(GameLaunchKind.Project, resolved.Target.Kind);
            Assert.Equal(
                Path.GetFullPath(Path.Combine(repo, GameProjectPaths.Current)),
                resolved.Target.Path);
            Assert.True(File.Exists(resolved.Target.Path));
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void ResolveTarget_FromNestedDirectory()
    {
        var repo = CreateFakeRepo();
        var nested = Path.Combine(repo, "DTXMania.Game", "Properties");
        Directory.CreateDirectory(nested);
        try
        {
            var resolved = RecorderGameLaunchPolicy.ResolveTarget(nested);

            Assert.Equal(Path.GetFullPath(repo), resolved.RepositoryRoot);
            Assert.Equal(
                Path.GetFullPath(Path.Combine(repo, GameProjectPaths.Current)),
                resolved.Target.Path);
        }
        finally
        {
            Delete(repo);
        }
    }

    [Fact]
    public void CreateOptions_PreservesResolvedTarget()
    {
        var repo = CreateFakeRepo();
        var sourceRoot = CreateSandboxSourceRoot();
        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);
            var resolved = RecorderGameLaunchPolicy.ResolveTarget(repo);

            var options = RecorderGameLaunchPolicy.CreateOptions(sandbox, resolved);

            Assert.Equal(resolved.WorkingDirectory, options.WorkingDirectory);
            Assert.Equal(resolved.Target, options.Target);
            Assert.Equal(sandbox.AppDataRoot, options.AppDataRoot);
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
            Delete(repo);
        }
    }

    [Fact]
    public void CreateOptions_AddsFreshLaunchToken()
    {
        var repo = CreateFakeRepo();
        var sourceRoot = CreateSandboxSourceRoot();
        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);
            var resolved = RecorderGameLaunchPolicy.ResolveTarget(repo);

            var first = RecorderGameLaunchPolicy.CreateOptions(sandbox, resolved);
            var second = RecorderGameLaunchPolicy.CreateOptions(sandbox, resolved);

            Assert.False(string.IsNullOrWhiteSpace(first.LaunchToken));
            Assert.False(string.IsNullOrWhiteSpace(second.LaunchToken));
            Assert.NotEqual(first.LaunchToken, second.LaunchToken);
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
            Delete(repo);
        }
    }

    [Fact]
    public void CreateOptions_UsesNoBuildDebugArguments()
    {
        var repo = CreateFakeRepo();
        var sourceRoot = CreateSandboxSourceRoot();
        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);
            var resolved = RecorderGameLaunchPolicy.ResolveTarget(repo);

            var options = RecorderGameLaunchPolicy.CreateOptions(sandbox, resolved);

            Assert.Equal(new[] { "--no-build", "--configuration", "Debug" }, options.ProjectRunArguments);
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
            Delete(repo);
        }
    }

    [Fact]
    public void CreateOptions_ShouldClearInheritedRenderDirectoryOverrideOnly()
    {
        var repo = CreateFakeRepo();
        var sourceRoot = CreateSandboxSourceRoot();
        RecordingSandbox? sandbox = null;
        const string environmentVariable = "DTXMANIA_RENDER_DIR";
        var previous = Environment.GetEnvironmentVariable(environmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(environmentVariable, "/tmp/offline-render");
            sandbox = RecordingSandbox.Create(sourceRoot);
            var resolved = RecorderGameLaunchPolicy.ResolveTarget(repo);

            var options = RecorderGameLaunchPolicy.CreateOptions(sandbox, resolved);

            // An exported DTXMANIA_RENDER_DIR would make the OBS-recorded game run
            // as a simulated unpaced render with no native audio; the launch must
            // remove it and must not alter any other environment entry beyond
            // re-anchoring relative PATH entries when the inherited PATH has
            // any (covered by the dedicated PATH anchoring test).
            var overrides = options.EnvironmentOverrides!;
            Assert.True(overrides.TryGetValue(environmentVariable, out var renderDirectory));
            Assert.Null(renderDirectory);
            Assert.All(
                overrides.Where(entry => entry.Key != environmentVariable),
                entry => Assert.Equal("PATH", entry.Key));
        }
        finally
        {
            Environment.SetEnvironmentVariable(environmentVariable, previous);
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
            Delete(repo);
        }
    }

    [Fact]
    public void CreateOptions_WhenPathHasRelativeEntries_ShouldAnchorThemAtInvocationDirectory()
    {
        var repo = CreateFakeRepo();
        var sourceRoot = CreateSandboxSourceRoot();
        RecordingSandbox? sandbox = null;
        var previousPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            var rootedEntry = Path.Combine(Path.GetPathRoot(repo)!, "usr", "bin");
            Environment.SetEnvironmentVariable(
                "PATH",
                "bin" + Path.PathSeparator + rootedEntry);
            sandbox = RecordingSandbox.Create(sourceRoot);
            var resolved = RecorderGameLaunchPolicy.ResolveTarget(repo);

            var options = RecorderGameLaunchPolicy.CreateOptions(sandbox, resolved);

            // The child runs from the repository root, not the invocation
            // directory, so a relative PATH entry must be re-anchored here
            // or preflight and game discovery would search different
            // directories. Rooted entries pass through unchanged.
            Assert.Equal(repo, resolved.InvocationDirectory);
            Assert.Equal(
                Path.Combine(repo, "bin") + Path.PathSeparator + rootedEntry,
                options.EnvironmentOverrides!["PATH"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", previousPath);
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
            Delete(repo);
        }
    }

    [Fact]
    public void CreateOptions_WhenPathHasTrailingSeparator_ShouldNotRewriteEmptyEntryToInvocationDirectory()
    {
        var repo = CreateFakeRepo();
        var sourceRoot = CreateSandboxSourceRoot();
        RecordingSandbox? sandbox = null;
        var previousPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            var rootedEntry = Path.Combine(Path.GetPathRoot(repo)!, "usr", "bin");
            // A trailing separator yields an empty final entry. It must pass
            // through unchanged (preflight skips empty entries), not be
            // rewritten into the invocation directory where the child would
            // search it for tools.
            Environment.SetEnvironmentVariable(
                "PATH",
                "bin" + Path.PathSeparator + rootedEntry + Path.PathSeparator);
            sandbox = RecordingSandbox.Create(sourceRoot);
            var resolved = RecorderGameLaunchPolicy.ResolveTarget(repo);

            var options = RecorderGameLaunchPolicy.CreateOptions(sandbox, resolved);

            Assert.Equal(
                Path.Combine(repo, "bin") + Path.PathSeparator + rootedEntry + Path.PathSeparator,
                options.EnvironmentOverrides!["PATH"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", previousPath);
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
            Delete(repo);
        }
    }

    private static string CreateFakeRepo()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-launch-policy-repo",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "DTXMania.sln"), string.Empty);
        var projectPath = Path.Combine(root, GameProjectPaths.Current);
        Directory.CreateDirectory(Path.GetDirectoryName(projectPath)!);
        File.WriteAllText(projectPath, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        return root;
    }

    [Fact]
    public void CreateRenderOptions_ShouldSetOwnedRawDirectoryAndClearNothingElse()
    {
        var repo = CreateFakeRepo();
        var songRoot = CreateSongRoot();
        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.CreateForRender(songRoot);
            var resolved = RecorderGameLaunchPolicy.ResolveTarget(repo);

            var options = RecorderGameLaunchPolicy.CreateRenderOptions(sandbox, resolved);

            Assert.Equal(resolved.WorkingDirectory, options.WorkingDirectory);
            Assert.Equal(resolved.Target, options.Target);
            Assert.Equal(sandbox.AppDataRoot, options.AppDataRoot);
            Assert.Equal(new[] { "--no-build", "--configuration", "Debug" }, options.ProjectRunArguments);
            var overrides = options.EnvironmentOverrides!;
            Assert.Equal(
                Path.GetFullPath(sandbox.RawCaptureDirectory!),
                overrides["DTXMANIA_RENDER_DIR"]);
            Assert.All(
                overrides.Where(entry => entry.Key != "DTXMANIA_RENDER_DIR"),
                entry => Assert.Equal("PATH", entry.Key));
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(songRoot);
            Delete(repo);
        }
    }

    [Fact]
    public void CreateRenderOptions_WithoutRawDirectory_ShouldReject()
    {
        var repo = CreateFakeRepo();
        var sourceRoot = CreateSandboxSourceRoot();
        RecordingSandbox? sandbox = null;
        try
        {
            sandbox = RecordingSandbox.Create(sourceRoot);
            var resolved = RecorderGameLaunchPolicy.ResolveTarget(repo);

            Assert.Throws<InvalidOperationException>(
                () => RecorderGameLaunchPolicy.CreateRenderOptions(sandbox, resolved));
        }
        finally
        {
            if (sandbox is not null)
                Delete(sandbox.RunRoot);
            Delete(sourceRoot);
            Delete(repo);
        }
    }

    private static string CreateSongRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-launch-policy-songs",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string CreateSandboxSourceRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "dtx-video-launch-policy-source",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        TestSourceConfigDatabase.Create(root, TestSourceConfigDatabase.BuildValidRows(root));
        return root;
    }

    private static void Delete(string path) => TestSourceConfigDatabase.DeleteDirectory(path);
}
