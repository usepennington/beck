namespace Beck.Styles;

/// <summary>
/// The <c>halo</c> built-in style (Beck 2027 "soft depth" set): hairline cards floating on an
/// accent-tinted ambient shadow. Each card's shadow takes its own accent, so on a dark ground —
/// where the accent is lighter than the page — it reads as a glow under the card. Packets are
/// capsules (<see cref="PacketGlyph.Capsule"/>), and an arrival swells the shadow under the card
/// instead of drawing a ring (<see cref="PulseEffect.Bloom"/>; impact/working rings are off).
/// Groups are a filled hairline panel (<c>--beck-group-fill</c>) with the label inside, icon chips
/// are circles, and status pills are outlined rather than filled
/// (<see cref="StyleMix.StatusPillStroke"/>). Derived from <see cref="BeckStyle.Classic"/> with a
/// <c>with</c> expression, so every feature stays available.
/// </summary>
/// <remarks>
/// The hairline is a low-alpha mix of the ink (<c>--beck-text</c>) rather than a ramp step, so it
/// flips with the theme by itself: dark ink at 8% in light, light ink at 9% in dark.
/// <see cref="StyleMix.NodeStroke"/> is <c>0</c>, so the accent stays out of the border and lives
/// only in the shadow.
/// </remarks>
public static class HaloStyle
{
    public static readonly BeckStyle Instance = Build();

    private static BeckStyle Build()
    {
        var c = BeckStyle.Classic;

        var light = new StyleTokens([
            ("--beck-surface", "var(--color-base-50, #fafafb)"),
            ("--beck-node-bg", "var(--color-base-50, #ffffff)"),
            ("--beck-node-border", "color-mix(in srgb, var(--beck-text) 8%, transparent)"),
            ("--beck-node-shadow", "0 10px 30px -8px rgb(59 91 219 / 0.22)"),
            ("--beck-text", "var(--color-base-900, #141821)"),
            ("--beck-text-muted", "var(--color-base-500, #5b6472)"),
            ("--beck-text-faint", "var(--color-base-400, #9aa3b2)"),
            ("--beck-primary", "var(--color-primary-600, #3b5bdb)"),
            ("--beck-success", "var(--color-emerald-700, #1e6b34)"),
            ("--beck-warn", "var(--color-amber-800, #7a4b00)"),
            ("--beck-danger", "var(--color-red-700, #b42318)"),
            ("--beck-info", "var(--color-violet-700, #6741d9)"),
            ("--beck-neutral", "var(--color-base-400, #9aa3b2)"),
            ("--beck-group-border", $"color-mix(in srgb, var(--beck-neutral) {P(GroupBorder)}%, transparent)"),
            ("--beck-group-label", "var(--beck-text-muted)"),
            ("--beck-edge", "var(--color-base-300, #b4bcca)"),
            ("--beck-packet", "var(--beck-primary)"),
            ("--beck-icon-bg", "var(--beck-node-bg)"),
            ("--beck-accent", "var(--beck-primary)"),
            // The group panel: halfway between the ground and a card, in both themes.
            (StyleTokens.GroupFill, "color-mix(in srgb, var(--beck-node-bg) 50%, var(--beck-surface))"),
        ]);

        var dark = new StyleTokens([
            ("--beck-surface", "var(--color-base-950, #0c0d11)"),
            ("--beck-node-bg", "var(--color-base-900, #171a21)"),
            ("--beck-node-border", "color-mix(in srgb, var(--beck-text) 9%, transparent)"),
            ("--beck-node-shadow", "0 10px 30px -8px rgb(124 147 245 / 0.24)"),
            ("--beck-text", "var(--color-base-50, #e8eaf0)"),
            ("--beck-text-muted", "var(--color-base-400, #a0a8b8)"),
            ("--beck-text-faint", "var(--color-base-500, #6b7385)"),
            ("--beck-primary", "var(--color-primary-400, #7c93f5)"),
            ("--beck-success", "var(--color-emerald-300, #8fdda3)"),
            ("--beck-warn", "var(--color-amber-300, #f0c36a)"),
            ("--beck-danger", "var(--color-red-300, #ff9b8f)"),
            ("--beck-info", "var(--color-violet-300, #b9a6ff)"),
            ("--beck-neutral", "var(--color-base-500, #6b7385)"),
            ("--beck-edge", "var(--color-base-600, #4a5162)"),
        ]);

        var geo = c.Geometry with
        {
            CardRadius = 22,
            ClassRadius = 18,
            GhostRadius = 20,
            GroupRadius = 28,
            // Half the 34px chip: a circle.
            IconChipRadius = c.Geometry.IconW / 2,
            NarrationRadius = 18,
            BandRadius = 20,

            // Hairline chrome. NodeStroke 1 measures to MeasureBorder 2 — classic's budget — so card
            // sizing is unchanged.
            NodeStroke = 1,
            // External/ghost outlines are dashed — at the card's 8% hairline they would vanish.
            OutlineStroke = 1.2,
            GroupStroke = 1,
            EdgeStroke = 2,
            MessageStroke = 2,
            GroupLabelInset = 14,

            // The ambient shadow, tinted by each node's own accent. A CSS drop-shadow has no spread,
            // so the mock's `0 10px 30px -8px` box-shadow becomes a tighter blur at the same offset.
            NodeShadow = "drop-shadow(0 10px 11px color-mix(in srgb, var(--beck-accent) 20%, transparent))",
            NodeShadowDark = "drop-shadow(0 10px 12px color-mix(in srgb, var(--beck-accent) 26%, transparent))",
            NarrationShadow = "drop-shadow(0 10px 11px color-mix(in srgb, var(--beck-accent) 14%, transparent))",
        };

        var mix = c.Mix with
        {
            GroupBorder = GroupBorder,
            // Pure hairline: no accent in the card border.
            NodeStroke = 0,
            IconChip = 12,
            // Outlined pills: no fill, a tinted hairline.
            StatusPill = 0,
            StatusPillStroke = 45,
        };

        var strokes = c.Strokes with
        {
            EdgeDash = "6 6",
            // The group panel's border is a solid hairline.
            GroupDash = "none",
        };

        var motion = c.Motion with
        {
            // The arrival swells the shadow under the card — no ring, no lift.
            Pulse = PulseEffect.Bloom,
            PulseDur = 0.9,
            LiftEnabled = false,
            RingsEnabled = false,
            // Capsule packets with a soft bloom.
            PacketGlyph = PacketGlyph.Capsule,
            PacketGlowBlur = 4,
        };

        return c with
        {
            Name = "halo",
            LightTokens = light,
            DarkTokens = dark,
            Geometry = geo,
            Mix = mix,
            Strokes = strokes,
            Motion = motion,
        };
    }

    // The panel border is a quiet solid hairline, not classic's dashed 45%.
    private const int GroupBorder = 24;

    private static string P(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
