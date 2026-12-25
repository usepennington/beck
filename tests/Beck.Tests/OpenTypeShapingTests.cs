using System.Text.Json;
using Beck.Text.OpenType;
using Xunit;

namespace Beck.Tests;

/// <summary>
/// Gates the managed OpenType shaper (<see cref="OpenTypeFont"/>) against a frozen reference:
/// <c>Goldens/measure/shaping.json</c> holds the shaped advance HarfBuzz produced (and the line
/// metrics SkiaSharp reported) for every string in a corpus, for every font file committed to the
/// repo — Inter and IBM Plex (TrueType), Archivo, Source Serif 4 (OTF/CFF) and variable Shantell
/// Sans. It was captured from the native stack immediately before <c>Beck.Skia</c> was retired, when
/// the managed shaper also matched HarfBuzz glyph-for-glyph over ~77k generated strings per font.
/// Advances are integers in font units, so the comparison is exact — no tolerance.
/// </summary>
public sealed class OpenTypeShapingTests
{
    private sealed record FontGolden(int UnitsPerEm, double Ascent, double Descent, long[] Advances);

    private sealed record Golden(string[] Corpus, Dictionary<string, FontGolden> Fonts);

    private static readonly Golden _golden = JsonSerializer.Deserialize<Golden>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Goldens", "measure", "shaping.json")),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    private static string FontPath(string file) =>
        Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "fonts"), file, SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).First();

    public static TheoryData<string> FontFiles() => [.. _golden.Fonts.Keys];

    [Theory]
    [MemberData(nameof(FontFiles))]
    public void ShapedAdvances_MatchHarfBuzz(string file)
    {
        var golden = _golden.Fonts[file];
        var font = OpenTypeFont.Load(FontPath(file));

        var wrong = new List<string>();
        for (var i = 0; i < _golden.Corpus.Length; i++)
        {
            var actual = font.MeasureAdvance(_golden.Corpus[i]);
            if (actual != golden.Advances[i])
            {
                wrong.Add($"  \"{_golden.Corpus[i]}\"  harfbuzz={golden.Advances[i]}  managed={actual}");
            }
        }

        Assert.True(wrong.Count == 0,
            $"{file}: {wrong.Count}/{_golden.Corpus.Length} advances differ from HarfBuzz:\n{string.Join("\n", wrong.Take(20))}");
    }

    [Theory]
    [MemberData(nameof(FontFiles))]
    public void LineMetrics_MatchSkia(string file)
    {
        var golden = _golden.Fonts[file];
        var font = OpenTypeFont.Load(FontPath(file));

        Assert.Equal(golden.UnitsPerEm, font.UnitsPerEm);
        Assert.Equal(golden.Ascent, font.Ascent, 3);
        Assert.Equal(golden.Descent, font.Descent, 3);
    }

    [Fact]
    public void Shape_AppliesLigaturesAndKerning()
    {
        // Sanity that the golden is exercising real shaping, not just summed hmtx advances.
        var serif = OpenTypeFont.Load(FontPath("SourceSerif4-Regular.otf"));
        Assert.True(serif.Shape("fi").Count == 1, "fi should form a ligature in Source Serif 4");

        var inter = OpenTypeFont.Load(FontPath("Inter-Regular.ttf"));
        Assert.True(inter.MeasureAdvance("AV") < inter.MeasureAdvance("A") + inter.MeasureAdvance("V"),
            "AV should kern tighter than its parts");
    }

    [Fact]
    public void EmptyAndUnmappedText_DoNotThrow()
    {
        var font = OpenTypeFont.Load(FontPath("Inter-Regular.ttf"));
        Assert.Equal(0, font.MeasureAdvance(""));
        Assert.True(font.MeasureAdvance("\uD83D\uDE00\u65E5") > 0); // .notdef advances
        Assert.False(font.HasGlyph(0x65E5));
        Assert.True(font.HasGlyph('A'));
    }

    [Fact]
    public void NotAFont_ThrowsInvalidData()
    {
        Assert.Throws<InvalidDataException>(() => new OpenTypeFont(new byte[64]));
        Assert.Throws<InvalidDataException>(() => new OpenTypeFont("wOF2-not-supported-here"u8.ToArray()));
    }
}
