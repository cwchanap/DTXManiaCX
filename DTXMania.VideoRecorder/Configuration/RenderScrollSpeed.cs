namespace DTXMania.VideoRecorder.Configuration;

/// <summary>
/// The scroll speeds a render accepts, as the game's config percent (100 is
/// x1.0, 400 is x4.0). Mirrors ScrollSpeedRange in
/// DTXMania.Game/Lib/Config/ScrollSpeedRange.cs (the recorder keeps no game
/// reference). The game snaps other values, so every render boundary rejects
/// them instead of silently rendering another speed.
/// </summary>
internal static class RenderScrollSpeed
{
    public const int MinPercent = 50;
    public const int MaxPercent = 400;
    public const int StepPercent = 50;

    public static bool IsValid(int percent) =>
        percent >= MinPercent &&
        percent <= MaxPercent &&
        percent % StepPercent == 0;

    public static string DescribeInvalid(string value) =>
        $"--scroll-speed must be a percent from {MinPercent} to {MaxPercent} " +
        $"in steps of {StepPercent} (400 is x4.0), not '{value}'.";
}
