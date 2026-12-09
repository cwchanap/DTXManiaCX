using System;
using System.Threading;
using Microsoft.Xna.Framework.Audio;

namespace DTXMania.Game.Lib.Resources
{
    /// <summary>
    /// Game-owned, mode-aware sound factory (HPA-1019). Live mode keeps the
    /// native decode/create/fallback behavior; render mode swaps one factory so
    /// capture sources never construct a native <see cref="SoundEffect"/> and
    /// every playback instance is a simulated voice on the fixed clock. The
    /// decode/create split is preserved for callers that decode on a worker and
    /// create on the update thread.
    /// </summary>
    public interface IGameSoundFactory
    {
        /// <summary>
        /// Decodes an audio file without touching the audio device, so it can run
        /// on a worker thread. Render mode normalizes to s16le stereo 48 kHz PCM
        /// and observes <paramref name="cancellationToken"/> by killing its decoder
        /// child; live mode ignores it.
        /// </summary>
        DecodedSound Decode(
            string filePath,
            string? sourcePath = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Creates the managed sound from decoded data. Live mode constructs the
        /// native effect and must run on the update thread; render mode creates a
        /// device-free sound.
        /// </summary>
        ISound Create(DecodedSound decoded, string sourcePath);

        /// <summary>
        /// Creates the silent fallback used for an absent optional asset (skin
        /// sound). Never throws.
        /// </summary>
        ISound? CreateSilent(string sourcePath);

        /// <summary>
        /// Reports a required load/decode failure. Render mode records one sticky
        /// capture failure, so an upstream catch cannot hide it.
        /// </summary>
        void ReportLoadFailure(string sourcePath, Exception exception);

        /// <summary>
        /// True when live skip/fallback semantics apply to a failed load. Render
        /// mode requires a referenced chart sound or a current preview to fail
        /// loudly instead.
        /// </summary>
        bool AllowsSilentLoadFallback { get; }
    }

    /// <summary>Live wrapper: the existing native decode/create/fallback paths.</summary>
    public sealed class LiveGameSoundFactory : IGameSoundFactory
    {
        public static LiveGameSoundFactory Default { get; } = new();

        private LiveGameSoundFactory()
        {
        }

        public bool AllowsSilentLoadFallback => true;

        public DecodedSound Decode(
            string filePath,
            string? sourcePath = null,
            CancellationToken cancellationToken = default) =>
            // Live decode stays exactly as before and never observes the offline token.
            ManagedSound.Decode(filePath, sourcePath);

        public ISound Create(DecodedSound decoded, string sourcePath) =>
            new ManagedSound(decoded, sourcePath);

        public ISound? CreateSilent(string sourcePath)
        {
            try
            {
                // 1 silent sample at 44.1 kHz mono, as before.
                var soundEffect = new SoundEffect(new byte[2], 44100, AudioChannels.Mono);
                return new ManagedSound(soundEffect, sourcePath);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public void ReportLoadFailure(string sourcePath, Exception exception)
        {
            // Live mode keeps the existing per-caller logging and skip policy.
        }
    }
}
