using DTXMania.Game.Lib.Resources;
using Xunit;

namespace DTXMania.Test.Resources
{
    /// <summary>
    /// SpriteFont asset selection: requested (family, size, style) snaps to the
    /// nearest baked asset. NotoSerifJP is the CJK-capable default family
    /// (14/24/48px, Bold only at 14); Orbitron is a Latin display family
    /// (14/18/24/32/40px, no Bold) used by skins for numeric and display text.
    /// </summary>
    [Trait("Category", "Unit")]
    public class ManagedFontAssetMappingTests
    {
        [Theory]
        [InlineData("BIZUDPGothic", 14, "BIZUDPGothic")]
        [InlineData("BIZUDPGothic", 16, "BIZUDPGothic")]
        [InlineData("BIZUDPGothic.ttf", 20, "BIZUDPGothic-24")]
        [InlineData("BIZUDPGothic", 30, "BIZUDPGothic-24")]
        [InlineData("BIZUDPGothic", 40, "BIZUDPGothic-48")]
        public void GetBestSpriteFontAssetName_BizUdpGothic_ShouldSnapLikeNotoSerif(
            string fontPath, int size, string expectedAsset)
        {
            var (asset, _, resolvedSize) = ManagedFont.GetBestSpriteFontAssetName(fontPath, size, FontStyle.Regular);

            Assert.Equal(expectedAsset, asset);
            Assert.Equal(ManagedFont.GetBestSpriteFontAssetName("NotoSerifJP", size, FontStyle.Regular).resolvedSize, resolvedSize);
        }

        [Fact]
        public void TransitionNxArtistRequest_ShouldPickTheLargerAtlasThanTheRegularArtist()
        {
            var regular = ManagedFont.GetBestSpriteFontAssetName("BIZUDPGothic",
                DTXMania.Game.Lib.UI.Layout.SongTransitionUILayout.Artist.FontSize, FontStyle.Regular).assetName;
            var nx = ManagedFont.GetBestSpriteFontAssetName("BIZUDPGothic",
                DTXMania.Game.Lib.UI.Layout.SongTransitionUILayout.Artist.NxFontRequestSize, FontStyle.Regular).assetName;

            Assert.Equal("BIZUDPGothic-24", regular);
            Assert.Equal("BIZUDPGothic-48", nx);
        }

        [Fact]
        public void GetBestSpriteFontAssetName_BizUdpGothicBold_ShouldFallBackToRegular()
        {
            var (asset, style, _) = ManagedFont.GetBestSpriteFontAssetName("BIZUDPGothic", 14, FontStyle.Bold);

            Assert.Equal("BIZUDPGothic", asset);
            Assert.Equal(FontStyle.Regular, style);
        }

        [Theory]
        [InlineData("BIZUDPGothic.spritefont", "BIZUDPGothic.ttf", 14)]
        [InlineData("BIZUDPGothic-24.spritefont", "BIZUDPGothic.ttf", 24)]
        [InlineData("BIZUDPGothic-48.spritefont", "BIZUDPGothic.ttf", 48)]
        public void BizUdpGothicSpriteFont_ShouldBakeTheBundledFontAtItsSize(string spriteFont, string fontFile, int size)
        {
            var dir = DTXMania.Test.TestData.RepoPaths.GameContentDir;
            var xml = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, spriteFont));

            Assert.Contains($"<FontName>{fontFile}</FontName>", xml);
            Assert.Contains($"<Size>{size}</Size>", xml);
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(dir, fontFile)));
            Assert.Contains($"/build:{spriteFont}",
                System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "Content.mgcb")));
        }

        [Theory]
        [InlineData("NotoSerifJP", 14, "NotoSerifJP")]
        [InlineData("NotoSerifJP", 16, "NotoSerifJP")]
        [InlineData("NotoSerifJP", 20, "NotoSerifJP-24")]
        [InlineData("NotoSerifJP", 48, "NotoSerifJP-48")]
        [InlineData("Arial", 14, "NotoSerifJP")]
        public void GetBestSpriteFontAssetName_DefaultFamily_ShouldSnapToNotoSerif(
            string fontPath, int size, string expectedAsset)
        {
            var (asset, style, _) = ManagedFont.GetBestSpriteFontAssetName(fontPath, size, FontStyle.Regular);

            Assert.Equal(expectedAsset, asset);
            Assert.Equal(FontStyle.Regular, style);
        }

        [Theory]
        [InlineData(10, "Orbitron-10")]
        [InlineData(11, "Orbitron-10")]
        [InlineData(13, "Orbitron-14")]
        [InlineData(14, "Orbitron-14")]
        [InlineData(16, "Orbitron-14")]
        [InlineData(18, "Orbitron-18")]
        [InlineData(24, "Orbitron-24")]
        [InlineData(30, "Orbitron-32")]
        [InlineData(32, "Orbitron-32")]
        [InlineData(40, "Orbitron-40")]
        [InlineData(50, "Orbitron-40")]
        public void GetBestSpriteFontAssetName_OrbitronFamily_ShouldSnapToOrbitron(
            int size, string expectedAsset)
        {
            var (asset, style, _) = ManagedFont.GetBestSpriteFontAssetName("Orbitron", size, FontStyle.Regular);

            Assert.Equal(expectedAsset, asset);
            Assert.Equal(FontStyle.Regular, style);
        }

        [Theory]
        [InlineData(11, "ShareTechMono-11")]
        [InlineData(12, "ShareTechMono-11")]
        [InlineData(13, "ShareTechMono-14")]
        [InlineData(14, "ShareTechMono-14")]
        // A tie snaps to the smaller asset, as it does for Orbitron.
        [InlineData(16, "ShareTechMono-14")]
        [InlineData(17, "ShareTechMono-18")]
        [InlineData(18, "ShareTechMono-18")]
        [InlineData(30, "ShareTechMono-18")]
        public void GetBestSpriteFontAssetName_ShareTechMonoFamily_ShouldSnapToShareTechMono(
            int size, string expectedAsset)
        {
            var (asset, style, _) = ManagedFont.GetBestSpriteFontAssetName("ShareTechMono", size, FontStyle.Regular);

            Assert.Equal(expectedAsset, asset);
            Assert.Equal(FontStyle.Regular, style);
        }

        /// <summary>
        /// The notation font family (HPA-409) ships a single pinned 60pt asset
        /// (60pt ≈ 20px/staff-space, HPA-410 Task 0), so every requested size
        /// resolves to it regardless of the size asked for.
        /// </summary>
        [Theory]
        [InlineData(40, "Bravura-Notation")]
        [InlineData(18, "Bravura-Notation")]
        [InlineData(56, "Bravura-Notation")]
        public void GetBestSpriteFontAssetName_BravuraNotationFamily_ShouldSnapToSingleNotationAsset(
            int size, string expectedAsset)
        {
            var (asset, style, resolvedSize) = ManagedFont.GetBestSpriteFontAssetName("Bravura-Notation", size, FontStyle.Regular);

            Assert.Equal(expectedAsset, asset);
            Assert.Equal(FontStyle.Regular, style);
            // The single 60pt asset reports its own baked size regardless of request.
            Assert.Equal(60, resolvedSize);
        }

        [Fact]
        public void GetBestSpriteFontAssetName_BravuraNotationFamily_ShouldBeCaseInsensitive()
        {
            var (asset, _, _) = ManagedFont.GetBestSpriteFontAssetName("bravura-notation", 40, FontStyle.Regular);

            Assert.Equal("Bravura-Notation", asset);
        }

        [Fact]
        public void GetBestSpriteFontAssetName_ShareTechMonoFamily_ShouldIgnoreBoldRequest()
        {
            // The mono telemetry face ships Regular only.
            var (asset, style, _) = ManagedFont.GetBestSpriteFontAssetName("ShareTechMono", 14, FontStyle.Bold);

            Assert.Equal("ShareTechMono-14", asset);
            Assert.Equal(FontStyle.Regular, style);
        }

        [Fact]
        public void GetBestSpriteFontAssetName_ShareTechMonoFamily_ShouldBeCaseInsensitive()
        {
            var (asset, _, _) = ManagedFont.GetBestSpriteFontAssetName("sharetechmono", 14, FontStyle.Regular);

            Assert.Equal("ShareTechMono-14", asset);
        }

        [Fact]
        public void GetBestSpriteFontAssetName_OrbitronFamily_ShouldBeCaseInsensitive()
        {
            var (asset, _, _) = ManagedFont.GetBestSpriteFontAssetName("orbitron", 18, FontStyle.Regular);

            Assert.Equal("Orbitron-18", asset);
        }

        [Theory]
        [InlineData("Orbitron.ttf", 18, "Orbitron-18")]
        [InlineData("fonts/Orbitron.ttf", 24, "Orbitron-24")]
        [InlineData("ShareTechMono.ttf", 14, "ShareTechMono-14")]
        [InlineData("path/to/ShareTechMono.otf", 18, "ShareTechMono-18")]
        public void GetBestSpriteFontAssetName_PathFormRequest_ShouldResolveFamily(
            string fontPath, int size, string expectedAsset)
        {
            var (asset, style, _) = ManagedFont.GetBestSpriteFontAssetName(fontPath, size, FontStyle.Regular);

            Assert.Equal(expectedAsset, asset);
            Assert.Equal(FontStyle.Regular, style);
        }

        [Fact]
        public void GetBestSpriteFontAssetName_OrbitronBold_ShouldFallBackToRegular()
        {
            // Orbitron has no baked Bold variant; requests resolve to the
            // nearest Regular asset with the style downgraded.
            var (asset, style, _) = ManagedFont.GetBestSpriteFontAssetName("Orbitron", 18, FontStyle.Bold);

            Assert.Equal("Orbitron-18", asset);
            Assert.Equal(FontStyle.Regular, style);
        }

        [Fact]
        public void GetBestSpriteFontAssetName_NotoSerifBold14_ShouldKeepBoldVariant()
        {
            var (asset, style, _) = ManagedFont.GetBestSpriteFontAssetName("NotoSerifJP", 14, FontStyle.Bold);

            Assert.Equal("NotoSerifJP-Bold", asset);
            Assert.Equal(FontStyle.Bold, style);
        }

        [Fact]
        public void GetBestSpriteFontAssetName_NotoSerifBold24_ShouldPreferRightSizedRegular()
        {
            var (asset, style, _) = ManagedFont.GetBestSpriteFontAssetName("NotoSerifJP", 24, FontStyle.Bold);

            Assert.Equal("NotoSerifJP-24", asset);
            Assert.Equal(FontStyle.Regular, style);
        }

        // HPA-736 fix: the canonical baked family a request resolves to —
        // shipped families keep their name, every unrecognized path silently
        // substitutes NotoSerifJP. Role loaders compare this against the
        // requested family to reject substituted faces.

        [Theory]
        [InlineData("ShareTechMono", "ShareTechMono")]
        [InlineData("sharetechmono", "ShareTechMono")]
        [InlineData("Orbitron", "Orbitron")]
        [InlineData("orbitron", "Orbitron")]
        [InlineData("BIZUDPGothic", "BIZUDPGothic")]
        [InlineData("bizudpgothic", "BIZUDPGothic")]
        [InlineData("Bravura-Notation", "Bravura-Notation")]
        [InlineData("NotoSerifJP", "NotoSerifJP")]
        [InlineData("fonts/ShareTechMono.ttf", "ShareTechMono")]
        [InlineData("fonts\\ShareTechMono.ttf", "ShareTechMono")]
        [InlineData("fonts\\ShareTechMono", "ShareTechMono")]
        [InlineData("path/to/Orbitron.otf", "Orbitron")]
        [InlineData("path\\to\\Orbitron.otf", "Orbitron")]
        [InlineData("fonts/BIZUDPGothic.ttf", "BIZUDPGothic")]
        [InlineData("fonts\\BIZUDPGothic.ttf", "BIZUDPGothic")]
        // Unknown families — including path-form and empty requests — take
        // the silent NotoSerifJP substitution.
        [InlineData("Arial", "NotoSerifJP")]
        [InlineData("MissingFamily", "NotoSerifJP")]
        [InlineData("fonts/MissingFamily.ttf", "NotoSerifJP")]
        [InlineData("", "NotoSerifJP")]
        public void ResolveBakedFontFamily_ShouldReturnCanonicalFamily(
            string fontPath, string expectedFamily)
        {
            Assert.Equal(expectedFamily, ManagedFont.ResolveBakedFontFamily(fontPath));
        }
    }
}
