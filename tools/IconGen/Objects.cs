using SkiaSharp;
using static IconGen.Symbols;

namespace IconGen;

/// <summary>
/// The Arctolite house style (5.0): realistic, skeuomorphic objects on a fully transparent background, in the spirit of
/// HTC Sense's weather icons. No tile, squircle or backdrop: each app is one object (a manila folder, a glossy sun
/// behind clouds, a tear-off calendar) built from rich gradients, highlights, soft shading and a soft drop shadow that
/// is part of the transparent PNG. Every drawing works in a 256 × 256 box; <see cref="Small"/> leaves out the fine
/// detail (text lines, grooves, textures) for the 16–32 px drawings, which also get a thin dark contour so they read
/// on light, dark and busy wallpapers alike.
/// </summary>
sealed class Objects(SKCanvas c, bool small)
{
    readonly SKCanvas C = c;
    readonly bool Small = small;

    // ------------------------------------------------------------------ paint helpers

    static SKColor H(uint argb) => new(argb);
    static SKColor[] Cs(uint[] c) => c.Select(H).ToArray();
    static SKShader Lin(float x0, float y0, float x1, float y1, params uint[] c) =>
        SKShader.CreateLinearGradient(new SKPoint(x0, y0), new SKPoint(x1, y1), Cs(c), null, SKShaderTileMode.Clamp);
    static SKShader Rad(float cx, float cy, float r, params uint[] c) =>
        SKShader.CreateRadialGradient(new SKPoint(cx, cy), r, Cs(c), null, SKShaderTileMode.Clamp);
    static SKShader RadAt(float cx, float cy, float r, uint[] c, float[] pos) =>
        SKShader.CreateRadialGradient(new SKPoint(cx, cy), r, Cs(c), pos, SKShaderTileMode.Clamp);

    void F(SKPath p, SKShader s) { using var pt = new SKPaint { IsAntialias = true, Shader = s }; C.DrawPath(p, pt); s.Dispose(); }
    void F(SKPath p, uint col) { using var pt = new SKPaint { IsAntialias = true, Color = H(col) }; C.DrawPath(p, pt); }
    void St(SKPath p, float w, uint col, SKStrokeCap cap = SKStrokeCap.Round)
    {
        using var pt = new SKPaint { IsAntialias = true, Color = H(col), Style = SKPaintStyle.Stroke, StrokeWidth = w, StrokeCap = cap, StrokeJoin = SKStrokeJoin.Round };
        C.DrawPath(p, pt);
    }
    void St(SKPath p, float w, SKShader s)
    {
        using var pt = new SKPaint { IsAntialias = true, Shader = s, Style = SKPaintStyle.Stroke, StrokeWidth = w, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        C.DrawPath(p, pt); s.Dispose();
    }
    /// <summary>A blurred fill (glows, halos and contact shadows).</summary>
    void Blur(SKPath p, uint col, float sigma)
    {
        using var pt = new SKPaint { IsAntialias = true, Color = H(col), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma) };
        C.DrawPath(p, pt);
    }
    /// <summary>A soft shadow of <paramref name="p"/> cast down onto what lies under it.</summary>
    void Shadow(SKPath p, float dy = 4, float sigma = 4, uint col = 0x50000000)
    {
        using var q = new SKPath(p);
        q.Transform(SKMatrix.CreateTranslation(0, dy));
        Blur(q, col, Small ? sigma * 0.5f : sigma);
    }
    /// <summary>Glossy highlight: white fading down from the top of <paramref name="p"/>, between y0 and y1.</summary>
    void Gloss(SKPath p, float y0, float y1, uint top = 0xA0FFFFFF)
    {
        C.Save();
        C.ClipPath(p, SKClipOperation.Intersect, true);
        using var r = new SKPath(); r.AddRect(new SKRect(-10, y0, 266, y1));
        F(r, Lin(0, y0, 0, y1, top, top & 0x00FFFFFF));
        C.Restore();
    }
    /// <summary>A highlight ellipse (specular), fading out from its middle.</summary>
    void Spec(float cx, float cy, float rx, float ry, uint col = 0xC0FFFFFF)
    {
        C.Save();
        C.Translate(cx, cy); C.Scale(1, ry / rx);
        using var o = Circle(0, 0, rx);
        F(o, Rad(0, 0, rx, col, col & 0x00FFFFFF));
        C.Restore();
    }
    void Clip(SKPath p) { C.Save(); C.ClipPath(p, SKClipOperation.Intersect, true); }
    void Unclip() => C.Restore();
    /// <summary>A subtle grain over <paramref name="p"/> (leather, cardboard, felt).</summary>
    void Grain(SKPath p, float freq, byte alpha)
    {
        if (Small) return;
        Clip(p);
        using var pt = new SKPaint { Shader = SKShader.CreatePerlinNoiseFractalNoise(freq, freq, 3, 7), Color = SKColors.White.WithAlpha(alpha), BlendMode = SKBlendMode.Overlay };
        C.DrawRect(new SKRect(0, 0, 256, 256), pt);
        Unclip();
    }
    void Text(string s, float x, float y, float size, uint col, string family = "Helvetica Neue", SKFontStyle? style = null, SKTypeface? tf = null)
    {
        using var face = tf ?? SKTypeface.FromFamilyName(family, style ?? SKFontStyle.Bold);
        using var font = new SKFont(face, size) { Edging = SKFontEdging.Antialias, Subpixel = true };
        using var pt = new SKPaint { IsAntialias = true, Color = H(col) };
        C.DrawText(s, x, y, SKTextAlign.Center, font, pt);
    }
    static SKPath Rot(SKPath p, float deg, float cx, float cy) { var q = new SKPath(p); q.Transform(SKMatrix.CreateRotationDegrees(deg, cx, cy)); return q; }
    static SKPath Poly(params float[] xy) { var p = new SKPath(); p.MoveTo(xy[0], xy[1]); for (int i = 2; i < xy.Length; i += 2) p.LineTo(xy[i], xy[i + 1]); p.Close(); return p; }
    static SKPath Star4(float cx, float cy, float r, float waist = 0.16f) =>
        P(FormattableString.Invariant($"M {cx},{cy - r} Q {cx + r * waist},{cy - r * waist} {cx + r},{cy} Q {cx + r * waist},{cy + r * waist} {cx},{cy + r} Q {cx - r * waist},{cy + r * waist} {cx - r},{cy} Q {cx - r * waist},{cy - r * waist} {cx},{cy - r} Z"));
    static SKPath Ring(float cx, float cy, float r, float w) => Minus(Circle(cx, cy, r), Circle(cx, cy, r - w));

    const uint Chrome0 = 0xFFF7F8FA, Chrome1 = 0xFFC3C8CF, Chrome2 = 0xFF8C939C, Chrome3 = 0xFFE3E6EA;
    SKShader ChromeV(float y0, float y1) => SKShader.CreateLinearGradient(new(0, y0), new(0, y1), Cs([Chrome0, Chrome1, Chrome2, Chrome3]), [0, .45f, .55f, 1], SKShaderTileMode.Clamp);
    SKShader ChromeH(float x0, float x1) => SKShader.CreateLinearGradient(new(x0, 0), new(x1, 0), Cs([Chrome2, Chrome0, Chrome1, Chrome2]), [0, .3f, .7f, 1], SKShaderTileMode.Clamp);

    // ------------------------------------------------------------------ the objects

    public void Draw(string app)
    {
        switch (app)
        {
            case "Launch": Launch(); break;
            case "Home": Home(); break;
            case "Files": Files(); break;
            case "Player": Player(); break;
            case "Photos": Photos(); break;
            case "Browser": Browser(); break;
            case "Music": Music(); break;
            case "Notes": Notes(); break;
            case "Reader": Reader(); break;
            case "Calendar": Calendar(); break;
            case "Calculator": Calculator(); break;
            case "Weather": Weather(); break;
            case "Camera": Camera(); break;
            case "Clock": Clock(); break;
            case "Mail": Mail(); break;
            case "News": News(); break;
            case "Reminders": Reminders(); break;
            case "Whiteboard": Whiteboard(); break;
            case "AI": AI(); break;
            case "Maps": Maps(); break;
            case "Messages": Messages(); break;
            case "Podcasts": Podcasts(); break;
            case "Memos": Memos(); break;
            case "Translate": Translate(); break;
            case "Bible": Bible(); break;
            case "Almanac": Almanac(); break;
            case "Edges": Edges(); break;
            default: throw new ArgumentException(app);
        }
    }

    /// <summary>Arctolite: a polished, extruded sapphire A with an aurora ribbon sweeping through it.</summary>
    void Launch()
    {
        using var legs = new SKPath(); legs.MoveTo(54, 250); legs.LineTo(128, 50); legs.LineTo(202, 250);
        using var aRaw = S(legs, Small ? 60 : 52);
        using var floor = R(0, 0, 256, 218, 0);
        using var a0 = aRaw.Op(floor, SKPathOp.Intersect) ?? aRaw;
        using var arcLine = P("M 22,186 Q 128,104 234,160");
        using var gap = S(arcLine, Small ? 40 : 38);
        using var a = Minus(a0, gap);
        using var back = new SKPath(a); back.Transform(SKMatrix.CreateTranslation(0, 7));
        F(back, Lin(0, 40, 0, 226, 0xFF0B2E7A, 0xFF061A4A));
        F(a, Lin(0, 30, 0, 218, 0xFFA9CCFF, 0xFF3D8BFF, 0xFF1F5FE0, 0xFF0E3A9E));
        Gloss(a, 30, 128, 0x90FFFFFF);
        if (!Small) St(a, 2.5f, 0x40FFFFFF);
        // The aurora: a glowing ribbon, teal → cyan → violet.
        using var ribbon = S(arcLine, Small ? 22 : 20);
        if (!Small) Blur(ribbon, 0xA01DE9B6, 9);
        F(ribbon, Lin(22, 0, 234, 0, 0xFF00E6A0, 0xFF1DE9B6, 0xFF00D4FF, 0xFF8C6CFF, 0xFFE07BFF));
        Gloss(ribbon, 100, 190, 0x80FFFFFF);
    }

    void Home()
    {
        using var walls = R(52, 112, 152, 112, 6);
        F(walls, Lin(0, 112, 0, 224, 0xFFFFF4E2, 0xFFF3DDB8, 0xFFD9B98C));
        Grain(walls, 0.9f, 40);
        using var chimney = R(166, 46, 24, 50, 3);
        F(chimney, Lin(166, 0, 190, 0, 0xFFC2553A, 0xFF9E3A24));
        using var roof = P("M 18,128 L 128,34 L 238,128 Q 242,136 232,138 L 128,58 L 24,138 Q 14,136 18,128 Z");
        using var roofBody = P("M 24,128 L 128,40 L 232,128 L 214,136 L 128,64 L 42,136 Z");
        using var eave = Poly(52, 112, 128, 54, 204, 112, 204, 128, 128, 74, 52, 128);
        Shadow(roof, 6, 5, 0x60000000);
        F(roof, Lin(0, 34, 0, 138, 0xFFFFC46B, 0xFFFF8F00, 0xFFD45500));
        if (!Small)
        {
            Clip(roof);
            for (int i = 0; i < 4; i++) St(Poly(0, 70 + i * 18, 256, 70 + i * 18), 1.5f, 0x30000000);
            Unclip();
        }
        Gloss(roof, 34, 90, 0x80FFFFFF);
        // Door and two lit windows.
        using var door = P("M 112,224 L 112,172 Q 112,156 128,156 Q 144,156 144,172 L 144,224 Z");
        F(door, Lin(112, 0, 144, 0, 0xFF5A86C8, 0xFF2D5C9E));
        if (!Small) { using var knob = Circle(138, 192, 3); F(knob, 0xFFFFD54F); }
        foreach (var x in new float[] { 68, 158 })
        {
            using var w = R(x, 146, 32, 32, 4);
            F(w, Rad(x + 16, 162, 26, 0xFFFFF7C2, 0xFFFFD54F, 0xFFFFA000));
            if (!Small) { St(w, 4, 0xFFFFFFFF); St(Poly(x + 16, 146, x + 16, 178), 3, 0xFFFFFFFF); St(Poly(x, 162, x + 32, 162), 3, 0xFFFFFFFF); }
        }
    }

    void Files()
    {
        using var back = P("M 30,64 Q 30,52 42,52 L 98,52 Q 106,52 111,58 L 120,70 L 214,70 Q 226,70 226,82 L 226,204 L 30,204 Z");
        F(back, Lin(0, 52, 0, 204, 0xFFDDA54C, 0xFFB97C25));
        // Papers sticking out.
        using var p1 = Rot(R(48, 60, 160, 130, 4), -4, 128, 130);
        using var p2 = Rot(R(52, 62, 156, 130, 4), 3, 128, 130);
        foreach (var p in new[] { p1, p2 })
        {
            Shadow(p, 2, 3, 0x40000000);
            F(p, Lin(0, 60, 0, 140, 0xFFFFFFFF, 0xFFEDEDE8));
        }
        if (!Small)
        {
            Clip(p2);
            for (int i = 0; i < 3; i++) St(Rot(Poly(72, 80 + i * 10, 184, 80 + i * 10), 3, 128, 130), 2, 0x40607080);
            Unclip();
        }
        using var front = P("M 22,98 Q 21,88 32,88 L 224,88 Q 235,88 234,98 L 223,206 Q 222,218 210,218 L 46,218 Q 34,218 33,206 Z");
        Shadow(front, -3, 4, 0x40000000);
        F(front, Lin(0, 88, 0, 218, 0xFFFFDE95, 0xFFF4BE5E, 0xFFDDA03E));
        Grain(front, 0.8f, 36);
        Gloss(front, 88, 140, 0x70FFFFFF);
        St(P("M 32,91 L 224,91"), Small ? 3 : 2, 0xA0FFFFFF);
        if (!Small) St(front, 1.5f, 0x40804000);
    }

    void Player()
    {
        using var disc = Circle(128, 124, 98);
        F(disc, Rad(108, 88, 150, 0xFFFF7AA6, 0xFFF50057, 0xFF8C0033));
        St(Circle(128, 124, 96), 4, Lin(0, 26, 0, 222, 0x80FFFFFF, 0x00FFFFFF, 0x60000000));
        using var tri = P("M 102,78 Q 96,74 96,82 L 96,166 Q 96,174 102,170 L 176,129 Q 182,124 176,119 Z");
        Shadow(tri, 4, 4, 0x70500020);
        F(tri, Lin(0, 76, 0, 172, 0xFFFFFFFF, 0xFFF1E4EA));
        Clip(disc);
        Spec(128, 70, 72, 40, 0xB0FFFFFF);
        Spec(128, 200, 60, 18, 0x50FFB0D0);
        Unclip();
    }

    void Photos()
    {
        using var backFrame = Rot(R(52, 36, 152, 176, 4), -11, 128, 128);
        Shadow(backFrame, 3, 4, 0x40000000);
        F(backFrame, Lin(0, 36, 0, 212, 0xFFF6F5F1, 0xFFDEDCD5));
        if (!Small) { using var bp = Rot(R(64, 48, 128, 124, 2), -11, 128, 128); F(bp, Lin(0, 48, 0, 172, 0xFF8FB8C8, 0xFF4E7F8C)); }

        using var frame = Rot(R(46, 40, 164, 188, 4), 6, 128, 134);
        Shadow(frame, 5, 6, 0x50000000);
        F(frame, Lin(0, 40, 0, 228, 0xFFFFFFFF, 0xFFEDEBE5));
        using var photo = Rot(R(58, 52, 140, 136, 2), 6, 128, 134);
        Clip(photo);
        C.Save(); C.RotateDegrees(6, 128, 134);
        F(R(40, 40, 180, 160, 0), Lin(0, 52, 0, 160, 0xFF4FC3F7, 0xFFB3E5FC, 0xFFE0F7FA));
        using var sun = Circle(160, 86, 18); F(sun, Rad(156, 82, 20, 0xFFFFFDE7, 0xFFFFD54F, 0xFFFFA000));
        F(P("M 40,200 L 40,150 Q 80,108 118,148 Q 150,124 210,160 L 210,200 Z"), Lin(0, 110, 0, 200, 0xFF5EE0B5, 0xFF00BFA5, 0xFF00796B));
        F(P("M 40,200 L 40,176 Q 110,150 210,182 L 210,200 Z"), Lin(0, 150, 0, 200, 0xFF9CCC65, 0xFF558B2F));
        C.Restore();
        Unclip();
        St(photo, 1.5f, 0x30000000);
        Gloss(frame, 40, 120, 0x50FFFFFF);
    }

    void Browser()
    {
        using var sphere = Circle(128, 126, 100);
        F(sphere, Rad(98, 86, 160, 0xFF8AD8FF, 0xFF2979FF, 0xFF0D2A8C));
        Clip(sphere);
        using var land = Group(
            P("M 58,70 Q 90,44 122,58 Q 138,74 120,94 Q 104,100 110,122 Q 114,146 94,156 Q 76,140 74,116 Q 52,98 58,70 Z"),
            P("M 150,120 Q 180,108 206,128 Q 212,162 186,190 Q 164,198 158,172 Q 140,150 150,120 Z"),
            P("M 142,46 Q 178,40 204,70 Q 186,84 166,78 Q 148,70 142,46 Z"),
            P("M 70,190 Q 100,180 130,200 Q 120,226 90,224 Q 70,212 70,190 Z"));
        F(land, Lin(0, 40, 0, 226, 0xFF9CF08A, 0xFF4CBF4A, 0xFF1E7A34));
        if (!Small)
        {
            foreach (var rx in new float[] { 40, 76 }) St(Oval(128, 126, rx, 100), 1.6f, 0x50FFFFFF);
            foreach (var y in new float[] { 76, 126, 176 }) St(Poly(20, y, 236, y), 1.6f, 0x50FFFFFF);
        }
        // Night side and glass.
        F(R(0, 0, 256, 256, 0), RadAt(110, 100, 130, [0x00000000, 0x00000000, 0x70000A30], [0, .62f, 1]));
        Spec(96, 72, 58, 36, 0xD0FFFFFF);
        Spec(150, 200, 50, 16, 0x5080E0FF);
        Unclip();
        St(Circle(128, 126, 99), 2.5f, Lin(0, 26, 0, 226, 0xA0FFFFFF, 0x20FFFFFF, 0x80001040));
    }

    void Music()
    {
        using var disc = Circle(128, 126, 102);
        F(disc, Rad(128, 126, 102, 0xFF2C2C31, 0xFF141417, 0xFF08080A));
        Clip(disc);
        if (!Small) for (float r = 42; r < 100; r += 4.5f) St(Circle(128, 126, r), 1, 0x18FFFFFF);
        using var sheen = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateSweepGradient(new SKPoint(128, 126),
                Cs([0x00FFFFFF, 0x60FFFFFF, 0x00FFFFFF, 0x00FFFFFF, 0x00FFFFFF, 0x50FFFFFF, 0x00FFFFFF, 0x00FFFFFF]),
                [0, .08f, .18f, .5f, .5f, .58f, .68f, 1]),
        };
        C.DrawCircle(128, 126, 102, sheen);
        Unclip();
        St(Circle(128, 126, 101), Small ? 4 : 2.5f, Lin(0, 24, 0, 228, 0xC0FFFFFF, 0x30FFFFFF, 0x60FFFFFF));
        using var label = Circle(128, 126, Small ? 44 : 38);
        F(label, Rad(118, 112, 50, 0xFFFF8A9A, 0xFFFF1744, 0xFFB0102C));
        if (!Small) { St(Circle(128, 126, 26), 1.2f, 0x60FFFFFF); Text("ARCTO", 128, 112, 9, 0xD0FFFFFF); }
        using var hole = Circle(128, 126, Small ? 7 : 5);
        F(hole, Rad(128, 126, 7, 0xFF050505, 0xFF3A3A3A));
        Spec(108, 70, 46, 18, 0x40FFFFFF);
    }

    void Notes()
    {
        using var under = R(50, 36, 164, 196, 8);
        F(under, 0xFFE8C860);
        using var under2 = R(48, 34, 164, 194, 8);
        F(under2, 0xFFF5D877);
        using var page = R(44, 30, 166, 194, 8);
        Shadow(page, 2, 3, 0x30000000);
        F(page, Lin(0, 30, 0, 224, 0xFFFFF6A8, 0xFFFFE778, 0xFFFFD84A));
        if (!Small)
        {
            for (float y = 86; y < 216; y += 20) St(Poly(48, y, 206, y), 1.8f, 0x704A90D9, SKStrokeCap.Butt);
            St(Poly(76, 60, 76, 222), 2, 0xA0E53935, SKStrokeCap.Butt);
            St(P("M 86,80 q 6,-10 12,-2 t 12,0 t 12,-2 t 12,2 t 12,-2 M 86,100 q 6,-10 12,-2 t 12,0 t 12,-2 t 12,2 t 12,-2 t 12,0 t 12,-2 M 86,120 q 6,-10 12,-2 t 12,0 t 12,-2"), 3, 0xD0243A8A);
        }
        else for (float y = 96; y < 216; y += 36) St(Poly(64, y, 190, y), 8, 0x904A90D9, SKStrokeCap.Butt);
        using var bind = R(38, 20, 178, 40, 8);
        Shadow(bind, 3, 3, 0x50000000);
        F(bind, Lin(0, 20, 0, 60, 0xFFB8453A, 0xFF8E2A20, 0xFF5E160F));
        Gloss(bind, 20, 40, 0x70FFFFFF);
        Grain(bind, 1.2f, 50);
    }

    void Reader()
    {
        using var cover = P("M 18,80 Q 72,66 128,84 Q 184,66 238,80 L 238,214 Q 184,202 128,222 Q 72,202 18,214 Z");
        Shadow(cover, 5, 6, 0x50000000);
        F(cover, Lin(0, 66, 0, 222, 0xFF3DDB7E, 0xFF00A84A, 0xFF006B2E));
        Grain(cover, 1, 40);
        for (int i = 3; i >= 0; i--)
        {
            float o = i * 3;
            using var l = P(FormattableString.Invariant($"M 28,{70 + o} Q 78,{54 + o} 125,{74 + o} L 125,{204 + o} Q 78,{186 + o} 28,{198 + o} Z"));
            using var r = P(FormattableString.Invariant($"M 228,{70 + o} Q 178,{54 + o} 131,{74 + o} L 131,{204 + o} Q 178,{186 + o} 228,{198 + o} Z"));
            uint edge = i == 0 ? 0 : 0xFFD9D2C0;
            if (i == 0)
            {
                F(l, Lin(28, 0, 125, 0, 0xFFF0EADB, 0xFFFFFDF7, 0xFFD8D0BC));
                F(r, Lin(131, 0, 228, 0, 0xFFD8D0BC, 0xFFFFFDF7, 0xFFF0EADB));
            }
            else { F(l, edge); F(r, edge); }
        }
        if (!Small)
            for (int i = 0; i < 6; i++)
            {
                float y = 92 + i * 16;
                St(P(FormattableString.Invariant($"M 44,{y - 4} Q 80,{y - 12} 112,{y}")), 3, 0x40303030);
                St(P(FormattableString.Invariant($"M 144,{y} Q 176,{y - 12} 212,{y - 4}")), 3, 0x40303030);
            }
        else foreach (var y in new float[] { 104, 140 })
            {
                St(P(FormattableString.Invariant($"M 46,{y - 4} Q 80,{y - 12} 110,{y}")), 9, 0x50303030);
                St(P(FormattableString.Invariant($"M 146,{y} Q 176,{y - 12} 210,{y - 4}")), 9, 0x50303030);
            }
        F(R(108, 60, 40, 160, 0), Lin(108, 0, 148, 0, 0x00000000, 0x38000000, 0x00000000));
    }

    void Calendar()
    {
        for (int i = 2; i >= 1; i--) { using var b = R(36 + i * 2, 34 + i * 3, 184, 186, 14); F(b, i == 2 ? 0xFFC9CDD3 : 0xFFE2E5E9); }
        using var page = R(36, 34, 184, 186, 14);
        Shadow(page, 3, 4, 0x40000000);
        F(page, Lin(0, 92, 0, 220, 0xFFFFFFFF, 0xFFEEF0F3));
        using var head = Group(R(36, 34, 184, 66, 14));
        Clip(page);
        F(R(30, 30, 196, 64, 0), Lin(0, 34, 0, 94, 0xFFFF7A50, 0xFFFF3D00, 0xFFC62800));
        Gloss(R(30, 30, 196, 64, 0), 34, 64, 0x70FFFFFF);
        F(R(30, 94, 196, 4, 0), 0x30000000);
        Unclip();
        if (!Small) Text("DEC", 128, 80, 34, 0xFFFFFFFF);
        Text("17", 128, Small ? 206 : 196, Small ? 128 : 100, 0xFF2B2E33);
        foreach (var x in new float[] { 84, 172 })
        {
            using var hole = Circle(x, 46, 6); F(hole, 0xFF6A1A00);
            using var ring = R(x - 5, 18, 10, 34, 5); F(ring, ChromeH(x - 5, x + 5));
        }
    }

    void Calculator()
    {
        using var body = R(50, 20, 156, 216, 22);
        Shadow(body, 5, 6, 0x60000000);
        F(body, Lin(0, 20, 0, 236, 0xFF66737B, 0xFF3D4A52, 0xFF1F272C));
        St(R(52, 22, 152, 212, 20), 2.5f, Lin(0, 22, 0, 234, 0x80FFFFFF, 0x10FFFFFF, 0x30000000));
        using var screen = R(66, 38, 124, 48, 8);
        F(screen, Lin(0, 38, 0, 86, 0xFFC6E3B0, 0xFF95BE84));
        St(screen, 2, 0x60000000);
        if (!Small) Text("3.1416", 128, 75, 30, 0xC01E2B1B, "Menlo", SKFontStyle.Bold);
        int n = Small ? 3 : 4;
        float step = Small ? 41 : 31, sz = Small ? 34 : 25, x0 = Small ? 69 : 68, y0 = Small ? 100 : 100;
        for (int r = 0; r < n; r++)
            for (int col = 0; col < n; col++)
            {
                float x = x0 + col * step, y = y0 + r * step;
                bool op = col == n - 1;
                using var key = R(x, y, sz, sz, 6);
                using var under = R(x, y + 3, sz, sz, 6); F(under, 0xC0000000);
                F(key, op ? Lin(0, y, 0, y + sz, 0xFFFFC266, 0xFFFF9100, 0xFFE06A00) : Lin(0, y, 0, y + sz, 0xFFFFFFFF, 0xFFE3E6EA, 0xFFB9BEC5));
            }
        Gloss(body, 20, 60, 0x30FFFFFF);
    }

    void Weather()
    {
        // The sun, glossy and glowing, partly behind the clouds.
        using var sun = Circle(162, 80, 60);
        F(sun, Rad(146, 60, 80, 0xFFFFFDE0, 0xFFFFE04A, 0xFFFFA000, 0xFFF57C00));
        Clip(sun); Spec(146, 56, 36, 22, 0xC0FFFFFF); Unclip();
        St(Circle(162, 80, 59), 2, 0x60FF8F00);
        // Cloud: puffs shaded white → cool grey, a glossy top and a soft underside.
        using var cloud = Union(Circle(76, 168, 40), Circle(118, 140, 52), Circle(166, 156, 44), Circle(204, 180, 30), R(40, 166, 190, 52, 26));
        Shadow(cloud, 6, 6, 0x50203050);
        F(cloud, Lin(0, 88, 0, 218, 0xFFFFFFFF, 0xFFF1F5FA, 0xFFC5D3E3, 0xFF9DB0C8));
        Clip(cloud);
        Spec(112, 112, 40, 22, 0xD0FFFFFF);
        Spec(170, 128, 28, 14, 0xB0FFFFFF);
        Spec(72, 146, 24, 12, 0xA0FFFFFF);
        F(R(0, 0, 256, 256, 0), RadAt(128, 330, 170, [0x403A5A80, 0x003A5A80], [.55f, 1]));
        Unclip();
        if (!Small) St(cloud, 1.5f, 0x30304A70);
    }

    void Camera()
    {
        using var body = R(22, 70, 212, 146, 24);
        using var hump = P("M 82,74 L 92,46 Q 94,40 100,40 L 156,40 Q 162,40 164,46 L 174,74 Z");
        Shadow(Union(body, hump), 5, 6, 0x60000000);
        F(hump, Lin(0, 40, 0, 74, Chrome0, Chrome1, Chrome2));
        F(body, Lin(0, 70, 0, 216, 0xFF45454B, 0xFF26262A, 0xFF121214));
        Clip(body);
        F(R(0, 60, 256, 40, 0), ChromeV(70, 100));
        F(R(0, 196, 256, 30, 0), Lin(0, 196, 0, 216, Chrome1, Chrome2));
        Unclip();
        Grain(R(22, 100, 212, 96, 0), 1.4f, 60);
        St(body, 2, Lin(0, 70, 0, 216, 0x90FFFFFF, 0x00FFFFFF, 0x40FFFFFF));
        using var shutter = R(184, 58, 32, 16, 5); F(shutter, Lin(0, 58, 0, 74, 0xFFF39CFF, 0xFFD500F9, 0xFF8E00A8));
        if (!Small) { using var flash = R(36, 78, 34, 16, 4); F(flash, Lin(0, 78, 0, 94, 0xFFFFFFFF, 0xFFCFD6DE)); }
        // The lens: a chrome barrel, black rings, deep glass with violet and cyan reflections.
        using var outer = Circle(128, 146, 64);
        Shadow(outer, 3, 4, 0x80000000);
        F(outer, Lin(0, 82, 0, 210, Chrome0, Chrome1, Chrome2, Chrome3));
        using var mid = Circle(128, 146, 54); F(mid, Rad(128, 146, 54, 0xFF2A2A30, 0xFF0C0C0E));
        if (!Small) St(Circle(128, 146, 49), 1.2f, 0x40FFFFFF);
        using var glass = Circle(128, 146, 42);
        F(glass, Rad(116, 132, 52, 0xFF7A4BC8, 0xFF2A1352, 0xFF07040E));
        Clip(glass);
        Spec(150, 170, 26, 14, 0x9000E5FF);
        Spec(110, 124, 22, 14, 0x90E040FB);
        Unclip();
        Spec(112, 126, 10, 7, 0xF0FFFFFF);
    }

    void Clock()
    {
        foreach (var (x, dir) in new[] { (84f, -1f), (172f, 1f) })
            St(Poly(x, 200, x + dir * 22, 230), 11, ChromeH(x - 30, x + 30));
        using var bells = Union(Rot(P("M 30,78 A 40,40 0 0 1 104,40 Z"), 0, 0, 0), P("M 152,40 A 40,40 0 0 1 226,78 Z"));
        Shadow(bells, 2, 3, 0x40000000);
        F(bells, Lin(0, 20, 0, 80, Chrome0, Chrome1, Chrome2));
        St(Poly(128, 46, 128, 30), 8, Chrome2);
        using var knob = Circle(128, 28, 9); F(knob, Rad(124, 24, 12, Chrome0, Chrome2));
        using var body = Circle(128, 136, 90);
        Shadow(body, 5, 6, 0x60000000);
        F(body, Rad(104, 100, 130, 0xFF9AA8FF, 0xFF3D5AFE, 0xFF15238A));
        Clip(body); Spec(110, 66, 52, 22, 0x90FFFFFF); Unclip();
        using var face = Circle(128, 138, 70);
        F(face, Rad(120, 124, 80, 0xFFFFFFFF, 0xFFF2F3F7, 0xFFD5D9E3));
        St(face, 3, 0x40000040);
        for (int i = 0; i < 12; i++)
        {
            if (Small && i % 3 != 0) continue;
            float a = i * MathF.PI / 6;
            float r0 = i % 3 == 0 ? 52 : 57;
            St(Poly(128 + MathF.Sin(a) * r0, 138 - MathF.Cos(a) * r0, 128 + MathF.Sin(a) * 63, 138 - MathF.Cos(a) * 63), i % 3 == 0 ? 5 : 3, 0xFF2B2E3A);
        }
        St(Poly(128, 138, 96, 118), Small ? 11 : 8, 0xFF20232E);
        St(Poly(128, 138, 168, 102), Small ? 9 : 6, 0xFF20232E);
        if (!Small) St(Poly(128, 138, 118, 186), 2.5f, 0xFFE53935);
        using var cap = Circle(128, 138, 6); F(cap, 0xFFE53935);
        Clip(face); Spec(118, 96, 50, 24, 0x60FFFFFF); Unclip();
    }

    void Mail()
    {
        C.Save(); C.RotateDegrees(-6, 128, 132);
        using var env = R(20, 60, 216, 146, 10);
        Shadow(env, 5, 6, 0x50000000);
        F(env, Lin(0, 60, 0, 206, 0xFFFFFFFF, 0xFFF1F3F6, 0xFFDCE1E8));
        // Airmail border: red and blue stripes around the edge.
        using var band = Minus(env, R(Small ? 34 : 30, Small ? 74 : 70, Small ? 188 : 196, Small ? 118 : 126, 4));
        Clip(band);
        for (int i = -20; i < 40; i++)
        {
            using var s = Poly(i * 16, 40, i * 16 + 8, 40, i * 16 - 160, 240, i * 16 - 168, 240);
            F(s, (i & 1) == 0 ? 0xFFE53935 : 0xFF1E5BD8);
        }
        Unclip();
        St(P("M 34,74 L 128,142 L 222,74"), 3, 0x30000000);
        if (!Small)
        {
            St(Circle(146, 110, 20), 2, 0x60505A68);
            St(P("M 116,104 q 8,-6 16,0 t 16,0 t 16,0 M 116,116 q 8,-6 16,0 t 16,0 t 16,0"), 2, 0x60505A68);
        }
        using var stamp = R(166, 78, 46, 56, 2);
        Shadow(stamp, 1, 2, 0x50000000);
        F(stamp, 0xFFFFFFFF);
        using var art = R(171, 83, 36, 46, 1);
        F(art, Lin(0, 83, 0, 129, 0xFF6EF6FF, 0xFF00B8D4, 0xFF00838F));
        if (!Small) { F(P("M 171,129 L 184,108 L 192,118 L 198,110 L 207,129 Z"), 0xE0FFFFFF); St(stamp, 2, 0xFFDDE3EA); }
        C.Restore();
    }

    void News()
    {
        using var back = Rot(R(40, 30, 190, 190, 4), 6, 128, 128);
        Shadow(back, 3, 4, 0x40000000);
        F(back, Lin(0, 30, 0, 220, 0xFFEDE7D6, 0xFFD6CDB6));
        C.Save(); C.RotateDegrees(-4, 128, 128);
        using var page = R(28, 36, 196, 190, 4);
        Shadow(page, 4, 5, 0x50000000);
        F(page, Lin(28, 0, 224, 0, 0xFFFFFCF2, 0xFFF4EEDF, 0xFFE2D9C3));
        Grain(page, 1.5f, 30);
        if (!Small)
        {
            Text("The Daily", 126, 76, 34, 0xFF1A1A1A, "Times New Roman", SKFontStyle.Bold);
            St(Poly(40, 88, 212, 88), 2, 0xFF1A1A1A, SKStrokeCap.Butt);
            St(Poly(40, 93, 212, 93), 1, 0xFF1A1A1A, SKStrokeCap.Butt);
            for (int i = 0; i < 6; i++) St(Poly(126, 108 + i * 11, 210, 108 + i * 11), 4, 0x60404040, SKStrokeCap.Butt);
            for (int i = 0; i < 4; i++) St(Poly(42, 180 + i * 11, 210, 180 + i * 11), 4, 0x60404040, SKStrokeCap.Butt);
        }
        else
        {
            F(R(40, 50, 172, 24, 3), 0xFF2A2A2A);
            for (int i = 0; i < 2; i++) St(Poly(126, 120 + i * 30, 210, 120 + i * 30), 12, 0x70404040, SKStrokeCap.Butt);
            St(Poly(42, 196, 210, 196), 12, 0x70404040, SKStrokeCap.Butt);
        }
        using var photo = R(42, 102, 74, 64, 2);
        F(photo, Lin(0, 102, 0, 166, 0xFFFFB26B, 0xFFFF6D00, 0xFFC43C00));
        if (!Small) { using var dot = Circle(96, 120, 9); F(dot, 0xC0FFF3D0); F(P("M 42,166 L 66,132 L 84,150 L 96,140 L 116,166 Z"), 0x90501A00); }
        F(R(120, 36, 16, 190, 0), Lin(120, 0, 136, 0, 0x00000000, 0x20000000, 0x00000000));
        C.Restore();
    }

    void Reminders()
    {
        using var board = R(40, 28, 176, 206, 16);
        Shadow(board, 5, 6, 0x60000000);
        F(board, Lin(0, 28, 0, 234, 0xFFC08A55, 0xFF94613A, 0xFF6A4022));
        Grain(board, 1.1f, 70);
        St(R(41, 29, 174, 204, 15), 2, 0x40FFFFFF);
        using var paper = R(54, 50, 148, 170, 3);
        Shadow(paper, 2, 2, 0x50000000);
        F(paper, Lin(0, 50, 0, 220, 0xFFFFFFFF, 0xFFF0F1F2));
        float[] rows = Small ? [100, 150, 196] : [96, 136, 176];
        for (int i = 0; i < rows.Length; i++)
        {
            float y = rows[i];
            using var box = R(66, y - 15, 28, 28, 6);
            bool done = i < 2;
            F(box, done ? Lin(0, y - 15, 0, y + 13, 0xFF9CFF57, 0xFF64DD17, 0xFF33A000) : Lin(0, y - 15, 0, y + 13, 0xFFFFFFFF, 0xFFE5E7EA));
            if (!done) St(box, 2.5f, 0xFF9AA0A8);
            else St(P(FormattableString.Invariant($"M 72,{y - 1} L 78,{y + 6} L 89,{y - 8}")), Small ? 6 : 4.5f, 0xFFFFFFFF);
            St(Poly(106, y - 1, Small ? 186 : (i == 2 ? 160 : 186), y - 1), Small ? 10 : 7, done ? 0x60606870 : 0x90404850);
        }
        using var clip = R(90, 18, 76, 40, 9);
        using var loop = Minus(R(108, 6, 40, 24, 10), R(118, 12, 20, 10, 5));
        Shadow(clip, 4, 3, 0x60000000);
        F(loop, Lin(0, 6, 0, 30, Chrome0, Chrome2));
        F(clip, ChromeV(18, 58));
        St(clip, 1.5f, 0x40000000);
    }

    void Whiteboard()
    {
        using var frame = R(16, 30, 224, 164, 10);
        Shadow(frame, 5, 6, 0x50000000);
        F(frame, Lin(0, 30, 0, 194, 0xFFF2F4F6, 0xFFB7BEC7, 0xFF8F98A3));
        using var surface = R(26, 40, 204, 144, 4);
        F(surface, Lin(26, 40, 230, 184, 0xFFFFFFFF, 0xFFF3F6F9, 0xFFE4EAF0));
        Clip(surface);
        F(Poly(80, 40, 130, 40, 70, 184, 20, 184), 0x50FFFFFF);
        St(P("M 44,110 Q 64,60 86,100 T 128,96 T 168,80"), Small ? 10 : 6, 0xFFF500A0);
        if (!Small) { St(Circle(184, 84, 22), 5, 0xFF2962FF); St(P("M 48,152 L 120,152 M 108,142 L 120,152 L 108,162"), 5, 0xFF00A884); }
        Unclip();
        using var tray = R(46, 192, 164, 10, 4); F(tray, Lin(0, 192, 0, 202, Chrome0, Chrome2));
        // A pink marker lying across the corner.
        C.Save(); C.RotateDegrees(-32, 170, 190);
        using var barrel = R(110, 176, 112, 30, 12);
        using var tip = P("M 112,180 L 90,191 L 112,202 Z");
        Shadow(Union(barrel, tip), 6, 5, 0x60000000);
        F(tip, Lin(0, 180, 0, 202, 0xFFFF6FD0, 0xFF9C0068));
        F(barrel, Lin(0, 176, 0, 206, 0xFFFF7AD4, 0xFFF500A0, 0xFF9C0068));
        using var label = R(136, 176, 44, 30, 0); F(label, Lin(0, 176, 0, 206, 0xFFFFFFFF, 0xFFDDE1E6));
        using var cap = R(186, 174, 40, 34, 10); F(cap, Lin(0, 174, 0, 208, 0xFFFF5CC8, 0xFFC70082, 0xFF7A0050));
        Gloss(barrel, 176, 190, 0x90FFFFFF);
        C.Restore();
    }

    void AI()
    {
        using var orb = Circle(128, 128, 84);
        F(orb, Rad(106, 98, 130, 0xFFE2D8FF, 0xFF8C5CFF, 0xFF5A2BD8, 0xFF240A78));
        Clip(orb);
        Spec(160, 168, 60, 44, 0x90FF5CC8);
        Spec(92, 170, 40, 30, 0x7000E5FF);
        Unclip();
        using var star = Star4(128, 128, 62, 0.14f);
        if (!Small) Blur(star, 0xC0FFFFFF, 8);
        F(star, Rad(128, 128, 62, 0xFFFFFFFF, 0xFFFFF5C0, 0xFFFFD54F));
        using var s2 = Star4(182, 70, 22, 0.16f);
        F(s2, Rad(182, 70, 22, 0xFFFFFFFF, 0xFFFFD54F));
        Clip(orb); Spec(100, 76, 44, 22, 0xB0FFFFFF); Unclip();
        St(Circle(128, 128, 83), 2, Lin(0, 44, 0, 212, 0x80FFFFFF, 0x10FFFFFF, 0x60FFB0FF));
    }

    void Maps()
    {
        float[] xs = [22, 93, 163, 234];
        using var sheet = Poly(22, 70, 93, 56, 163, 70, 234, 56, 234, 214, 163, 228, 93, 214, 22, 228);
        Shadow(sheet, 5, 6, 0x50000000);
        F(sheet, 0xFFEFF1E2);
        Clip(sheet);
        F(P("M 0,150 Q 60,130 90,170 Q 120,210 170,200 L 170,260 L 0,260 Z"), Lin(0, 130, 0, 240, 0xFF8FD3FF, 0xFF4FA8E8));
        F(P("M 150,50 Q 200,70 260,60 L 260,130 Q 210,140 170,110 Z"), 0xFFB5E3A0);
        F(Circle(60, 92, 26), 0xFFB5E3A0);
        St(P("M 0,120 Q 90,110 130,140 T 260,150"), Small ? 10 : 7, 0xFFFFFFFF);
        St(P("M 0,120 Q 90,110 130,140 T 260,150"), Small ? 5 : 3, 0xFFFFC107);
        if (!Small) St(P("M 110,40 L 120,240 M 200,40 Q 190,140 220,240"), 4, 0xFFFFFFFF);
        // Folds: each panel shaded by how it faces the light.
        F(Poly(22, 70, 93, 56, 93, 214, 22, 228), Lin(22, 0, 93, 0, 0x10FFFFFF, 0x20000000));
        F(Poly(93, 56, 163, 70, 163, 228, 93, 214), Lin(93, 0, 163, 0, 0x30FFFFFF, 0x05FFFFFF));
        F(Poly(163, 70, 234, 56, 234, 214, 163, 228), Lin(163, 0, 234, 0, 0x08000000, 0x30000000));
        Unclip();
        if (!Small) St(sheet, 1.5f, 0x30000000);
        // The red pin.
        using var pinShadow = Oval(150, 168, 16, 6); Blur(pinShadow, 0x60000000, 3);
        using var pin = P("M 150,168 C 140,138 116,118 116,90 A 34,34 0 1 1 184,90 C 184,118 160,138 150,168 Z");
        F(pin, Rad(138, 76, 70, 0xFFFF8A80, 0xFFFF1744, 0xFFA00020));
        using var dot = Circle(150, 90, 13); F(dot, Rad(146, 86, 14, 0xFFFFFFFF, 0xFFE8E8EE));
        Clip(pin); Spec(138, 70, 18, 10, 0xA0FFFFFF); Unclip();
    }

    void Messages()
    {
        using var back = Union(R(20, 34, 150, 104, 52), P("M 46,120 Q 34,148 18,154 Q 52,152 70,132 Z"));
        Shadow(back, 4, 5, 0x40000000);
        F(back, Lin(0, 34, 0, 154, 0xFFFFFFFF, 0xFFE8EDF2, 0xFFC9D2DC));
        Gloss(back, 34, 80, 0x80FFFFFF);
        using var front = Union(R(84, 96, 154, 110, 55), P("M 212,186 Q 226,214 242,220 Q 208,220 188,198 Z"));
        Shadow(front, 5, 6, 0x50000000);
        F(front, Lin(0, 96, 0, 220, 0xFF7CF5AE, 0xFF00D25B, 0xFF009A40));
        Clip(front); Spec(160, 112, 62, 18, 0xB0FFFFFF); Unclip();
        foreach (var x in new float[] { 128, 161, 194 })
        {
            using var d = Circle(x, 152, Small ? 12 : 10);
            F(d, Lin(0, 142, 0, 162, 0xFFFFFFFF, 0xFFDCF5E6));
        }
    }

    void Podcasts()
    {
        using var baseO = Oval(128, 224, 56, 12); F(baseO, Lin(0, 212, 0, 236, 0xFF5A5F68, 0xFF1E2126));
        St(Poly(128, 186, 128, 220), 14, ChromeH(118, 138));
        St(P("M 66,106 Q 66,186 128,186 Q 190,186 190,106"), 10, ChromeH(60, 196));
        using var capsule = R(80, 20, 96, 146, 48);
        Shadow(capsule, 5, 6, 0x60000000);
        F(capsule, ChromeH(80, 176));
        Clip(capsule);
        if (!Small)
            for (float d = -200; d < 300; d += 8)
            {
                St(Poly(d, 0, d + 200, 200), 1.6f, 0x50202028);
                St(Poly(d + 200, 0, d, 200), 1.6f, 0x50202028);
            }
        else for (float y = 34; y < 100; y += 16) St(Poly(70, y, 190, y), 4, 0x60202028);
        F(R(70, 102, 120, 22, 0), Lin(0, 102, 0, 124, 0xFFB388FF, 0xFF6200EA, 0xFF34008A));
        F(R(70, 124, 120, 50, 0), ChromeH(80, 176));
        Spec(104, 66, 12, 40, 0xA0FFFFFF);
        Unclip();
        St(capsule, 2, 0x40000000);
    }

    void Memos()
    {
        using var body = R(64, 18, 128, 218, 34);
        Shadow(body, 5, 6, 0x60000000);
        F(body, Lin(64, 0, 192, 0, 0xFFB71C1C, 0xFFFF5252, 0xFFFF8A80, 0xFFE53935, 0xFFA01818));
        Gloss(body, 18, 70, 0x60FFFFFF);
        if (!Small)
            for (int r = 0; r < 4; r++)
                for (int col = 0; col < 6; col++)
                {
                    using var h = Circle(93 + col * 14, 40 + r * 11, 3.2f); F(h, 0xA0400000);
                }
        else F(R(88, 34, 80, 34, 8), 0x80400000);
        using var screen = R(82, 84, 92, 56, 10);
        F(screen, Lin(0, 84, 0, 140, 0xFF2A3038, 0xFF0D1014));
        float[] bars = [10, 22, 34, 18, 40, 26, 14, 30, 20, 8];
        int nb = Small ? 5 : bars.Length;
        for (int i = 0; i < nb; i++)
        {
            float hgt = Small ? bars[i * 2 + 1] : bars[i];
            float x = Small ? 96 + i * 16 : 92 + i * 8;
            St(Poly(x, 112 - hgt / 2, x, 112 + hgt / 2), Small ? 8 : 4.5f, Lin(0, 92, 0, 132, 0xFF7CF7FF, 0xFFFF8A80));
        }
        Spec(110, 92, 26, 6, 0x50FFFFFF);
        using var ring = Circle(128, 186, 28); F(ring, Lin(0, 158, 0, 214, Chrome0, Chrome1, Chrome2));
        using var btn = Circle(128, 186, 19); F(btn, Rad(122, 178, 24, 0xFFFF8080, 0xFFD50000, 0xFF7F0000));
        Spec(124, 178, 9, 5, 0xB0FFFFFF);
    }

    void Translate()
    {
        using var back = Union(R(18, 28, 138, 116, 28), P("M 40,128 L 30,170 L 76,138 Z"));
        Shadow(back, 4, 5, 0x40000000);
        F(back, Lin(0, 28, 0, 170, 0xFFFFFFFF, 0xFFE9EDF2, 0xFFCBD3DE));
        Gloss(back, 28, 70, 0x80FFFFFF);
        using var cjk = SKFontManager.Default.MatchCharacter('文');
        if (!Small || true) Text("文", 86, 112, Small ? 84 : 72, 0xFF283593, tf: cjk);
        using var front = Union(R(100, 92, 138, 118, 28), P("M 214,196 L 228,238 L 180,206 Z"));
        Shadow(front, 5, 6, 0x50000000);
        F(front, Lin(0, 92, 0, 238, 0xFF8C9CFF, 0xFF304FFE, 0xFF1A2AA8));
        Clip(front); Spec(168, 104, 56, 16, 0xA0FFFFFF); Unclip();
        Text("A", 169, 180, Small ? 100 : 84, 0xFFFFFFFF);
    }

    void Bible()
    {
        using var pages = R(54, 30, 160, 202, 8);
        Shadow(pages, 5, 6, 0x60000000);
        F(pages, Lin(54, 0, 214, 0, 0xFFFFE9A0, 0xFFE8B830, 0xFFB8860B));
        if (!Small) for (float y = 40; y < 226; y += 5) St(Poly(200, y, 213, y), 0.8f, 0x50805000, SKStrokeCap.Butt);
        using var cover = R(38, 22, 164, 202, 12);
        Shadow(cover, 2, 3, 0x40000000);
        F(cover, Lin(0, 22, 0, 224, 0xFFA02050, 0xFF7A1038, 0xFF4A0820));
        Grain(cover, 1.4f, 90);
        F(R(38, 22, 22, 202, 0), Lin(38, 0, 60, 0, 0x50000000, 0x00000000));
        if (!Small) St(R(68, 34, 122, 178, 6), 1.5f, 0x90E8B830);
        using var cross = Union(R(112, 56, 20, 116, 3), R(84, 88, 76, 20, 3));
        Shadow(cross, 2, 2, 0x80000000);
        F(cross, Lin(0, 56, 0, 172, 0xFFFFF0B0, 0xFFE8B830, 0xFFA87808));
        Gloss(cover, 22, 70, 0x30FFFFFF);
        using var ribbon = P("M 150,220 L 150,246 L 158,240 L 166,246 L 166,220 Z");
        F(ribbon, Lin(150, 0, 166, 0, 0xFFE8B830, 0xFFB8860B));
    }

    void Almanac()
    {
        using var moon = Minus(Circle(112, 132, 88), Circle(162, 104, 76));
        Shadow(moon, 4, 5, 0x40000000);
        F(moon, Rad(70, 120, 140, 0xFFFFFBE0, 0xFFFFE170, 0xFFF0B400, 0xFFC08000));
        if (!Small)
        {
            Clip(moon);
            foreach (var (x, y, r) in new[] { (52f, 140f, 10f), (74f, 186f, 8f), (96f, 204f, 6f), (46f, 104f, 6f) })
            {
                using var cr = Circle(x, y, r); F(cr, Rad(x + 2, y + 2, r, 0x30804000, 0x10804000));
                St(Circle(x, y, r), 1.2f, 0x30FFFFFF);
            }
            Spec(60, 112, 18, 30, 0x80FFFFFF);
            Unclip();
        }
        using var s1 = Star4(184, 160, 30, 0.15f);
        using var s2 = Star4(204, 72, 18, 0.16f);
        using var s3 = Star4(150, 214, 12, 0.18f);
        foreach (var s in new[] { s1, s2, s3 })
        {
            if (!Small) Blur(s, 0x90FFFFFF, 5);
            F(s, Rad(184, 140, 120, 0xFFFFFFFF, 0xFFD1C4FF, 0xFF9575CD));
        }
    }

    void Edges()
    {
        using var tab = R(44, 18, 152, 220, 22);
        Shadow(tab, 5, 6, 0x60000000);
        F(tab, Lin(0, 18, 0, 238, 0xFF3C424C, 0xFF1A1D22, 0xFF0C0E10));
        St(R(45, 19, 150, 218, 21), 2.5f, Lin(0, 18, 0, 238, Chrome0, Chrome2, Chrome1));
        using var screen = R(56, 32, 128, 192, 8);
        F(screen, Lin(56, 32, 184, 224, 0xFF6EF0FF, 0xFF00B8D4, 0xFF006B7A));
        Clip(screen);
        if (!Small)
            for (int r = 0; r < 4; r++)
                for (int col = 0; col < 3; col++)
                {
                    using var ic = R(66 + col * 26, 46 + r * 30, 18, 18, 5); F(ic, 0x40FFFFFF);
                }
        // The edge panel sliding in on the right.
        using var panel = R(150, 32, 34, 192, 0);
        F(panel, Lin(150, 0, 184, 0, 0x90FFFFFF, 0xD0FFFFFF));
        Spec(80, 40, 70, 30, 0x40FFFFFF);
        Unclip();
        // A big arrow swiping in from the edge.
        using var arrow = P("M 226,110 L 132,110 L 132,88 L 82,128 L 132,168 L 132,146 L 226,146 Q 236,146 236,136 L 236,120 Q 236,110 226,110 Z");
        Shadow(arrow, 4, 4, 0x70000000);
        F(arrow, Lin(0, 88, 0, 168, 0xFFFFFFFF, 0xFFE0F7FA, 0xFFB2EBF2));
        St(arrow, Small ? 3 : 2, 0xFF00838F);
    }
}
