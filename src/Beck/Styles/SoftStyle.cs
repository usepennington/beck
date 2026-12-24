namespace Beck.Styles;

/// <summary>
/// The <c>soft</c> built-in style (Beck 2027 "soft depth" set): borderless cards on a tinted ground.
/// Depth comes from a two-layer neutral drop-shadow rather than a stroke
/// (<see cref="StyleGeometry.NodeStroke"/> <c>= 0</c>), groups are a quiet strokeless wash
/// (the opt-in <c>--beck-group-fill</c> token) with their label set inside the box
/// (<see cref="StyleGeometry.GroupLabelInset"/>), async edges are round-capped dots, and an arrival
/// ripples a soft ring off the card. Derived from <see cref="BeckStyle.Classic"/> with a <c>with</c>
/// expression, so every feature stays available — only tokens, geometry, and strokes change.
/// </summary>
/// <remarks>
/// <para><b>The ground is painted.</b> Borderless white cards need something to sit on, so soft is
/// the one style that fills the diagram's own box (<see cref="StyleGeometry.SurfaceBackground"/>)
/// with <c>--beck-surface</c> — a step darker than the card surface in light, near-black in dark,
/// where cards separate by lightness first and shadow second.</para>
/// <para><b>Dashed-outline variants keep their outline.</b> External and ghost nodes are defined by
/// a dashed border, so <see cref="StyleGeometry.OutlineStroke"/> gives them one even though ordinary
/// cards have none.</para>
/// <para><b>Status colours are text-grade.</b> The success/warn/danger/info fallbacks are the deep
/// (light) / pale (dark) ends of their ramps, so pill text clears 4.5:1 on its own tint. Every entry
/// keeps the <c>var(--color-*, literal)</c> indirection, so a host palette still wins.</para>
/// </remarks>
public static class SoftStyle
{
    public static readonly BeckStyle Instance = Build();

    private static BeckStyle Build()
    {
        var c = BeckStyle.Classic;

        var light = new StyleTokens([
            ("--beck-surface", "var(--color-base-100, #f3f4f6)"),
            ("--beck-node-bg", "var(--color-base-50, #ffffff)"),
            ("--beck-node-border", "var(--color-base-300, #cbd0d9)"),
            ("--beck-node-shadow", "0 1px 2px rgb(16 24 40 / 0.06), 0 8px 24px rgb(16 24 40 / 0.08)"),
            ("--beck-text", "var(--color-base-900, #141821)"),
            ("--beck-text-muted", "var(--color-base-500, #5b6472)"),
            ("--beck-text-faint", "var(--color-base-400, #9aa3b2)"),
            ("--beck-primary", "var(--color-primary-600, #3b5bdb)"),
            ("--beck-success", "var(--color-emerald-700, #1e6b34)"),
            ("--beck-warn", "var(--color-amber-800, #7a4b00)"),
            ("--beck-danger", "var(--color-red-700, #b42318)"),
            ("--beck-info", "var(--color-violet-700, #6741d9)"),
            ("--beck-neutral", "var(--color-base-400, #9aa3b2)"),
            ("--beck-group-border", $"color-mix(in srgb, var(--beck-neutral) {P(c.Mix.GroupBorder)}%, transparent)"),
            ("--beck-group-label", "var(--beck-text-muted)"),
            ("--beck-edge", "var(--color-base-400, #9aa3b2)"),
            ("--beck-packet", "var(--beck-primary)"),
            // Icon chips tint the card surface itself (Mix.IconChip below), in both themes.
            ("--beck-icon-bg", "var(--beck-node-bg)"),
            ("--beck-accent", "var(--beck-primary)"),
            // The group wash: 4% of the ink over the ground — darkens in light, lightens in dark.
            (StyleTokens.GroupFill, "color-mix(in srgb, var(--beck-text) 4%, transparent)"),
        ]);

        // Dark table: the ground drops to near-black and cards lift by lightness; the accent and
        // status ramps move to their pale ends so the packet, ripple, and pill text keep their weight.
        var dark = new StyleTokens([
            ("--beck-surface", "var(--color-base-950, #0f1115)"),
            ("--beck-node-bg", "var(--color-base-900, #1b1e26)"),
            ("--beck-node-border", "var(--color-base-700, #343946)"),
            ("--beck-node-shadow", "0 1px 2px rgb(0 0 0 / 0.4), 0 8px 24px rgb(0 0 0 / 0.45)"),
            ("--beck-text", "var(--color-base-50, #e8eaf0)"),
            ("--beck-text-muted", "var(--color-base-400, #a0a8b8)"),
            ("--beck-text-faint", "var(--color-base-500, #6b7385)"),
            ("--beck-primary", "var(--color-primary-400, #7c93f5)"),
            ("--beck-success", "var(--color-emerald-300, #8fdda3)"),
            ("--beck-warn", "var(--color-amber-300, #f0c36a)"),
            ("--beck-danger", "var(--color-red-300, #ff9b8f)"),
            ("--beck-info", "var(--color-violet-300, #b9a6ff)"),
            ("--beck-neutral", "var(--color-base-500, #6b7385)"),
            ("--beck-edge", "var(--color-base-600, #5c6475)"),
        ]);

        var geo = c.Geometry with
        {
            CardRadius = 18,
            ClassRadius = 16,
            GhostRadius = 18,
            GroupRadius = 28,
            IconChipRadius = 10,
            NarrationRadius = 16,
            BandRadius = 18,

            // Borderless: no card stroke, no group stroke. External/ghost nodes keep a dashed outline.
            NodeStroke = 0,
            OutlineStroke = 1.5,
            GroupStroke = 0,
            EdgeStroke = 1.5,
            GroupLabelInset = 14,

            // The two-layer depth shadow (a tight contact shadow + a wide ambient one). A CSS
            // drop-shadow's blur is a standard deviation — half a box-shadow's blur radius.
            NodeShadow = "drop-shadow(0 1px 1px rgb(16 24 40/.06)) drop-shadow(0 8px 12px rgb(16 24 40/.08))",
            NodeShadowDark = "drop-shadow(0 1px 1px rgb(0 0 0/.4)) drop-shadow(0 8px 12px rgb(0 0 0/.45))",
            NarrationShadow = "drop-shadow(0 8px 12px rgb(16 24 40/.08))",

            // The tinted ground the borderless cards sit on.
            SurfaceBackground = "background:var(--beck-surface);border-radius:20px;",
        };

        var mix = c.Mix with
        {
            IconChip = 12,
        };

        var strokes = c.Strokes with
        {
            // Round-capped 1px dashes read as a dotted line.
            EdgeDash = "1 5",
        };

        var motion = c.Motion with
        {
            // A wider, quieter ripple ring.
            OverlayStroke = 2.5,
            EffectAmplitude = 0.75,
        };

        return c with
        {
            Name = "soft",
            LightTokens = light,
            DarkTokens = dark,
            Geometry = geo,
            Mix = mix,
            Strokes = strokes,
            Motion = motion,
        };
    }

    private static string P(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
