namespace Arctolite.Core.Settings;

/// <summary>
/// Home's default widgets (3.8): date (the calendar), weather and now playing, stacked in the left column in that order;
/// the sticky note is off by default (Add a widget brings it back). The right column starts empty, so the apps (and
/// the search bar) get the rest of the width.
/// </summary>
public static class WidgetDefaults
{
    /// <summary>The default set for a new install, in column order.</summary>
    public static List<WidgetItem> NewSet(bool calendar = true, bool weather = true)
    {
        var items = new List<WidgetItem>();
        if (calendar) items.Add(WidgetItem.Make(WidgetKind.Calendar, WidgetSize.Large, WidgetSide.Left));
        if (weather) items.Add(WidgetItem.Make(WidgetKind.Weather, WidgetSize.Medium, WidgetSide.Left));
        items.Add(WidgetItem.Make(WidgetKind.NowPlaying, WidgetSize.Medium, WidgetSide.Left));
        return items;
    }

    /// <summary>
    /// Whether <paramref name="items"/> is still exactly the pre-3.8 default set: calendar (large) and weather on the
    /// left, then now playing and an empty sticky note on the right, untouched (same order, sizes, sides and look, on
    /// every page). Calendar or weather may be missing (1.5/1.6 files that had one switched off). Anything changed by
    /// hand — a note with text, a widget moved, resized, restyled, removed or added — is an explicit choice.
    /// </summary>
    public static bool IsOldDefaultSet(IReadOnlyList<WidgetItem> items)
    {
        var expected = new List<(WidgetKind kind, WidgetSize size, WidgetSide side)>();
        int i = 0;
        if (i < items.Count && items[i]?.Kind == WidgetKind.Calendar) { expected.Add((WidgetKind.Calendar, WidgetSize.Large, WidgetSide.Left)); i++; }
        if (i < items.Count && items[i]?.Kind == WidgetKind.Weather) expected.Add((WidgetKind.Weather, WidgetSize.Medium, WidgetSide.Left));
        expected.Add((WidgetKind.NowPlaying, WidgetSize.Medium, WidgetSide.Right));
        expected.Add((WidgetKind.Notes, WidgetSize.Medium, WidgetSide.Right));
        if (items.Count != expected.Count) return false;
        for (int k = 0; k < items.Count; k++)
        {
            var it = items[k];
            if (it is null || it.Kind != expected[k].kind || it.Size != expected[k].size || it.Side != expected[k].side) return false;
            if (it.Page is not null || it.Look != WidgetLook.Standard) return false;
            if (it.Kind == WidgetKind.Notes && (!string.IsNullOrWhiteSpace(it.Text) || it.Color is not (null or WidgetItem.FrostNote))) return false;
        }
        return true;
    }

    /// <summary>
    /// Once (3.8): a settings file still on the old default set gets the new one — the empty sticky note goes and now
    /// playing moves to the left column under weather (the same widgets keep their ids and settings). Returns whether
    /// anything changed. Any other set was chosen by hand and is left alone.
    /// </summary>
    public static bool MigrateOldDefaults(WidgetSettings w)
    {
        if (!IsOldDefaultSet(w.Items)) return false;
        w.Items.RemoveAll(i => i.Kind == WidgetKind.Notes);
        foreach (var i in w.Items) i.Side = WidgetSide.Left;
        return true;
    }

    /// <summary>
    /// The space between stacked widgets went from 36 px (2.4) to <see cref="WidgetSettings.DefaultVerticalGap"/>
    /// (3.8) because it looked too airy. Only the untouched old default moves; a gap picked by hand stays.
    /// </summary>
    public static double MigrateVerticalGap(double gap) =>
        Math.Abs(gap - WidgetSettings.PreviousVerticalGap) < 0.01 ? WidgetSettings.DefaultVerticalGap : gap;

    /// <summary>
    /// The room kept for each widget column, and the room a side without widgets lends to the apps. "Keep space on
    /// both sides" (<see cref="WidgetSettings.KeepAppsCentered"/>, off by default and never on unless picked) is the only
    /// thing that reserves an empty column; otherwise a side with no widgets takes no room and the apps fill it.
    /// </summary>
    /// <summary>
    /// 3.15: a widget column's real margin when its content keeps <paramref name="room"/> (the accent glow's reach,
    /// AccentGlowLogic.Room, in the column's own units) free on every side, so a card's glow is never cut off by the
    /// column's scrolling viewport — not at the screen edge, not under the top bar, not on the side facing the apps.
    /// The column grows by that room on every side (it may reach past the screen or under the top bar; the extra room
    /// is see-through and takes no input), so the cards stay exactly where <paramref name="left"/>…<paramref name="bottom"/>
    /// put them. <paramref name="scale"/> is the widgets' size (the room is scaled with them).
    /// </summary>
    public static (double Left, double Top, double Right, double Bottom) GlowRoomMargin(double left, double top, double right, double bottom, double room, double scale)
    {
        double r = double.IsFinite(room) && room > 0 ? room : 0;
        double s = double.IsFinite(scale) && scale > 0 ? scale : 1;
        double d = r * s;
        static double F(double v) => double.IsFinite(v) ? v : 0;
        return (F(left) - d, F(top) - d, F(right) - d, F(bottom) - d);
    }

    public static (double left, double right, double freeLeft, double freeRight) ColumnSpace(double left, double right, bool twoColumns, bool keepCentered)
    {
        if (!twoColumns || (left <= 0 && right <= 0)) return (left, right, 0, 0);
        double full = Math.Max(left, right);
        return keepCentered ? (full, full, 0, 0) : (left, right, full - left, full - right);
    }
}
