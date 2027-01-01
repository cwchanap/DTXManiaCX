using System;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>Visual feedback and drawing, inside the stage's sprite batches.</summary>
    public interface IPerformancePlayfield : IDisposable
    {
        DrumsNoteDisplayStyle Mode { get; }

        /// <summary>The left and right edge of the lane area, which the stage's shutter covers.</summary>
        (int Left, int Right) LaneArea => (LaneGeometry.Classic.AreaLeft, LaneGeometry.Classic.AreaRight);

        /// <summary>The screen always shows the scroll speed, so the stage shows no message when it changes.</summary>
        bool ShowsScrollSpeed => false;
        void Update(double deltaTime, bool gameplayActive);
        void OnChartPublished(double bpm, int scrollSpeedPercent);
        void OnLaneInput(int lane);
        void OnAutoHit(int lane);
        void OnJudgement(JudgementEvent judgement, PerformanceFrameState frame, bool showHitTiming);
        void OnScrollSpeedChanged(int scrollSpeedPercent);
        void DrawBase(SpriteBatch spriteBatch, ChartManager? chart, bool transportActive, double songTimeMs);
        /// <summary>
        /// Drawn between the base and the UI batches, while no batch is open. It opens its
        /// own and leaves none open.
        /// </summary>
        void DrawColumns(SpriteBatch spriteBatch, PerformanceFrameState frame) { }
        void DrawHud(SpriteBatch spriteBatch, PerformanceFrameState frame);
        void DrawAdditive(SpriteBatch spriteBatch);

        /// <summary>How the batch given to <see cref="DrawAdditive"/> blends.</summary>
        BlendState AdditiveBlend => BlendState.Additive;
    }
}
