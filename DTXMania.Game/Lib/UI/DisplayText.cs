using DTXMania.Game.Lib.Resources;
using System;
using System.Collections.Generic;
using System.IO;

namespace DTXMania.Game.Lib.UI
{
    /// <summary>
    /// Helpers for text drawn in a skin's display face.
    ///
    /// Display faces (Orbitron and friends) bake a subset of the source font's
    /// cmap with a '*' default character, so every draw site that offers one
    /// must fall back to the CJK-capable serif when the string steps outside
    /// that face's baked coverage.
    /// </summary>
    internal static class DisplayText
    {
        /// <summary>
        /// True when the actual acquired <paramref name="font"/> is the
        /// requested face — not a silent default-asset substitution — and
        /// covers every character of <paramref name="text"/>, i.e. it can
        /// render the string without substituting the default glyph. CR/LF
        /// are ignored: line breaking is the renderer's job, not glyph
        /// coverage.
        /// </summary>
        internal static bool CanRender(IFont? font, string text)
        {
            // A font whose requested asset failed to load wraps the shared
            // default SpriteFont at the wrong size; its coverage says nothing
            // about the preferred face, so the role must fall back instead.
            if (font == null || font.IsDefaultFontFallback)
                return false;

            foreach (var ch in text)
            {
                if (ch is '\r' or '\n')
                    continue;
                if (!font.SupportsCharacter(ch))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Picks the whole-string face for one draw site: the
        /// <paramref name="preferred"/> role face when the actual acquired font
        /// covers <paramref name="text"/>, otherwise <paramref name="fallback"/>
        /// (the CJK-capable serif, used unchecked so its explicit missing-glyph
        /// behavior is preserved). Callers must measure, truncate and draw with
        /// the returned face so metrics stay on one face. When no fallback was
        /// acquired the preferred face is returned as-is — it is the only
        /// option and keeps headless/legacy paths working unchanged.
        /// </summary>
        internal static IFont? SelectFont(string? text, IFont? preferred, IFont? fallback)
        {
            if (fallback == null)
                return preferred;
            return CanRender(preferred, text ?? string.Empty) ? preferred : fallback;
        }

        /// <summary>
        /// <see cref="SelectFont"/> with a per-instance <see cref="CanRenderCache"//>
        /// so draw loops do not rescan stable strings every frame. Use for
        /// renderers whose preferred/fallback pair is fixed for the frame;
        /// the cache keys on the font reference, so a font swap naturally
        /// misses and recomputes.
        /// </summary>
        internal static IFont? SelectFont(string? text, IFont? preferred, IFont? fallback, CanRenderCache cache)
        {
            if (fallback == null)
                return preferred;
            return cache.CanRender(preferred, text ?? string.Empty) ? preferred : fallback;
        }

        /// <summary>
        /// Multi-face variant of <see cref="SelectFont(string?, IFont?, IFont?, CanRenderCache)"/>:
        /// the first <paramref name="preferredFaces"/> entry (in order) whose
        /// actual acquired font covers <paramref name="text"/> wins. When none
        /// covers, <paramref name="serifFallback"/> is returned unchecked — it
        /// keeps its explicit missing-glyph behavior — or, when no serif was
        /// acquired, the legacy <paramref name="legacyFallback"/> unchecked so
        /// headless/legacy paths still draw. With neither fallback acquired the
        /// first non-null preferred face is kept as the last resort, matching
        /// the pre-helper behavior of drawing the role face unchecked rather
        /// than nothing at all.
        /// </summary>
        internal static IFont? SelectFont(
            string? text,
            CanRenderCache cache,
            IFont? serifFallback,
            IFont? legacyFallback,
            params IFont?[] preferredFaces)
        {
            // A literal null binds the whole params array, not one element.
            preferredFaces ??= Array.Empty<IFont?>();
            foreach (var face in preferredFaces)
            {
                if (cache.CanRender(face, text ?? string.Empty))
                    return face;
            }
            if (serifFallback != null)
                return serifFallback;
            if (legacyFallback != null)
                return legacyFallback;
            foreach (var face in preferredFaces)
            {
                if (face != null)
                    return face;
            }
            return null;
        }

        /// <summary>
        /// Whole-string face for one overlay-panel text run: the preferred
        /// role face (bold slot = boldFont ?? font) when the actual acquired
        /// font covers <paramref name="text"/>, else the matching fallback
        /// face. The fallback pair is a chain with the same policy the parent
        /// stage uses — bold prefers the bold serif then the regular, plain
        /// prefers the regular then the bold — so a partially acquired serif
        /// pair still floors panel text instead of dropping to the unchecked
        /// preferred face. Null fallbacks keep the legacy unchecked behavior
        /// for direct/test callers.
        /// </summary>
        internal static IFont? SelectPanelFont(
            string? text, IFont? font, IFont? boldFont,
            IFont? fallbackFont, IFont? fallbackBoldFont, bool bold)
        {
            var preferred = bold ? boldFont ?? font : font;
            var fallback = bold ? fallbackBoldFont ?? fallbackFont : fallbackFont ?? fallbackBoldFont;
            return SelectFont(text, preferred, fallback);
        }

        /// <summary>
        /// First <paramref name="faces"/> entry (in order) whose actual acquired
        /// font covers <paramref name="text"/>; null when none does, leaving the
        /// caller's shared CJK-capable fallback in charge.
        /// </summary>
        internal static IFont? SelectCoveringFont(string? text, CanRenderCache cache, params IFont?[] faces)
        {
            // A literal null binds the whole params array, not one element.
            faces ??= Array.Empty<IFont?>();
            foreach (var face in faces)
            {
                if (cache.CanRender(face, text ?? string.Empty))
                    return face;
            }
            return null;
        }

        /// <summary>
        /// True when <paramref name="font"/> provably wraps a different baked
        /// family than <paramref name="requestedFamily"/> names — ManagedFont's
        /// silent NotoSerifJP substitution for unrecognized families. Fonts
        /// without family provenance (mocks, SpriteFont-built faces) return
        /// false and are treated as the requested face.
        /// </summary>
        internal static bool IsSubstitutedFontFamily(IFont? font, string requestedFamily)
        {
            if (font is not ManagedFont managed
                || managed.ResolvedFamily == null
                || requestedFamily.Length == 0)
                return false;

            // ResourceManager normalizes both separator styles for every
            // platform; Path.GetFileNameWithoutExtension only honors the
            // host OS's separator, so fold '\' into '/' first or a
            // Windows-style request ("fonts\ShareTechMono.ttf") on
            // macOS/Linux would compare the whole path and falsely report
            // substitution.
            var requestedKey = Path.GetFileNameWithoutExtension(
                requestedFamily.Replace('\\', '/'));
            return requestedKey.Length > 0
                && !string.Equals(requestedKey, managed.ResolvedFamily, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Memoizes <see cref="CanRender"/> results per (font, text) pair so
        /// per-frame draw loops stop rescanning stable strings. Not
        /// thread-safe; one instance per renderer/stage. Entries are bounded
        /// by the distinct strings a surface draws, with a hard cap so a
        /// stream of unique texts cannot grow the map without limit — on
        /// overflow the whole map clears and entries recompute on demand.
        /// </summary>
        internal sealed class CanRenderCache
        {
            // A stage draws a bounded set of stable strings (titles, artists,
            // captions); 512 leaves generous headroom while keeping a runaway
            // key stream from growing the map forever.
            internal const int MaxEntries = 512;

            private readonly Dictionary<(IFont? Font, string Text), bool> _results = new();

            internal bool CanRender(IFont? font, string text)
            {
                var key = (font, text);
                if (!_results.TryGetValue(key, out var result))
                {
                    if (_results.Count >= MaxEntries)
                        _results.Clear();
                    result = DisplayText.CanRender(font, text);
                    _results[key] = result;
                }
                return result;
            }

            internal void Clear() => _results.Clear();
        }
    }
}
