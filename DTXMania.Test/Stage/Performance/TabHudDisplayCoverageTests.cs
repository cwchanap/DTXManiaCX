using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using TabHud = DTXMania.Game.Lib.UI.Layout.PerformanceUILayout.TabHud;

namespace DTXMania.Test.Stage.Performance;

/// <summary>
/// HPA-736: the Tab HUD title/artist keep their display/mono faces only when
/// the actual acquired font covers the whole string; a rejected candidate is
/// disposed and the CJK-capable serif takes over. Mocked coverage mirrors the
/// shipped cmaps: Orbitron bakes NBSP but not U+00B7, ShareTechMono bakes both,
/// NotoSerifJP covers Japanese.
/// </summary>
[Trait("Category", "Unit")]
public class TabHudDisplayCoverageTests
{
    private sealed record AcquiredFont(string Family, int Size, Mock<IFont> Font);

    private static (TabHudDisplay Hud, List<AcquiredFont> Fonts) CreateHud(
        string title, string artist, HashSet<(string Family, int Size)>? fallbackAssets = null)
    {
        var fonts = new List<AcquiredFont>();
        IFont CreateFont(string family, int size)
        {
            var font = new Mock<IFont>();
            font.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns<string>(s => new Vector2(s.Length * 5f, 10f));
            font.SetupGet(f => f.LineSpacing).Returns(10f);
            font.Setup(f => f.SupportsCharacter(It.IsAny<char>()))
                .Returns<char>(c => Supports(family, c));
            font.Setup(f => f.IsDefaultFontFallback)
                .Returns(fallbackAssets?.Contains((family, size)) == true);
            fonts.Add(new AcquiredFont(family, size, font));
            return font.Object;
        }

        var hud = new TabHudDisplay(null, title, artist, null, null, null, null,
            CreateFont, (_, _, _, _) => { }, (_, _, _, _, _) => { });
        return (hud, fonts);
    }

    private static bool Supports(string family, char c) => family switch
    {
        // Orbitron-like: printable ASCII + NBSP; no U+00B7, no CJK.
        TabHud.DisplayFontFamily => c == '\u00A0' || (c >= ' ' && c <= '~'),
        // ShareTechMono-like: ASCII + NBSP + U+00B7.
        TabHud.MonoFontFamily => c == '\u00A0' || c == '\u00B7' || (c >= ' ' && c <= '~'),
        // NotoSerifJP-like: full coverage incl. Japanese.
        _ => true,
    };

    private static AcquiredFont SingleFont(List<AcquiredFont> fonts, string family, int size) =>
        Assert.Single(fonts, f => f.Family == family && f.Size == size);

    private static void VerifyDrawn(AcquiredFont font, string text, Times times) =>
        font.Font.Verify(f => f.DrawString(
            It.IsAny<SpriteBatch>(), text, It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), times);

    [Fact]
    public void TitleWithMiddleDot_ShouldUseSerifAndReleaseRejectedDisplayCandidate()
    {
        var (hud, fonts) = CreateHud("A·B", "Artist");
        Assert.True(hud.IsReady);

        var orbitronTitle = SingleFont(fonts, TabHud.DisplayFontFamily, TabHud.TitleFontSizePt);
        var serifTitle = SingleFont(fonts, TabHud.SerifFontFamily, TabHud.SerifTitleFontSizePt);

        hud.Draw(null, new PerformanceFrameState(), hideCombo: true);

        // The rejected Orbitron candidate was disposed at acquisition and never drew.
        orbitronTitle.Font.Verify(f => f.Dispose(), Times.Once);
        VerifyDrawn(orbitronTitle, "A·B", Times.Never());
        VerifyDrawn(serifTitle, "A·B", Times.Once());
        hud.Dispose();
    }

    [Fact]
    public void TitleWithNbsp_ShouldKeepDisplayFace()
    {
        var (hud, fonts) = CreateHud("A\u00A0B", "Artist");
        Assert.True(hud.IsReady);

        var orbitronTitle = SingleFont(fonts, TabHud.DisplayFontFamily, TabHud.TitleFontSizePt);

        // No serif title was acquired: the display candidate covered the string.
        Assert.DoesNotContain(fonts, f => f.Family == TabHud.SerifFontFamily && f.Size == TabHud.SerifTitleFontSizePt);

        hud.Draw(null, new PerformanceFrameState(), hideCombo: true);

        orbitronTitle.Font.Verify(f => f.Dispose(), Times.Never());
        VerifyDrawn(orbitronTitle, "A\u00A0B", Times.Once());
        hud.Dispose();
    }

    [Fact]
    public void TitleWithJapanese_ShouldUseSerif()
    {
        var (hud, fonts) = CreateHud("星空のオルゴール", "Artist");
        Assert.True(hud.IsReady);

        var orbitronTitle = SingleFont(fonts, TabHud.DisplayFontFamily, TabHud.TitleFontSizePt);
        var serifTitle = SingleFont(fonts, TabHud.SerifFontFamily, TabHud.SerifTitleFontSizePt);

        hud.Draw(null, new PerformanceFrameState(), hideCombo: true);

        orbitronTitle.Font.Verify(f => f.Dispose(), Times.Once);
        VerifyDrawn(orbitronTitle, "星空のオルゴール", Times.Never());
        VerifyDrawn(serifTitle, "星空のオルゴール", Times.Once());
        hud.Dispose();
    }

    [Fact]
    public void ArtistWithMiddleDot_ShouldKeepMonoFace()
    {
        // ShareTechMono bakes U+00B7, so the artist keeps the mono face even
        // though the Orbitron title face could not render the same string.
        var (hud, fonts) = CreateHud("Title", "A·B");
        Assert.True(hud.IsReady);

        // Orbitron title candidate kept (ASCII title) — no serif title acquired.
        Assert.DoesNotContain(fonts, f => f.Family == TabHud.SerifFontFamily && f.Size == TabHud.SerifTitleFontSizePt);
        // No serif artist acquired either: the mono face covered '·'.
        Assert.DoesNotContain(fonts, f => f.Family == TabHud.SerifFontFamily && f.Size == TabHud.SerifSmallFontSizePt);

        hud.Draw(null, new PerformanceFrameState(), hideCombo: true);

        // Exactly one of the two ShareTechMono-14 roles (_monoFont plus the
        // artist candidate) drew the artist string — the kept candidate.
        var monoFonts = fonts.Where(f => f.Family == TabHud.MonoFontFamily && f.Size == TabHud.MonoFontSizePt).ToList();
        Assert.Equal(2, monoFonts.Count);
        var artistDraws = monoFonts.Sum(f => f.Font.Invocations.Count(i =>
            i.Method.Name == nameof(IFont.DrawString)
            && i.Arguments.Count > 1 && i.Arguments[1] as string == "A·B"));
        Assert.Equal(1, artistDraws);
        hud.Dispose();
    }

    [Theory]
    // "Title" is covered by the Orbitron mock, so only the fallback flag can
    // reject it; "星空" mirrors the reported missing-Orbitron-24 scenario
    // where the 14pt default wrap covered Japanese and was wrongly kept.
    [InlineData("Title")]
    [InlineData("星空")]
    public void TitleFaceResolvingToDefaultAsset_ShouldUseRequestedSerif(string title)
    {
        var (hud, fonts) = CreateHud(title, "Artist",
            fallbackAssets: new HashSet<(string, int)> { (TabHud.DisplayFontFamily, TabHud.TitleFontSizePt) });
        Assert.True(hud.IsReady);

        var orbitronTitle = SingleFont(fonts, TabHud.DisplayFontFamily, TabHud.TitleFontSizePt);
        var serifTitle = SingleFont(fonts, TabHud.SerifFontFamily, TabHud.SerifTitleFontSizePt);

        hud.Draw(null, new PerformanceFrameState(), hideCombo: true);

        // The default-asset substitution is not the requested face: released
        // at acquisition and never drawn, even when its coverage would pass.
        orbitronTitle.Font.Verify(f => f.Dispose(), Times.Once);
        VerifyDrawn(orbitronTitle, title, Times.Never());
        VerifyDrawn(serifTitle, title, Times.Once());
        hud.Dispose();
    }

    [Fact]
    public void ArtistWithJapanese_ShouldUseSerifAndReleaseRejectedMonoCandidate()
    {
        var (hud, fonts) = CreateHud("Title", "星空");
        Assert.True(hud.IsReady);

        var monoArtist = fonts.Last(f => f.Family == TabHud.MonoFontFamily && f.Size == TabHud.MonoFontSizePt);
        var serifArtist = SingleFont(fonts, TabHud.SerifFontFamily, TabHud.SerifSmallFontSizePt);

        hud.Draw(null, new PerformanceFrameState(), hideCombo: true);

        // The second ShareTechMono-14 acquisition is the artist candidate; the
        // first is _monoFont. Only the candidate was rejected and disposed.
        var monoFont = fonts.First(f => f.Family == TabHud.MonoFontFamily && f.Size == TabHud.MonoFontSizePt);
        monoFont.Font.Verify(f => f.Dispose(), Times.Never());
        monoArtist.Font.Verify(f => f.Dispose(), Times.Once());
        VerifyDrawn(monoArtist, "星空", Times.Never());
        VerifyDrawn(serifArtist, "星空", Times.Once());
        hud.Dispose();
    }
}
