using System.Globalization;

namespace Arctolite.Core.Apps.Whiteboard;

/// <summary>The board templates: plain paper and ready-made layouts.</summary>
public enum BoardTemplate { Blank, Dots, Grid, Lines, WeeklyPlanner, Kanban, MindMap, Flowchart }

public sealed record TemplateInfo(BoardTemplate Kind, string Name, string Description);

/// <summary>What a template puts on a board: its background (null = keep the board's) and items around (0, 0).</summary>
public sealed record TemplateContent(BoardBackground? Background, List<BoardItemData> Items);

/// <summary>
/// Builds the templates. Everything is ordinary board items (shapes, sticky notes, text and connectors), so a
/// template can be edited, moved and deleted like anything else. Colours are see-through tints so they read on
/// light, dark and OLED boards alike.
/// </summary>
public static class BoardTemplates
{
    public static readonly IReadOnlyList<TemplateInfo> All = new[]
    {
        new TemplateInfo(BoardTemplate.Blank, "Blank", "An empty board"),
        new TemplateInfo(BoardTemplate.Dots, "Dots", "Dot grid paper"),
        new TemplateInfo(BoardTemplate.Grid, "Grid", "Squared paper"),
        new TemplateInfo(BoardTemplate.Lines, "Lines", "Ruled lines"),
        new TemplateInfo(BoardTemplate.WeeklyPlanner, "Weekly planner", "Seven days, priorities and notes"),
        new TemplateInfo(BoardTemplate.Kanban, "Kanban", "To do, doing, done"),
        new TemplateInfo(BoardTemplate.MindMap, "Mind map", "A main idea with branches"),
        new TemplateInfo(BoardTemplate.Flowchart, "Flowchart", "Start, steps, a decision, end"),
    };

    // See-through tints (they sit on any board colour) and solid outlines.
    const string Grey = "#1F8E8E93", GreyLine = "#668E8E93";
    const string Blue = "#260A84FF", BlueLine = "#FF0A84FF";
    const string Yellow = "#33FFCC00", YellowLine = "#FFE0A800";
    const string Green = "#2634C759", GreenLine = "#FF30B350";
    const string Purple = "#26AF52DE", PurpleLine = "#FFAF52DE";
    const string Orange = "#26FF9500", OrangeLine = "#FFFF9500";
    const string Pink = "#26FF2D55", PinkLine = "#FFFF2D55";
    const string Teal = "#2600C7BE", TealLine = "#FF00B3AB";

    public static TemplateContent Build(BoardTemplate t, DateTime today) => t switch
    {
        BoardTemplate.Dots => new(BoardBackground.Dots, new()),
        BoardTemplate.Grid => new(BoardBackground.Grid, new()),
        BoardTemplate.Lines => new(BoardBackground.Lines, new()),
        BoardTemplate.WeeklyPlanner => new(null, Planner(today)),
        BoardTemplate.Kanban => new(null, Kanban()),
        BoardTemplate.MindMap => new(null, MindMap()),
        BoardTemplate.Flowchart => new(null, Flowchart()),
        _ => new(BoardBackground.Plain, new()),
    };

    static BoardItemData Shape(BoardShape shape, double x, double y, double w, double h, string text, string fill, string? line, bool top = false, double font = 22) => new()
    {
        Kind = BoardItemKind.Shape, Shape = shape, X = x, Y = y, W = w, H = h, Text = text, Color = fill, Stroke = line, TextTop = top, FontSize = font, LineWidth = 2.5,
    };

    static BoardItemData Title(double x, double y, double w, string text, double font = 44) => new()
    {
        Kind = BoardItemKind.Text, X = x, Y = y, W = w, H = font * 1.6, Text = text, Color = "auto", FontSize = font,
    };

    static BoardItemData Note(double x, double y, string text, string color = "#FFFFE066") => new()
    {
        Kind = BoardItemKind.Sticky, X = x, Y = y, W = 200, H = 200, Text = text, Color = color, FontSize = 20,
    };

    static BoardItemData Link(BoardItemData from, BoardItemData to, ConnectorRoute route, bool arrow, string color, string label = "") => new()
    {
        Kind = BoardItemKind.Connector, From = from.Id, To = to.Id, Route = route, ArrowEnd = arrow, Color = color, Text = label, LineWidth = 3, FontSize = 18,
    };

    /// <summary>Monday of the week that holds <paramref name="day"/>.</summary>
    public static DateTime WeekStart(DateTime day)
    {
        int back = ((int)day.DayOfWeek + 6) % 7;
        return day.Date.AddDays(-back);
    }

    static List<BoardItemData> Planner(DateTime today)
    {
        var monday = WeekStart(today);
        var ci = CultureInfo.CurrentCulture;
        var items = new List<BoardItemData> { Title(0, -110, 1200, "Week of " + monday.ToString("d MMMM yyyy", ci)) };
        const double colW = 250, gap = 16, colH = 560;
        string[] tints = { Blue, Teal, Green, Yellow, Orange, Pink, Purple };
        string[] lines = { BlueLine, TealLine, GreenLine, YellowLine, OrangeLine, PinkLine, PurpleLine };
        for (int i = 0; i < 7; i++)
        {
            var day = monday.AddDays(i);
            var name = ci.TextInfo.ToTitleCase(day.ToString("dddd", ci)) + "  " + day.Day;
            items.Add(Shape(BoardShape.Rounded, i * (colW + gap), 0, colW, colH, name, tints[i], lines[i], top: true, font: 22));
        }
        double y2 = colH + 30, half = (7 * colW + 6 * gap - gap) / 2;
        items.Add(Shape(BoardShape.Rounded, 0, y2, half, 300, "Top priorities", Grey, GreyLine, top: true));
        items.Add(Shape(BoardShape.Rounded, half + gap, y2, half, 300, "Notes", Grey, GreyLine, top: true));
        return items;
    }

    static List<BoardItemData> Kanban()
    {
        const double colW = 340, gap = 24, colH = 820;
        var items = new List<BoardItemData> { Title(0, -110, 1000, "Kanban board") };
        (string name, string fill, string line)[] cols = { ("To do", Blue, BlueLine), ("Doing", Yellow, YellowLine), ("Done", Green, GreenLine) };
        for (int i = 0; i < cols.Length; i++)
            items.Add(Shape(BoardShape.Rounded, i * (colW + gap), 0, colW, colH, cols[i].name, cols[i].fill, cols[i].line, top: true, font: 26));
        items.Add(Note(70, 80, "A task: drag it to Doing when you start"));
        items.Add(Note(70, 300, "Another task", "#FFFFB3C7"));
        items.Add(Note(70, 520, "Double-tap a note to type", "#FFA9D8FF"));
        return items;
    }

    static List<BoardItemData> MindMap()
    {
        var center = Shape(BoardShape.Ellipse, -150, -80, 300, 160, "Main idea", Blue, BlueLine, font: 30);
        var items = new List<BoardItemData> { center };
        (string fill, string line)[] tints = { (Green, GreenLine), (Orange, OrangeLine), (Purple, PurpleLine), (Pink, PinkLine), (Teal, TealLine), (Yellow, YellowLine) };
        for (int i = 0; i < 6; i++)
        {
            // Three branches each side, fanned out.
            bool right = i < 3;
            int k = i % 3;
            double x = right ? 330 : -330 - 220, y = -230 + k * 190 - 40;
            var node = Shape(BoardShape.Rounded, x, y, 220, 80, "Idea " + (i + 1), tints[i].fill, tints[i].line);
            items.Add(node);
            items.Add(Link(center, node, ConnectorRoute.Curved, false, tints[i].line));
        }
        return items;
    }

    static List<BoardItemData> Flowchart()
    {
        const double w = 240, h = 100, x = 0;
        var start = Shape(BoardShape.Ellipse, x, 0, w, h, "Start", Green, GreenLine);
        var step = Shape(BoardShape.Rectangle, x, 180, w, h, "Step", Blue, BlueLine);
        var decide = Shape(BoardShape.Diamond, x - 20, 360, w + 40, 150, "Decision?", Yellow, YellowLine);
        var yes = Shape(BoardShape.Rectangle, x, 590, w, h, "Do this", Blue, BlueLine);
        var no = Shape(BoardShape.Rectangle, x + 380, 385, w, h, "Do that", Blue, BlueLine);
        var end = Shape(BoardShape.Ellipse, x, 770, w, h, "End", Pink, PinkLine);
        var items = new List<BoardItemData> { Title(-20, -120, 800, "Flowchart", 40), start, step, decide, yes, no, end };
        items.Add(Link(start, step, ConnectorRoute.Elbow, true, "#FF8E8E93"));
        items.Add(Link(step, decide, ConnectorRoute.Elbow, true, "#FF8E8E93"));
        items.Add(Link(decide, yes, ConnectorRoute.Elbow, true, "#FF8E8E93", "Yes"));
        items.Add(Link(decide, no, ConnectorRoute.Elbow, true, "#FF8E8E93", "No"));
        items.Add(Link(yes, end, ConnectorRoute.Elbow, true, "#FF8E8E93"));
        items.Add(Link(no, end, ConnectorRoute.Elbow, true, "#FF8E8E93"));
        return items;
    }

    /// <summary>The bounds of a set of items (connectors excluded).</summary>
    public static BoardRect Bounds(IEnumerable<BoardItemData> items)
    {
        var r = BoardRect.Empty;
        foreach (var d in items) if (d.Kind != BoardItemKind.Connector) r = r.Union(new BoardRect(d.X, d.Y, d.W, d.H));
        return r;
    }
}
