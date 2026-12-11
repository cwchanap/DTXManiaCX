namespace DTXMania.Automation.Process;

public static class GameProjectPaths
{
    public const string Windows = "DTXMania.Game/DTXMania.Game.Windows.csproj";
    public const string Mac = "DTXMania.Game/DTXMania.Game.Mac.csproj";

    public static string Current
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                return Windows;
            }

            if (OperatingSystem.IsMacOS())
            {
                return Mac;
            }

            if (OperatingSystem.IsLinux())
            {
                // The Mac csproj is the already-proven net10.0 DesktopGL
                // build, which runs on Linux (HPA-1020 render only).
                return Mac;
            }

            throw new PlatformNotSupportedException("DTXMania automation game launch supports Windows, macOS and Linux (DesktopGL render) only.");
        }
    }
}
