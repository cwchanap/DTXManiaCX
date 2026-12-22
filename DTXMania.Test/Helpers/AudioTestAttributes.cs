using System;
using Microsoft.Xna.Framework.Audio;
using Xunit;

namespace DTXMania.Test.Helpers
{
    /// <summary>
    /// Capability probe for tests that need a real playing
    /// <see cref="SoundEffectInstance"/>. Locally, where no OpenAL context can
    /// be created, the dependent tests report Skipped instead of fabricating
    /// playback state. Under ALSOFT_DRIVERS=null (CI) they always run, and a
    /// broken fixture fails them rather than skipping.
    /// </summary>
    public static class AudioTestGate
    {
        public const string SkipReason =
            "Requires a working OpenAL context (e.g. ALSOFT_DRIVERS=null or a real audio device).";

        // CI selects the null driver, which needs no audio hardware. A failure
        // there is a real bug, so run the tests and let them fail, not skip.
        private static readonly Lazy<bool> s_isAvailable = new(() =>
            IsNullDriverConfigured(Environment.GetEnvironmentVariable("ALSOFT_DRIVERS")) || ProbeAvailability());

        public static bool IsAvailable => s_isAvailable.Value;

        internal static bool IsNullDriverConfigured(string? drivers)
            => drivers?.Split(',', StringSplitOptions.TrimEntries)
                .Any(static entry => entry == "null") == true;

        private static bool ProbeAvailability()
        {
            try
            {
                using var playing = PlayingSoundInstance.Create();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Fact for a real-audio test: Skipped (never passed) when the platform
    /// cannot produce a playing SoundEffectInstance.
    /// </summary>
    public sealed class AudioFactAttribute : FactAttribute
    {
        public AudioFactAttribute()
        {
            if (!AudioTestGate.IsAvailable)
            {
                Skip = AudioTestGate.SkipReason;
            }
        }
    }

    /// <summary>
    /// Theory for a real-audio test: Skipped (never passed) when the platform
    /// cannot produce a playing SoundEffectInstance.
    /// </summary>
    public sealed class AudioTheoryAttribute : TheoryAttribute
    {
        public AudioTheoryAttribute()
        {
            if (!AudioTestGate.IsAvailable)
            {
                Skip = AudioTestGate.SkipReason;
            }
        }
    }

    /// <summary>
    /// A real playing <see cref="SoundEffectInstance"/> over a silent buffer,
    /// together with the <see cref="SoundEffect"/> that owns its audio data.
    /// Disposing releases both.
    /// </summary>
    public sealed class PlayingSoundInstance : IDisposable
    {
        internal const int BufferDurationMs = 100;

        // Mono PCM16 silence: a real source needs a real buffer. Create() loops
        // it, so playback never ends on its own during a slow test.
        private static readonly byte[] s_silencePcm = new byte[44100 * 2 * BufferDurationMs / 1000];

        private readonly SoundEffect _effect;

        private PlayingSoundInstance(SoundEffect effect, SoundEffectInstance instance)
        {
            _effect = effect;
            Instance = instance;
        }

        public SoundEffectInstance Instance { get; }

        private static SoundEffect CreateEffect()
            => new(s_silencePcm, 44100, AudioChannels.Mono);

        /// <summary>
        /// Creates a real playing instance. Throws (rather than faking state)
        /// when the platform cannot produce one — callers should be gated by
        /// <see cref="AudioFactAttribute"/>.
        /// </summary>
        public static PlayingSoundInstance Create()
        {
            var effect = CreateEffect();
            SoundEffectInstance? instance = null;
            try
            {
                instance = effect.CreateInstance();
                instance.IsLooped = true;
                instance.Play();
                if (instance.State != SoundState.Playing)
                {
                    throw new InvalidOperationException(
                        "SoundEffectInstance did not reach the Playing state.");
                }
                return new PlayingSoundInstance(effect, instance);
            }
            catch
            {
                instance?.Dispose();
                effect.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            Instance.Dispose();
            _effect.Dispose();
        }
    }
}
