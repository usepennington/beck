using System.Globalization;
using System.Text;

namespace Beck.Text.OpenType;

/// <summary>
/// A read-only, fully managed OpenType/TrueType font: just enough of the format to turn a string
/// into the advance width a browser would lay it out at — <c>cmap</c> (character → glyph),
/// <c>hmtx</c> (advances), <c>GSUB</c> (ligatures / contextual alternates change which glyphs are
/// measured), <c>GPOS</c> + legacy <c>kern</c> (kerning), and <c>GDEF</c> (glyph classes for lookup
/// flags and zero-width marks). No rasterization, no outlines, no native dependencies.
/// </summary>
/// <remarks>
/// <para>The shaping model follows HarfBuzz's <em>default</em> shaper (the one Latin, Greek and
/// Cyrillic use) step for step — same default feature set, same lookup ordering, same
/// skipping/recursion rules — and is gated against frozen HarfBuzz output in the test suite, so for
/// those scripts the summed advance is identical, not merely close. Scripts that need a
/// <em>complex</em> shaper (Arabic joining, Indic reordering, …) are measured through the same
/// default path and are therefore approximate; cursive attachment (GPOS type 3) is not applied.</para>
/// <para>Variable fonts are measured at their default instance (no axis instancing). WOFF/WOFF2
/// containers are not decoded — pass the <c>.ttf</c>/<c>.otf</c>/<c>.ttc</c> file.</para>
/// <para>Instances are immutable after construction and safe to share across threads. This type is
/// deliberately free of any Beck dependency so it can be lifted into a shared library.</para>
/// </remarks>
internal sealed class OpenTypeFont
{
    private readonly byte[] _d;
    private readonly Dictionary<uint, int> _tables = new();

    private readonly int _numHMetrics;
    private readonly int _hmtx;
    private readonly int _cmap;
    private readonly int _cmapFormat;
    private readonly int _gdefClasses;
    private readonly int _gdefMarkAttach;
    private readonly int _gdefMarkSets;
    private readonly int _kern;
    private readonly LayoutTable? _gsub;
    private readonly LayoutTable? _gpos;

    /// <summary>Font design units per em.</summary>
    public int UnitsPerEm { get; }

    /// <summary>Distance from the baseline to the top of the line box, in font units (positive up).</summary>
    public int Ascent { get; }

    /// <summary>Distance from the baseline to the bottom of the line box, in font units (positive down).</summary>
    public int Descent { get; }

    /// <summary>Load a font from a <c>.ttf</c>/<c>.otf</c> file (or the first face of a <c>.ttc</c>).</summary>
    public static OpenTypeFont Load(string path) => new(File.ReadAllBytes(path));

    public OpenTypeFont(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _d = data;
        try
        {
            var start = 0;
            var tag = U32(0);
            if (tag == Tag("ttcf"))
            {
                start = (int)U32(12); // first face of the collection
                tag = U32(start);
            }

            if (tag == Tag("wOFF") || tag == Tag("wOF2"))
            {
                throw new InvalidDataException(
                    "WOFF/WOFF2 font containers are not supported; supply the .ttf or .otf file.");
            }

            if (tag != 0x00010000 && tag != Tag("OTTO") && tag != Tag("true"))
            {
                throw new InvalidDataException("Not an OpenType/TrueType font file.");
            }

            var numTables = U16(start + 4);
            for (var i = 0; i < numTables; i++)
            {
                var rec = start + 12 + i * 16;
                _tables[U32(rec)] = (int)U32(rec + 8);
            }

            var head = Required("head");
            UnitsPerEm = U16(head + 18);
            var hhea = Required("hhea");
            _numHMetrics = U16(hhea + 34);
            _hmtx = Required("hmtx");

            // Line metrics: the hhea ascender/descender, unless OS/2 asks for its typographic
            // metrics (fsSelection bit 7, USE_TYPO_METRICS) — the rule browsers and FreeType follow.
            var ascent = (int)I16(hhea + 4);
            var descent = -I16(hhea + 6);
            if (_tables.TryGetValue(Tag("OS/2"), out var os2))
            {
                var useTypo = (U16(os2 + 62) & 0x80) != 0;
                if (useTypo || (ascent == 0 && descent == 0))
                {
                    ascent = I16(os2 + 68);
                    descent = -I16(os2 + 70);
                }
            }

            Ascent = ascent;
            Descent = descent;

            (_cmap, _cmapFormat) = PickCmap();

            if (_tables.TryGetValue(Tag("GDEF"), out var gdef))
            {
                _gdefClasses = Abs(gdef, U16(gdef + 4));
                _gdefMarkAttach = Abs(gdef, U16(gdef + 10));
                if (U16(gdef) == 1 && U16(gdef + 2) >= 2)
                {
                    _gdefMarkSets = Abs(gdef, U16(gdef + 12));
                }
            }

            if (_tables.TryGetValue(Tag("GSUB"), out var gsub))
            {
                _gsub = ReadLayout(gsub, true);
            }

            if (_tables.TryGetValue(Tag("GPOS"), out var gpos))
            {
                _gpos = ReadLayout(gpos, false);
            }

            // Only the classic Microsoft 'kern' (version 0) is read; Apple's 1.0 variant is ignored.
            if (_tables.TryGetValue(Tag("kern"), out var kern) && U16(kern) == 0)
            {
                _kern = kern;
            }
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("The font file is truncated or malformed.", e);
        }
    }

    // ── public measuring surface ─────────────────────────────────────────────────────────────

    /// <summary>True when the font maps <paramref name="codepoint"/> to a real glyph (not <c>.notdef</c>).</summary>
    public bool HasGlyph(int codepoint) => GlyphId(codepoint) != 0;

    /// <summary>The shaped advance width of <paramref name="text"/> as one left-to-right run, in font units.</summary>
    public long MeasureAdvance(string text)
    {
        long sum = 0;
        foreach (var g in Shape(text))
        {
            sum += g.Advance;
        }

        return sum;
    }

    /// <summary>Shape <paramref name="text"/> into positioned glyphs (ids + advances, font units).</summary>
    public IReadOnlyList<ShapedGlyph> Shape(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        try
        {
            var buf = ShapeCore(text);
            var result = new ShapedGlyph[buf.Count];
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = new ShapedGlyph(buf[i].Id, buf[i].Adv);
            }

            return result;
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("The font's layout tables are malformed.", e);
        }
    }

    // ── shaping ──────────────────────────────────────────────────────────────────────────────

    private sealed class Glyph
    {
        public int Id;
        public int Cp;
        public int Adv;
        public byte Guess;        // GDEF-less class guess: 1 base, 2 ligature, 3 mark
        public bool Ignorable;    // Unicode Default_Ignorable_Code_Point → zero advance
        public bool Substituted;
        public int SpaceAdv = -1; // synthesized advance for a space the font has no glyph for
    }

    private const int ClassBase = 1, ClassLigature = 2, ClassMark = 3;

    private List<Glyph> ShapeCore(string text)
    {
        // Compose base+combining-mark sequences when possible (HarfBuzz recomposes diacritics
        // whenever the font carries the precomposed glyph).
        foreach (var c in text)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                text = text.Normalize(NormalizationForm.FormC);
                break;
            }
        }

        var buf = new List<Glyph>(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            AddCodepoint(buf, rune.Value);
        }

        var script = GuessScript(text);

        if (_gsub is not null)
        {
            foreach (var li in PlanFor(_gsub, script).Lookups)
            {
                ApplyLookup(_gsub, _gsub.Lookups[li], buf);
            }
        }

        foreach (var g in buf)
        {
            g.Adv = g.SpaceAdv >= 0 && !g.Substituted ? g.SpaceAdv : HAdvance(g.Id);
        }

        var gposKern = false;
        if (_gpos is not null)
        {
            var plan = PlanFor(_gpos, script);
            gposKern = plan.HasKern;
            foreach (var li in plan.Lookups)
            {
                ApplyLookup(_gpos, _gpos.Lookups[li], buf);
            }
        }

        // Marks carry no advance of their own (HarfBuzz zeroes them by GDEF class, after GPOS), and
        // default-ignorable characters render as an invisible zero-width glyph.
        var space = GlyphId(0x20);
        foreach (var g in buf)
        {
            if (ClassOf(g) == ClassMark)
            {
                g.Adv = 0;
            }

            if (g.Ignorable && !g.Substituted)
            {
                g.Adv = 0;
                g.Id = space;
            }
        }

        // Legacy 'kern' table: only when GPOS offers no kern feature for this script.
        if (_kern != 0 && !gposKern)
        {
            ApplyLegacyKern(buf);
        }

        return buf;
    }

    private void AddCodepoint(List<Glyph> buf, int cp)
    {
        var id = GlyphId(cp);
        if (id == 0)
        {
            // A missing precomposed character falls back to its canonical decomposition when the
            // font has every piece (e.g. no "é" glyph, but "e" + combining acute).
            var s = char.ConvertFromUtf32(cp);
            var d = s.Normalize(NormalizationForm.FormD);
            if (d != s && d.EnumerateRunes().All(r => GlyphId(r.Value) != 0))
            {
                foreach (var r in d.EnumerateRunes())
                {
                    buf.Add(NewGlyph(GlyphId(r.Value), r.Value));
                }

                return;
            }

            // Spaces the font lacks are synthesized from the regular space; U+2011 borrows U+2010.
            var spaceAdv = SpaceFallbackAdvance(cp);
            if (spaceAdv >= 0)
            {
                var g = NewGlyph(GlyphId(0x20) != 0 ? GlyphId(0x20) : GlyphId(0xA0), cp);
                g.SpaceAdv = spaceAdv;
                buf.Add(g);
                return;
            }

            if (cp == 0x2011 && GlyphId(0x2010) != 0)
            {
                id = GlyphId(0x2010);
            }
        }

        buf.Add(NewGlyph(id, cp));
    }

    private static Glyph NewGlyph(int id, int cp) => new()
    {
        Id = id,
        Cp = cp,
        Ignorable = IsDefaultIgnorable(cp),
        Guess = CharUnicodeInfo.GetUnicodeCategory(cp) == UnicodeCategory.NonSpacingMark
            ? (byte)ClassMark
            : (byte)ClassBase,
    };

    /// <summary>HarfBuzz's fallback width for a Unicode space with no glyph; -1 when not applicable.</summary>
    private int SpaceFallbackAdvance(int cp)
    {
        var space = GlyphId(0x20) != 0 ? GlyphId(0x20) : GlyphId(0xA0);
        if (space == 0)
        {
            return -1;
        }

        int Em(int n) => (UnitsPerEm + n / 2) / n;
        switch (cp)
        {
            case 0x00A0: return HAdvance(space);
            case 0x2000 or 0x2002: return Em(2);
            case 0x2001 or 0x2003 or 0x3000: return Em(1);
            case 0x2004: return Em(3);
            case 0x2005: return Em(4);
            case 0x2006: return Em(6);
            case 0x2009: return Em(5);
            case 0x200A: return Em(16);
            case 0x205F: return UnitsPerEm * 4 / 18;
            case 0x202F: return HAdvance(space) / 2;
            case 0x2007:
                for (var c = '0'; c <= '9'; c++)
                {
                    if (GlyphId(c) != 0)
                    {
                        return HAdvance(GlyphId(c));
                    }
                }

                return HAdvance(space);
            case 0x2008:
                return GlyphId('.') != 0 ? HAdvance(GlyphId('.'))
                    : GlyphId(',') != 0 ? HAdvance(GlyphId(','))
                    : HAdvance(space);
            default: return -1;
        }
    }

    private static bool IsDefaultIgnorable(int cp) => cp switch
    {
        0x00AD or 0x034F or 0x061C or 0x3164 or 0xFEFF or 0xFFA0 => true,
        >= 0x115F and <= 0x1160 => true,
        >= 0x17B4 and <= 0x17B5 => true,
        >= 0x180B and <= 0x180F => true,
        >= 0x200B and <= 0x200F => true,
        >= 0x202A and <= 0x202E => true,
        >= 0x2060 and <= 0x206F => true,
        >= 0xFE00 and <= 0xFE0F => true,
        >= 0xFFF0 and <= 0xFFF8 => true,
        >= 0x1BCA0 and <= 0x1BCA3 => true,
        >= 0x1D173 and <= 0x1D17A => true,
        >= 0xE0000 and <= 0xE0FFF => true,
        _ => false,
    };

    /// <summary>The OpenType script tag of the run: the first character with a script of its own.</summary>
    private static uint GuessScript(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var c = rune.Value;
            if (c < 0x41)
            {
                continue;
            }

            if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or 0xAA or 0xBA
                or (>= 0xC0 and <= 0x24F and not 0xD7 and not 0xF7)
                or (>= 0x1E00 and <= 0x1EFF) or (>= 0x2C60 and <= 0x2C7F) or (>= 0xA720 and <= 0xA7FF)
                or (>= 0xFB00 and <= 0xFB06) or (>= 0xFF21 and <= 0xFF3A) or (>= 0xFF41 and <= 0xFF5A))
            {
                return Tag("latn");
            }

            if (c is (>= 0x370 and <= 0x3FF and not 0x37E and not 0x385 and not 0x387) or (>= 0x1F00 and <= 0x1FFF))
            {
                return Tag("grek");
            }

            if (c is (>= 0x400 and <= 0x52F) or (>= 0x1C80 and <= 0x1C8F) or (>= 0x2DE0 and <= 0x2DFF)
                or (>= 0xA640 and <= 0xA69F))
            {
                return Tag("cyrl");
            }

            // Any other letter belongs to a script this shaper has no dedicated support for.
            if (Rune.IsLetter(rune))
            {
                return Tag("DFLT");
            }
        }

        return Tag("DFLT");
    }

    // ── layout tables: scripts → features → lookups ──────────────────────────────────────────

    private sealed class Lookup
    {
        public int Flag;
        public int MarkSet;
        public (int Type, int Offset)[] Subtables = [];
    }

    private sealed record Plan(int[] Lookups, bool HasKern);

    private sealed class LayoutTable
    {
        public bool IsGsub;
        public int ScriptList;
        public int FeatureList;
        public Lookup[] Lookups = [];
        public readonly Dictionary<uint, Plan> Plans = new();
    }

    // The features HarfBuzz's default shaper turns on for horizontal text.
    private static readonly HashSet<uint> _defaultFeatures = new(
        new[] { "abvm", "blwm", "ccmp", "locl", "mark", "mkmk", "rlig", "calt", "clig", "curs", "dist", "kern", "liga", "rclt" }
            .Select(Tag));

    private LayoutTable ReadLayout(int t, bool isGsub)
    {
        var table = new LayoutTable
        {
            IsGsub = isGsub,
            ScriptList = Abs(t, U16(t + 4)),
            FeatureList = Abs(t, U16(t + 6)),
        };
        var lookupList = Abs(t, U16(t + 8));
        if (lookupList == 0)
        {
            return table;
        }

        var extensionType = isGsub ? 7 : 9;
        var count = U16(lookupList);
        table.Lookups = new Lookup[count];
        for (var i = 0; i < count; i++)
        {
            var lo = lookupList + U16(lookupList + 2 + i * 2);
            var type = U16(lo);
            var flag = U16(lo + 2);
            var subCount = U16(lo + 4);
            var subs = new (int, int)[subCount];
            for (var s = 0; s < subCount; s++)
            {
                var so = lo + U16(lo + 6 + s * 2);
                var st = type;
                if (st == extensionType)
                {
                    st = U16(so + 2);
                    so += (int)U32(so + 4);
                }

                subs[s] = (st, so);
            }

            table.Lookups[i] = new Lookup
            {
                Flag = flag,
                MarkSet = (flag & 0x10) != 0 ? U16(lo + 6 + subCount * 2) : 0,
                Subtables = subs,
            };
        }

        return table;
    }

    private Plan PlanFor(LayoutTable t, uint script)
    {
        lock (t.Plans)
        {
            if (!t.Plans.TryGetValue(script, out var plan))
            {
                t.Plans[script] = plan = BuildPlan(t, script);
            }

            return plan;
        }
    }

    private Plan BuildPlan(LayoutTable t, uint script)
    {
        var none = new Plan([], false);
        if (t.ScriptList == 0 || t.FeatureList == 0)
        {
            return none;
        }

        // Script fallback chain, as HarfBuzz: the run's script, then DFLT, dflt, latn.
        var scriptTable = 0;
        foreach (var want in new[] { script, Tag("DFLT"), Tag("dflt"), Tag("latn") })
        {
            var n = U16(t.ScriptList);
            for (var i = 0; i < n && scriptTable == 0; i++)
            {
                var rec = t.ScriptList + 2 + i * 6;
                if (U32(rec) == want)
                {
                    scriptTable = t.ScriptList + U16(rec + 4);
                }
            }

            if (scriptTable != 0)
            {
                break;
            }
        }

        if (scriptTable == 0 || U16(scriptTable) == 0)
        {
            return none;
        }

        var langSys = scriptTable + U16(scriptTable); // default language system
        var early = new SortedSet<int>();              // 'rvrn' runs as its own first stage
        var main = new SortedSet<int>();
        var hasKern = false;

        void AddFeature(int featureIndex, bool required)
        {
            if (featureIndex >= U16(t.FeatureList))
            {
                return;
            }

            var rec = t.FeatureList + 2 + featureIndex * 6;
            var tag = U32(rec);
            SortedSet<int> stage;
            if (tag == Tag("rvrn"))
            {
                stage = early;
            }
            else if (_defaultFeatures.Contains(tag))
            {
                stage = main;
            }
            else if (required)
            {
                stage = early;
            }
            else
            {
                return;
            }

            hasKern |= tag == Tag("kern");
            var feature = t.FeatureList + U16(rec + 4);
            var n = U16(feature + 2);
            for (var i = 0; i < n; i++)
            {
                var li = U16(feature + 4 + i * 2);
                if (li < t.Lookups.Length)
                {
                    stage.Add(li);
                }
            }
        }

        var requiredIndex = U16(langSys + 2);
        if (requiredIndex != 0xFFFF)
        {
            AddFeature(requiredIndex, true);
        }

        var featureCount = U16(langSys + 4);
        for (var i = 0; i < featureCount; i++)
        {
            AddFeature(U16(langSys + 6 + i * 2), false);
        }

        return new Plan([.. early, .. main], hasKern);
    }

    // ── lookup application ───────────────────────────────────────────────────────────────────

    private void ApplyLookup(LayoutTable t, Lookup l, List<Glyph> buf)
    {
        var i = 0;
        while (i < buf.Count)
        {
            if (!Skip(buf[i], l) && ApplyAt(t, l, buf, i, out var next, 0))
            {
                i = next;
            }
            else
            {
                i++;
            }
        }
    }

    /// <summary>Try the lookup's subtables at position <paramref name="i"/>; the first that applies wins.</summary>
    private bool ApplyAt(LayoutTable t, Lookup l, List<Glyph> buf, int i, out int next, int depth)
    {
        next = i + 1;
        if (depth > 32)
        {
            return false;
        }

        foreach (var (type, st) in l.Subtables)
        {
            var applied = t.IsGsub
                ? ApplyGsub(t, l, type, st, buf, i, ref next, depth)
                : ApplyGpos(t, l, type, st, buf, i, ref next, depth);
            if (applied)
            {
                return true;
            }
        }

        return false;
    }

    private int ClassOf(Glyph g) => _gdefClasses != 0 ? ClassDef(_gdefClasses, g.Id) : g.Guess;

    /// <summary>Whether the lookup's flags tell it to step over this glyph.</summary>
    private bool Skip(Glyph g, Lookup l)
    {
        var flag = l.Flag;
        if ((flag & 0xFF1E) == 0)
        {
            return false;
        }

        var cls = ClassOf(g);
        if ((cls == ClassBase && (flag & 0x02) != 0) || (cls == ClassLigature && (flag & 0x04) != 0)
            || (cls == ClassMark && (flag & 0x08) != 0))
        {
            return true;
        }

        if (cls == ClassMark)
        {
            if ((flag & 0x10) != 0)
            {
                if (_gdefMarkSets == 0 || l.MarkSet >= U16(_gdefMarkSets + 2))
                {
                    return true;
                }

                var set = _gdefMarkSets + (int)U32(_gdefMarkSets + 4 + l.MarkSet * 4);
                return Coverage(set, g.Id) < 0;
            }

            if ((flag & 0xFF00) != 0)
            {
                return (flag >> 8) != ClassDef(_gdefMarkAttach, g.Id);
            }
        }

        return false;
    }

    /// <summary>
    /// Default-ignorable characters (soft hyphen, zero-width space/joiners, …) are transparent to
    /// matching: kerning and contextual rules see through them unless a rule names them explicitly.
    /// ZWNJ still blocks GSUB input sequences (that is its job); "hidden" ones (CGJ, …) block GSUB.
    /// </summary>
    private static bool Transparent(LayoutTable t, Glyph g, bool context)
    {
        if (!g.Ignorable || g.Substituted)
        {
            return false;
        }

        if (t.IsGsub)
        {
            if (g.Cp == 0x200C && !context)
            {
                return false;
            }

            if (g.Cp is 0x034F or (>= 0x180B and <= 0x180F) or (>= 0xE0020 and <= 0xE007F))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The next glyph (in direction <paramref name="dir"/>) a rule without an expected glyph acts on.</summary>
    private int Next(LayoutTable t, List<Glyph> buf, Lookup l, int i, int dir = 1)
    {
        for (var j = i + dir; j >= 0 && j < buf.Count; j += dir)
        {
            if (!Skip(buf[j], l) && !Transparent(t, buf[j], false))
            {
                return j;
            }
        }

        return -1;
    }

    /// <summary>The next glyph matching entry <paramref name="k"/> of <paramref name="seq"/>, or -1 when
    /// the first non-skippable glyph does not match.</summary>
    private int NextMatching(LayoutTable t, List<Glyph> buf, Lookup l, int i, int dir, bool context, Seq seq, int k)
    {
        for (var j = i + dir; j >= 0 && j < buf.Count; j += dir)
        {
            if (Skip(buf[j], l))
            {
                continue;
            }

            if (SeqMatches(seq, k, buf[j].Id))
            {
                return j;
            }

            if (!Transparent(t, buf[j], context))
            {
                return -1;
            }
        }

        return -1;
    }

    // ── GSUB ─────────────────────────────────────────────────────────────────────────────────

    private bool ApplyGsub(LayoutTable t, Lookup l, int type, int st, List<Glyph> buf, int i, ref int next, int depth)
    {
        var g = buf[i];
        switch (type)
        {
            case 1: // single
            {
                var cov = Coverage(st + U16(st + 2), g.Id);
                if (cov < 0)
                {
                    return false;
                }

                if (U16(st) == 1)
                {
                    g.Id = (g.Id + I16(st + 4)) & 0xFFFF;
                }
                else
                {
                    if (cov >= U16(st + 4))
                    {
                        return false;
                    }

                    g.Id = U16(st + 6 + cov * 2);
                }

                g.Substituted = true;
                next = i + 1;
                return true;
            }

            case 2: // multiple
            {
                var cov = Coverage(st + U16(st + 2), g.Id);
                if (cov < 0 || cov >= U16(st + 4))
                {
                    return false;
                }

                var seq = st + U16(st + 6 + cov * 2);
                var n = U16(seq);
                if (n == 0)
                {
                    buf.RemoveAt(i);
                    next = i;
                    return true;
                }

                g.Id = U16(seq + 2);
                g.Substituted = true;
                for (var k = 1; k < n; k++)
                {
                    buf.Insert(i + k, new Glyph { Id = U16(seq + 2 + k * 2), Guess = ClassBase, Substituted = true });
                }

                next = i + n;
                return true;
            }

            case 3: // alternate — no feature here selects an alternate, so the first one is used
            {
                var cov = Coverage(st + U16(st + 2), g.Id);
                if (cov < 0 || cov >= U16(st + 4))
                {
                    return false;
                }

                var set = st + U16(st + 6 + cov * 2);
                if (U16(set) == 0)
                {
                    return false;
                }

                g.Id = U16(set + 2);
                g.Substituted = true;
                next = i + 1;
                return true;
            }

            case 4: // ligature
            {
                var cov = Coverage(st + U16(st + 2), g.Id);
                if (cov < 0 || cov >= U16(st + 4))
                {
                    return false;
                }

                var set = st + U16(st + 6 + cov * 2);
                var n = U16(set);
                for (var k = 0; k < n; k++)
                {
                    var lig = set + U16(set + 2 + k * 2);
                    var comps = U16(lig + 2);
                    if (comps == 0)
                    {
                        continue;
                    }

                    var positions = new int[comps];
                    positions[0] = i;
                    var matched = true;
                    var components = new Seq(ByGlyph, lig + 2, 0, comps); // entry c lives at lig + 2 + 2c
                    for (var c = 1; c < comps; c++)
                    {
                        var j = NextMatching(t, buf, l, positions[c - 1], 1, false, components, c);
                        if (j < 0)
                        {
                            matched = false;
                            break;
                        }

                        positions[c] = j;
                    }

                    if (!matched)
                    {
                        continue;
                    }

                    g.Id = U16(lig);
                    g.Substituted = true;
                    if (comps > 1)
                    {
                        g.Guess = ClassLigature;
                    }

                    // Components collapse into the ligature; glyphs skipped between them stay.
                    for (var c = comps - 1; c >= 1; c--)
                    {
                        buf.RemoveAt(positions[c]);
                    }

                    next = positions[comps - 1] + 1 - (comps - 1);
                    return true;
                }

                return false;
            }

            case 5:
                return ApplyContext(t, l, st, buf, i, false, ref next, depth);
            case 6:
                return ApplyContext(t, l, st, buf, i, true, ref next, depth);
            default:
                return false; // 8 (reverse chaining single) is not used by the default feature set
        }
    }

    // ── GPOS ─────────────────────────────────────────────────────────────────────────────────

    private static int ValueSize(int format) => 2 * int.PopCount(format & 0xFF);

    private int XAdvance(int format, int valueOffset) =>
        (format & 0x04) == 0 ? 0 : I16(valueOffset + 2 * int.PopCount(format & 0x03));

    private bool ApplyGpos(LayoutTable t, Lookup l, int type, int st, List<Glyph> buf, int i, ref int next, int depth)
    {
        var g = buf[i];
        switch (type)
        {
            case 1: // single adjustment
            {
                var cov = Coverage(st + U16(st + 2), g.Id);
                if (cov < 0)
                {
                    return false;
                }

                var vf = U16(st + 4);
                if (U16(st) == 1)
                {
                    g.Adv += XAdvance(vf, st + 6);
                }
                else
                {
                    if (cov >= U16(st + 6))
                    {
                        return false;
                    }

                    g.Adv += XAdvance(vf, st + 8 + cov * ValueSize(vf));
                }

                next = i + 1;
                return true;
            }

            case 2: // pair adjustment (kerning)
            {
                var cov = Coverage(st + U16(st + 2), g.Id);
                if (cov < 0)
                {
                    return false;
                }

                var j = Next(t, buf, l, i);
                if (j < 0)
                {
                    return false;
                }

                var second = buf[j];
                int vf1 = U16(st + 4), vf2 = U16(st + 6);
                int s1 = ValueSize(vf1), s2 = ValueSize(vf2);
                int rec;
                if (U16(st) == 1)
                {
                    if (cov >= U16(st + 8))
                    {
                        return false;
                    }

                    var set = st + U16(st + 10 + cov * 2);
                    var size = 2 + s1 + s2;
                    int lo = 0, hi = U16(set) - 1;
                    rec = -1;
                    while (lo <= hi)
                    {
                        var mid = (lo + hi) >> 1;
                        var r = set + 2 + mid * size;
                        var id = U16(r);
                        if (id == second.Id)
                        {
                            rec = r + 2;
                            break;
                        }

                        if (id < second.Id)
                        {
                            lo = mid + 1;
                        }
                        else
                        {
                            hi = mid - 1;
                        }
                    }

                    if (rec < 0)
                    {
                        return false;
                    }
                }
                else
                {
                    int c1 = ClassDef(st + U16(st + 8), g.Id), c2 = ClassDef(st + U16(st + 10), second.Id);
                    int n1 = U16(st + 12), n2 = U16(st + 14);
                    if (c1 >= n1 || c2 >= n2)
                    {
                        return false;
                    }

                    rec = st + 16 + (c1 * n2 + c2) * (s1 + s2);
                }

                g.Adv += XAdvance(vf1, rec);
                second.Adv += XAdvance(vf2, rec + s1);
                // A pair that positions its second glyph consumes it; otherwise it may start the next pair.
                next = vf2 != 0 ? j + 1 : j;
                return true;
            }

            case 7:
                return ApplyContext(t, l, st, buf, i, false, ref next, depth);
            case 8:
                return ApplyContext(t, l, st, buf, i, true, ref next, depth);
            default:
                return false; // 3–6 (cursive / mark attachment) never change a Latin run's advance
        }
    }

    private void ApplyLegacyKern(List<Glyph> buf)
    {
        var nTables = U16(_kern + 2);
        var sub = _kern + 4;
        for (var t = 0; t < nTables; t++)
        {
            var length = U16(sub + 2);
            var coverage = U16(sub + 4);
            // format 0, horizontal, not minimum, not cross-stream
            if ((coverage >> 8) == 0 && (coverage & 0x07) == 0x01)
            {
                var nPairs = U16(sub + 6);
                var prev = -1;
                for (var i = 0; i < buf.Count; i++)
                {
                    if (ClassOf(buf[i]) == ClassMark)
                    {
                        continue;
                    }

                    if (prev >= 0)
                    {
                        var key = ((uint)buf[prev].Id << 16) | (uint)buf[i].Id;
                        int lo = 0, hi = nPairs - 1;
                        while (lo <= hi)
                        {
                            var mid = (lo + hi) >> 1;
                            var p = sub + 14 + mid * 6;
                            var k = U32(p);
                            if (k == key)
                            {
                                buf[prev].Adv += I16(p + 4);
                                break;
                            }

                            if (k < key)
                            {
                                lo = mid + 1;
                            }
                            else
                            {
                                hi = mid - 1;
                            }
                        }
                    }

                    prev = i;
                }
            }

            if (length == 0)
            {
                break;
            }

            sub += length;
        }
    }

    // ── (chained) contextual lookups, shared by GSUB 5/6 and GPOS 7/8 ────────────────────────

    /// <summary>One glyph sequence of a context rule: literal glyph ids, classes, or coverage tables.</summary>
    private readonly record struct Seq(int Kind, int Array, int Context, int Count);

    private const int ByGlyph = 0, ByClass = 1, ByCoverage = 2;

    private bool SeqMatches(Seq s, int k, int glyph)
    {
        var v = U16(s.Array + k * 2);
        return s.Kind switch
        {
            ByGlyph => v == glyph,
            ByClass => ClassDef(s.Context, glyph) == v,
            _ => Coverage(s.Context + v, glyph) >= 0,
        };
    }

    private bool ApplyContext(LayoutTable t, Lookup l, int st, List<Glyph> buf, int i, bool chain, ref int next, int depth)
    {
        var format = U16(st);
        var glyph = buf[i].Id;

        if (format == 3)
        {
            // One rule; every position is a coverage table. Input index 0 is the current glyph.
            int p = st + 2, btCount = 0, btArr = 0, laCount = 0, laArr = 0;
            if (chain)
            {
                btCount = U16(p);
                btArr = p + 2;
                p = btArr + btCount * 2;
            }

            var inCount = U16(p);
            int inArr, recCount, recs;
            if (chain)
            {
                inArr = p + 2;
                p = inArr + inCount * 2;
                laCount = U16(p);
                laArr = p + 2;
                p = laArr + laCount * 2;
                recCount = U16(p);
                recs = p + 2;
            }
            else
            {
                recCount = U16(p + 2);
                inArr = p + 4;
                recs = inArr + inCount * 2;
            }

            if (inCount == 0 || Coverage(st + U16(inArr), glyph) < 0)
            {
                return false;
            }

            return MatchAndApply(t, l, buf, i,
                new Seq(ByCoverage, inArr, st, inCount),
                new Seq(ByCoverage, btArr, st, btCount),
                new Seq(ByCoverage, laArr, st, laCount),
                recs, recCount, ref next, depth);
        }

        if (format != 1 && format != 2)
        {
            return false;
        }

        var cov = Coverage(st + U16(st + 2), glyph);
        if (cov < 0)
        {
            return false;
        }

        int kind, setIndex, setCountAt, btCtx = 0, inCtx = 0, laCtx = 0;
        if (format == 1)
        {
            kind = ByGlyph;
            setIndex = cov;
            setCountAt = st + 4;
        }
        else
        {
            kind = ByClass;
            if (chain)
            {
                btCtx = Abs(st, U16(st + 4));
                inCtx = Abs(st, U16(st + 6));
                laCtx = Abs(st, U16(st + 8));
                setCountAt = st + 10;
            }
            else
            {
                inCtx = Abs(st, U16(st + 4));
                setCountAt = st + 6;
            }

            setIndex = ClassDef(inCtx, glyph);
        }

        if (setIndex >= U16(setCountAt))
        {
            return false;
        }

        var setOffset = U16(setCountAt + 2 + setIndex * 2);
        if (setOffset == 0)
        {
            return false;
        }

        var set = st + setOffset;
        var ruleCount = U16(set);
        for (var r = 0; r < ruleCount; r++)
        {
            var p = set + U16(set + 2 + r * 2);
            int btCount = 0, btArr = 0, laCount = 0, laArr = 0, inCount, inArr, recCount, recs;
            if (chain)
            {
                btCount = U16(p);
                btArr = p + 2;
                p = btArr + btCount * 2;
                inCount = U16(p);
                inArr = p + 2;
                p = inArr + (inCount - 1) * 2;
                laCount = U16(p);
                laArr = p + 2;
                p = laArr + laCount * 2;
                recCount = U16(p);
                recs = p + 2;
            }
            else
            {
                inCount = U16(p);
                recCount = U16(p + 2);
                inArr = p + 4;
                recs = inArr + (inCount - 1) * 2;
            }

            if (inCount == 0)
            {
                continue;
            }

            // Rule arrays start at input index 1 (index 0 is the covered glyph), hence the -2.
            if (MatchAndApply(t, l, buf, i,
                    new Seq(kind, inArr - 2, inCtx, inCount),
                    new Seq(kind, btArr, btCtx, btCount),
                    new Seq(kind, laArr, laCtx, laCount),
                    recs, recCount, ref next, depth))
            {
                return true;
            }
        }

        return false;
    }

    private bool MatchAndApply(LayoutTable t, Lookup l, List<Glyph> buf, int i, Seq input, Seq backtrack, Seq lookahead,
        int records, int recordCount, ref int next, int depth)
    {
        var positions = new List<int>(input.Count) { i };
        for (var k = 1; k < input.Count; k++)
        {
            var j = NextMatching(t, buf, l, positions[k - 1], 1, false, input, k);
            if (j < 0)
            {
                return false;
            }

            positions.Add(j);
        }

        var at = i;
        for (var k = 0; k < backtrack.Count; k++)
        {
            at = NextMatching(t, buf, l, at, -1, true, backtrack, k);
            if (at < 0)
            {
                return false;
            }
        }

        at = positions[^1];
        for (var k = 0; k < lookahead.Count; k++)
        {
            at = NextMatching(t, buf, l, at, 1, true, lookahead, k);
            if (at < 0)
            {
                return false;
            }
        }

        // Run the rule's nested lookups, each once at its matched position. A nested substitution
        // can grow or shrink the buffer, so later positions are re-based exactly as HarfBuzz does.
        var end = positions[^1] + 1;
        for (var r = 0; r < recordCount; r++)
        {
            var seqIndex = U16(records + r * 4);
            var lookupIndex = U16(records + r * 4 + 2);
            if (seqIndex >= positions.Count || lookupIndex >= t.Lookups.Length)
            {
                continue;
            }

            var origLen = buf.Count;
            var pos = positions[seqIndex];
            if (pos >= origLen)
            {
                continue;
            }

            if (!ApplyAt(t, t.Lookups[lookupIndex], buf, pos, out _, depth + 1))
            {
                continue;
            }

            var delta = buf.Count - origLen;
            if (delta == 0)
            {
                continue;
            }

            end += delta;
            if (end < pos)
            {
                delta += pos - end;
                end = pos;
            }

            var nextIndex = seqIndex + 1;
            if (delta > 0)
            {
                for (var k = 0; k < delta; k++)
                {
                    positions.Insert(nextIndex + k, positions[nextIndex + k - 1] + 1);
                }

                nextIndex += delta;
            }
            else
            {
                var remove = Math.Min(-delta, positions.Count - nextIndex);
                positions.RemoveRange(nextIndex, remove);
                delta = -remove;
            }

            for (var k = nextIndex; k < positions.Count; k++)
            {
                positions[k] += delta;
            }
        }

        next = Math.Max(end, i);

        return true;
    }

    // ── common table primitives ──────────────────────────────────────────────────────────────

    /// <summary>Coverage index of <paramref name="glyph"/>, or -1 when not covered.</summary>
    private int Coverage(int off, int glyph)
    {
        if (off == 0)
        {
            return -1;
        }

        var format = U16(off);
        int lo = 0, hi = U16(off + 2) - 1;
        if (format == 1)
        {
            while (lo <= hi)
            {
                var mid = (lo + hi) >> 1;
                var id = U16(off + 4 + mid * 2);
                if (id == glyph)
                {
                    return mid;
                }

                if (id < glyph)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
        }
        else if (format == 2)
        {
            while (lo <= hi)
            {
                var mid = (lo + hi) >> 1;
                var r = off + 4 + mid * 6;
                if (glyph < U16(r))
                {
                    hi = mid - 1;
                }
                else if (glyph > U16(r + 2))
                {
                    lo = mid + 1;
                }
                else
                {
                    return U16(r + 4) + glyph - U16(r);
                }
            }
        }

        return -1;
    }

    /// <summary>Class of <paramref name="glyph"/> in a ClassDef table (0 when unlisted).</summary>
    private int ClassDef(int off, int glyph)
    {
        if (off == 0)
        {
            return 0;
        }

        var format = U16(off);
        if (format == 1)
        {
            var start = U16(off + 2);
            var count = U16(off + 4);
            return glyph >= start && glyph < start + count ? U16(off + 6 + (glyph - start) * 2) : 0;
        }

        if (format == 2)
        {
            int lo = 0, hi = U16(off + 2) - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) >> 1;
                var r = off + 4 + mid * 6;
                if (glyph < U16(r))
                {
                    hi = mid - 1;
                }
                else if (glyph > U16(r + 2))
                {
                    lo = mid + 1;
                }
                else
                {
                    return U16(r + 4);
                }
            }
        }

        return 0;
    }

    private int HAdvance(int glyph)
    {
        if (_numHMetrics == 0)
        {
            return 0;
        }

        return U16(_hmtx + Math.Min(glyph, _numHMetrics - 1) * 4);
    }

    // ── cmap ─────────────────────────────────────────────────────────────────────────────────

    private (int Offset, int Format) PickCmap()
    {
        if (!_tables.TryGetValue(Tag("cmap"), out var cmap))
        {
            return (0, 0);
        }

        // Preference order (HarfBuzz's): full-repertoire Unicode first, then BMP-only.
        (int Platform, int Encoding)[] order = [(3, 10), (0, 6), (0, 4), (3, 1), (0, 3), (0, 2), (0, 1), (0, 0)];
        var n = U16(cmap + 2);
        foreach (var (platform, encoding) in order)
        {
            for (var i = 0; i < n; i++)
            {
                var rec = cmap + 4 + i * 8;
                if (U16(rec) == platform && U16(rec + 2) == encoding)
                {
                    var sub = cmap + (int)U32(rec + 4);
                    var format = U16(sub);
                    if (format is 0 or 4 or 6 or 12)
                    {
                        return (sub, format);
                    }
                }
            }
        }

        return (0, 0);
    }

    private int GlyphId(int cp)
    {
        var s = _cmap;
        switch (_cmapFormat)
        {
            case 0:
                return cp < 256 ? _d[s + 6 + cp] : 0;

            case 4:
            {
                if (cp > 0xFFFF)
                {
                    return 0;
                }

                var segX2 = U16(s + 6);
                int ends = s + 14, starts = ends + segX2 + 2, deltas = starts + segX2, ranges = deltas + segX2;
                int lo = 0, hi = segX2 / 2 - 1;
                while (lo < hi)
                {
                    var mid = (lo + hi) >> 1;
                    if (U16(ends + mid * 2) < cp)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        hi = mid;
                    }
                }

                if (segX2 == 0 || U16(ends + lo * 2) < cp || U16(starts + lo * 2) > cp)
                {
                    return 0;
                }

                var rangeOffset = U16(ranges + lo * 2);
                if (rangeOffset == 0)
                {
                    return (cp + U16(deltas + lo * 2)) & 0xFFFF;
                }

                var at = ranges + lo * 2 + rangeOffset + (cp - U16(starts + lo * 2)) * 2;
                if (at + 1 >= _d.Length)
                {
                    return 0;
                }

                var g = U16(at);
                return g == 0 ? 0 : (g + U16(deltas + lo * 2)) & 0xFFFF;
            }

            case 6:
            {
                var first = U16(s + 6);
                var count = U16(s + 8);
                return cp >= first && cp < first + count ? U16(s + 10 + (cp - first) * 2) : 0;
            }

            case 12:
            {
                long lo = 0, hi = U32(s + 12) - 1L;
                while (lo <= hi)
                {
                    var mid = (lo + hi) >> 1;
                    var g = s + 16 + (int)mid * 12;
                    if (cp < U32(g))
                    {
                        hi = mid - 1;
                    }
                    else if (cp > U32(g + 4))
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        return (int)(U32(g + 8) + (uint)cp - U32(g));
                    }
                }

                return 0;
            }

            default:
                return 0;
        }
    }

    // ── byte readers ─────────────────────────────────────────────────────────────────────────

    private int Required(string tag) =>
        _tables.TryGetValue(Tag(tag), out var off)
            ? off
            : throw new InvalidDataException($"The font has no '{tag}' table.");

    private static int Abs(int tableBase, int relative) => relative == 0 ? 0 : tableBase + relative;

    private int U16(int o) => (_d[o] << 8) | _d[o + 1];

    private short I16(int o) => (short)((_d[o] << 8) | _d[o + 1]);

    private uint U32(int o) => ((uint)_d[o] << 24) | ((uint)_d[o + 1] << 16) | ((uint)_d[o + 2] << 8) | _d[o + 3];

    private static uint Tag(string s) => ((uint)s[0] << 24) | ((uint)s[1] << 16) | ((uint)s[2] << 8) | s[3];
}

/// <summary>One shaped glyph: its id in the font and its advance in font units.</summary>
internal readonly record struct ShapedGlyph(int GlyphId, int Advance);
