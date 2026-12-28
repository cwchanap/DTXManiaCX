using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Neon
{
    /// <summary>The faces of the Neon screens, one per point size a text role uses.</summary>
    internal enum NeonFace
    {
        Marker23, Marker37, Marker62, Medium13, Medium19, Bold11, Bold12, Bold13, Bold15, Bold18, Black12,
        Black17, Black19, Oxanium12, Oxanium15, Oxanium18, Oxanium23, Oxanium26, Oxanium31, Oxanium33,
        Oxanium38, Oxanium47, Oxanium63, Caps10, Tomorrow16, Oxanium14, Oxanium17, Oxanium32, Tomorrow11,
        Tomorrow12, Tomorrow14, Tomorrow17, Caps14, Script42, Tomorrow13, Tomorrow38, Caps11, Caps13, Caps15,
        Caps20, Black22, Black26
    }

    internal enum NeonAlign { Left, Center, Right }

    /// <summary>
    /// A fitted string ready to place. <paramref name="Drop"/> moves it down so that its
    /// capitals or digits, not its line box, are centred on the anchor.
    /// </summary>
    internal readonly record struct NeonLabel(NeonRun Run, Vector2 Size, float Drop)
    {
        /// <summary>Drawn width with <paramref name="spacing"/> pixels added between its letters.</summary>
        public float Width(float spacing = 0f) =>
            Size.X + spacing * Math.Max(0, Run.Text.Length - 1);

        public Vector2 TopLeft(Vector2 anchor, NeonAlign align = NeonAlign.Left, float spacing = 0f) => new(
            anchor.X - Width(spacing) * (align switch
            {
                NeonAlign.Center => 0.5f,
                NeonAlign.Right => 1f,
                _ => 0f
            }),
            anchor.Y - Size.Y / 2f + Drop);
    }

    /// <summary>The font table of the Neon screens and the fonts a screen loaded.</summary>
    internal sealed class NeonFontSet
    {
        private const string Gothic = "BIZUDPGothic";
        private static readonly int[] GothicSizes = { 14, 24, 48 };

        /// <summary>
        /// Draws titles with kanji the gothic lacks, such as 她 or 說. One size is enough for
        /// so few titles.
        /// </summary>
        private const string Serif = "NotoSerifJP";
        private const int SerifSize = 24;
        private const float SerifDrop = -2f;

        /// <summary>
        /// Family, baked point size, and how far the middle of the face's capitals (digits
        /// for Oxanium and Tomorrow) lies above the middle of its line box, in baked pixels.
        /// </summary>
        internal static (string Family, int Size, float Drop) Spec(NeonFace face) => face switch
        {
            NeonFace.Marker23 => ("PermanentMarker", 23, -1.5f),
            NeonFace.Marker37 => ("PermanentMarker", 37, -1.5f),
            NeonFace.Marker62 => ("PermanentMarker", 62, -2.5f),
            NeonFace.Medium13 => ("Kanit-Medium", 13, -1.5f),
            NeonFace.Medium19 => ("Kanit-Medium", 19, -1f),
            NeonFace.Bold11 => ("Kanit-Bold", 11, -1f),
            NeonFace.Bold12 => ("Kanit-Bold", 13, -1f),
            NeonFace.Bold13 => ("Kanit-Bold", 13, -1f),
            NeonFace.Bold15 => ("Kanit-Bold", 15, 0f),
            NeonFace.Bold18 => ("Kanit-Bold", 18, -1f),
            NeonFace.Black12 => ("Kanit-Black", 12, 0f),
            NeonFace.Black17 => ("Kanit-Black", 17, 0f),
            NeonFace.Black19 => ("Kanit-Black", 19, -0.5f),
            NeonFace.Oxanium12 => ("Oxanium", 12, 3.5f),
            NeonFace.Oxanium15 => ("Oxanium", 15, 3f),
            NeonFace.Oxanium18 => ("Oxanium", 18, 4f),
            NeonFace.Oxanium23 => ("Oxanium", 23, 5f),
            NeonFace.Oxanium26 => ("Oxanium", 26, 5f),
            NeonFace.Oxanium31 => ("Oxanium", 31, 6f),
            NeonFace.Oxanium33 => ("Oxanium", 33, 6.5f),
            NeonFace.Oxanium38 => ("Oxanium", 38, 7f),
            NeonFace.Oxanium47 => ("Oxanium", 47, 9.5f),
            NeonFace.Oxanium63 => ("Oxanium", 63, 12.5f),
            NeonFace.Caps10 => ("SairaCondensed", 10, -0.5f),
            NeonFace.Tomorrow16 => ("Tomorrow", 16, -0.5f),
            NeonFace.Oxanium14 => ("Oxanium", 14, 3f),
            NeonFace.Oxanium17 => ("Oxanium", 17, 4f),
            NeonFace.Oxanium32 => ("Oxanium", 32, 6f),
            NeonFace.Tomorrow11 => ("Tomorrow", 11, -0.5f),
            NeonFace.Tomorrow12 => ("Tomorrow", 12, -0.5f),
            NeonFace.Tomorrow14 => ("Tomorrow", 14, -0.5f),
            NeonFace.Tomorrow17 => ("Tomorrow", 17, -0.5f),
            NeonFace.Caps14 => ("SairaCondensed", 14, -0.5f),
            NeonFace.Script42 => ("KaushanScript", 42, -3f),
            NeonFace.Tomorrow13 => ("Tomorrow", 13, -0.5f),
            NeonFace.Tomorrow38 => ("Tomorrow", 38, -1.5f),
            NeonFace.Caps11 => ("SairaCondensed", 11, -0.5f),
            NeonFace.Caps13 => ("SairaCondensed", 13, -0.5f),
            NeonFace.Caps15 => ("SairaCondensed", 15, -0.5f),
            NeonFace.Caps20 => ("SairaCondensed", 20, -0.5f),
            NeonFace.Black22 => ("Kanit-Black", 22, -1f),
            NeonFace.Black26 => ("Kanit-Black", 26, -1.5f),
            _ => throw new ArgumentOutOfRangeException(nameof(face), face, null)
        };

        /// <summary>
        /// The size a face is drawn at: its baked size, except the five-card names, which the
        /// mockup sets at 12 pt. Their family has no 12 pt bake, so the 13 pt one is shrunk.
        /// </summary>
        private static int DrawSize(NeonFace face) => face == NeonFace.Bold12 ? 12 : Spec(face).Size;

        private readonly IReadOnlyDictionary<NeonFace, IFont> _faces;
        private readonly IReadOnlyList<IFont> _gothic;
        private readonly IReadOnlyList<IFont> _serif;

        private NeonFontSet(
            IReadOnlyDictionary<NeonFace, IFont> faces, IReadOnlyList<IFont> gothic, IReadOnlyList<IFont> serif)
        {
            _faces = faces;
            _gothic = gothic;
            _serif = serif;
        }

        /// <summary>
        /// The requested faces and the CJK fallbacks, or null with nothing held. Faces are
        /// loaded by their table entry, never by their place in a full list.
        /// </summary>
        public static NeonFontSet? TryLoad(
            IResourceManager resources, ILogger? logger, IReadOnlyList<NeonFace> faces, string screenName)
        {
            var wanted = faces.Distinct()
                .Select(face => (Face: (NeonFace?)face, Spec: Spec(face)))
                .Concat(GothicSizes.Select(size => (Face: (NeonFace?)null, Spec: (Family: Gothic, Size: size, Drop: 0f))))
                .Append((Face: (NeonFace?)null, Spec: (Family: Serif, Size: SerifSize, Drop: 0f)))
                .ToList();

            var loaded = new List<IFont>(wanted.Count);
            var loadedFaces = new Dictionary<NeonFace, IFont>(faces.Count);
            var gothic = new List<IFont>(GothicSizes.Length);
            IFont? serif = null;
            foreach (var (face, spec) in wanted)
            {
                IFont? font = null;
                try
                {
                    font = resources.LoadFont(spec.Family, spec.Size);
                }
                catch (Exception ex)
                {
                    if (!ResourceProbe.IsQuiet)
                        logger?.LogDebug(ex, "Loading the font {Family} {Size} failed", spec.Family, spec.Size);
                }

                // For a missing font the resource manager hands out its default one instead.
                if (font == null || font.IsDefaultFontFallback)
                {
                    font?.RemoveReference();
                    foreach (var held in loaded)
                        held.RemoveReference();
                    logger?.LogInformation(
                        "CX Neon {Screen} unavailable: missing font {Family}-{Size}",
                        screenName, spec.Family, spec.Size);
                    return null;
                }
                loaded.Add(font);
                if (face is { } key)
                    loadedFaces[key] = font;
                else if (spec.Family == Gothic)
                    gothic.Add(font);
                else
                    serif = font;
            }

            return new NeonFontSet(loadedFaces, gothic, new[] { serif! });
        }

        /// <summary>
        /// Whether every requested face came at its baked size, which the layouts measure
        /// with. Logs the first that did not, naming the screen.
        /// </summary>
        public bool HasBakedSizes(ILogger? logger, string screenName)
        {
            foreach (var (face, font) in _faces)
            {
                var spec = Spec(face);
                if (font.Size != spec.Size)
                {
                    logger?.LogInformation(
                        "CX Neon {Screen} unavailable: font {Family}-{Size} loaded at {Loaded}",
                        screenName, spec.Family, spec.Size, font.Size);
                    return false;
                }
            }
            return true;
        }

        /// <summary>The font loaded for a requested face, or null when this screen did not ask for it.</summary>
        public IFont? LoadedFont(NeonFace face) => _faces.TryGetValue(face, out var font) ? font : null;

        /// <summary>
        /// <see cref="NeonText.Fit"/> in a face of the table at <paramref name="scale"/> times
        /// its baked draw size; null when nothing can draw it. A scale of 1 is the table face.
        /// </summary>
        public NeonLabel? Label(
            NeonFace face, string? text, int maxWidth = 0, float spacing = 0f, float scale = 1f)
        {
            if (LoadedFont(face) is not { } font)
                return null;

            var spec = Spec(face);
            var fallbacks = DisplayText.CanRender(_gothic[0], text ?? string.Empty) ? _gothic : _serif;
            if (NeonText.Fit(text, font, DrawSize(face) * scale, fallbacks, maxWidth, spacing) is not { } run)
                return null;

            // The gothic sits close enough to its line box to need no correction.
            float drop = ReferenceEquals(run.Font, font) ? spec.Drop
                : ReferenceEquals(run.Font, _serif[0]) ? SerifDrop
                : 0f;
            return new NeonLabel(run, run.Size, drop * run.Scale.Y);
        }

        public void Release()
        {
            foreach (var font in _faces.Values.Concat(_gothic).Concat(_serif))
                font.RemoveReference();
        }
    }
}
