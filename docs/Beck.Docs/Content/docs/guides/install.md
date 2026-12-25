---
title: Add Beck to your site
description: Render diagrams to SVG server-side with the Beck NuGet package, measure with your own fonts, and wire your palette so diagrams match your site.
order: 20
sectionLabel: Setup
uid: docs.guide.install
---

This guide shows you how to render Beck diagrams **server-side** in your own ASP.NET Core site and
make them adopt your colours and dark mode. Beck renders to a self-contained inline `<svg>` — there
is no client-side engine and no JavaScript to include. It assumes a host with a Tailwind-style CSS
palette (colours exposed as `--color-*` custom properties). On a Pennington site, see [Add Beck to a
Pennington site](/docs/guides/pennington) — you can render fenced ` ```beck ` blocks automatically
there.

## Add the package

Beck renders diagrams with **`Beck`**, a pure-C# package — no Node, no browser, no CDN:

```bash
dotnet add package Beck
```

That one package is everything: its only dependency is YamlDotNet, there are no native binaries,
and it includes the exact font measurer covered in [Measure with your own
fonts](#measure-with-your-own-fonts) below. It targets net8.0 and later.

## Render a diagram

`BeckSvg.Render(yaml)` returns a self-contained, self-animating `<svg>` string. Write it into any
page you produce — a Razor view, a minimal-API endpoint, a build step:

```csharp
using Beck.Rendering;

string svg = BeckSvg.Render("""
    type: architecture
    meta: { direction: LR }
    nodes:
      - { id: web, title: Web App, kind: user }
      - { id: api, title: API, kind: gateway }
      - { id: db, title: Postgres, kind: db }
    edges:
      - { from: web, to: api }
      - { from: api, to: db, label: queries }
    """);
```

In a Razor view, drop the result straight in with `@((MarkupString)svg)` (or `@Html.Raw(svg)`). That
YAML produces:

```beck
type: architecture
meta: { direction: LR }
nodes:
  - { id: web, title: Web App, kind: user }
  - { id: api, title: API, kind: gateway }
  - { id: db, title: Postgres, kind: db }
edges:
  - { from: web, to: api }
  - { from: api, to: db, label: queries }
```

It works out of the box: the package ships a built-in text measurer, so you need no font files to get
started. Motion is baked into the SVG and respects `prefers-reduced-motion` and `meta.animate: false`,
emitting a static frame instead when either applies.

## Measure with your own fonts

Beck sizes every card to its text, which means it has to **measure** that text. Getting the
measurement right is what makes cards fit snugly instead of clipping or floating in empty space.

The built-in default measures against **Inter + IBM Plex Mono** metrics. That is perfect if your site
draws diagrams in those faces (or leaves Beck's default font stack in place) — but if your diagrams
render in a *different* font, its glyphs are wider or narrower than Beck assumed, so cards come out a
little too tight or too roomy. A per-text `textLength` guard keeps text from ever overflowing, but the
fit won't be pixel-perfect.

> [!IMPORTANT]
> **For diagrams that match your site's design, measure with your site's actual fonts.** Pass an
> `OpenTypeTextMeasurer` — Beck's built-in, fully managed OpenType shaper reads the exact
> `.ttf`/`.otf` files the browser will draw and applies their kerning and ligatures, so card sizing
> is exact. This is how these docs render every diagram, and it's the recommended setup for
> anything you ship.

```csharp
using Beck;
using Beck.Text;

// Point the spec at the same font files your CSS serves to the browser.
var font = new BeckFontSpec
{
    Family = "IBM Plex Sans",
    MonoFamily = "IBM Plex Mono",
    Files = new Dictionary<int, string>
    {
        [400] = "wwwroot/fonts/IBMPlexSans-Regular.ttf",
        [500] = "wwwroot/fonts/IBMPlexSans-Medium.ttf",
        [600] = "wwwroot/fonts/IBMPlexSans-SemiBold.ttf",
        [700] = "wwwroot/fonts/IBMPlexSans-Bold.ttf",
    },
    MonoFiles = new Dictionary<int, string>
    {
        [400] = "wwwroot/fonts/IBMPlexMono-Regular.ttf",
    },
};
var measurer = new OpenTypeTextMeasurer(font);

string svg = BeckSvg.Render(yaml, new SvgRenderOptions { Measurer = measurer, Font = font });
```

Passing `Font` also rewrites the SVG's `--beck-font` tokens to ask for those families, so what you
measure and what the browser draws are the same. An `OpenTypeTextMeasurer` caches its fonts and is
thread-safe, so build one and reuse it across every render.

It is exact for Latin, Greek, Cyrillic and CJK text. Scripts that need complex shaping (Arabic,
Indic, …) are measured approximately, variable fonts are measured at their default instance, and
font files must be `.ttf`, `.otf` or `.ttc` — not WOFF/WOFF2.

## Make diagrams match your site

Out of the box a diagram renders in Beck's built-in palette. To make it *yours*, you give it your
colours — and the mechanism is plain CSS variables, so it works with any Tailwind-style host.

Every colour Beck paints is a `--beck-*` custom property whose default reads a `--color-*` variable
from your page:

```text
--beck-primary  →  var(--color-primary-600)
--beck-success  →  var(--color-emerald-500)
--beck-surface  →  var(--color-base-50)     (and darker base shades in dark mode)
--beck-text     →  var(--color-base-800)
…
```

So Beck adopts your palette the moment those `--color-*` variables exist on the page. Tailwind
already publishes its built-in colours as `--color-*` (so `--color-emerald-500`, `--color-amber-500`,
`--color-red-500`, and `--color-violet-500` — the `success`, `warn`, `danger`, and `info` accents —
resolve for free). You only need to supply the two ramps Beck names that Tailwind doesn't: your brand
`primary` and a neutral `base`.

```css
:root {
  /* Brand accent — Beck reads --color-primary-600 */
  --color-primary-600: #4f46e5;

  /* Neutral ramp — Beck reads --color-base-50 … --color-base-950 */
  --color-base-50:  #f8fafc;
  --color-base-100: #f1f5f9;
  --color-base-200: #e2e8f0;
  --color-base-300: #cbd5e1;
  --color-base-400: #94a3b8;
  --color-base-500: #64748b;
  --color-base-700: #334155;
  --color-base-800: #1e293b;
  --color-base-900: #0f172a;
  --color-base-950: #020617;
}
```

> [!TIP]
> If you define your Tailwind theme with `@theme`, declare the same variables there instead — they
> land on `:root` just the same, and a `primary` colour in your theme already publishes
> `--color-primary-600`.

### Dark mode comes for free

Beck reads dark mode from a `data-theme="dark"` attribute on an ancestor (falling back to the OS
`prefers-color-scheme` when no `data-theme` marker is present). When it fires, the diagram switches
to the darker shades of your `base` ramp and re-themes automatically. If your site signals dark
mode differently — Tailwind's `.dark` class convention, say — tell the renderer once:

```csharp
var svg = BeckSvg.Render(yaml, new SvgRenderOptions { ThemeHooks = ThemeHooks.Class });
```

`ThemeHooks.Class` keys dark mode off a `.dark` ancestor with no OS fallback (the class is
authoritative on such sites — its absence means light); a custom `ThemeHooks` takes any selectors
your site uses.

For finer control — pinning one diagram's theme, or overriding a single token — see [Match your
theme and colours](/docs/guides/theme).

Next, learn the language in [Your first diagram](/docs/tutorials/first-diagram), and keep the [YAML
schema](/docs/reference/yaml) handy for every field.
