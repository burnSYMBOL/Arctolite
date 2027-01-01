using Arctolite.UI.Apps.Calculator;

namespace Arctolite;

static class Program
{
    static CalculatorWindow? _w;
    internal static Window Window() => _w = new CalculatorWindow();
    [STAThread]
    static int Main(string[] args) { if (args is ["--self-test"]) return SelfTest.Run(); MacApp.Settings = () => _w?.ShowSettings(); MacApp.Reopened = () => { if (!UI.Linger.Hidden && _w is { } w) { if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); } }; MacApp.Menus = m => _w?.Bar.Fill(m); return MacApp.Run("calculator", args, Window); }
}

/// <summary>The packaged (trimmed) program without a window: settings and the tape survive writing and reading. Needs ARCTOLITE_HOME.</summary>
static class SelfTest
{
    public static int Run()
    {
        if (Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is not { Length: > 0 }) { Console.WriteLine("Set ARCTOLITE_HOME to an empty folder first."); return 2; }
        var app = CalculatorApp.Info; Services.AppHost.Save(app, new CalculatorSettings { Memory = "42", Pairs = { ["length"] = ["m", "ft"] }, KeyColour = Core.Apps.Calculator.CalcKeyColour.Accent, Page = CalcPage.Graph, MenuBar = true, QuickSum = true, Places = 2, RpnStack = { "1.5" }, Graphs = { "x^2" }, Tools = { ["bill"] = "12" } }); Services.AppHost.Save(app, new List<SheetFile> { new() { Name = "A", Text = "1 + 1", Pinned = true } }, "sheets.json"); Services.AppHost.Save(app, new List<HistoryItem> { new() { Expression = "1 + 2", Result = "3", Shown = "3 (hex)" } }, "history.json"); Services.AppHost.Save(app, new RatesCache { Json = "{}" }, "rates.json");
        var s = Services.AppHost.Load<CalculatorSettings>(app); var h = Services.AppHost.Load<List<HistoryItem>>(app, "history.json"); var r = Services.AppHost.Load<RatesCache>(app, "rates.json");
        var n = Services.AppHost.Load<List<SheetFile>>(app, "sheets.json"); bool more = s.MenuBar && s.QuickSum && s.Page == CalcPage.Graph && s.Places == 2 && s.RpnStack is ["1.5"] && s.Graphs is ["x^2"] && s.Tools["bill"] == "12" && n is [{ Name: "A", Text: "1 + 1", Pinned: true }]; var pdf = UI.TextPdf.Make("t", [new("1 + 1", "2")]); bool paper = pdf.Length > 500 && pdf[0] == (byte)'%'; Console.WriteLine($"sheets {more}, paper {paper}"); bool ok = more && paper && s.Memory == "42" && s.Pairs["length"][1] == "ft" && s.KeyColour == Core.Apps.Calculator.CalcKeyColour.Accent && h is [{ Result: "3", Shown: "3 (hex)" }] && r.Json == "{}"; Console.WriteLine("files " + ok); return ok ? 0 : 1;
    }
}
