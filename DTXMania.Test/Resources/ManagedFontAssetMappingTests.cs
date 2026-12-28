using System.Linq;
using System.Xml.Linq;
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

        // The Neon faces (HPA-1107, DTXCX-97, DTXCX-92, DTXCX-89): family, source file, baked point sizes.
        private static readonly (string Family, string FontFile, int[] Sizes)[] NeonFaces =
        {
            ("PermanentMarker", "PermanentMarker-Regular.ttf", new[] { 23, 37, 62 }),
            ("Kanit-Medium", "Kanit-Medium.ttf", new[] { 13, 19 }),
            ("Kanit-Bold", "Kanit-Bold.ttf", new[] { 11, 13, 15, 18 }),
            ("Kanit-Black", "Kanit-Black.ttf", new[] { 12, 17, 19, 22, 26 }),
            ("Oxanium", "Oxanium-ExtraBold.ttf", new[] { 12, 14, 15, 17, 18, 23, 26, 31, 32, 33, 38, 47, 63 }),
            ("SairaCondensed", "SairaCondensed-Bold.ttf", new[] { 10, 11, 13, 14, 15, 20 }),
            ("Tomorrow", "Tomorrow-Bold.ttf", new[] { 11, 12, 13, 14, 16, 17, 38 }),
            ("KaushanScript", "KaushanScript-Regular.ttf", new[] { 42 })
        };

        public static System.Collections.Generic.IEnumerable<object[]> NeonBakeCases =>
            from face in NeonFaces
            from size in face.Sizes
            select new object[] { face.Family, face.FontFile, size };

        /// <summary>
        /// Tomorrow 14 writes the player's name; the other sizes write numbers only, 13 the
        /// scroll speed with its multiplication sign.
        /// </summary>
        [Theory]
        [InlineData(11)]
        [InlineData(12)]
        [InlineData(13, ":\u00D7")]
        [InlineData(16)]
        [InlineData(17)]
        [InlineData(38)]
        public void TomorrowNumberBake_ShouldHoldOnlyDigitsAndNumberSigns(int size, string extra = "")
        {
            var regions = ReadRegions($"Tomorrow-{size}.spritefont");
            var declared = regions
                .SelectMany(region => Enumerable.Range(region.Start, region.End - region.Start + 1))
                .ToList();

            Assert.Equal(" %*+,-./0123456789" + extra, new string(declared.Select(c => (char)c).ToArray()));
        }

        [Theory]
        [MemberData(nameof(NeonBakeCases))]
        public void NeonBake_ShouldBePickedByFamilyAndSizeAndBuiltFromItsFace(
            string family, string fontFile, int size)
        {
            var dir = DTXMania.Test.TestData.RepoPaths.GameContentDir;
            var spriteFont = $"{family}-{size}.spritefont";
            var xml = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, spriteFont));
            var mgcb = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "Content.mgcb"))
                .Replace("\r\n", "\n");

            var (asset, _, resolvedSize) = ManagedFont.GetBestSpriteFontAssetName(family, size, FontStyle.Regular);

            Assert.Equal($"{family}-{size}", asset);
            Assert.Equal(size, resolvedSize);
            Assert.Contains($"<FontName>{fontFile}</FontName>", xml);
            Assert.Contains($"<Size>{size}</Size>", xml);
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(dir, fontFile)));

            // Small captions stay sharp uncompressed (spec section 6).
            var format = size <= 14 ? "Color" : "Compressed";
            var entry = mgcb.Split("#begin ").Single(block => block.StartsWith(spriteFont + "\n"));
            Assert.Contains($"/processorParam:TextureFormat={format}\n", entry);
            Assert.Contains($"/build:{spriteFont}", entry);
        }

        /// <summary>
        /// A display face declares only what its cmap holds, so an uncovered
        /// character is detected and the whole string falls back.
        /// </summary>
        [Theory]
        [MemberData(nameof(NeonBakeCases))]
        public void NeonSpriteFont_ShouldDrawWhatItDeclaresAndReportTheRestUncovered(string family, string fontFile, int size)
        {
            var asset = $"{family}-{size}";
            var xnb = System.IO.Path.Combine(System.AppContext.BaseDirectory, "Content", asset + ".xnb");
            using var font = new ManagedFont(
                DTXMania.Test.Helpers.SpriteFontXnb.ReadSpriteFont(xnb), fontFile, size);

            foreach (var (start, end) in ReadRegions(asset + ".spritefont"))
            {
                for (var codepoint = start; codepoint <= end; codepoint++)
                {
                    Assert.True(font.SupportsCharacter((char)codepoint),
                        $"{asset} declares U+{codepoint:X4} but does not draw it");
                }
            }

            Assert.False(font.SupportsCharacter('\u3042'));
            Assert.False(font.SupportsCharacter('\u4E00'));
            Assert.False(font.SupportsCharacter('\u266A'));
        }

        [Fact]
        public void NeonSpriteFontSizes_ShouldShareTheirFacesRegions()
        {
            foreach (var face in NeonFaces)
            {
                var first = ReadRegions($"{face.Family}-{face.Sizes[0]}.spritefont");

                // Tomorrow 13 and 14 hold more than the other number bakes.
                foreach (var size in face.Sizes.Where(size => face.Family != "Tomorrow" || size is not (13 or 14)))
                    Assert.Equal(first, ReadRegions($"{face.Family}-{size}.spritefont"));
            }
        }

        // The CJK-capable faces (song titles, artists and the serif fallback
        // behind every display face). They share one set of glyph regions.
        private static readonly string[] CjkSpriteFonts =
        {
            "NotoSerifJP.spritefont", "NotoSerifJP-24.spritefont", "NotoSerifJP-48.spritefont",
            "NotoSerifJP-Bold.spritefont",
            "BIZUDPGothic.spritefont", "BIZUDPGothic-24.spritefont", "BIZUDPGothic-48.spritefont"
        };

        public static System.Collections.Generic.IEnumerable<object[]> CjkSpriteFontCases =>
            CjkSpriteFonts.Select(spriteFont => new object[] { spriteFont });

        private static System.Collections.Generic.List<(int Start, int End)> ReadRegions(string spriteFont)
        {
            var dir = DTXMania.Test.TestData.RepoPaths.GameContentDir;
            // PreserveWhitespace keeps the '&#32;' space Start: the default
            // load drops whitespace-only text nodes and would lose it.
            return XDocument.Load(System.IO.Path.Combine(dir, spriteFont), LoadOptions.PreserveWhitespace)
                .Descendants("CharacterRegion")
                .Select(region => (
                    Start: (int)region.Element("Start")!.Value[0],
                    End: (int)region.Element("End")!.Value[0]))
                .ToList();
        }

        /// <summary>
        /// Every CJK face bake carries the Latin-1/punctuation ranges (HPA-736)
        /// and the symbol and script blocks real song titles use (Greek α,
        /// ♪ ☆ ♡, Ⅰ, arrows, ∫, the ideographic space), so titles draw their
        /// real glyphs instead of substituting '*'. Regions are parsed from
        /// the XML so decimal and hex entities both count.
        /// </summary>
        [Theory]
        [MemberData(nameof(CjkSpriteFontCases))]
        public void CjkSpriteFont_ShouldBakeSymbolAndScriptRanges(string spriteFont)
        {
            var regions = ReadRegions(spriteFont);

            bool Covers(int codepoint) =>
                regions.Any(region => codepoint >= region.Start && codepoint <= region.End);

            foreach (var codepoint in new[]
            {
                0x00A0, 0x00B7, 0x00E9,   // NBSP, middle dot, e-acute
                0x014D,                   // o-macron (romanized Japanese)
                0x2013, 0x2014,           // en/em dash
                0x2018, 0x2019, 0x201A,   // single quotes
                0x201C, 0x201D, 0x201E,   // double quotes
                0x2020, 0x2021, 0x2022,   // dagger, double dagger, bullet
                0x2026, 0x203B,           // ellipsis, reference mark
                0x03B1, 0x0414,           // Greek alpha, Cyrillic De
                0x2160, 0x2193, 0x222B,   // roman numeral one, down arrow, integral
                0x2460,                   // circled digit one
                0x2605, 0x2606,           // black star (bookmark marker), white star
                0x2661, 0x266A,           // white heart, eighth note
                0x3000,                   // ideographic space
                0x3042,                   // hiragana
                0x4E00                    // kanji
            })
            {
                Assert.True(Covers(codepoint), $"{spriteFont} does not bake U+{codepoint:X4}");
            }
        }

        [Fact]
        public void CjkSpriteFonts_ShouldShareIdenticalGlyphRegions()
        {
            // The bakes differ only in face, <Size> and <Style>; a range added
            // to one but not the others would make coverage depend on which
            // asset a size or family snaps to.
            var regionSets = CjkSpriteFonts.Select(ReadRegions).ToList();

            for (var i = 1; i < regionSets.Count; i++)
                Assert.True(regionSets[0].SequenceEqual(regionSets[i]),
                    $"{CjkSpriteFonts[i]} glyph regions differ from {CjkSpriteFonts[0]}");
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
        [InlineData("PermanentMarker", "PermanentMarker")]
        [InlineData("Kanit-Medium", "Kanit-Medium")]
        [InlineData("Kanit-Bold", "Kanit-Bold")]
        [InlineData("kanit-black", "Kanit-Black")]
        [InlineData("Oxanium", "Oxanium")]
        [InlineData("fonts/SairaCondensed.ttf", "SairaCondensed")]
        [InlineData("tomorrow", "Tomorrow")]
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
