using Beck.Text.OpenType;

namespace Beck.Text;

/// <summary>
/// Exact text measurement over your own font files, in pure managed code: a built-in OpenType
/// reader and shaper applies the font's kerning (<c>GPOS</c>/<c>kern</c>) and substitutions
/// (<c>GSUB</c> ligatures and contextual alternates) the way a browser does, so cards size to the
/// real glyph advances instead of the embedded fallback table. No native dependencies.
/// Constructed from a <see cref="BeckFontSpec"/>; pass the same spec to
/// <see cref="SvgRenderOptions.Font"/> so the SVG asks for the measured font.
/// </summary>
/// <remarks>
/// Exact for scripts shaped by the default OpenType model (Latin, Greek, Cyrillic, CJK, …). Scripts
/// that need a complex shaper (Arabic, Indic, …) are measured approximately. Variable fonts are
/// measured at their default instance. Accepts <c>.ttf</c>, <c>.otf</c> and <c>.ttc</c> (first
/// face); WOFF/WOFF2 are not decoded. Thread-safe: one instance can serve concurrent renders.
/// </remarks>
public sealed class OpenTypeTextMeasurer : ITextMeasurer
{
    private readonly BeckFontSpec _spec;
    private readonly Dictionary<(bool Mono, int Weight), OpenTypeFont> _fonts = new();
    private readonly Dictionary<string, OpenTypeFont> _files = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public OpenTypeTextMeasurer(BeckFontSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        _spec = spec;
    }

    /// <summary>Exact, font-file-backed measurement — never an approximation, so
    /// <see cref="TextLengthGuard.FallbackOnly"/> suppresses the <c>textLength</c> guard under it.</summary>
    public bool IsApproximate => false;

    /// <inheritdoc />
    public TextMetrics Measure(string text, FontRole role) => Measure(text, FontRoles.Of(role));

    /// <inheritdoc />
    public TextMetrics Measure(string text, FontRole role, FontRoleSpec spec) => Measure(text, spec);

    /// <summary>The exact-measurement primitive: shape <paramref name="text"/> against
    /// <paramref name="spec"/> (the caller resolves role → spec, classic or style-remapped). Uppercase
    /// specs shape the transformed string, so a style that uppercases a role widens its measured box.</summary>
    public TextMetrics Measure(string text, FontRoleSpec spec)
    {
        var s = spec;
        var t = s.Uppercase ? text.ToUpperInvariant() : text;
        var f = Load(s.Mono, s.Weight);

        double width = 0;
        if (t.Length > 0)
        {
            width = f.MeasureAdvance(t) * s.SizePx / f.UnitsPerEm;
            // CSS letter-spacing adds a gap after every character (Chrome keeps the trailing gap).
            if (s.LetterSpacingEm != 0)
            {
                width += t.Length * s.LetterSpacingEm * s.SizePx;
            }
        }

        return new TextMetrics(width, f.Ascent * s.SizePx / f.UnitsPerEm, f.Descent * s.SizePx / f.UnitsPerEm);
    }

    private OpenTypeFont Load(bool mono, int weight)
    {
        lock (_gate)
        {
            var key = (mono, weight);
            if (_fonts.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var files = mono ? _spec.MonoFiles : _spec.Files;
            if (files is null || files.Count == 0)
            {
                throw new InvalidOperationException(
                    $"BeckFontSpec provides no {(mono ? "monospace " : "")}font files for weight {weight}.");
            }

            var path = files[NearestWeight(files.Keys, weight)];
            if (!_files.TryGetValue(path, out var font))
            {
                try
                {
                    font = OpenTypeFont.Load(path);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    throw new InvalidOperationException($"Could not load font file '{path}': {e.Message}", e);
                }

                _files[path] = font;
            }

            _fonts[key] = font;
            return font;
        }
    }

    private static int NearestWeight(IEnumerable<int> available, int want)
    {
        int best = -1, bestDistance = int.MaxValue;
        foreach (var w in available)
        {
            var d = Math.Abs(w - want);
            if (d < bestDistance) { bestDistance = d; best = w; }
        }
        return best;
    }
}
