using System;
using System.Collections.Generic;

namespace DTXMania.Game.Lib.Config
{
    /// <summary>
    /// The single declarative catalog of the live scalar settings (HPA-803).
    /// Each ordinary setting has one typed immutable descriptor here — canonical
    /// nameof key, get/set delegates, type codec, one Normalize delegate and its
    /// optional UI metadata — registered once in <see cref="All"/>. The eight
    /// persistence-only scalars (skin/resolution/API compound-lifecycle values)
    /// share the same catalog mechanics as <see cref="PersistenceOnlySetting{T}"/>
    /// instances, which are not assignable to <see cref="ConfigSetting{T}"/> and
    /// therefore cannot be supplied to the generic edit API. Screen placement is
    /// explicit in each UI; descriptors carry no category/order numbers.
    /// </summary>
    public static class ConfigSettings
    {
        private static readonly EnumOptionTable<GaugeDamageLevel> DamageLevelOptionTable = new(
            (GaugeDamageLevel.Low, "Low"),
            (GaugeDamageLevel.Normal, "Normal"),
            (GaugeDamageLevel.High, "High"));

        private static TEnum NormalizeEnumOrDefault<TEnum>(TEnum value, TEnum fallback)
            where TEnum : struct, Enum =>
            System.Enum.IsDefined(value) ? value : fallback;

        // ── Ordinary edit handles (public, internal construction) ────────

        public static ConfigSetting<int> ScrollSpeed { get; } = new(
            nameof(ConfigData.ScrollSpeed),
            config => config.ScrollSpeed,
            (config, value) => config.ScrollSpeed = value,
            SettingCodecs.Int32,
            ScrollSpeedRange.SnapAndClamp,
            label: "Scroll Speed",
            baseDescription: "Sets how fast notes scroll down the lanes.",
            integerUi: new IntegerUiSpec(
                ScrollSpeedRange.Min, ScrollSpeedRange.Max, ScrollSpeedRange.Step, ScrollSpeedRange.Format));

        public static ConfigSetting<int> PlaySpeedPercent { get; } = new(
            nameof(ConfigData.PlaySpeedPercent),
            config => config.PlaySpeedPercent,
            (config, value) => config.PlaySpeedPercent = value,
            SettingCodecs.Int32,
            PlaySpeedRange.SnapAndClamp,
            label: "Play Speed",
            baseDescription: "Sets gameplay tempo independently from visual scroll speed.",
            integerUi: new IntegerUiSpec(
                PlaySpeedRange.Min, PlaySpeedRange.Max, PlaySpeedRange.Step, PlaySpeedRange.Format));

        public static ConfigSetting<int> PitchSemitones { get; } = new(
            nameof(ConfigData.PitchSemitones),
            config => config.PitchSemitones,
            (config, value) => config.PitchSemitones = value,
            SettingCodecs.Int32,
            PitchRange.SnapAndClamp,
            label: "Pitch",
            baseDescription: "Shifts audio pitch without changing the selected gameplay speed.",
            integerUi: new IntegerUiSpec(
                PitchRange.Min, PitchRange.Max, PitchRange.Step, PitchRange.Format));

        public static ConfigSetting<bool> Metronome { get; } = new(
            nameof(ConfigData.Metronome),
            config => config.Metronome,
            (config, value) => config.Metronome = value,
            SettingCodecs.Bool,
            label: "Metronome",
            baseDescription: "Accents each measure start and clicks later quarter-note beats during gameplay.");

        public static ConfigSetting<int> MetronomeVolume { get; } = new(
            nameof(ConfigData.MetronomeVolume),
            config => config.MetronomeVolume,
            (config, value) => config.MetronomeVolume = value,
            SettingCodecs.Int32,
            MetronomeVolumeRange.SnapAndClamp,
            label: "Metronome Volume",
            baseDescription: "Adjusts the extra clicks when Metronome is on. Practice songs have their own fixed-volume clicks.",
            integerUi: new IntegerUiSpec(
                MetronomeVolumeRange.Min, MetronomeVolumeRange.Max, MetronomeVolumeRange.Step,
                MetronomeVolumeRange.Format));

        public static ConfigSetting<bool> RandomSelectFromSubBox { get; } = new(
            nameof(ConfigData.RandomSelectFromSubBox),
            config => config.RandomSelectFromSubBox,
            (config, value) => config.RandomSelectFromSubBox = value,
            SettingCodecs.Bool,
            label: "Random Select Sub-BOXes",
            baseDescription: "Include songs inside descendant BOXes when using RANDOM SELECT.");

        public static ConfigSetting<bool> NoFail { get; } = new(
            nameof(ConfigData.NoFail),
            config => config.NoFail,
            (config, value) => config.NoFail = value,
            SettingCodecs.Bool,
            label: "No Fail",
            baseDescription: "Continue playing without entering a failed gauge state.");

        public static ConfigSetting<int> Risky { get; } = new(
            nameof(ConfigData.Risky),
            config => config.Risky,
            (config, value) => config.Risky = value,
            SettingCodecs.Int32,
            RiskyRange.Clamp,
            label: "Risky",
            baseDescription: "Fail after this many Poor/Miss judgements. Off uses the life gauge.",
            integerUi: new IntegerUiSpec(
                RiskyRange.Min, RiskyRange.Max, RiskyRange.Step, RiskyRange.Format));

        public static ConfigSetting<GaugeDamageLevel> DamageLevel { get; } = new(
            nameof(ConfigData.DamageLevel),
            config => config.DamageLevel,
            (config, value) => config.DamageLevel = value,
            SettingCodecs.Enum<GaugeDamageLevel>(),
            value => NormalizeEnumOrDefault(value, GaugeDamageLevel.Normal),
            label: "Damage Level",
            baseDescription: "Controls Miss damage to the life gauge.",
            enumOptions: DamageLevelOptionTable);

        public static ConfigSetting<bool> AutoAddGauge { get; } = new(
            nameof(ConfigData.AutoAddGauge),
            config => config.AutoAddGauge,
            (config, value) => config.AutoAddGauge = value,
            SettingCodecs.Bool,
            label: "Auto Add Gauge",
            baseDescription: "Allow Auto Play judgements to change the life gauge.");

        public static ConfigSetting<DrumsLaneDisplayMode> LaneDisplayMode { get; } = new(
            nameof(ConfigData.LaneDisplayMode),
            config => config.LaneDisplayMode,
            (config, value) => config.LaneDisplayMode = value,
            SettingCodecs.Enum<DrumsLaneDisplayMode>(),
            value => NormalizeEnumOrDefault(value, DrumsLaneDisplayMode.AllOn),
            label: "Lane Display",
            baseDescription: "Controls drum lane background and measure line visibility. No effect when Note Display is TAB.",
            enumOptions: DrumsLaneDisplayModeExtensions.OptionTable);

        public static ConfigSetting<DrumsNoteDisplayStyle> NoteDisplayStyle { get; } = new(
            nameof(ConfigData.NoteDisplayStyle),
            config => config.NoteDisplayStyle,
            (config, value) => config.NoteDisplayStyle = value,
            SettingCodecs.Enum<DrumsNoteDisplayStyle>(),
            value => NormalizeEnumOrDefault(value, DrumsNoteDisplayStyle.Lanes),
            label: "Note Display",
            baseDescription: "Selects how notes are presented during gameplay.",
            enumOptions: DrumsNoteDisplayStyleExtensions.OptionTable);

        public static ConfigSetting<bool> ShowTabPadNames { get; } = new(
            nameof(ConfigData.ShowTabPadNames),
            config => config.ShowTabPadNames,
            (config, value) => config.ShowTabPadNames = value,
            SettingCodecs.Bool,
            label: "Tab Pad Names",
            baseDescription: "Writes each pad's name beside its picture when Note Display is TAB. CX Neon skin only.");

        public static ConfigSetting<bool> ColorTabNotes { get; } = new(
            nameof(ConfigData.ColorTabNotes),
            config => config.ColorTabNotes,
            (config, value) => config.ColorTabNotes = value,
            SettingCodecs.Bool,
            label: "Tab Note Colors",
            baseDescription: "Draws TAB notes in the colors of their drum pads. OFF draws them white. CX Neon skin only.");

        public static ConfigSetting<bool> ShowJudgementLine { get; } = new(
            nameof(ConfigData.ShowJudgementLine),
            config => config.ShowJudgementLine,
            (config, value) => config.ShowJudgementLine = value,
            SettingCodecs.Bool,
            label: "Judge Line",
            baseDescription: "Toggles the judgement line during gameplay. No effect when Note Display is TAB.");

        public static ConfigSetting<bool> EnableLaneFlush { get; } = new(
            nameof(ConfigData.EnableLaneFlush),
            config => config.EnableLaneFlush,
            (config, value) => config.EnableLaneFlush = value,
            SettingCodecs.Bool,
            label: "Lane Flush",
            baseDescription: "Toggles the lane flash effect when a drum is hit. No effect when Note Display is TAB.");

        public static ConfigSetting<bool> ShowCombo { get; } = new(
            nameof(ConfigData.ShowCombo),
            config => config.ShowCombo,
            (config, value) => config.ShowCombo = value,
            SettingCodecs.Bool,
            label: "Combo",
            baseDescription: "Toggles the combo counter during gameplay.");

        public static ConfigSetting<bool> ShowHitTimingFeedback { get; } = new(
            nameof(ConfigData.ShowHitTimingFeedback),
            config => config.ShowHitTimingFeedback,
            (config, value) => config.ShowHitTimingFeedback = value,
            SettingCodecs.Bool,
            label: "Hit Timing Feedback",
            baseDescription: "Toggles hit timing feedback during gameplay.");

        public static ConfigSetting<bool> ShareCymbalLanes { get; } = new(
            nameof(ConfigData.ShareCymbalLanes),
            config => config.ShareCymbalLanes,
            (config, value) => config.ShareCymbalLanes = value,
            SettingCodecs.Bool,
            label: "Cymbal Group",
            baseDescription: "Shared lets CY and RD pads hit each other's notes, like NX's CY Group.",
            booleanFormatter: shared => shared ? "Shared" : "Separate");

        public static ConfigSetting<bool> ColorCodeLeftBass { get; } = new(
            nameof(ConfigData.ColorCodeLeftBass),
            config => config.ColorCodeLeftBass,
            (config, value) => config.ColorCodeLeftBass = value,
            SettingCodecs.Bool,
            label: "LBD Graphics",
            baseDescription: "Type B draws left bass chips apart from LP chips, like NX's LBDGraphics.",
            booleanFormatter: colorCoded => colorCoded ? "Type B" : "Type A");

        public static ConfigSetting<int> InputAdjustMs { get; } = new(
            nameof(ConfigData.InputAdjustMs),
            config => config.InputAdjustMs,
            (config, value) => config.InputAdjustMs = value,
            SettingCodecs.Int32,
            InputAdjustRange.Clamp,
            label: "Input Adjust",
            baseDescription: "Shifts every hit by this many ms before judging, like NX. If results show hits late, lower it.",
            integerUi: new IntegerUiSpec(
                InputAdjustRange.Min, InputAdjustRange.Max, InputAdjustRange.Step, InputAdjustRange.Format));

        public static ConfigSetting<bool> FullScreen { get; } = new(
            nameof(ConfigData.FullScreen),
            config => config.FullScreen,
            (config, value) => config.FullScreen = value,
            SettingCodecs.Bool,
            label: "Fullscreen",
            baseDescription: "Toggles fullscreen display mode.");

        public static ConfigSetting<bool> VSyncWait { get; } = new(
            nameof(ConfigData.VSyncWait),
            config => config.VSyncWait,
            (config, value) => config.VSyncWait = value,
            SettingCodecs.Bool,
            label: "VSync Wait",
            baseDescription: "Syncs drawing to the monitor refresh rate to reduce tearing.");

        // ── Persistence-only descriptors (no ordinary edit handles) ──────
        // Compound lifecycle operations (skin token resolution, resolution,
        // API-key provisioning) stay behind their existing manager APIs.

        private static readonly PersistenceOnlySetting<string> SkinPath = new(
            nameof(ConfigData.SkinPath),
            config => config.SkinPath,
            (config, value) => config.SkinPath = value,
            SettingCodecs.String);

        private static readonly PersistenceOnlySetting<string> SystemSkinRoot = new(
            nameof(ConfigData.SystemSkinRoot),
            config => config.SystemSkinRoot,
            (config, value) => config.SystemSkinRoot = value,
            SettingCodecs.String);

        private static readonly PersistenceOnlySetting<bool> UseBoxDefSkin = new(
            nameof(ConfigData.UseBoxDefSkin),
            config => config.UseBoxDefSkin,
            (config, value) => config.UseBoxDefSkin = value,
            SettingCodecs.Bool);

        private static readonly PersistenceOnlySetting<int> ScreenWidth = new(
            nameof(ConfigData.ScreenWidth),
            config => config.ScreenWidth,
            (config, value) => config.ScreenWidth = value,
            SettingCodecs.Int32);

        private static readonly PersistenceOnlySetting<int> ScreenHeight = new(
            nameof(ConfigData.ScreenHeight),
            config => config.ScreenHeight,
            (config, value) => config.ScreenHeight = value,
            SettingCodecs.Int32);

        private static readonly PersistenceOnlySetting<bool> EnableGameApi = new(
            nameof(ConfigData.EnableGameApi),
            config => config.EnableGameApi,
            (config, value) => config.EnableGameApi = value,
            SettingCodecs.Bool);

        private static readonly PersistenceOnlySetting<int> GameApiPort = new(
            nameof(ConfigData.GameApiPort),
            config => config.GameApiPort,
            (config, value) => config.GameApiPort = value,
            SettingCodecs.Int32);

        private static readonly PersistenceOnlySetting<string> GameApiKey = new(
            nameof(ConfigData.GameApiKey),
            config => config.GameApiKey,
            (config, value) => config.GameApiKey = value,
            SettingCodecs.String);

        private static readonly PersistenceOnlySetting<string> LibraryUrl = new(
            nameof(ConfigData.LibraryUrl),
            config => config.LibraryUrl,
            (config, value) => config.LibraryUrl = value,
            SettingCodecs.String);

        // ── Catalog ──────────────────────────────────────────────────────

        internal static IReadOnlyList<IScalarSetting> All { get; } = new IScalarSetting[]
        {
            SkinPath,
            SystemSkinRoot,
            UseBoxDefSkin,
            ScreenWidth,
            ScreenHeight,
            FullScreen,
            VSyncWait,
            ScrollSpeed,
            PlaySpeedPercent,
            PitchSemitones,
            Metronome,
            MetronomeVolume,
            RandomSelectFromSubBox,
            NoFail,
            Risky,
            DamageLevel,
            AutoAddGauge,
            LaneDisplayMode,
            NoteDisplayStyle,
            ShowTabPadNames,
            ColorTabNotes,
            ShowJudgementLine,
            EnableLaneFlush,
            ShowCombo,
            ShowHitTimingFeedback,
            ShareCymbalLanes,
            ColorCodeLeftBass,
            InputAdjustMs,
            EnableGameApi,
            GameApiPort,
            GameApiKey,
            LibraryUrl,
        };

        private static readonly IReadOnlyDictionary<string, IScalarSetting> ByKey = BuildLookup();

        private static IReadOnlyDictionary<string, IScalarSetting> BuildLookup()
        {
            var lookup = new Dictionary<string, IScalarSetting>(StringComparer.Ordinal);
            foreach (var setting in All)
            {
                lookup.Add(setting.Key, setting);
            }
            return lookup;
        }

        /// <summary>Ordinal exact-key lookup over the shared scalar catalog.</summary>
        internal static bool TryGetByKey(string key, out IScalarSetting? setting) =>
            ByKey.TryGetValue(key, out setting);
    }
}
