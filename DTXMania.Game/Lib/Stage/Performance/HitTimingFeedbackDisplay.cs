using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Performance;

internal sealed class HitTimingFeedbackState
{
    public HitTimingFeedbackState(
        int laneIndex,
        PerformanceUILayout.HitTimingFeedback.DeltaProjection projection)
    {
        LaneIndex = laneIndex;
        Projection = projection;
    }

    public int LaneIndex { get; }
    public PerformanceUILayout.HitTimingFeedback.DeltaProjection Projection { get; }
    public double ElapsedSeconds { get; private set; }
    public float Alpha { get; private set; } = 1f;
    public bool IsActive { get; private set; } = true;
    public int GlyphCount => Projection.GlyphSlots.Count;

    public bool Update(double deltaTime)
    {
        if (!IsActive)
            return false;

        ElapsedSeconds += Math.Max(0.0, deltaTime);
        var duration = PerformanceUILayout.HitTimingFeedback.TotalDurationSeconds;
        if (ElapsedSeconds >= duration)
        {
            Alpha = 0f;
            IsActive = false;
            return false;
        }

        Alpha = MathHelper.Clamp((float)(1.0 - ElapsedSeconds / duration), 0f, 1f);
        return true;
    }
}

public sealed class HitTimingFeedbackDisplay : IDisposable
{
    private readonly HitTimingFeedbackState?[] _activeStates;
    private readonly IResourceManager? _resourceManager;
    private readonly Func<ITexture, bool> _isInvalidTexture;
    private readonly LaneGeometry _geometry;
    private ITexture? _lagNumbersTexture;
    private bool _reloadAttempted;
    private bool _disposed;

    public HitTimingFeedbackDisplay(IResourceManager resourceManager, LaneGeometry? geometry = null)
    {
        ArgumentNullException.ThrowIfNull(resourceManager);

        _resourceManager = resourceManager;
        _geometry = geometry ?? LaneGeometry.Classic;
        _isInvalidTexture = IsInvalidTexture;
        _activeStates = new HitTimingFeedbackState?[PerformanceUILayout.LaneCount];
        _lagNumbersTexture = LoadLagNumbersTexture(resourceManager);
        _reloadAttempted = _lagNumbersTexture == null;
    }

    private HitTimingFeedbackDisplay(
        ITexture? lagNumbersTexture,
        IResourceManager? resourceManager,
        Func<ITexture, bool>? isInvalidTexture,
        LaneGeometry? geometry)
    {
        _geometry = geometry ?? LaneGeometry.Classic;
        _lagNumbersTexture = lagNumbersTexture;
        _resourceManager = resourceManager;
        _isInvalidTexture = isInvalidTexture ?? IsInvalidTexture;
        _activeStates = new HitTimingFeedbackState?[PerformanceUILayout.LaneCount];

        _reloadAttempted = lagNumbersTexture == null;
    }

    internal static HitTimingFeedbackDisplay CreateForTesting(
        ITexture? lagNumbersTexture,
        IResourceManager? resourceManager = null,
        Func<ITexture, bool>? isInvalidTexture = null,
        LaneGeometry? geometry = null)
    {
        return new HitTimingFeedbackDisplay(lagNumbersTexture, resourceManager, isInvalidTexture, geometry);
    }

    internal IReadOnlyList<HitTimingFeedbackState?> ActiveStatesForTesting => _activeStates;

    internal int ActiveLaneCountForTesting
    {
        get
        {
            var count = 0;
            foreach (var state in _activeStates)
            {
                if (state?.IsActive == true)
                    count++;
            }

            return count;
        }
    }

    public void Spawn(JudgementEvent judgementEvent)
    {
        if (_disposed || judgementEvent == null)
            return;

        var laneIndex = judgementEvent.Lane;
        if (laneIndex < 0 || laneIndex >= _activeStates.Length)
            return;

        if (!TryEnsureTextureAvailable())
            return;

        _activeStates[laneIndex] = new HitTimingFeedbackState(
            laneIndex,
            PerformanceUILayout.HitTimingFeedback.ProjectDelta(judgementEvent.DeltaMs));
    }

    public void Update(double deltaTime)
    {
        if (_disposed)
            return;

        for (var laneIndex = 0; laneIndex < _activeStates.Length; laneIndex++)
        {
            var state = _activeStates[laneIndex];
            if (state == null || !state.Update(deltaTime))
                _activeStates[laneIndex] = null;
        }
    }

    public void Draw(SpriteBatch spriteBatch)
    {
        if (_disposed || !TryEnsureTextureAvailable() || spriteBatch == null)
            return;

        var texture = _lagNumbersTexture;
        if (texture == null)
            return;

        foreach (var state in _activeStates)
        {
            if (state?.IsActive != true || state.Alpha <= 0f)
                continue;

            var position = _geometry.TimingNumberPosition(state.LaneIndex, state.GlyphCount);
            var glyph = _geometry.TimingGlyph;
            var tint = state.Projection.IsSlow ? Color.Red : Color.Cyan;

            try
            {
                for (var glyphIndex = 0; glyphIndex < state.Projection.GlyphSlots.Count; glyphIndex++)
                {
                    var source = PerformanceUILayout.HitTimingFeedback.GetSourceRectangle(
                        state.Projection.GlyphSlots[glyphIndex],
                        state.Projection.IsSlow);
                    var destination = new Rectangle(
                        (int)MathF.Round(position.X + glyphIndex * glyph.X),
                        (int)MathF.Round(position.Y),
                        glyph.X,
                        glyph.Y);

                    texture.Draw(
                        spriteBatch,
                        destination,
                        source,
                        tint * state.Alpha,
                        0f,
                        Vector2.Zero,
                        SpriteEffects.None,
                        0.5f);
                }
            }
            catch (Exception ex)
            {
                if (!HandleTextureDrawFailure(texture, ex))
                    throw;

                return;
            }
        }
    }

    /// <summary>Drops every number on screen.</summary>
    public void ClearAll() => Array.Clear(_activeStates);

    public void Dispose()
    {
        if (_disposed)
            return;

        Array.Clear(_activeStates, 0, _activeStates.Length);
        ReleaseHeldTexture();
        _disposed = true;
    }

    private static ITexture? LoadLagNumbersTexture(IResourceManager resourceManager)
    {
        ITexture? texture = null;
        try
        {
            if (!resourceManager.ResourceExists(TexturePath.LagNumbers))
                return null;

            texture = resourceManager.LoadTexture(TexturePath.LagNumbers);
            if (texture == null)
                return null;

            if (IsInvalidTexture(texture))
            {
                var invalidTexture = texture;
                texture = null;
                invalidTexture.RemoveReference();
                return null;
            }

            return texture;
        }
        catch (Exception)
        {
            try
            {
                texture?.RemoveReference();
            }
            catch
            {
            }

            return null;
        }
    }

    private bool TryEnsureTextureAvailable()
    {
        var texture = _lagNumbersTexture;
        if (texture == null)
            return TryReloadTexture();

        try
        {
            if (!_isInvalidTexture(texture))
                return true;
        }
        catch (Exception)
        {
        }

        ReleaseHeldTexture();
        return TryReloadTexture();
    }

    private bool TryReloadTexture()
    {
        if (_reloadAttempted || _resourceManager == null || _disposed)
            return false;

        _reloadAttempted = true;
        var reloaded = LoadLagNumbersTexture(_resourceManager);
        if (reloaded == null)
            return false;

        _lagNumbersTexture = reloaded;
        _reloadAttempted = false;
        return true;
    }

    private void ReleaseHeldTexture()
    {
        var texture = _lagNumbersTexture;
        if (texture == null)
            return;

        _lagNumbersTexture = null;
        try
        {
            texture.RemoveReference();
        }
        catch (Exception)
        {
        }
    }

    private bool HandleTextureDrawFailure(ITexture texture, Exception exception)
    {
        var invalid = true;
        try
        {
            invalid = _isInvalidTexture(texture);
        }
        catch
        {
        }

        if (!invalid)
            return false;

        ReleaseHeldTexture();
        TryReloadTexture();
        return true;
    }

    private static bool IsInvalidTexture(ITexture texture)
    {
        if (texture.IsDisposed)
            return true;

        if (texture.Width < PerformanceUILayout.HitTimingFeedback.RequiredTextureWidth
            || texture.Height < PerformanceUILayout.HitTimingFeedback.RequiredTextureHeight)
            return true;

        var underlyingTexture = texture.Texture;
        return underlyingTexture == null || underlyingTexture.IsDisposed;
    }
}
