using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using System.Runtime.CompilerServices;

namespace DTXMania.Test.UI;

/// <summary>
/// Coverage-aware face selection (HPA-736): <see cref="DisplayText.CanRender"/>
/// asks the actual acquired face's baked set, so an Orbitron-like face wins for
/// NBSP yet loses the U+00B7 it never shipped, a ShareTechMono-like face keeps
/// both, and the CJK serif covers Japanese. Coverage is per mocked face — no
/// hardcoded Latin repertoire.
/// </summary>
[Trait("Category", "Unit")]
public class DisplayTextTests
{
    // Orbitron-like: printable ASCII + NBSP; no U+00B7, no CJK.
    private static Mock<IFont> OrbitronLikeFont() => FontCovering(
        c => c == '\u00A0' || (c >= ' ' && c <= '~'));

    // ShareTechMono-like: ASCII + Latin-1 punctuation incl. U+00B7.
    private static Mock<IFont> MonoLikeFont() => FontCovering(
        c => c == '\u00A0' || c == '\u00B7' || (c >= ' ' && c <= '~'));

    // NotoSerifJP-like: covers the metadata repertoire incl. Japanese.
    private static Mock<IFont> CjkFont() => FontCovering(_ => true);

    private static Mock<IFont> FontCovering(Func<char, bool> supports)
    {
        var font = new Mock<IFont>();
        font.Setup(f => f.SupportsCharacter(It.IsAny<char>()))
            .Returns((char c) => supports(c));
        return font;
    }

    [Fact]
    public void CanRender_NullFont_ShouldReturnFalse()
    {
        Assert.False(DisplayText.CanRender(null, "anything"));
    }

    [Fact]
    public void CanRender_DefaultAssetFallback_ShouldReturnFalseDespiteCoverage()
    {
        // Orbitron-24 missing → ManagedFont wraps the shared 14pt NotoSerifJP.
        // That font covers Japanese, but it is not the requested face: the
        // role must fall back to the explicitly requested serif asset.
        var font = FontCovering(_ => true);
        font.Setup(f => f.IsDefaultFontFallback).Returns(true);

        Assert.False(DisplayText.CanRender(font.Object, "星空"));
        Assert.False(DisplayText.CanRender(font.Object, "plain ascii"));
    }

    [Fact]
    public void CanRender_EmptyText_ShouldReturnTrue()
    {
        Assert.True(DisplayText.CanRender(OrbitronLikeFont().Object, string.Empty));
    }

    [Theory]
    [InlineData("My Hope Is Gone")]
    [InlineData("AC/DC - T.N.T. (Live '77)")]
    [InlineData("A\u00A0B")]
    [InlineData("2*4=8")]
    public void CanRender_OrbitronLikeFace_ShouldCoverLatinAndNbsp(string text)
    {
        Assert.True(DisplayText.CanRender(OrbitronLikeFont().Object, text));
    }

    [Theory]
    [InlineData("A·B")]
    [InlineData("100% · pitch 0")]
    [InlineData("蒼穹への翔歌")]
    [InlineData("NPC feat.ねんね")]
    public void CanRender_OrbitronLikeFace_ShouldRejectUncoveredGlyphs(string text)
    {
        // U+00B7 and CJK are outside the Orbitron cmap subset.
        Assert.False(DisplayText.CanRender(OrbitronLikeFont().Object, text));
    }

    [Fact]
    public void CanRender_MonoLikeFace_ShouldCoverNbspAndMiddleDot()
    {
        var font = MonoLikeFont();

        Assert.True(DisplayText.CanRender(font.Object, "A\u00A0B · C"));
        Assert.False(DisplayText.CanRender(font.Object, "蒼穹への翔歌"));
    }

    [Fact]
    public void CanRender_CjkFace_ShouldCoverJapanese()
    {
        var font = CjkFont();

        Assert.True(DisplayText.CanRender(font.Object, "星空のオルゴール"));
        Assert.True(DisplayText.CanRender(font.Object, "Mixed 星 A\u00A0B · C"));
    }

    [Theory]
    [InlineData("line1\nline2")]
    [InlineData("line1\r\nline2")]
    public void CanRender_ShouldIgnoreCrLf(string text)
    {
        // The renderer owns line breaking: a face that reports no coverage for
        // the newline characters themselves still covers the string.
        var font = FontCovering(c => c != '\n' && c != '\r');

        Assert.True(DisplayText.CanRender(font.Object, text));
    }

    [Fact]
    public void CanRender_LiteralStar_ShouldBeCheckedLikeAnyCharacter()
    {
        // '*' is baked into every shipped face, so covered text keeps it; a
        // face without it reports the gap instead of treating '*' as missing.
        Assert.True(DisplayText.CanRender(OrbitronLikeFont().Object, "A*B"));
        Assert.False(DisplayText.CanRender(FontCovering(c => c != '*').Object, "A*B"));
    }

    [Fact]
    public void SelectFont_WhenPreferredCovers_ShouldReturnPreferred()
    {
        var preferred = OrbitronLikeFont();
        var fallback = CjkFont();

        Assert.Same(preferred.Object, DisplayText.SelectFont("plain ascii", preferred.Object, fallback.Object));
    }

    [Fact]
    public void SelectFont_WhenPreferredCannotCover_ShouldReturnFallback()
    {
        var preferred = OrbitronLikeFont();
        var fallback = CjkFont();

        // U+00B7 is outside the Orbitron-like cmap: the whole string moves to
        // the serif so measure/truncate/ink stay on one face.
        Assert.Same(fallback.Object, DisplayText.SelectFont("A·B", preferred.Object, fallback.Object));
    }

    [Fact]
    public void SelectFont_WhenPreferredIsNull_ShouldReturnFallback()
    {
        var fallback = CjkFont();

        Assert.Same(fallback.Object, DisplayText.SelectFont("anything", null, fallback.Object));
    }

    [Fact]
    public void SelectFont_WhenFallbackIsNull_ShouldReturnPreferredUnchecked()
    {
        // No serif was acquired (headless/legacy paths): the role face is the
        // only option and keeps drawing, coverage notwithstanding.
        var preferred = OrbitronLikeFont();

        Assert.Same(preferred.Object, DisplayText.SelectFont("A·B", preferred.Object, null));
    }

    [Fact]
    public void SelectFont_WhenBothNull_ShouldReturnNull()
    {
        Assert.Null(DisplayText.SelectFont("anything", null, null));
    }

    [Fact]
    public void SelectFont_WhenPreferredIsDefaultAssetFallback_ShouldReturnFallback()
    {
        // The requested family failed to load and wrapped the shared default
        // asset: its coverage must not win the role.
        var preferred = FontCovering(_ => true);
        preferred.Setup(f => f.IsDefaultFontFallback).Returns(true);
        var fallback = CjkFont();

        Assert.Same(fallback.Object, DisplayText.SelectFont("plain ascii", preferred.Object, fallback.Object));
    }

    [Fact]
    public void SelectFont_WhenTextIsNullOrEmpty_ShouldReturnPreferred()
    {
        var preferred = OrbitronLikeFont();
        var fallback = CjkFont();

        // Nothing to cover: the preferred face wins so empty rows keep their
        // role face (and an uncovered preferred never hides behind fallback).
        Assert.Same(preferred.Object, DisplayText.SelectFont(null, preferred.Object, fallback.Object));
        Assert.Same(preferred.Object, DisplayText.SelectFont(string.Empty, preferred.Object, fallback.Object));
    }

    // HPA-736 fix: ManagedFont family provenance + CanRenderCache memoization.

    private static ManagedFont ManagedFontWithFamily(string? resolvedFamily)
    {
        var spriteFont = (SpriteFont)RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont));
        return new ManagedFont(spriteFont, "TestFont", 14, FontStyle.Regular,
            isDefaultFontFallback: false, resolvedFamily: resolvedFamily);
    }

    [Fact]
    public void IsSubstitutedFontFamily_WhenManagedFontResolvedFamilyDiffers_ShouldReturnTrue()
    {
        // The real resolver substitutes NotoSerifJP for unknown families; the
        // returned face's provenance says so, so role loaders can reject it.
        var font = ManagedFontWithFamily("NotoSerifJP");

        Assert.True(DisplayText.IsSubstitutedFontFamily(font, "MissingFamily"));
        // Path-form requests normalize to the same family comparison.
        Assert.True(DisplayText.IsSubstitutedFontFamily(font, "fonts\\MissingFamily.ttf"));
    }

    [Theory]
    [InlineData("ShareTechMono")]
    [InlineData("fonts/ShareTechMono.ttf")]
    [InlineData("sharetechmono")]
    // Windows-style separators must resolve identically on every host OS —
    // Path.GetFileNameWithoutExtension only honors the host separator, so
    // the comparison folds '\' into '/' before extracting the family name.
    [InlineData("fonts\\ShareTechMono.ttf")]
    [InlineData("fonts\\ShareTechMono")]
    [InlineData("C:\\Windows\\Fonts\\ShareTechMono.ttf")]
    [InlineData("fonts/ShareTechMono")]
    public void IsSubstitutedFontFamily_WhenManagedFontResolvedFamilyMatches_ShouldReturnFalse(
        string requestedFamily)
    {
        var font = ManagedFontWithFamily("ShareTechMono");

        Assert.False(DisplayText.IsSubstitutedFontFamily(font, requestedFamily));
    }

    [Fact]
    public void IsSubstitutedFontFamily_WhenProvenanceUnknownOrRequestEmpty_ShouldReturnFalse()
    {
        // SpriteFont-built faces and mocks carry no family provenance; they
        // are treated as the requested face rather than rejected.
        Assert.False(DisplayText.IsSubstitutedFontFamily(
            FontCovering(_ => true).Object, "MissingFamily"));
        Assert.False(DisplayText.IsSubstitutedFontFamily(
            ManagedFontWithFamily(null), "MissingFamily"));
        Assert.False(DisplayText.IsSubstitutedFontFamily(
            ManagedFontWithFamily("NotoSerifJP"), string.Empty));
        Assert.False(DisplayText.IsSubstitutedFontFamily(null, "MissingFamily"));
    }

    [Fact]
    public void CanRenderCache_ShouldMemoizePerFontAndText()
    {
        var font = FontCovering(c => c != 'X');
        var cache = new DisplayText.CanRenderCache();

        Assert.False(cache.CanRender(font.Object, "X"));
        Assert.False(cache.CanRender(font.Object, "X"));
        // The repeat lookup must not rescan the face.
        font.Verify(f => f.SupportsCharacter('X'), Times.Once);
        font.VerifyGet(f => f.IsDefaultFontFallback, Times.Once);

        // A different text is a different key and rescans.
        Assert.True(cache.CanRender(font.Object, "Y"));
        font.Verify(f => f.SupportsCharacter('Y'), Times.Once);

        // A different font instance is a different key.
        var otherFont = FontCovering(c => c != 'X');
        Assert.False(cache.CanRender(otherFont.Object, "X"));
        otherFont.Verify(f => f.SupportsCharacter('X'), Times.Once);

        // Clear drops memoized results so a mutated face re-scans.
        cache.Clear();
        Assert.False(cache.CanRender(font.Object, "X"));
        font.Verify(f => f.SupportsCharacter('X'), Times.Exactly(2));
    }

    [Fact]
    public void SelectFont_WithCache_ShouldMatchUncachedChoiceAndMemoize()
    {
        var preferred = OrbitronLikeFont();
        var fallback = CjkFont();
        var cache = new DisplayText.CanRenderCache();

        Assert.Same(preferred.Object,
            DisplayText.SelectFont("plain ascii", preferred.Object, fallback.Object, cache));
        Assert.Same(preferred.Object,
            DisplayText.SelectFont("plain ascii", preferred.Object, fallback.Object, cache));
        Assert.Same(fallback.Object,
            DisplayText.SelectFont("A·B", preferred.Object, fallback.Object, cache));
        Assert.Same(fallback.Object,
            DisplayText.SelectFont("A·B", preferred.Object, fallback.Object, cache));

        // 'p' appears only in "plain ascii" and '·' only in "A·B": each was
        // probed once despite two SelectFont calls per string.
        preferred.Verify(f => f.SupportsCharacter('p'), Times.Once);
        preferred.Verify(f => f.SupportsCharacter('·'), Times.Once);
    }

    [Fact]
    public void SelectFont_WithCache_WhenFallbackIsNull_ShouldReturnPreferredUnchecked()
    {
        var preferred = OrbitronLikeFont();
        var cache = new DisplayText.CanRenderCache();

        Assert.Same(preferred.Object,
            DisplayText.SelectFont("A·B", preferred.Object, null, cache));
        preferred.Verify(f => f.SupportsCharacter(It.IsAny<char>()), Times.Never);
    }

    // HPA-736 merge review: the multi-face overload's fallback order is
    // covering preferred → serif → legacy → first non-null preferred, so a
    // stage that acquired no fallback faces still draws the role face
    // unchecked instead of nothing.

    [Fact]
    public void SelectFont_MultiFace_WhenPreferredCannotCover_ShouldReturnSerif()
    {
        // '蒼' is outside the role and mono faces' repertoires, so no
        // preferred face covers the string and the serif fallback wins.
        var role = OrbitronLikeFont();
        var family = MonoLikeFont();
        var serif = CjkFont();
        var cache = new DisplayText.CanRenderCache();

        Assert.Same(serif.Object, DisplayText.SelectFont(
            "A·B 蒼", cache, serif.Object, null, role.Object, family.Object));
    }

    [Fact]
    public void SelectFont_MultiFace_WhenOnlyLegacyFallback_ShouldReturnLegacy()
    {
        var role = OrbitronLikeFont();
        var legacy = CjkFont();
        var cache = new DisplayText.CanRenderCache();

        Assert.Same(legacy.Object, DisplayText.SelectFont(
            "A·B 蒼", cache, null, legacy.Object, role.Object));
    }

    [Fact]
    public void SelectFont_MultiFace_WhenNoFallbacksAcquired_ShouldKeepFirstPreferred()
    {
        // Regression: serif and legacy both null used to return null even
        // though a non-covering preferred face existed — the pre-helper
        // behavior drew that face unchecked.
        var role = OrbitronLikeFont();
        var family = MonoLikeFont(); // neither covers '蒼'
        var cache = new DisplayText.CanRenderCache();

        Assert.Same(role.Object, DisplayText.SelectFont(
            "A·B 蒼", cache, null, null, role.Object, family.Object));
        // Null preferred entries are skipped: the first ACQUIRED face wins.
        Assert.Same(family.Object, DisplayText.SelectFont(
            "A·B 蒼", cache, null, null, null, family.Object));
    }

    [Fact]
    public void SelectFont_MultiFace_WhenNothingAcquired_ShouldReturnNull()
    {
        var cache = new DisplayText.CanRenderCache();

        Assert.Null(DisplayText.SelectFont("text", cache, null, null));
        Assert.Null(DisplayText.SelectFont("text", cache, null, null, null));
    }

    [Fact]
    public void CanRenderCache_WhenFull_ShouldClearAndRecompute()
    {
        var font = FontCovering(c => c != 'X');
        var cache = new DisplayText.CanRenderCache();

        // Fill the map past its cap with unique texts; the overflow clear
        // evicts the oldest entries so the map stays bounded.
        var overflowText = $"text-{DisplayText.CanRenderCache.MaxEntries + 8}";
        for (var i = 0; i <= DisplayText.CanRenderCache.MaxEntries + 8; i++)
            Assert.True(cache.CanRender(font.Object, $"text-{i}"));

        var probes = () => font.Invocations.Count(
            i => i.Method.Name == nameof(IFont.SupportsCharacter));
        var before = probes();

        // "text-0" was evicted by the overflow clear: it rescans its six
        // characters instead of hitting a stale memoized entry.
        Assert.True(cache.CanRender(font.Object, "text-0"));
        // The most recent text is still memoized: no rescan.
        Assert.True(cache.CanRender(font.Object, overflowText));
        Assert.Equal(before + "text-0".Length, probes());
    }

    // HPA-736 merge review: overlay panels share the stage's serif-pair
    // policy — each weight's fallback is itself a chain, so a partially
    // acquired serif pair still floors panel text instead of dropping to
    // the unchecked preferred face.

    [Fact]
    public void SelectPanelFont_WhenPreferredCovers_ShouldReturnPreferred()
    {
        var font = OrbitronLikeFont();
        var boldFont = MonoLikeFont();
        var fallback = CjkFont();

        Assert.Same(font.Object, DisplayText.SelectPanelFont(
            "plain ascii", font.Object, boldFont.Object, fallback.Object, null, bold: false));
    }

    [Fact]
    public void SelectPanelFont_WhenPlainCannotCover_ShouldPreferRegularSerif()
    {
        var font = OrbitronLikeFont();   // lacks U+00B7
        var fallback = CjkFont();
        var fallbackBold = CjkFont();

        Assert.Same(fallback.Object, DisplayText.SelectPanelFont(
            "A·B", font.Object, null, fallback.Object, fallbackBold.Object, bold: false));
    }

    [Fact]
    public void SelectPanelFont_WhenOnlyBoldSerifSurvives_ShouldFloorPlainText()
    {
        // The regular serif failed to acquire: plain text must not fall back
        // to the unchecked preferred face — the bold serif is the floor.
        var font = OrbitronLikeFont();
        var fallbackBold = CjkFont();

        Assert.Same(fallbackBold.Object, DisplayText.SelectPanelFont(
            "A·B", font.Object, null, null, fallbackBold.Object, bold: false));
    }

    [Fact]
    public void SelectPanelFont_WhenBoldCannotCover_ShouldPreferBoldSerif()
    {
        var font = OrbitronLikeFont();
        var boldFont = OrbitronLikeFont(); // also lacks U+00B7
        var fallback = CjkFont();
        var fallbackBold = CjkFont();

        Assert.Same(fallbackBold.Object, DisplayText.SelectPanelFont(
            "A·B", font.Object, boldFont.Object, fallback.Object, fallbackBold.Object, bold: true));
    }

    [Fact]
    public void SelectPanelFont_WhenOnlyRegularSerifSurvives_ShouldFloorBoldText()
    {
        var font = OrbitronLikeFont();
        var boldFont = OrbitronLikeFont();
        var fallback = CjkFont();

        Assert.Same(fallback.Object, DisplayText.SelectPanelFont(
            "A·B", font.Object, boldFont.Object, fallback.Object, null, bold: true));
    }

    [Fact]
    public void SelectPanelFont_WhenNoFallbacks_ShouldKeepPreferredUnchecked()
    {
        var font = OrbitronLikeFont();
        var boldFont = OrbitronLikeFont();

        // Headless/direct callers pass no serif pair: the role face is the
        // only option and keeps drawing, coverage notwithstanding.
        Assert.Same(font.Object, DisplayText.SelectPanelFont(
            "A·B", font.Object, null, null, null, bold: false));
        Assert.Same(boldFont.Object, DisplayText.SelectPanelFont(
            "A·B", font.Object, boldFont.Object, null, null, bold: true));
    }
}
