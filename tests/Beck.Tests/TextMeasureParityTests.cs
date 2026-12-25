using System.Text.Json;
using Beck.Text;
using Xunit;

namespace Beck.Tests;

/// <summary>
/// Isolates text-measurement fidelity from the box model: the exact (managed OpenType) measurer's
/// advance width must match the browser's <c>getBoundingClientRect</c> width for
/// the same pinned fonts, per role. Golden = <c>Goldens/measure/text.json</c>,
/// captured via the font-pinned oracle page (tools/oracle/measure.html).
/// </summary>
public sealed class TextMeasureParityTests
{
    private sealed record Case(string Role, string Text, double Width);

    [Fact]
    public void ExactText_MatchesBrowser()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Goldens", "measure", "text.json");
        var cases = JsonSerializer.Deserialize<Case[]>(File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        var m = new OpenTypeTextMeasurer(TestFonts.Spec());
        var rows = cases.Select(c =>
        {
            var exact = m.Measure(c.Text, Enum.Parse<FontRole>(c.Role)).Width;
            return (c, exact, delta: exact - c.Width);
        }).ToList();

        var maxAbs = rows.Max(r => Math.Abs(r.delta));
        var mean = rows.Average(r => Math.Abs(r.delta));
        var worst = string.Join("\n", rows.OrderByDescending(r => Math.Abs(r.delta)).Take(15)
            .Select(r => $"  {r.c.Role,-16} \"{r.c.Text}\"  browser={r.c.Width,8:0.00}  exact={r.exact,8:0.00}  Δ={r.delta,+7:0.00}"));

        // OpenType shaping matches the browser's to ~0.02px (browser 1/64px rounding);
        // 0.1px catches real regressions with margin.
        Assert.True(maxAbs <= 0.1,
            $"Measured text width off by up to {maxAbs:0.00}px (mean {mean:0.00}px) across {rows.Count} cases. Worst:\n{worst}");
    }
}