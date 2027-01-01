using Arctolite.Core.Apps.Weather;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Weather;

/// <summary>
/// Notifications for the places somebody chose, the temperature in the menu bar, and going on with both after the window
/// is closed. One timer every five minutes, only while something of it is turned on; it asks the services no more often
/// than the open window would.
/// </summary>
sealed partial class WeatherWindow
{
    internal bool Watching => _s.AlertNotifications || _s.RainNotifications || _s.MenuBar;
    bool Notify(WeatherEntry e) => _s.NotifyPlaces is { } l ? l.Contains(e.Loc.Id) : _pages.IndexOf(e) == 0;
    WeatherEntry? MenuEntry => _pages.FirstOrDefault(p => p.Loc.Id == _s.MenuPlace) ?? _pages.FirstOrDefault();
    void Wanted() { _alertTimer.IsEnabled = Watching; Status(); }

    async Task Watch()
    {
        foreach (var e in _pages.ToList())
        {
            if (!double.IsFinite(e.Loc.Latitude)) continue; bool notify = Notify(e), menu = _s.MenuBar && e == MenuEntry;
            if (notify && _s.RainNotifications && e.Age.TotalMinutes >= 15 || menu && e.Age.TotalMinutes >= 30) await RefreshPage(_pages.IndexOf(e), force: false);
            else if (notify && _s.AlertNotifications) await RefreshAlerts(e, force: false);
            if (notify) AnnounceRain(e);
        }
        Status();
    }

    static DateTime NowAt(Forecast f) => DateTime.SpecifyKind(DateTime.UtcNow.AddSeconds(f.UtcOffsetSeconds), DateTimeKind.Unspecified);
    void AnnounceRain(WeatherEntry e)
    {
        if (!_s.RainNotifications || e.Forecast is not { } f || e.Age.TotalMinutes > 60 || Soon.Starting(e.More, NowAt(f)) is null) return;
        WeatherAlertService.AnnounceRain(e.Loc.Id, e.Loc.Name, Soon.Say(e.More, NowAt(f))!);
    }

    // ───────── the menu bar ─────────

    static string Symbol(int code, bool day) => Wmo.Kind(code) switch
    {
        Wmo.Sky.Clear => day ? "sun.max.fill" : "moon.stars.fill", Wmo.Sky.PartlyCloudy => day ? "cloud.sun.fill" : "cloud.moon.fill", Wmo.Sky.Fog => "cloud.fog.fill", Wmo.Sky.Drizzle => "cloud.drizzle.fill",
        Wmo.Sky.Rain => "cloud.rain.fill", Wmo.Sky.Snow => "cloud.snow.fill", Wmo.Sky.Storm => "cloud.bolt.rain.fill", _ => "cloud.fill",
    };
    /// <summary>What it is now by the last forecast: the hour's own values once that's older than an hour.</summary>
    static (double Temp, int Code, bool Day) NowOf(WeatherEntry e)
    {
        var f = e.Forecast!; if (e.Age.TotalMinutes < 75) return (f.Temp, f.Code, f.IsDay); var now = NowAt(f); return f.AllHours.LastOrDefault(h => h.Time <= now) is { } h ? (h.Temp, h.Code, h.IsDay) : (f.Temp, f.Code, f.IsDay);
    }

    /// <summary>Brings the menu bar item up to date (or takes it away). It's there while the person wants the temperature, and while the window is closed but Weather still watches.</summary>
    void Status(WeatherEntry? changed = null, bool closing = false)
    {
        if (!_s.MenuBar && !((closing || Linger.Hidden) && Watching)) { if (StatusItem.Shown) StatusItem.Remove(); return; }
        var items = new List<BarItem>(); var e = MenuEntry; string symbol = "cloud.sun.fill"; string? text = null;
        void Open(WeatherEntry p) { Linger.Show(); ShowList(false); if (_pages.IndexOf(p) is >= 0 and var i) ShowPage(i, 0); }
        if (e?.Forecast is { } f)
        {
            var (temp, code, day) = NowOf(e); symbol = Symbol(code, day); text = _s.MenuBar ? _units.Deg(temp) : null;
            items.Add(new($"{e.Loc.Name}: {_units.Deg(temp)}, {Wmo.Describe(code, day)}", () => Open(e)));
            if (f.Today is { } t) items.Add(new($"High {_units.Deg(t.High)}, low {_units.Deg(t.Low)}", null!));
            if (e.Age.TotalMinutes < 60 && Soon.Any(e.More, NowAt(f))) items.Add(new(Soon.Say(e.More, NowAt(f))!, null!));
            if (e.Age.TotalMinutes > 90) items.Add(new("From " + Ago(e.Age) + ": no newer forecast yet", null!));
        }
        else items.Add(new(e is null ? "No place yet" : e.Loc.Name + ": no forecast yet", null!));
        foreach (var p in _pages) foreach (var a in p.ActiveAlerts.Where(a => a.IsSevere).Take(2)) items.Add(new($"⚠ {a.Event} · {p.Loc.Name}", () => Open(p)));
        var others = _pages.Where(p => p != e && p.Forecast is not null).Take(8).ToList(); if (others.Count > 0) items.Add(new("-")); foreach (var p in others) { var (temp, code, day) = NowOf(p); items.Add(new($"{p.Loc.Name}: {_units.Deg(temp)}, {Wmo.Describe(code, day)}", () => Open(p))); }
        items.Add(new("-")); items.Add(new("Open Weather", Linger.Show)); items.Add(new("Refresh", () => { if (MenuEntry is { } m) _ = RefreshPage(_pages.IndexOf(m), force: true); }));
        StatusItem.Set(symbol, text, items);
    }

    // ───────── settings ─────────

    void WatchSettings(StackPanel s)
    {
        void AskMac() => Notices.Ask(ok => { if (!ok) Toast("macOS doesn't let Weather notify you.", "Open Settings", Notices.OpenSettings); });
        TextBlock Note(string t) { var n = Ui.Text(t, 12, Skin.SubText, wrap: true); n.Margin = new Thickness(0, 6, 0, 0); return n; }
        var places = new StackPanel(); var menu = new StackPanel();
        void Places()
        {
            places.Children.Clear(); if (!_s.AlertNotifications && !_s.RainNotifications || _pages.Count < 2) return; places.Children.Add(Note("Notify me about")); var w = new WrapPanel(); places.Children.Add(w);
            foreach (var e in _pages)
            {
                var b = new GlassButton(null, e.Loc.IsCurrent ? "My Location" : e.Loc.Name) { Margin = new Thickness(0, 4, 8, 4) }; void Look() { b.SetAccent(Notify(e)); AutomationProperties.SetItemStatus(b, Notify(e) ? "On" : "Off"); AutomationProperties.SetName(b, "Notifications for " + e.Loc.Name); }
                b.Click += () => { var l = _pages.Where(Notify).Select(p => p.Loc.Id).ToList(); bool on = !l.Remove(e.Loc.Id); if (on) l.Add(e.Loc.Id); _s.NotifyPlaces = l; Save(); Look(); if (on) _ = RefreshThen(e); }; Look(); w.Children.Add(b);
            }
        }
        async Task RefreshThen(WeatherEntry e) { if (_s.AlertNotifications) await RefreshAlerts(e, force: true); AnnounceRain(e); }
        void On(bool v) { Save(); Wanted(); Places(); if (!v) return; AskMac(); foreach (var e in _pages.Where(Notify).ToList()) _ = RefreshThen(e); }
        s.Children.Add(SwitchRow("Severe weather notifications", "For new severe or extreme official alerts (winter storm, tornado, orange and red warnings…). United States, Canada and most of Europe.", _s.AlertNotifications, v => { _s.AlertNotifications = v; On(v); }));
        s.Children.Add(SwitchRow("Rain and snow notifications", "When it's about to start within the hour.", _s.RainNotifications, v => { _s.RainNotifications = v; On(v); }));
        Places(); s.Children.Add(places);
        s.Children.Add(SettingsCaption("Menu bar"));
        void MenuPlaces() { menu.Children.Clear(); if (!_s.MenuBar || _pages.Count < 2) return; var c = new ChoiceChips([.. _pages.Select(p => p.Loc.IsCurrent ? "My Location" : p.Loc.Name)], Math.Max(0, _pages.IndexOf(MenuEntry!))); c.SelectionChanged += i => { if (i < _pages.Count) { _s.MenuPlace = _pages[i].Loc.Id; Save(); Status(); } }; menu.Children.Add(c); }
        s.Children.Add(SwitchRow("Temperature in the menu bar", "Click it for the forecast in short, alerts and your other places.", _s.MenuBar, v => { _s.MenuBar = v; Save(); Wanted(); MenuPlaces(); }));
        MenuPlaces(); s.Children.Add(menu);
        s.Children.Add(Note("With any of these on, Weather goes on in the menu bar when you close its window; “Quit Arctolite Weather” there ends it."));
    }
}
