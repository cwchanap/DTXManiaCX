using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;

namespace DTXMania.Game.Lib.Stage.Performance;

/// <summary>
/// Prepare the code first reached on a drum hit. Compiling the methods does
/// not dispatch a judgement, start audio or touch a graphics device.
/// </summary>
internal static class FirstHitWarmup
{
    private static readonly Lock Gate = new();
    private static bool _attempted;

    internal static void Run(ILogger? logger)
    {
        if (!RuntimeFeature.IsDynamicCodeCompiled)
            return;

        lock (Gate)
        {
            RunOnce(ref _attempted, Prepare, logger);
        }
    }

    internal static bool RunOnce(ref bool attempted, Action prepare, ILogger? logger)
    {
        if (attempted)
            return false;
        attempted = true;
        try
        {
            prepare();
        }
        catch (Exception ex)
        {
            // This optimization must never turn a playable chart into a load failure.
            logger?.LogWarning(ex, "Could not prepare first-hit methods. Gameplay will compile them on demand.");
        }
        return true;
    }

    internal static void Prepare()
    {
        JudgementManager.PrepareFirstHit();
        GameplayRules.PrepareFirstHit();
        PerformanceStage.PrepareFirstHit();
        Compile<HitRanges>(nameof(HitRanges.Judge));
        Compile<PlaybackClock>(nameof(PlaybackClock.GetLogicalTimeMsAt));
        Compile<ScoreManager>(nameof(ScoreManager.ProcessJudgement), nameof(ScoreManager.GetScoreMultiplierStatic));
        Compile<ComboManager>(nameof(ComboManager.ProcessJudgement));
        Compile<GaugeManager>(nameof(GaugeManager.ProcessJudgement), nameof(GaugeManager.GetLifeAdjustment));
        Compile<SkillManager>(nameof(SkillManager.ProcessJudgement));
        Compile<ProgressSectionBar>(nameof(ProgressSectionBar.Record));
        Compile<SongScore>(nameof(SongScore.CalculatePlayingSkill));
        Compile<GameplayAudioSession>(nameof(GameplayAudioSession.PlayChip));
        Compile<ChipSoundCache>(nameof(ChipSoundCache.Play));

        NxAttackEffectManager.PrepareFirstHit();
        Compile<SpriteJudgementTextPopupManager>(nameof(SpriteJudgementTextPopupManager.SpawnPopup));
        Compile<SpriteJudgementTextPopup>(nameof(SpriteJudgementTextPopup.Update));
        Compile<TabHitEffects>(nameof(TabHitEffects.OnJudgement));
        NeonLanesPlayfield.PrepareFirstHit();
        NeonTabPlayfield.PrepareFirstHit();

        // Pure layout calls also initialize static data and the glyph enumerator.
        _ = PerformanceUILayout.HitTimingFeedback.ProjectDelta(0);
        _ = LaneGeometry.Classic.TimingNumberPosition(0, 1);
        var source = PerformanceUILayout.SpriteJudgementTextAssets.GetJudgementSource(JudgementType.Perfect);
        _ = PerformanceUILayout.SpriteJudgementTextAssets.GetLaneTextPosition(0, source);
        foreach (var _ in ComboDisplay.CalculateDrumComboGlyphs(1)) { }
        _ = ComboDisplay.CalculateNxDrumComboGlyphs(1);
    }

    internal static void Compile<T>(params string[] names)
    {
        const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var name in names)
        {
            // Include all overloads (e.g. ChipSoundCache.Play). Keep private
            // method names in the owning types so nameof tracks refactors.
            var methods = typeof(T).GetMember(name, MemberTypes.Method, flags);
            if (methods.Length == 0)
                throw new MissingMethodException(typeof(T).FullName, name);

            foreach (MethodInfo method in methods)
                RuntimeHelpers.PrepareMethod(method.MethodHandle);
        }
    }
}
