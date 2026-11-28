#nullable enable

using System;
using System.Linq;

namespace DTXMania.Game.Lib.Config
{
    /// <summary>
    /// Builds the existing config widgets from a typed scalar descriptor's UI
    /// metadata. Getters always read the manager's live Config object; ordinary
    /// edits use the manager's typed mutation path unless a screen supplies one
    /// of the narrow view-local setter overrides required by existing behavior.
    /// </summary>
    internal static class ConfigItemFactory
    {
        internal static IConfigItem Create<T>(
            ConfigSetting<T> setting,
            IConfigManager manager,
            Action<T>? setValueOverride = null,
            string? descriptionOverride = null)
        {
            ArgumentNullException.ThrowIfNull(setting);
            ArgumentNullException.ThrowIfNull(manager);

            var scalar = (IScalarSetting)setting;
            var label = scalar.Label ?? throw new InvalidOperationException(
                $"Setting '{scalar.Key}' has no UI label metadata.");
            var description = descriptionOverride ?? scalar.BaseDescription ?? string.Empty;
            var setValue = setValueOverride ?? (value => manager.Set(setting, value));

            if (setting is ConfigSetting<bool> boolSetting)
            {
                return new ToggleConfigItem(
                    label,
                    () => boolSetting.GetValue(manager.Config),
                    (Action<bool>)(object)setValue,
                    boolSetting.BooleanFormatter)
                {
                    Description = description,
                };
            }

            if (setting is ConfigSetting<int> integerSetting)
            {
                var integerUi = integerSetting.IntegerUi ?? throw new InvalidOperationException(
                    $"Setting '{scalar.Key}' has no integer UI metadata.");
                return new IntegerConfigItem(
                    label,
                    () => integerSetting.GetValue(manager.Config),
                    (Action<int>)(object)setValue,
                    integerUi.MinValue,
                    integerUi.MaxValue,
                    integerUi.Step,
                    integerUi.Formatter)
                {
                    Description = description,
                };
            }

            if (typeof(T).IsEnum)
            {
                if (scalar.EnumOptions is not IEnumOptionTable options)
                {
                    throw new InvalidOperationException(
                        $"Setting '{scalar.Key}' has no enum option metadata.");
                }

                return new DropdownConfigItem(
                    label,
                    () => options.ToLabel(setting.GetValue(manager.Config)!),
                    options.Labels.ToArray(),
                    value => setValue((T)options.FromLabel(value)))
                {
                    Description = description,
                };
            }

            throw new InvalidOperationException(
                $"Setting '{scalar.Key}' has no supported widget metadata.");
        }
    }
}
