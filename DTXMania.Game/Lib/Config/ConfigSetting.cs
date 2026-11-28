#nullable enable

using System;
using System.Globalization;
using System.Linq;

namespace DTXMania.Game.Lib.Config
{
    /// <summary>
    /// Integer widget metadata for a scalar setting: UI bounds/step plus the
    /// optional display formatter. UI bounds are deliberately separate from
    /// storage normalization (e.g. audio latency stores any nonnegative value
    /// while the UI stays 0–500 in steps of 10).
    /// </summary>
    internal sealed record IntegerUiSpec(
        int MinValue,
        int MaxValue,
        int Step,
        Func<int, string>? Formatter);

    /// <summary>
    /// Internal non-generic view of one scalar setting's persistence mechanics
    /// and optional UI metadata, shared by the ordinary edit handles
    /// (<see cref="ConfigSetting{T}"/>) and the persistence-only descriptors.
    /// This is one catalog with two capabilities, not parallel registries.
    /// </summary>
    internal interface IScalarSetting
    {
        /// <summary>Canonical persisted key — the nameof of the ConfigData property.</summary>
        string Key { get; }

        /// <summary>The typed value type, matching the ConfigData property type.</summary>
        Type ValueType { get; }

        /// <summary>UI item label; null for persistence-only descriptors.</summary>
        string? Label { get; }

        /// <summary>UI base description; null for persistence-only descriptors.</summary>
        string? BaseDescription { get; }

        /// <summary>Integer widget metadata when the setting edits through one.</summary>
        IntegerUiSpec? IntegerUi { get; }

        /// <summary>Boolean display formatter when the toggle uses custom labels.</summary>
        Func<bool, string>? BooleanFormatter { get; }

        /// <summary>
        /// The <see cref="EnumOptionTable{TEnum}"/> for enum dropdown settings
        /// (stored untyped because the generic parameter is only known per
        /// descriptor; it is always the table of this setting's value type).
        /// </summary>
        object? EnumOptions { get; }

        /// <summary>
        /// Parses <paramref name="persisted"/>; on success normalizes and assigns
        /// the value. Unparseable input leaves the current value unchanged.
        /// Never publishes edit events.
        /// </summary>
        void LoadInto(ConfigData config, string persisted);

        /// <summary>
        /// Serializes <c>Format(Normalize(Get(config)))</c> — serialization
        /// normalizes without mutating the live value or publishing events.
        /// </summary>
        string FormatForSave(ConfigData config);

        // Boxed surface used by the catalog-wide codec/round-trip tests.
        object? GetBoxed(ConfigData config);
        object? NormalizeBoxed(object? value);
        string FormatBoxed(object? value);
        bool TryParseBoxed(string persisted, out object? value);
    }

    /// <summary>Type codec: persisted-string parsing and formatting for one scalar type.</summary>
    internal interface ISettingCodec<T>
    {
        bool TryParse(string persisted, out T value);
        string Format(T value);
    }

    /// <summary>
    /// The scalar type codecs shared by every descriptor. Bool accepts the
    /// documented true/1/yes/on — false/0/no/off spellings (case-insensitive,
    /// trimmed) and formats as True/False; ints are invariant; enums accept
    /// declared names only (case-insensitive — numeric strings never match a
    /// name, so they are rejected) and format as the declared name; strings
    /// pass through with null coalesced for the NOT NULL store column.
    /// </summary>
    internal static class SettingCodecs
    {
        internal static readonly ISettingCodec<bool> Bool = new BoolCodec();
        internal static readonly ISettingCodec<int> Int32 = new Int32Codec();
        internal static readonly ISettingCodec<string> String = new StringCodec();

        internal static ISettingCodec<TEnum> Enum<TEnum>() where TEnum : struct, Enum =>
            EnumCodec<TEnum>.Instance;

        private sealed class BoolCodec : ISettingCodec<bool>
        {
            public bool TryParse(string persisted, out bool value)
            {
                value = false;
                if (string.IsNullOrEmpty(persisted))
                    return false;

                var trimmed = persisted.Trim().ToLowerInvariant();
                if (trimmed is "true" or "1" or "yes" or "on")
                {
                    value = true;
                    return true;
                }
                if (trimmed is "false" or "0" or "no" or "off")
                {
                    value = false;
                    return true;
                }
                return false;
            }

            public string Format(bool value) => value.ToString();
        }

        private sealed class Int32Codec : ISettingCodec<int>
        {
            public bool TryParse(string persisted, out int value) =>
                int.TryParse(persisted, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

            public string Format(int value) => value.ToString(CultureInfo.InvariantCulture);
        }

        private sealed class StringCodec : ISettingCodec<string>
        {
            public bool TryParse(string persisted, out string value)
            {
                value = persisted;
                return true;
            }

            public string Format(string value) => value ?? string.Empty;
        }

        private sealed class EnumCodec<TEnum> : ISettingCodec<TEnum> where TEnum : struct, Enum
        {
            internal static readonly EnumCodec<TEnum> Instance = new();

            public bool TryParse(string persisted, out TEnum value)
            {
                var matchedName = System.Enum.GetNames<TEnum>()
                    .FirstOrDefault(name =>
                        string.Equals(name, persisted, StringComparison.OrdinalIgnoreCase));

                if (matchedName == null)
                {
                    value = default;
                    return false;
                }

                value = System.Enum.Parse<TEnum>(matchedName);
                return true;
            }

            public string Format(TEnum value) => value.ToString();
        }
    }

    /// <summary>
    /// The shared scalar descriptor mechanics: canonical key, typed get/set
    /// delegates, type codec and one pure Normalize delegate (identity unless
    /// specified). Consumed by both the ordinary edit handles and the
    /// persistence-only descriptors so load/save behavior cannot drift.
    /// </summary>
    internal sealed class ScalarSettingCore<T>
    {
        private readonly Func<ConfigData, T> _getter;
        private readonly Action<ConfigData, T> _setter;
        private readonly ISettingCodec<T> _codec;

        internal ScalarSettingCore(
            string key,
            Func<ConfigData, T> getter,
            Action<ConfigData, T> setter,
            ISettingCodec<T> codec,
            Func<T, T>? normalize = null)
        {
            Key = key;
            _getter = getter;
            _setter = setter;
            _codec = codec;
            Normalize = normalize ?? (value => value);
        }

        internal string Key { get; }
        internal Func<T, T> Normalize { get; }

        internal T Get(ConfigData config) => _getter(config);

        internal void Assign(ConfigData config, T value) => _setter(config, value);

        internal void LoadInto(ConfigData config, string persisted)
        {
            if (_codec.TryParse(persisted, out var parsed))
                _setter(config, Normalize(parsed));
        }

        internal string FormatForSave(ConfigData config) =>
            _codec.Format(Normalize(_getter(config)));

        internal object? NormalizeBoxed(object? value) => Normalize((T)value!);
        internal string FormatBoxed(object? value) => _codec.Format((T)value!);

        internal bool TryParseBoxed(string persisted, out object? value)
        {
            if (_codec.TryParse(persisted, out var parsed))
            {
                value = parsed;
                return true;
            }
            value = null;
            return false;
        }
    }

    /// <summary>
    /// Public immutable typed handle for one ordinary scalar setting. Handles
    /// can only be constructed inside the game assembly and are passed to
    /// <see cref="IConfigManager.Set{T}"/> at the mutation boundary; the eight
    /// persistence-only descriptors share the catalog mechanics but are a
    /// distinct type that cannot be supplied there.
    /// </summary>
    public sealed class ConfigSetting<T> : IScalarSetting
    {
        private readonly ScalarSettingCore<T> _core;

        internal ConfigSetting(
            string key,
            Func<ConfigData, T> getter,
            Action<ConfigData, T> setter,
            ISettingCodec<T> codec,
            Func<T, T>? normalize = null,
            string? label = null,
            string? baseDescription = null,
            IntegerUiSpec? integerUi = null,
            Func<bool, string>? booleanFormatter = null,
            IEnumOptionTable<T>? enumOptions = null)
        {
            _core = new ScalarSettingCore<T>(key, getter, setter, codec, normalize);
            Label = label;
            BaseDescription = baseDescription;
            IntegerUi = integerUi;
            BooleanFormatter = booleanFormatter;
            EnumOptions = enumOptions;
        }

        internal string? Label { get; }
        internal string? BaseDescription { get; }
        internal IntegerUiSpec? IntegerUi { get; }
        internal Func<bool, string>? BooleanFormatter { get; }
        internal IEnumOptionTable<T>? EnumOptions { get; }

        internal T GetValue(ConfigData config) => _core.Get(config);
        internal T NormalizeValue(T value) => _core.Normalize(value);
        internal void SetValue(ConfigData config, T value) => _core.Assign(config, value);

        string IScalarSetting.Key => _core.Key;
        Type IScalarSetting.ValueType => typeof(T);
        string? IScalarSetting.Label => Label;
        string? IScalarSetting.BaseDescription => BaseDescription;
        IntegerUiSpec? IScalarSetting.IntegerUi => IntegerUi;
        Func<bool, string>? IScalarSetting.BooleanFormatter => BooleanFormatter;
        object? IScalarSetting.EnumOptions => EnumOptions;
        void IScalarSetting.LoadInto(ConfigData config, string persisted) => _core.LoadInto(config, persisted);
        string IScalarSetting.FormatForSave(ConfigData config) => _core.FormatForSave(config);
        object? IScalarSetting.GetBoxed(ConfigData config) => _core.Get(config);
        object? IScalarSetting.NormalizeBoxed(object? value) => _core.NormalizeBoxed(value);
        string IScalarSetting.FormatBoxed(object? value) => _core.FormatBoxed(value);
        bool IScalarSetting.TryParseBoxed(string persisted, out object? value) => _core.TryParseBoxed(persisted, out value);
    }

    /// <summary>
    /// Internal persistence-only scalar descriptor: participates in the same
    /// load/save catalog as the ordinary handles but is deliberately NOT a
    /// <see cref="ConfigSetting{T}"/>, so it can never be supplied to the
    /// generic edit API. Path/resolution/API lifecycle operations stay behind
    /// their existing manager APIs.
    /// </summary>
    internal sealed class PersistenceOnlySetting<T> : IScalarSetting
    {
        private readonly ScalarSettingCore<T> _core;

        internal PersistenceOnlySetting(
            string key,
            Func<ConfigData, T> getter,
            Action<ConfigData, T> setter,
            ISettingCodec<T> codec,
            Func<T, T>? normalize = null)
        {
            _core = new ScalarSettingCore<T>(key, getter, setter, codec, normalize);
        }

        public string Key => _core.Key;
        public Type ValueType => typeof(T);
        public string? Label => null;
        public string? BaseDescription => null;
        public IntegerUiSpec? IntegerUi => null;
        public Func<bool, string>? BooleanFormatter => null;
        public object? EnumOptions => null;
        public void LoadInto(ConfigData config, string persisted) => _core.LoadInto(config, persisted);
        public string FormatForSave(ConfigData config) => _core.FormatForSave(config);
        public object? GetBoxed(ConfigData config) => _core.Get(config);
        public object? NormalizeBoxed(object? value) => _core.NormalizeBoxed(value);
        public string FormatBoxed(object? value) => _core.FormatBoxed(value);
        public bool TryParseBoxed(string persisted, out object? value) => _core.TryParseBoxed(persisted, out value);
    }
}
