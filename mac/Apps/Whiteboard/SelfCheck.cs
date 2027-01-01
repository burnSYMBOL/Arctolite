using System.Diagnostics;
using System.Text;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;

namespace Arctolite.UI.Whiteboard;

/// <summary>
/// "ArctoliteWhiteboard --check [file.pdf]" tries what the packaged app needs that a trimmed program could miss (settings
/// and boards as JSON, ink, pictures, PDF in and out, SVG, macOS' text reader), without a window and in a folder of its own.
/// </summary>
static class SelfCheck
{
    public static int Run(string[] files)
    {
        int bad = 0; void Say(bool ok, string what, string? why = null) { if (!ok && why is not null) what += ": " + why; if (!ok) bad++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }
        var dir = Directory.CreateTempSubdirectory("arctolite-whiteboard-").FullName;
        try
        {
            Storage.AppsRoot = dir; MacApp.Headless = true; Mac.Quiet = true;
            AppBuilder.Configure<Application>().UseSkia().UseHarfBuzz().UseStandardRuntimePlatformSubsystem().UseWindowingSubsystem(() => { }, "none").WithInterFont().SetupWithoutStarting();
            var s = System.Text.Json.JsonSerializer.Deserialize<WhiteboardSettings>(System.Text.Json.JsonSerializer.Serialize(new WhiteboardSettings { Look = AppLook.Oled, PenWidth = 7, CustomColors = ["#FF112233"] }, AppHost.Json), AppHost.Json)!;
            Say(s is { Look: AppLook.Oled, PenWidth: 7, CustomColors: ["#FF112233"] }, "settings are read back");
            var doc = new BoardDoc { Name = "Check", Background = BoardBackground.Dots }; BoardFormat.Upgrade(doc);
            doc.Items.AddRange(BoardTemplates.Build(BoardTemplate.Kanban, DateTime.Today).Items); foreach (var i in doc.Items) i.Layer = doc.Layers[0].Id;
            byte[] png; using (var b = new SkiaSharp.SKBitmap(64, 48)) { b.Erase(SkiaSharp.SKColors.Teal); using var i = SkiaSharp.SKImage.FromBitmap(b); png = i.Encode().ToArray(); }
            doc.Items.Add(new BoardItemData { Kind = BoardItemKind.Image, W = 64, H = 48, Image = "images/a.png", Layer = doc.Layers[0].Id });
            var ink = Enumerable.Range(0, 200).Select(k => new Stroke(Enumerable.Range(0, 40).Select(i => new InkPoint(i * 4 + k, 30 * Math.Sin(i * .3) + k * 3, .3f + i * .01f)).ToArray(), new DrawingAttributes { Color = k % 2 == 0 ? Colors.Black : Colors.Orange, Width = 4, Height = 4, FitToCurve = true, IsHighlighter = k % 9 == 0 }, doc.Layers[0].Id)).ToList();
            var path = BoardStore.NewPath(); var t = Stopwatch.StartNew();
            var wrong = BoardStore.Write(new BoardSnapshot(path, BoardStore.ToJson(doc), ink.Select(k => new Isf.Item(k.Shape, k.Layer, k.Extras)).ToList(), new Dictionary<string, byte[]> { ["images/a.png"] = png }, new ThumbHolder(), null));
            var back = wrong is null ? BoardStore.Load(path) : null;
            Say(back is { ReadOnly: null, Restored: false } && back.Strokes.Count == 200 && back.Doc.Items.Count == doc.Items.Count && back.Doc.Name == "Check" && back.Pictures.Count == 1, $"a board is written and read in {t.ElapsedMilliseconds} ms {wrong}");
            var items = doc.Items.Select(d => new BoardDrawItem(d, d.Kind == BoardItemKind.Image ? back!.Pictures["images/a.png"] : null, [], png)).ToList(); var area = new Rect(-100, -100, 1400, 1000);
            using (var pic = BoardRenderer.Render(area, 1, Colors.White, items, ink, false, doc.Layers)) Say(pic is { PixelSize.Width: 1400 } && BoardStore.EncodePng(pic).Length > 10000, "a PNG is drawn");
            Say(System.Text.Encoding.UTF8.GetString(BoardRenderer.Svg(area, Colors.White, "Check", items, ink, doc.Layers, true)).Contains("Kanban"), "an SVG is written");
            var forms = BoardForms.All.Select((f, i) => new BoardItemData { Kind = BoardItemKind.Shape, Form = f.Id, X = i * 120, W = 100, H = 80, Turn = 15, Dash = "dash", Fade = .2, Bold = true, Text = "☑ " + f.Name, Color = "#30007AFF", Stroke = "#FF007AFF", LineWidth = 2, FontSize = 14 }).ToList();
            var cells = BoardTable.Make([["Name", "Age"], ["Ann", "31"]], 90, 40, 16); cells.Y = 140; forms.Add(cells); var kept = new BoardDoc { Name = "Shapes", Items = forms, Scenes = [new BoardScene { Name = "Scene 1", W = 500, H = 300 }] }; BoardFormat.Upgrade(kept); var two = BoardStore.NewPath();
            wrong = BoardStore.Write(new BoardSnapshot(two, BoardStore.ToJson(kept), [], new Dictionary<string, byte[]>(), new ThumbHolder(), null)); var again = wrong is null ? BoardStore.Load(two).Doc : null;
            Say(again is { Scenes: [{ Name: "Scene 1", W: 500 }] } && again.Items.Count == forms.Count && again.Items[3] is { Turn: 15, Dash: "dash", Bold: true } && again.Items[^1] is { IsTable: true, Cols.Length: 2 }, "every shape, a table and a scene are kept", wrong);
            var drawn = Encoding.UTF8.GetString(BoardRenderer.Svg(new Rect(-50, -50, 2400, 400), Colors.White, "Shapes", again!.Items.Select(d => new BoardDrawItem(d, null, [])).ToList(), [], again.Layers, true)); Say(drawn.Contains("rotate(") && drawn.Contains("Ann") && drawn.Contains("stroke-dasharray"), "and drawn turned and dashed");
            Say(BoardStore.Listing(two)?.Words.Contains("Cylinder") == true, "the gallery reads the words on it");
            var pdf = Path.Combine(dir, "out.pdf"); var made = BoardRenderer.Pdf(ExportPaging.Make(new BoardRect(-100, -100, 1400, 1000), 2), "Check", items, ink, doc.Layers);
            while (!made.IsCompleted) Dispatcher.UIThread.RunJobs(); File.WriteAllBytes(pdf, made.GetAwaiter().GetResult());
            foreach (var f in files.Prepend(pdf)) { t.Restart(); using var d = Pdf.Open(f); using var p = d?.Render(0, 2); Say(p is not null, $"{Path.GetFileName(f)}: {d?.Count ?? 0} pages, the first drawn in {t.ElapsedMilliseconds} ms"); }
            using (var d = Pdf.Open(pdf)) using (var p = d?.Render(0, 3)) Say(p is not null && Mac.OcrText(BoardStore.EncodePng(p)).Contains("Kanban", StringComparison.OrdinalIgnoreCase), "macOS reads the text in it");
        }
        catch (Exception e) { Say(false, e.ToString()); }
        finally { try { Directory.Delete(dir, true); } catch { } }
        Console.Out.Flush(); return bad == 0 ? 0 : 1;
    }
}
