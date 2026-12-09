using System;
using System.Threading;
using DTXMania.Game.Lib.Resources;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DTXMania.Game.Lib.Offline;

/// <summary>
/// Render-mode sound factory (HPA-1019): normalizes through the validated
/// explicit FFmpeg path, keeps only normalized PCM on each sound, and hands out
/// simulated voices. Every required load failure is forwarded to the one sticky
/// capture failure.
/// </summary>
internal sealed class OfflineGameSoundFactory : IGameSoundFactory
{
    private readonly OfflineAudioNormalizer _normalizer;
    private readonly OfflineSoundTransport _transport;
    private readonly ILogger _logger;

    public OfflineGameSoundFactory(
        string ffmpegPath,
        OfflineSoundTransport transport,
        ILogger? logger = null)
    {
        _normalizer = new OfflineAudioNormalizer(ffmpegPath);
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _logger = logger ?? NullLogger.Instance;
    }

    public bool AllowsSilentLoadFallback => false;

    public DecodedSound Decode(
        string filePath,
        string? sourcePath = null,
        CancellationToken cancellationToken = default)
    {
        var pcm = _normalizer.Normalize(filePath, sourcePath ?? filePath, cancellationToken);
        return new DecodedSound(
            pcm,
            Config.GameConstants.OfflineCapture.SampleRate,
            Microsoft.Xna.Framework.Audio.AudioChannels.Stereo);
    }

    public ISound Create(DecodedSound decoded, string sourcePath) =>
        new ManagedSound(decoded, sourcePath, _transport);

    public ISound CreateSilent(string sourcePath) =>
        new ManagedSound(OfflineAudioSource.Silence(), sourcePath, _transport);

    public void ReportLoadFailure(string sourcePath, Exception exception)
    {
        try
        {
            _transport.ReportLoadFailure(sourcePath, exception);
        }
        catch (Exception reportException)
        {
            // Reporting must never replace the original load failure.
            _logger.LogWarning(reportException, "Offline audio failure reporting failed");
        }
    }
}
