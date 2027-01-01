using Avalonia.Headless;
using Avalonia.Input.Raw;
using Arctolite.UI.Apps.Reader;

namespace Arctolite.Checks;

/// <summary>Pages that follow the finger: held, moved, pushed back, let go of, in PDFs, ebooks and comics; and the guided view, which can be dragged about freely.</summary>
static partial class Checks
{
    static async Task<string> Ptr(string kind, double x, double y, string more = "") => await Js($"(()=>{{const e=new PointerEvent('{kind}',{{clientX:{x:0},clientY:{y:0},button:0,buttons:{(kind == "pointerup" ? 0 : 1)},pointerType:'mouse',bubbles:true,cancelable:true}});(document.elementFromPoint({x:0},{y:0})||document.body).dispatchEvent(e);return 1}})()");
    static double Lifted => R.View switch { PdfBookView p => p.Grab.Turner?.Turned ?? -1, ComicBookView c => c.Grab.Turner?.Turned ?? -1, WebBookView w => w.Held?.Turned ?? -1, _ => -1 };
    static string Where => R.View is WebBookView w ? $"{w.Place.Chapter}:{w.Progress:0.0000}" : R.View!.Status;

    /// <summary>Drags with a real pointer over what the app draws, with script events over a web page. The pointer goes down beside any words.</summary>
    static async Task Hold(double from, double to, Func<Task>? held = null, double back = double.NaN, int steps = 8)
    {
        var view = R.View!; var host = view is PdfBookView p ? p.Face : view is ComicBookView c ? c.Face : (Control)Web.Pane; double w = host.Bounds.Width, y = view is WebBookView ? host.Bounds.Height - 22 : 300; bool web = view is WebBookView; Point P2(double x) => host.TranslatePoint(new Point(x, y), D.W) ?? default;
        async Task Go(double x) { if (web) await Ptr("pointermove", x, y); else D.W.MouseMove(P2(x)); await D.Pump(30); }
        double a = from * w, b = to * w; if (web) await Ptr("pointerdown", a, y); else { D.W.MouseMove(P2(a)); D.W.MouseDown(P2(a), MouseButton.Left); } for (int i = 1; i <= steps; i++) await Go(a + (b - a) * i / steps); if (web) await D.Until(() => Lifted >= 0, 1500); await D.Pump(150); if (held is not null) await held(); if (!double.IsNaN(back)) { for (int i = 1; i <= steps; i++) await Go(b + (back * w - b) * i / steps); b = back * w; } await D.Pump(140);
        if (web) await Ptr("pointerup", b, y); else D.W.MouseUp(P2(b), MouseButton.Left); await D.Pump(700); if (web) await D.Until(() => Ready() && Lifted < 0, 3000); await D.Pump(200);
    }

    static async Task Follow()
    {
        S.Scroll = false; S.PdfScroll = false; S.PdfTwo = false; S.ComicGuided = false; S.ComicSpreads = 1; S.ComicFit = 0; S.ComicRtl = false; var pic = Books.Png(300, 200, c => c.Clear(SkiaSharp.SKColors.SeaGreen)); var words = string.Concat(Enumerable.Range(0, 60).Select(i => $"<p>{Books.Line(i, 45)}</p>"));
        Make("f.mobi", Kindle($"<html><head></head><body><h1>Chapter A</h1>{words}<mbp:pagebreak/><h1>Chapter B</h1>{words}</body></html>", pic)); Books.Epub(At("f.epub"), "Following", Books.Chapter(1, 40), Books.Chapter(2, 10)); Keep(At("f.epub")); Make("f.pdf", Books.Pdf(8, "Following")); Books.Zip(At("f.cbz"), Enumerable.Range(1, 6).Select(i => ($"p{i}.png", (object)Books.ComicPage(i))).ToArray()); Keep(At("f.cbz"));
        foreach (var f in new[] { "f.pdf", "f.cbz", "f.epub", "f.mobi" }.Where(f => Environment.GetEnvironmentVariable("BOOKS") is not { } b || b.Split(',').Contains(f))) foreach (var how in new[] { 1, 0 })
        {
            S.PageTurn = how; await Open(At(f)); R.View!.GoTo(new BookPlace()); await D.Pump(500); var name = f[2..] + ", " + Names[how]; bool web = R.View is WebBookView; var first = Where; bool inside = web && how == 0; // (a slide inside a chapter is the page's own scrolling)
            double part = 0, more = 0, back = 0; async Task<double> Now() => inside ? double.Parse(await Js("document.scrollingElement.scrollLeft"), System.Globalization.CultureInfo.InvariantCulture) / Web.Pane.Bounds.Width : Lifted;
            await Hold(0.97, 0.7, async () => { part = await Now(); await Page($"f-{f[2..]}-{Names[how]}-1"); }, back: 0.95); D.Is(part is > 0.05 and < 0.9 && Where == first && Lifted < 0, name + ": it follows the pointer, and pushed back it stays on the page", $"{part:0.00}, {first} → {Where}");
            await Hold(0.97, 0.3, async () => { more = await Now(); await Page($"f-{f[2..]}-{Names[how]}-2"); }); var second = Where; D.Is(more > part + 0.1 && second != first, name + ": dragged far enough it turns", $"{more:0.00}, {first} → {second}"); if (web) await Page($"f-{f[2..]}-{Names[how]}-3");
            await Hold(0.03, 0.75, async () => { back = await Now(); await Page($"f-{f[2..]}-{Names[how]}-4"); }); D.Is(Where == first, name + ": and back the other way", $"{back:0.00}, {second} → {Where}");
            if (!web) continue; R.View!.GoTo(new BookPlace { Chapter = 0, Fraction = 0.99999 }); await D.Pump(500); double at = -1; await Hold(0.97, 0.35, async () => { at = Lifted; await Page($"f-{f[2..]}-{Names[how]}-5"); }); D.Is(at > 0.1 && Web.Place.Chapter == 1, name + ": also into the next chapter", $"{at:0.00}, {Where}");
            await Hold(0.03, 0.75); D.Is(Web.Place.Chapter == 0 && Web.Place.Fraction > 0.7, name + ": and out of it, to the last page", Where); var before = Where; await Hold(0.97, 0.75); D.Is(Where == before && Ready(), name + ": let go too early between chapters, the page stays", before + " → " + Where);
            await Js("for(let i=0;i<7;i++)setTimeout(()=>document.body.dispatchEvent(new WheelEvent('wheel',{deltaX:-14,clientX:400,clientY:300,bubbles:true,cancelable:true})),i*30)"); await D.Pump(1300); D.Is(Web.Place.Chapter == 0 && Where != before, name + ": two fingers turn it back by one page", before + " → " + Where);
        }
        if (Environment.GetEnvironmentVariable("BOOKS") is { } only && !only.Contains("f.cbz") && !only.Contains("f.pdf")) return;
        if (R.View is not null) await Home(); S.PageTurn = 1; await Open(At("f.pdf")); await Push(P.Face, -160, 0); await D.Pump(700); D.Is(P.Place.Page == 1, "PDF: two fingers turn one page", P.Status); await ReadWords(); var on = P.Map.Visible(P.Offset).First().At; var spot = P.Face.TranslatePoint(new Point(on.X + on.Width * 0.55, on.Y + on.Height * (792 - 645) / 792.0), D.W) ?? default; await D.Drag(spot, spot + new Vector(-160, 0)); D.Is(P.Place.Page == 1 && P.HasSelection, "dragging over words still selects them", P.SelectedText); await D.Key(Key.Escape);
        await D.Key(Key.OemPlus, Cmd); await D.Key(Key.OemPlus, Cmd); await D.Key(Key.OemPlus, Cmd); await D.Pump(500); var o = P.Offset; var at2 = In(P.Face, 0.5, 0.5); { var v0 = P.Map.Visible(P.Offset).First().At; at2 = P.Face.TranslatePoint(new Point(v0.X + v0.Width * 0.95, 400), D.W) ?? default; } await D.Drag(at2, at2 - new Vector(60, 90)); await D.Pump(500); D.Is(P.Offset != o && P.Place.Page == 1, "zoomed in, dragging beside the words moves the page", $"{o} → {P.Offset}"); S.PdfScroll = true;

        // The guided view: free to be dragged, and a way back.
        S.ComicGuided = true; S.PageTurn = 1; await Open(At("f.cbz")); D.Is(await D.Until(() => C.Frames == 4 && C.Frame == 0 && !C.Moving, 6000), "the guided view opens on a panel"); await D.Pump(1600); D.Is(D.Named("Back to the panel") is null, "no way back is offered while on the panel"); var cam = C.CameraAt; var mid = In(C.Face, 0.5, 0.5); var places = new HashSet<string>();
        D.W.MouseDown(mid, MouseButton.Left); for (int i = 1; i <= 10; i++) { D.W.MouseMove(mid - new Vector(i * 12, i * 10)); await D.Pump(30); places.Add(C.CameraAt); } await D.Pump(150); D.W.MouseUp(mid - new Vector(120, 100), MouseButton.Left); await D.Pump(500); D.Is(places.Count >= 9 && C.Free && C.Frame == 0, "guided: dragging moves the page freely", places.Count + " places"); await D.Pic("f-guided-free"); D.Is(D.Small().Length == 0, "every button is big enough", D.Small());
        await D.Click("Back to the panel", settle: 1800); D.Is(!C.Free && C.CameraAt.Split(' ')[0] == cam.Split(' ')[0] || Near(C.CameraAt, cam, 14), "the button leads back to the panel", cam + " / " + C.CameraAt); await D.Pic("f-guided-back");
        await D.Drag(mid, mid + new Vector(90, 60)); await D.Pump(400); D.Is(C.Free, "dragged again"); await D.Key(Key.Right); await D.Pump(1600); D.Is(!C.Free && C.Frame == 0, "the next step leads back to the panel too"); await D.Key(Key.Right); await D.Pump(1600); D.Is(C.Frame == 1, "and then on to the next");
        // Two fingers: the camera goes along, back when let go early, on when far enough.
        cam = C.CameraAt; D.W.MouseWheel(mid, new Vector(-0.4, 0)); await D.Pump(40); D.W.MouseWheel(mid, new Vector(-0.4, 0)); await D.Pump(20); D.Is(C.CameraAt != cam, "guided: the camera follows two fingers"); await D.Pump(1500); D.Is(C.Frame == 1, "a small push goes back", "panel " + (C.Frame + 1)); await Push(C.Face, -200, 0); await D.Pump(1500); D.Is(C.Frame == 2, "a longer one goes on", "panel " + (C.Frame + 1)); await D.Key(Key.Right); await D.Pump(1600); D.Is(C.Frame == 3, "the last panel");
        var was = C.Status; for (int i = 0; i < 4; i++) { D.W.MouseWheel(mid, new Vector(-0.9, 0)); await D.Pump(20); } var lift = Lifted; for (int i = 0; i < 3; i++) { D.W.MouseWheel(mid, new Vector(1.1, 0)); await D.Pump(20); } await D.Pump(1200); D.Is(lift > 0.03 && C.Status == was, "guided: the page curls after the fingers past the last panel, and lies down again", $"{lift:0.00} {was} → {C.Status}"); await D.Pic("f-guided-undone");
        for (int i = 0; i < 6; i++) { D.W.MouseWheel(mid, new Vector(-1.6, 0)); await D.Pump(20); } await D.Pic("f-guided-turn", 0); await D.Pump(2600); D.Is(C.Place.Page == 1 && C.Frame == 0, "pushed on it turns, to the next page's first panel", C.Status); await D.Pic("f-guided-next"); S.ComicGuided = false; S.PageTurn = 0;
    }
    static bool Near(string a, string b, double by) { double[] N(string s) => s.Split(' ').Select(x => double.Parse(x, System.Globalization.CultureInfo.CurrentCulture)).ToArray(); var (x, y) = (N(a), N(b)); return Math.Abs(x[0] - y[0]) < by * 3 && Math.Abs(x[1] - y[1]) < by * 3 && Math.Abs(x[2] - y[2]) < 0.1; }
    static async Task ReadWords() { await D.Pump(400); D.W.MouseMove(In(P.Face, 0.5, 0.4)); await D.Pump(300); }
}
