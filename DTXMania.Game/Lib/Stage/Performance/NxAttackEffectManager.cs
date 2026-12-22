using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Performance
{
    public sealed class NxAttackEffectSettings
    {
        public static NxAttackEffectSettings Default { get; } = new NxAttackEffectSettings();

        public double PrimaryFrameDurationSeconds { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.PrimarySparkFrameDurationSeconds;

        // The counter end value and scale divisor are independent hardcoded constants
        // in the original NX source (CActPerfDrumsChipFireD.cs). PrimaryFrameCount is
        // derived as CounterEndValue + 1 (the counter is 0-indexed). Exposing all three
        // through settings keeps the position/scale curves coupled to the frame count
        // so a future tuning change doesn't make sparks expire mid-flight.
        public int PrimarySparkCounterEndValue { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.PrimarySparkCounterEndValue;

        public int PrimarySparkScaleDivisor { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.PrimarySparkScaleDivisor;

        public int PrimaryFrameCount { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.PrimarySparkFrameCount;

        public int StarParticleCount { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.StarParticleCount;

        public int ChipFragmentCount { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.ChipFragmentCount;

        public int WaveParticleCount { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.WaveParticleCount;

        public int PrimarySparkPairCount { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.PrimarySparkPairCount;

        public double WaveStaggerSeconds { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.WaveStaggerSeconds;

        public double StarLifetimeSeconds { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.StarLifetimeSeconds;

        public double ChipFragmentLifetimeSeconds { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.ChipFragmentLifetimeSeconds;

        public double WaveLifetimeSeconds { get; init; } =
            PerformanceUILayout.NxAttackEffectAssets.WaveLifetimeSeconds;

        // Primary spark scale curve (matches NX CActPerfDrumsChipFireD.cs scale formula:
        // base + (offset + amplitude * cos(progress * PiOver2)), clamped to a minimum).
        public float PrimarySparkScaleBase { get; init; } = 0.2f;
        public float PrimarySparkScaleOffset { get; init; } = 0.2f;
        public float PrimarySparkScaleAmplitude { get; init; } = 0.8f;
        public float PrimarySparkScaleMin { get; init; } = 0.05f;

        // Particle rotation rates in radians per second.
        public float ChipRotationRateRadians { get; init; } = 6f;
        public float DefaultRotationRateRadians { get; init; } = 2f;

        // Particle scale lerp ranges (start -> end over the particle lifetime).
        public float WaveScaleStart { get; init; } = 0.6f;
        public float WaveScaleEnd { get; init; } = 1.7f;
        public float ParticleScaleStart { get; init; } = 1f;
        public float ParticleScaleEnd { get; init; } = 0.75f;

        // Spawn velocity ranges in pixels per second.
        public float StarSpeedMin { get; init; } = 70f;
        public float StarSpeedMax { get; init; } = 145f;
        public float ChipVelocityXMin { get; init; } = 90f;
        public float ChipVelocityXMax { get; init; } = 130f;
        public float ChipVelocityYMin { get; init; } = -150f;
        public float ChipVelocityYMax { get; init; } = -95f;
    }

    public sealed class NxAttackEffectManager : IDisposable
    {
        internal static void PrepareFirstHit()
        {
            FirstHitWarmup.Compile<NxAttackEffectManager>(nameof(Spawn), nameof(SpawnStars), nameof(SpawnChipFragments),
                nameof(SpawnWaves), nameof(GetArtLane), nameof(GetChipColumn), nameof(GetChipFragmentSource), nameof(GetDrumChipColumnX),
                nameof(DrawPrimarySpark), nameof(DrawParticle), nameof(CenteredDestination), nameof(RotationDrawDestination));
            FirstHitWarmup.Compile<PrimarySparkInstance>(nameof(PrimarySparkInstance.GetNxStaticFirePosition),
                nameof(PrimarySparkInstance.GetNxStaticFireScale));
            FirstHitWarmup.Compile<ParticleInstance>(nameof(ParticleInstance.Update));
        }

        private const int ChipFragmentSourceY = 640;
        private const int ChipFragmentSourceHeight = 64;
        private static readonly int[] DrumChipColumnWidths =
        {
            70, 58, 64, 56, 56, 56, 74, 48, 58, 74, 48, 56
        };

        // Skins have no left bass spark or star art; its chip is the bass drum's purple, so
        // it uses BD's.
        private const int LeftBassArtLane = (int)PerformanceUILayout.LaneType.DB;

        // NX skins draw the open hi-hat chip grey but have no art for its hit effect either,
        // so a grey copy of the hi-hat art is kept in one slot past the lanes.
        private const int OpenHiHatArtLane = PerformanceUILayout.LaneCount;
        private const int ArtLaneCount = PerformanceUILayout.LaneCount + 1;

        private const int OpenHiHatChannel = 0x18;
        private const int LeftBassChannel = 0x1C;

        private readonly NxAttackEffectSettings _settings;
        private readonly Random _random;
        private readonly IResourceManager? _resourceManager;
        private readonly List<PrimarySparkInstance> _primarySparks = new List<PrimarySparkInstance>();
        private readonly List<ParticleInstance> _particles = new List<ParticleInstance>();
        private readonly ITexture?[] _laneSparkTextures = new ITexture?[ArtLaneCount];
        private readonly ITexture?[] _laneStarTextures = new ITexture?[ArtLaneCount];
        private readonly bool _nxChipSheet;
        private ITexture? _chipTexture;
        private ITexture? _waveTexture;
        private bool _disposed;
        private bool _reloadAttempted;

        public NxAttackEffectManager(
            IResourceManager resourceManager,
            NxAttackEffectSettings? settings = null,
            Random? random = null)
        {
            ArgumentNullException.ThrowIfNull(resourceManager);

            _settings = settings ?? NxAttackEffectSettings.Default;
            // Production uses a runtime-seeded random so particle motion varies across
            // sessions. Tests inject an explicit Random (e.g. new Random(0)) for determinism.
            _random = random ?? new Random();
            _resourceManager = resourceManager;
            _nxChipSheet = NoteRenderer.UsesNxChipSheet(resourceManager.CurrentTheme ?? SkinTheme.Empty);

            for (var lane = 0; lane < ArtLaneCount; lane++)
            {
                _laneSparkTextures[lane] = LoadArt(resourceManager, TexturePath.GetDrumChipFireLanePath, lane);

                _laneStarTextures[lane] = LoadArt(resourceManager, TexturePath.GetDrumChipStarLanePath, lane);
            }

            _chipTexture = LoadOptionalTexture(resourceManager, TexturePath.DrumChips);
            _waveTexture = LoadOptionalTexture(resourceManager, TexturePath.ChipWave);
        }

        internal IReadOnlyList<PrimarySparkInstance> ActivePrimarySparksForTesting => _primarySparks;

        internal int ActivePrimarySparkCountForTesting => _primarySparks.Count;

        internal int ActiveParticleCountForTesting => _particles.Count;

        // The following test hooks record Spawn() *invocations*, not successful
        // spawns. The counters/last-* fields are updated before the early-return
        // guards (SuppressSpawnForTesting, _disposed, invalid lane, Miss), so they
        // reflect every call into Spawn() regardless of whether particles were
        // actually emitted. Tests that assert "no spawn occurred" should check
        // ActivePrimarySparkCountForTesting/ActiveParticleCountForTesting instead.
        internal int SpawnCallCountForTesting { get; private set; }

        internal int? LastSpawnLaneForTesting { get; private set; }

        internal JudgementType? LastSpawnJudgementTypeForTesting { get; private set; }

        internal bool SuppressSpawnForTesting { get; set; }

        /// <param name="lane">Lane the effect plays on</param>
        /// <param name="judgementType">Judgement of the hit; a miss spawns nothing</param>
        /// <param name="channel">
        /// DTX channel of the hit note. Notes that share a lane have their own chip, and the
        /// effect takes that chip's colour; 0 (unknown) plays the lane's effect without fragments.
        /// </param>
        /// <param name="colorCodedLeftBass">Whether left bass chips are drawn in their own colour (LBD Graphics type B)</param>
        public void Spawn(int lane, JudgementType judgementType, int channel = 0, bool colorCodedLeftBass = false)
        {
            SpawnCallCountForTesting++;
            LastSpawnLaneForTesting = lane;
            LastSpawnJudgementTypeForTesting = judgementType;

            if (SuppressSpawnForTesting)
                return;

            if (_disposed
                || lane < 0
                || lane >= PerformanceUILayout.LaneCount
                || judgementType == JudgementType.Miss)
            {
                return;
            }

            var origin = PerformanceUILayout.NxAttackEffectAssets.GetEffectOrigin(lane);
            var artLane = GetArtLane(lane, channel, colorCodedLeftBass);
            if (_laneSparkTextures[artLane] != null)
            {
                _primarySparks.RemoveAll(spark => spark.Lane == lane);
                var baseAngle = NextFloat(0f, MathHelper.TwoPi);
                for (var i = 0; i < _settings.PrimarySparkPairCount; i++)
                {
                    _primarySparks.Add(new PrimarySparkInstance(
                        lane,
                        judgementType,
                        origin,
                        baseAngle + (i * MathF.PI / 2f),
                        _settings)
                    {
                        ArtLane = artLane
                    });
                }
            }

            SpawnStars(artLane, origin);
            SpawnChipFragments(lane, channel, colorCodedLeftBass, origin);
            SpawnWaves(lane, origin);
        }

        private int GetArtLane(int lane, int channel, bool colorCodedLeftBass) => channel switch
        {
            LeftBassChannel when colorCodedLeftBass => LeftBassArtLane,
            OpenHiHatChannel when _nxChipSheet => OpenHiHatArtLane,
            _ => lane
        };

        public void Update(double deltaTime)
        {
            if (_disposed)
                return;

            var safeDelta = Math.Max(0.0, deltaTime);
            for (var i = _primarySparks.Count - 1; i >= 0; i--)
            {
                _primarySparks[i].Update(
                    safeDelta,
                    _settings.PrimaryFrameDurationSeconds,
                    _settings.PrimaryFrameCount);

                if (_primarySparks[i].IsExpired)
                    _primarySparks.RemoveAt(i);
            }

            for (var i = _particles.Count - 1; i >= 0; i--)
            {
                _particles[i].Update(safeDelta);
                if (_particles[i].IsExpired)
                    _particles.RemoveAt(i);
            }
        }

        public void Draw(SpriteBatch? spriteBatch)
        {
            if (_disposed || spriteBatch == null)
                return;

            TryEnsureTexturesAvailable();

            foreach (var spark in _primarySparks)
            {
                DrawPrimarySpark(spriteBatch, spark);
            }

            foreach (var particle in _particles)
            {
                DrawParticle(spriteBatch, particle);
            }
        }

        /// <summary>
        /// Checks whether any held texture has been disposed (e.g. by a graphics device
        /// reset) and attempts to reload them once before drawing. Without this, a device
        /// loss would permanently disable the affected effect layers for the remainder of
        /// the stage. Mirrors the reload pattern in <see cref="SpriteJudgementTextPopupManager"/>.
        /// </summary>
        private void TryEnsureTexturesAvailable()
        {
            var anyDisposed = false;

            for (var lane = 0; lane < ArtLaneCount; lane++)
            {
                if (IsTextureInvalid(_laneSparkTextures[lane]) || IsTextureInvalid(_laneStarTextures[lane]))
                {
                    anyDisposed = true;
                    break;
                }
            }

            if (!anyDisposed && !IsTextureInvalid(_chipTexture) && !IsTextureInvalid(_waveTexture))
                return;

            TryReloadTextures();
        }

        private static bool IsTextureInvalid(ITexture? texture)
        {
            if (texture == null)
                return false; // null means the asset was absent at load time, not disposed

            try
            {
                // ManagedTexture.IsDisposed only tracks the wrapper's disposed state; a
                // graphics device reset can dispose the underlying Texture2D without
                // flipping the wrapper flag. Mirror SpriteJudgementTextPopupManager's
                // IsInvalidSpriteTexture and also probe the inner Texture2D so a
                // device-loss-disposed texture triggers a reload instead of being drawn.
                if (texture.IsDisposed)
                    return true;

                var inner = texture.Texture;
                return inner == null || inner.IsDisposed;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>
        /// Releases a held texture reference, swallowing exceptions thrown by a
        /// device-reset-disposed texture so a single bad release cannot abort the
        /// surrounding reload pass. Mirrors <see cref="SpriteJudgementTextPopupManager"/>'s
        /// <c>ReleaseHeldSpriteTexture</c> pattern.
        /// </summary>
        private static void ReleaseTexture(ITexture? texture)
        {
            if (texture == null)
                return;

            try
            {
                texture.RemoveReference();
            }
            catch (Exception)
            {
            }
        }

        private void TryReloadTextures()
        {
            // Retry at most once per invalidation episode to avoid reloading on every frame.
            if (_reloadAttempted || _resourceManager == null || _disposed)
                return;

            _reloadAttempted = true;

            for (var lane = 0; lane < ArtLaneCount; lane++)
            {
                if (IsTextureInvalid(_laneSparkTextures[lane]))
                {
                    ReleaseTexture(_laneSparkTextures[lane]);
                    _laneSparkTextures[lane] = LoadArt(
                        _resourceManager, TexturePath.GetDrumChipFireLanePath, lane);
                }

                if (IsTextureInvalid(_laneStarTextures[lane]))
                {
                    ReleaseTexture(_laneStarTextures[lane]);
                    _laneStarTextures[lane] = LoadArt(
                        _resourceManager, TexturePath.GetDrumChipStarLanePath, lane);
                }
            }

            if (IsTextureInvalid(_chipTexture))
            {
                ReleaseTexture(_chipTexture);
                _chipTexture = LoadOptionalTexture(_resourceManager, TexturePath.DrumChips);
            }

            if (IsTextureInvalid(_waveTexture))
            {
                ReleaseTexture(_waveTexture);
                _waveTexture = LoadOptionalTexture(_resourceManager, TexturePath.ChipWave);
            }

            // Only reset the guard if no textures are still invalid after the reload
            // attempt. This mirrors the sticky-on-failure pattern in
            // SpriteJudgementTextPopupManager: a failed reload (texture still disposed)
            // keeps the guard set so we don't retry every frame.
            if (!AnyTextureStillInvalid())
                _reloadAttempted = false;
        }

        private bool AnyTextureStillInvalid()
        {
            for (var lane = 0; lane < ArtLaneCount; lane++)
            {
                if (IsTextureInvalid(_laneSparkTextures[lane]))
                    return true;
                if (IsTextureInvalid(_laneStarTextures[lane]))
                    return true;
            }

            return IsTextureInvalid(_chipTexture) || IsTextureInvalid(_waveTexture);
        }

        public void ClearAll()
        {
            _primarySparks.Clear();
            _particles.Clear();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            ClearAll();

            _chipTexture?.RemoveReference();
            _chipTexture = null;

            _waveTexture?.RemoveReference();
            _waveTexture = null;

            for (var lane = 0; lane < ArtLaneCount; lane++)
            {
                _laneSparkTextures[lane]?.RemoveReference();
                _laneSparkTextures[lane] = null;

                _laneStarTextures[lane]?.RemoveReference();
                _laneStarTextures[lane] = null;
            }

            _disposed = true;
        }

        private void SpawnStars(int artLane, Vector2 origin)
        {
            if (_laneStarTextures[artLane] == null)
                return;

            for (var i = 0; i < _settings.StarParticleCount; i++)
            {
                var angle = NextFloat(0f, MathHelper.TwoPi);
                var speed = NextFloat(_settings.StarSpeedMin, _settings.StarSpeedMax);
                var velocity = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * speed;
                _particles.Add(ParticleInstance.CreateStar(
                    artLane,
                    origin,
                    velocity,
                    _settings.StarLifetimeSeconds,
                    _settings));
            }
        }

        private void SpawnChipFragments(int lane, int channel, bool colorCodedLeftBass, Vector2 origin)
        {
            if (_chipTexture == null || GetChipColumn(channel, colorCodedLeftBass, _nxChipSheet) is not { } column)
                return;

            for (var i = 0; i < _settings.ChipFragmentCount; i++)
            {
                var direction = i % 2 == 0 ? -1f : 1f;
                var velocity = new Vector2(
                    direction * NextFloat(_settings.ChipVelocityXMin, _settings.ChipVelocityXMax),
                    NextFloat(_settings.ChipVelocityYMin, _settings.ChipVelocityYMax));

                var source = GetChipFragmentSource(column, i, _chipTexture.Width, _chipTexture.Height);
                if (source == Rectangle.Empty)
                    continue;

                _particles.Add(ParticleInstance.CreateChip(
                    lane,
                    origin,
                    velocity,
                    source,
                    _settings.ChipFragmentLifetimeSeconds,
                    _settings));
            }
        }

        private void SpawnWaves(int lane, Vector2 origin)
        {
            if (_waveTexture == null)
                return;

            for (var i = 0; i < _settings.WaveParticleCount; i++)
            {
                _particles.Add(ParticleInstance.CreateWave(
                    lane,
                    origin,
                    delaySeconds: i * _settings.WaveStaggerSeconds,
                    _settings.WaveLifetimeSeconds,
                    _settings));
            }
        }

        private void DrawPrimarySpark(SpriteBatch spriteBatch, PrimarySparkInstance spark)
        {
            var texture = _laneSparkTextures[spark.ArtLane];
            if (texture == null || texture.IsDisposed)
                return;

            var destination = CenteredDestination(
                spark.GetNxStaticFirePosition(),
                PerformanceUILayout.NxAttackEffectAssets.PrimarySparkDrawSize,
                spark.GetNxStaticFireScale());

            texture.Draw(
                spriteBatch,
                destination,
                null,
                Color.White,
                0f,
                Vector2.Zero,
                SpriteEffects.None,
                0f);
        }

        private void DrawParticle(SpriteBatch spriteBatch, ParticleInstance particle)
        {
            if (particle.DelaySeconds > 0)
                return;

            var color = Color.White * particle.Alpha;
            if (particle.Kind == ParticleKind.Star)
            {
                var starTexture = _laneStarTextures[particle.Lane];
                if (starTexture == null || starTexture.IsDisposed)
                    return;

                starTexture.Draw(
                    spriteBatch,
                    RotationDrawDestination(
                        particle.Position,
                        PerformanceUILayout.NxAttackEffectAssets.StarDrawSize,
                        particle.Scale),
                    null,
                    color,
                    particle.Rotation,
                    new Vector2(starTexture.Width / 2f, starTexture.Height / 2f),
                    SpriteEffects.None,
                    0f);
            }
            else if (particle.Kind == ParticleKind.Chip)
            {
                var chipTexture = _chipTexture;
                var source = particle.SourceRectangle;
                if (chipTexture == null || chipTexture.IsDisposed)
                    return;

                chipTexture.Draw(
                    spriteBatch,
                    RotationDrawDestination(
                        particle.Position,
                        new Vector2(source.Width, source.Height),
                        particle.Scale),
                    source,
                    color,
                    particle.Rotation,
                    new Vector2(source.Width / 2f, source.Height / 2f),
                    SpriteEffects.None,
                    0f);
            }
            else if (particle.Kind == ParticleKind.Wave)
            {
                var waveTexture = _waveTexture;
                if (waveTexture == null || waveTexture.IsDisposed)
                    return;

                waveTexture.Draw(
                    spriteBatch,
                    RotationDrawDestination(
                        particle.Position,
                        PerformanceUILayout.NxAttackEffectAssets.WaveDrawSize,
                        particle.Scale),
                    null,
                    color,
                    particle.Rotation,
                    new Vector2(waveTexture.Width / 2f, waveTexture.Height / 2f),
                    SpriteEffects.None,
                    0f);
            }
        }

        private static Rectangle CenteredDestination(Vector2 center, Vector2 size, float scale)
        {
            var width = Math.Max(1, (int)MathF.Round(size.X * scale));
            var height = Math.Max(1, (int)MathF.Round(size.Y * scale));

            return new Rectangle(
                (int)MathF.Round(center.X - width / 2f),
                (int)MathF.Round(center.Y - height / 2f),
                width,
                height);
        }

        /// <summary>
        /// Builds the destination rectangle for a rotation/origin-based draw where the
        /// sprite's effective rendered center must land at <paramref name="center"/>.
        /// Unlike <see cref="CenteredDestination"/>, the rectangle's top-left is placed
        /// AT <paramref name="center"/> (not offset by half the size); visual centering
        /// is achieved by passing a centered texel origin (w/2, h/2) to
        /// <c>SpriteBatch.Draw</c>. MonoGame's destRect-overload formula maps that origin
        /// texel to <c>dest.Location + origin * (dest.Size / sourceSize)</c>, so the
        /// origin offset cancels <c>dest.Size / 2</c> and the rendered center lands at
        /// <paramref name="center"/>. Callers MUST pass a centered origin for this to hold.
        /// </summary>
        private static Rectangle RotationDrawDestination(Vector2 center, Vector2 size, float scale)
        {
            var width = Math.Max(1, (int)MathF.Round(size.X * scale));
            var height = Math.Max(1, (int)MathF.Round(size.Y * scale));

            return new Rectangle(
                (int)MathF.Round(center.X),
                (int)MathF.Round(center.Y),
                width,
                height);
        }

        /// <summary>
        /// The column <see cref="NoteRenderer"/> draws a channel's chip from, or null for a
        /// channel without a chip.
        /// </summary>
        private static (int X, int Width)? GetChipColumn(int channel, bool colorCodedLeftBass, bool nxChipSheet)
        {
            if (nxChipSheet)
                return NoteRenderer.GetNxChipCell(channel, colorCodedLeftBass) is { } cell ? (cell.X, cell.Width) : null;

            var column = NoteRenderer.GetSpriteColumnForChannel(channel, colorCodedLeftBass);
            return column < 0 ? null : (GetDrumChipColumnX(column), DrumChipColumnWidths[column]);
        }

        private static Rectangle GetChipFragmentSource((int X, int Width) column, int side, int sheetWidth, int sheetHeight)
        {
            if (sheetHeight < ChipFragmentSourceY + ChipFragmentSourceHeight)
                return Rectangle.Empty;

            var (columnX, columnWidth) = column;
            var fragmentWidth = Math.Max(8, columnWidth / 2);
            var fragmentX = side % 2 == 0
                ? columnX
                : columnX + columnWidth - fragmentWidth;

            if (sheetWidth < fragmentWidth)
                return Rectangle.Empty;

            if (columnX >= sheetWidth || fragmentX >= sheetWidth)
                return Rectangle.Empty;

            var maxFragmentX = sheetWidth - fragmentWidth;
            if (maxFragmentX < columnX)
                return Rectangle.Empty;

            fragmentX = Math.Min(fragmentX, maxFragmentX);

            return new Rectangle(
                fragmentX,
                ChipFragmentSourceY,
                fragmentWidth,
                ChipFragmentSourceHeight);
        }

        private static int GetDrumChipColumnX(int column)
        {
            var x = 0;
            for (var i = 0; i < column; i++)
            {
                x += DrumChipColumnWidths[i];
            }

            return x;
        }

        private ITexture? LoadArt(IResourceManager resourceManager, Func<int, string> getPath, int artLane)
        {
            if (artLane != OpenHiHatArtLane)
                return LoadOptionalTexture(resourceManager, getPath(artLane));

            // Other skins colour the open hi-hat chip like the closed one, which plays the lane's art.
            if (!_nxChipSheet)
                return null;

            var hiHat = LoadOptionalTexture(resourceManager, getPath((int)PerformanceUILayout.LaneType.HH));
            if (hiHat?.Texture is not { IsDisposed: false } source)
                return hiHat;

            try
            {
                var pixels = new Color[source.Width * source.Height];
                source.GetData(pixels);
                ConvertToGrey(pixels);
                var texture = new Texture2D(source.GraphicsDevice, source.Width, source.Height);
                texture.SetData(pixels);
                var grey = new ManagedTexture(source.GraphicsDevice, texture, hiHat.SourcePath)
                {
                    DisposeWhenUnreferenced = true
                };
                grey.AddReference();
                hiHat.RemoveReference();
                return grey;
            }
            catch (Exception)
            {
                return hiHat;
            }
        }

        /// <summary>Drops the hue but keeps the brightness, so the grey art glows as strongly as the original.</summary>
        internal static void ConvertToGrey(Span<Color> pixels)
        {
            foreach (ref var pixel in pixels)
            {
                var value = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B));
                pixel = new Color(value, value, value, pixel.A);
            }
        }

        private static ITexture? LoadOptionalTexture(IResourceManager resourceManager, string path)
        {
            try
            {
                if (!resourceManager.ResourceExists(path))
                    return null;

                return resourceManager.LoadTexture(path);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private float NextFloat(float min, float max)
        {
            return min + (float)_random.NextDouble() * (max - min);
        }

        internal sealed class PrimarySparkInstance
        {
            private double _elapsedSeconds;
            private readonly NxAttackEffectSettings _settings;

            public PrimarySparkInstance(
                int lane,
                JudgementType judgementType,
                Vector2 position,
                float angleRadians,
                NxAttackEffectSettings? settings = null)
            {
                Lane = lane;
                ArtLane = lane;
                JudgementType = judgementType;
                Position = position;
                AngleRadians = angleRadians;
                _settings = settings ?? NxAttackEffectSettings.Default;
            }

            public int Lane { get; }

            /// <summary>Lane whose spark texture is drawn; differs from <see cref="Lane"/> for the left bass drum and open hi-hat.</summary>
            public int ArtLane { get; init; }

            public JudgementType JudgementType { get; }

            public Vector2 Position { get; }

            public float AngleRadians { get; }

            public int FrameIndex { get; private set; }

            public bool IsExpired { get; private set; }

            public void Update(double deltaTime, double frameDurationSeconds, int frameCount)
            {
                _elapsedSeconds += deltaTime;
                FrameIndex = (int)(_elapsedSeconds / frameDurationSeconds);

                if (FrameIndex >= frameCount)
                {
                    FrameIndex = frameCount - 1;
                    IsExpired = true;
                }
            }

            public Vector2 GetNxStaticFirePosition()
            {
                var progress = MathHelper.Clamp(
                    FrameIndex / (float)_settings.PrimarySparkCounterEndValue,
                    0f,
                    1f);
                var distance = MathF.Sin(progress * MathHelper.PiOver2)
                    * PerformanceUILayout.NxAttackEffectAssets.PrimarySparkTravelPixels;

                return Position + new Vector2(
                    MathF.Cos(AngleRadians) * distance,
                    MathF.Sin(AngleRadians) * distance);
            }

            public float GetNxStaticFireScale()
            {
                var scale = _settings.PrimarySparkScaleBase
                    + (_settings.PrimarySparkScaleOffset
                        + (_settings.PrimarySparkScaleAmplitude
                            * MathF.Cos((FrameIndex / (float)_settings.PrimarySparkScaleDivisor) * MathHelper.PiOver2)));

                return Math.Max(_settings.PrimarySparkScaleMin, scale);
            }
        }

        internal sealed class ParticleInstance
        {
            private readonly double _durationSeconds;
            private readonly NxAttackEffectSettings _settings;
            private double _elapsedSeconds;

            private ParticleInstance(
                ParticleKind kind,
                int lane,
                Vector2 position,
                Vector2 velocity,
                Rectangle sourceRectangle,
                double delaySeconds,
                double durationSeconds,
                NxAttackEffectSettings? settings = null)
            {
                Kind = kind;
                Lane = lane;
                Position = position;
                Velocity = velocity;
                SourceRectangle = sourceRectangle;
                DelaySeconds = delaySeconds;
                _durationSeconds = durationSeconds;
                _settings = settings ?? NxAttackEffectSettings.Default;
                Alpha = 1f;
                Scale = kind == ParticleKind.Wave ? _settings.WaveScaleStart : _settings.ParticleScaleStart;
            }

            public ParticleKind Kind { get; }

            /// <summary>
            /// Lane the particle was spawned for. Stars hold their art lane here, which
            /// differs for a left bass or open hi-hat hit in its own colour.
            /// </summary>
            public int Lane { get; }

            public Vector2 Position { get; private set; }

            public Vector2 Velocity { get; }

            public Rectangle SourceRectangle { get; }

            public double DelaySeconds { get; private set; }

            public float Alpha { get; private set; }

            public float Scale { get; private set; }

            public float Rotation { get; private set; }

            public bool IsExpired { get; private set; }

            public static ParticleInstance CreateStar(
                int lane,
                Vector2 position,
                Vector2 velocity,
                double durationSeconds,
                NxAttackEffectSettings? settings = null)
            {
                return new ParticleInstance(
                    ParticleKind.Star,
                    lane,
                    position,
                    velocity,
                    Rectangle.Empty,
                    0.0,
                    durationSeconds,
                    settings);
            }

            public static ParticleInstance CreateChip(
                int lane,
                Vector2 position,
                Vector2 velocity,
                Rectangle sourceRectangle,
                double durationSeconds,
                NxAttackEffectSettings? settings = null)
            {
                return new ParticleInstance(
                    ParticleKind.Chip,
                    lane,
                    position,
                    velocity,
                    sourceRectangle,
                    0.0,
                    durationSeconds,
                    settings);
            }

            public static ParticleInstance CreateWave(
                int lane,
                Vector2 position,
                double delaySeconds,
                double durationSeconds,
                NxAttackEffectSettings? settings = null)
            {
                return new ParticleInstance(
                    ParticleKind.Wave,
                    lane,
                    position,
                    Vector2.Zero,
                    Rectangle.Empty,
                    delaySeconds,
                    durationSeconds,
                    settings);
            }

            public void Update(double deltaTime)
            {
                if (DelaySeconds > 0)
                {
                    DelaySeconds = Math.Max(0.0, DelaySeconds - deltaTime);
                    return;
                }

                _elapsedSeconds += deltaTime;
                if (_elapsedSeconds >= _durationSeconds)
                {
                    Alpha = 0f;
                    IsExpired = true;
                    return;
                }

                var progress = (float)(_elapsedSeconds / _durationSeconds);
                Position += Velocity * (float)deltaTime;
                Rotation += (Kind == ParticleKind.Chip
                        ? _settings.ChipRotationRateRadians
                        : _settings.DefaultRotationRateRadians) * (float)deltaTime;
                Scale = Kind == ParticleKind.Wave
                    ? MathHelper.Lerp(_settings.WaveScaleStart, _settings.WaveScaleEnd, progress)
                    : MathHelper.Lerp(_settings.ParticleScaleStart, _settings.ParticleScaleEnd, progress);
                Alpha = MathHelper.Clamp(1f - progress, 0f, 1f);
            }
        }

        internal enum ParticleKind
        {
            Star,
            Chip,
            Wave
        }
    }
}
