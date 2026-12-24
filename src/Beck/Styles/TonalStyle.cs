namespace Beck.Styles;

/// <summary>
/// The <c>tonal</c> built-in style (Beck 2027 "soft depth" set): flat cards filled with a mix of
/// the accent into the surface. No shadows and no card strokes — hierarchy is tone alone
/// (<see cref="StyleMix.NodeFill"/>, resolved per node so each card tints toward its own accent).
/// Icon chips are solid accent with an inverted glyph (<c>--beck-icon-fg</c>), status pills are
/// solid with inverted text (<c>--beck-status-fg</c>), edges are accent-tinted, groups are a plain
/// solid outline, and an arriving packet flashes the card a step deeper
/// (<see cref="PulseEffect.Flash"/>). Derived from <see cref="BeckStyle.Classic"/> with a
/// <c>with</c> expression, so every feature stays available.
/// </summary>
/// <remarks>
/// <para><b>Dark.</b> The same accent mix into a dark, faintly blue surface, so cards read as deep
/// tinted panels; <c>--beck-on-accent</c> flips from white to the ground colour, so chips and pills
/// invert to a light accent with dark glyphs/text.</para>
/// <para><b>Status colours are fill-grade.</b> Pills are solid, so the success/warn/danger/info/
/// neutral fallbacks are chosen to carry <c>--beck-on-accent</c> text at 4.5:1 in both themes.</para>
/// </remarks>
public static class TonalStyle
{
    public static readonly BeckStyle Instance = Build();

    private static BeckStyle Build()
    {
        var c = BeckStyle.Classic;

        var light = new StyleTokens([
            ("--beck-surface", "var(--color-base-50, #ffffff)"),
            ("--beck-node-bg", "var(--color-base-50, #ffffff)"),
            // Only the dashed external/ghost outline and class dividers draw this.
            ("--beck-node-border", "color-mix(in srgb, var(--beck-primary) 22%, var(--beck-surface))"),
            ("--beck-node-shadow", "none"),
            ("--beck-text", "var(--color-base-900, #141821)"),
            ("--beck-text-muted", "var(--color-base-500, #5b6472)"),
            ("--beck-text-faint", "var(--color-base-400, #8b93a3)"),
            ("--beck-primary", "var(--color-primary-600, #3b5bdb)"),
            ("--beck-success", "var(--color-emerald-700, #1e6b34)"),
            ("--beck-warn", "var(--color-amber-800, #7a4b00)"),
            ("--beck-danger", "var(--color-red-700, #b42318)"),
            ("--beck-info", "var(--color-violet-700, #6741d9)"),
            ("--beck-neutral", "var(--color-base-500, #5b6472)"),
            ("--beck-group-border", $"color-mix(in srgb, var(--beck-neutral) {P(GroupBorder)}%, transparent)"),
            ("--beck-group-label", "var(--beck-text-muted)"),
            // Accent-tinted connectors.
            ("--beck-edge", "color-mix(in srgb, var(--beck-primary) 55%, var(--beck-surface))"),
            ("--beck-packet", "var(--beck-primary)"),
            ("--beck-icon-bg", "var(--beck-node-bg)"),
            ("--beck-accent", "var(--beck-primary)"),
            // What sits on a solid accent fill: chip glyphs and pill text.
            ("--beck-on-accent", "var(--color-base-50, #ffffff)"),
            (StyleTokens.IconFg, "var(--beck-on-accent)"),
            (StyleTokens.StatusFg, "var(--beck-on-accent)"),
        ]);

        var dark = new StyleTokens([
            ("--beck-surface", "var(--color-base-950, #0e1016)"),
            ("--beck-node-bg", "var(--color-base-900, #131729)"),
            ("--beck-node-shadow", "none"),
            ("--beck-text", "var(--color-base-50, #e8eaf0)"),
            ("--beck-text-muted", "var(--color-base-400, #a9b1c6)"),
            ("--beck-text-faint", "var(--color-base-500, #7c859b)"),
            ("--beck-primary", "var(--color-primary-400, #7c93f5)"),
            ("--beck-success", "var(--color-emerald-300, #8fdda3)"),
            ("--beck-warn", "var(--color-amber-300, #f0c36a)"),
            ("--beck-danger", "var(--color-red-300, #ff9b8f)"),
            ("--beck-info", "var(--color-violet-300, #b9a6ff)"),
            ("--beck-neutral", "var(--color-base-400, #a9b1c6)"),
            ("--beck-edge", "color-mix(in srgb, var(--beck-primary) 62%, var(--beck-surface))"),
            ("--beck-on-accent", "var(--color-base-950, #0e1016)"),
        ]);

        var geo = c.Geometry with
        {
            CardRadius = 14,
            ClassRadius = 12,
            GhostRadius = 14,
            GroupRadius = 22,
            IconChipRadius = 8,
            NarrationRadius = 14,
            BandRadius = 16,

            // No card strokes; external/ghost nodes keep their dashed outline.
            NodeStroke = 0,
            OutlineStroke = 1.5,
            EdgeStroke = 2,
            MessageStroke = 2,
            GroupLabelInset = 14,

            // No shadows anywhere.
            NodeShadow = "none",
            NodeShadowDark = "none",
            NarrationShadow = "none",
        };

        var mix = c.Mix with
        {
            GroupBorder = GroupBorder,
            // The tonal card: 9% of the node's own accent into the surface.
            NodeFill = 9,
            // Solid accent chips and pills (their glyph/text flips to --beck-on-accent).
            IconChip = 100,
            StatusPill = 100,
            // The head band sits on an already-tinted card, so it needs a touch more to read.
            ClassHead = 14,
        };

        var strokes = c.Strokes with
        {
            EdgeDash = "6 6",
            // A plain solid group outline (and section band box).
            GroupDash = "none",
        };

        var motion = c.Motion with
        {
            // The arrival flashes the card a step deeper in its own tone — no ring, no lift, no bloom.
            Pulse = PulseEffect.Flash,
            LiftEnabled = false,
            GlowEnabled = false,
            EffectAmplitude = 0.6,
        };

        return c with
        {
            Name = "tonal",
            LightTokens = light,
            DarkTokens = dark,
            Geometry = geo,
            Mix = mix,
            Strokes = strokes,
            Motion = motion,
        };
    }

    // A quieter outline than classic's dashed 45% — tonal's group box is solid.
    private const int GroupBorder = 30;

    private static string P(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
