using Beck.Styles;
using Xunit;

namespace Beck.Tests;

/// <summary>
/// The "soft depth" set — <c>soft</c>, <c>tonal</c>, <c>halo</c> — and the opt-in seams they ride:
/// the <c>--beck-group-fill</c> / <c>--beck-icon-fg</c> / <c>--beck-status-fg</c> tokens,
/// <see cref="StyleMix.NodeFill"/>, <see cref="StyleMix.StatusPillStroke"/>,
/// <see cref="StyleGeometry.OutlineStroke"/>, <see cref="StyleGeometry.GroupLabelInset"/>, and
/// <see cref="PacketGlyph.Capsule"/>. Each seam must be inert for classic (the whole-file goldens
/// freeze that) and present for the style that opts in.
/// </summary>
public sealed class SoftDepthStyleTests
{
    private const string Yaml = """
        type: architecture
        nodes:
          - { id: a, title: Client, icon: user, status: healthy }
          - { id: b, title: Engine, icon: server, group: core }
          - { id: x, title: Vendor, kind: external }
        groups:
          - { id: core, label: Core }
        edges:
          - { from: a, to: b }
          - { from: b, to: x, kind: async }
        flow:
          steps:
            - packet: { from: a, to: b }
            - status: { node: b, text: working, color: warn }
        """;

    private static string Render(BeckStyle style) =>
        BeckSvg.Render(Yaml, new SvgRenderOptions { Style = style, IdSuffix = "s0ftd3pt" });

    [Fact]
    public void BuiltIns_AreRegisteredByName()
    {
        Assert.Same(SoftStyle.Instance, BeckStyles.ByName["soft"]);
        Assert.Same(TonalStyle.Instance, BeckStyles.ByName["tonal"]);
        Assert.Same(HaloStyle.Instance, BeckStyles.ByName["halo"]);
    }

    [Fact]
    public void Classic_EmitsNoneOfTheOptInSeams()
    {
        var svg = Render(BeckStyle.Classic);
        Assert.Contains(".beck-group{fill:none;", svg);
        Assert.Contains(".beck-node{fill:var(--beck-node-bg);", svg);
        Assert.Contains("beck-group-label-bg\" x=", svg);
        Assert.DoesNotContain("--beck-group-fill", svg);
        Assert.DoesNotContain("--beck-icon-fg", svg);
        Assert.DoesNotContain("--beck-status-fg", svg);
    }

    [Fact]
    public void Soft_IsBorderless_OnAPaintedGround_WithAWashedGroup()
    {
        var svg = Render(SoftStyle.Instance);
        Assert.Contains("stroke-width:0;filter:drop-shadow(0 1px 1px", svg);
        Assert.Contains("background:var(--beck-surface);", svg);
        Assert.Contains(".beck-group{fill:var(--beck-group-fill);", svg);
        // External/ghost nodes keep the dashed outline that defines them.
        Assert.Contains(".beck-node--external{stroke-dasharray:5 4;stroke:color-mix(in srgb, var(--beck-accent) 50%, var(--beck-node-border));stroke-width:1.5;}", svg);
        // The group label sits inside the wash, with no backing pill cut into its edge.
        Assert.DoesNotContain("beck-group-label-bg\" x=", svg);
    }

    [Fact]
    public void Tonal_FillsEachCardWithItsOwnAccent_AndInvertsChipsAndPills()
    {
        var svg = Render(TonalStyle.Instance);
        Assert.Contains(".beck-node{fill:color-mix(in srgb, var(--beck-accent) 9%, var(--beck-node-bg));", svg);
        Assert.Contains("filter:none;", svg);
        Assert.Contains("style=\"color:var(--beck-icon-fg)\"", svg);
        Assert.Contains(".beck-status-text{fill:var(--beck-status-fg);}", svg);
        // A flow-swapped pill takes the same inverted text over its solid fill.
        Assert.Contains("style=\"fill:color-mix(in srgb,var(--beck-warn) 100%,transparent)\"", svg);
        Assert.Contains("style=\"fill:var(--beck-status-fg)\"", svg);
    }

    [Fact]
    public void Halo_OutlinesPills_AndRidesCapsulePackets()
    {
        var svg = Render(HaloStyle.Instance);
        Assert.Contains(".beck-status-bg{fill:color-mix(in srgb, var(--beck-accent) 0%, transparent);stroke:color-mix(in srgb, var(--beck-accent) 45%, transparent);stroke-width:1;}", svg);
        Assert.Contains("stroke:color-mix(in srgb,var(--beck-warn) 45%,transparent);stroke-width:1", svg);
        // An 18×8 stadium that turns with the path.
        Assert.Contains("class=\"beck-packet bp0-s0ftd3pt\" x=\"-9\" y=\"-4\" width=\"18\" height=\"8\" rx=\"4\"", svg);
        Assert.Contains("offset-rotate:auto", svg);
        Assert.Contains("drop-shadow(0 10px 11px color-mix(in srgb, var(--beck-accent) 20%, transparent))", svg);
    }

    [Fact]
    public void CustomStyle_OptInTokens_AreSanitizedLikeAnyToken()
    {
        var custom = BeckStyle.Classic with
        {
            Name = "custom-fill",
            LightTokens = new StyleTokens([.. BeckStyle.Classic.LightTokens.Entries,
                (StyleTokens.GroupFill, "red}</style><script>")]),
        };
        var svg = Render(custom);
        Assert.Contains(".beck-group{fill:var(--beck-group-fill);", svg);
        Assert.DoesNotContain("</style><script>", svg);
    }
}
