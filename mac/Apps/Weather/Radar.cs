using System.Globalization;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Weather;

/// <summary>
/// The animated precipitation map: Leaflet (inside the app) with OpenStreetMap/CARTO tiles and RainViewer's radar
/// frames for the past two hours, playing in a loop; or the temperature or wind now, from the forecast. Runs in the Mac's own web engine, made when the window opens and
/// gone when it closes; it holds still while it can't be seen or isn't in front. Links in the credits open in the browser.
/// </summary>
sealed class RadarWindow : AppWindow
{
    public string Place { get; }
    /// <summary>For the checks: the servers the map comes from.</summary>
    internal static string Home = "https://arctolite.invalid/", LightTiles = "https://{s}.basemaps.cartocdn.com/rastertiles/voyager/{z}/{x}/{y}{r}.png", DarkTiles = "https://{s}.basemaps.cartocdn.com/dark_all/{z}/{x}/{y}{r}.png";
    internal static readonly List<string> Opened_ = [];
    internal WebPane? Pane { get; private set; }
    readonly Grid _host = new(); readonly WeatherLocation _loc; readonly Units _units; readonly Sight _sight; bool _awake = true;

    public RadarWindow(WeatherLocation loc, AppLook look, Units? units = null) : base(WeatherApp.Info, look, 1000, 760)
    {
        _loc = loc; _units = units ?? Units.Metric; Place = loc.Id; TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; // the page shows through the window
        TitleText.Text = "Map"; Title = "Weather map: " + loc.Name; SetSubtitle(loc.Name); Body.Children.Add(_host);
        _sight = new Sight(this); _sight.Changed += Wake; Activated += (_, _) => Wake(); Deactivated += (_, _) => Wake();
        this.OnPreviewKeyDown((_, e) => { if (e.Key == Key.Escape && !e.Handled && !Sheets.IsOpen) { e.Handled = true; Close(); } });
        Closed += (_, _) => Drop(); LookChanged += () => _ = Load();
        Opened += (_, _) => _ = Load();
    }
    void Drop() { var p = Pane; Pane = null; _host.Children.Clear(); p?.Close(); }
    void Say(string text, bool again)
    {
        Drop(); var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420 }; var t = Text(text, 15, sub: true, wrap: true); t.TextAlignment = TextAlignment.Center; s.Children.Add(t);
        if (again) { var b = new GlassButton(Glyph.Refresh, "Try again") { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) }; b.Click += () => _ = Load(); s.Children.Add(b); } _host.Children.Add(s);
    }
    /// <summary>The loop runs only while the map is in front of somebody.</summary>
    void Wake() { bool on = _sight.Seen && IsActive; if (on == _awake) return; _awake = on; Pane?.Run($"window.awake&&awake({(on ? "true" : "false")})"); }
    int _load;
    async Task Load()
    {
        int my = ++_load; if (!WebPane.Available) { Say("The part of the app that shows the map is missing. Install Arctolite Weather again.", false); return; }
        Say("Loading the map…", false); string frames;
        try { frames = await RadarPreview.FramesJson(); using (JsonDocument.Parse(frames)) { } }
        catch (Exception ex) { Log.Info("Radar map: " + ex.Message); if (my == _load && IsVisible) Say("The map couldn't load. Check your connection.", true); return; }
        if (my != _load || !IsVisible) return; _host.Children.Clear();
        var p = Pane = new WebPane { Dark = !P.IsLight }; _host.Children.Add(p); bool first = true;
        p.Going += g => { if (!g.Main && !g.NewWindow) return; if (first) { first = false; return; } g.Cancel = true; Link(g.Url); };
        p.NewWindow = (u, _) => { Link(u); return false; };
        p.Permission += a => a.No();
        p.Message += (m, _, main) => { if (main && my == _load && m.Trim('"').StartsWith("grid|")) { var filling = FillGrid(p, m.Trim('"')); return; } if (main && m.Contains("no-map") && my == _load) Say("The map couldn't load. Check your connection.", true); };
        p.Gone += () => { if (my == _load) Say("The map stopped.", true); };
        p.Html(Html(_loc, frames, P.IsLight, _awake && !Anim.Reduced), Home); // (an address of its own, nobody else's)
    }
    static void Link(string url) { if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return; if (MacApp.Headless) Opened_.Add(url); else Mac.OpenUrl(url); }

    static string Part(string name) { using var r = new StreamReader(typeof(RadarWindow).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name)); return r.ReadToEnd(); }

    /// <summary>The page asks for the temperature or wind over what it shows: a few dozen points, each kept for half an hour.</summary>
    async Task FillGrid(WebPane p, string ask)
    {
        var a = ask.Split('|'); if (a.Length != 6 || a[1] is not ("temperature" or "wind")) return; var n = new double[4]; for (int i = 0; i < 4; i++) if (!double.TryParse(a[i + 2], CultureInfo.InvariantCulture, out n[i])) return;
        string js; try { js = $"typeof grid==='function'&&grid('{a[1]}',{await MapGrid.Json(n[0], n[1], n[2], n[3], a[1] == "wind", _units)})"; } catch (Exception ex) { Log.Info("Map layer: " + ex.Message); js = "typeof note==='function'&&note('The forecast for the map couldn\\'t load. Check your connection.')"; }
        if (p == Pane && !p.Closed) _ = p.Run(js);
    }

    static string Html(WeatherLocation loc, string framesJson, bool light, bool play)
    {
        // The frame list is checked JSON (not page text), so it's safe to embed as a script value.
        using (JsonDocument.Parse(framesJson)) { }
        framesJson = framesJson.Replace("</", "<\\/");
        string lat = ForecastParser.Inv(loc.Latitude), lon = ForecastParser.Inv(loc.Longitude);
        string tiles = light ? LightTiles : DarkTiles;
        string bg = light ? "#f2f2f7" : "#0b0b0d", fg = light ? "#1c1c1e" : "#fff", panel = light ? "rgba(255,255,255,.92)" : "rgba(28,28,32,.9)";
        return $$"""
            <!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <style>{{Part("leaflet.css")}}</style>
            <script>{{Part("leaflet.js")}}</script>
            <style>
              html,body,#map{height:100%;margin:0;background:{{bg}};font-family:-apple-system,sans-serif;}
              #bar,#kinds,#note{position:absolute;left:50%;transform:translateX(-50%);z-index:1000;background:{{panel}};color:{{fg}};box-shadow:0 8px 30px rgba(0,0,0,.35);}
              #bar{bottom:26px;display:flex;gap:12px;align-items:center;border-radius:24px;padding:6px 16px 6px 6px;}
              #kinds{top:12px;display:flex;gap:4px;border-radius:22px;padding:4px;}
              #kinds button{min-height:36px;padding:0 16px;border:0;border-radius:18px;background:transparent;color:inherit;font:600 14px -apple-system,sans-serif;cursor:pointer;}
              #kinds button[aria-pressed=true]{background:#0a84ff;color:#fff;}
              #note{bottom:88px;border-radius:14px;padding:8px 14px;font-size:13px;max-width:70vw;text-align:center;display:none;}
              #play{width:44px;height:44px;border-radius:22px;border:0;background:#0a84ff;color:#fff;font-size:18px;cursor:pointer;}
              #slider{width:min(46vw,360px);height:36px;}
              #time{min-width:64px;font-weight:600;font-variant-numeric:tabular-nums;white-space:nowrap;}
              .leaflet-container{background:{{bg}};font-family:inherit;}
              .leaflet-bar a{width:36px!important;height:36px!important;line-height:36px!important;background:{{panel}};color:{{fg}};border-color:rgba(128,128,128,.3);}
              .leaflet-control-attribution{background:{{panel}}!important;color:{{fg}};} .leaflet-control-attribution a{color:#3b9bff;}
              .spot{display:flex;align-items:center;justify-content:center;gap:3px;font:700 13px -apple-system,sans-serif;color:#fff;text-shadow:0 0 3px #000,0 1px 4px #000;white-space:nowrap;}
              .spot i{font-style:normal;display:inline-block;}
            </style></head><body>
            <div id="map"></div>
            <div id="kinds" role="group" aria-label="What the map shows"><button data-k="rain" aria-pressed="true">Rain</button><button data-k="temperature" aria-pressed="false">Temperature</button><button data-k="wind" aria-pressed="false">Wind</button></div>
            <div id="note" role="status"></div>
            <div id="bar"><button id="play" aria-label="Play or pause">{{(play ? "❚❚" : "▶")}}</button><input id="slider" type="range" min="0" max="0" value="0" aria-label="Time"><span id="time"></span></div>
            <script>
            const data = {{framesJson}}, post = m => window.webkit.messageHandlers.arctolite.postMessage(m);
            const map = L.map('map', { zoomControl: true, attributionControl: true, minZoom: 3, maxZoom: 12, worldCopyJump: true, fadeAnimation: false }).setView([{{lat}}, {{lon}}], 7);
            map.attributionControl.setPrefix('<a href="https://leafletjs.com">Leaflet</a>');
            let drawn = 0, missed = 0;
            const base = L.tileLayer('{{tiles}}', { maxZoom: 12, subdomains: 'abcd',
              attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors &copy; <a href="https://carto.com/attributions">CARTO</a> · Radar &copy; <a href="https://www.rainviewer.com/">RainViewer</a>' });
            base.on('tileload', () => drawn++).on('tileerror', () => { if (++missed === 4 && !drawn) post('no-map'); }).addTo(map);
            L.circleMarker([{{lat}}, {{lon}}], { radius: 7, color: '#fff', weight: 3, fillColor: '#0a84ff', fillOpacity: 1 }).addTo(map);
            const box = document.getElementById('note'); let noted = 0;
            function note(t) { box.textContent = t; box.style.display = 'block'; clearTimeout(noted); noted = setTimeout(() => box.style.display = 'none', 6000); }

            // The past two hours in steps of twenty minutes, in big tiles: RainViewer's free service sends about a hundred
            // pictures a minute, so the loop never asks for more than that (it waits, or plays what it has).
            const past = data.radar && data.radar.past || [], frames = past.filter((f, k) => (past.length - 1 - k) % 2 === 0), asked = [], LIMIT = 80;
            const recent = () => { const t = Date.now() - 60000; while (asked.length && asked[0] < t) asked.shift(); return asked.length; };
            let failed = 0;
            const layers = frames.map(f => L.tileLayer(data.host + f.path + '/512/{z}/{x}/{y}/2/1_1.png', { opacity: 0, tileSize: 512, zoomOffset: -1, maxNativeZoom: 8, maxZoom: 12, minZoom: 3, zIndex: 10, updateWhenIdle: true, updateWhenZooming: false, keepBuffer: 0 })
              .on('tileloadstart', () => asked.push(Date.now())).on('tileerror', () => { if (++failed % 6 === 1) note('Some radar pictures didn’t arrive. The free radar service may be busy; the map tries again as it plays.'); }));
            let i = Math.max(0, frames.length - 1), playing = {{(play ? "true" : "false")}}, timer = null, asleep = false, kind = 'rain';
            const slider = document.getElementById('slider'), time = document.getElementById('time'), play = document.getElementById('play');
            slider.max = Math.max(0, frames.length - 1); window.shows = 0;
            function show(n) {
              if (!frames.length) { time.textContent = 'No radar'; return; }
              layers.forEach((l, k) => { if (k === n) { if (!map.hasLayer(l)) l.addTo(map); l.setOpacity(kind === 'rain' ? 0.8 : 0); } else if (map.hasLayer(l)) l.setOpacity(0); });
              const next = layers[(n + 1) % layers.length]; if (playing && !asleep && !map.hasLayer(next) && recent() < LIMIT) next.addTo(map); // (ready before it's needed)
              const d = new Date(frames[n].time * 1000); time.textContent = d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
              slider.value = n; i = n; window.shows++;
            }
            function tick() { const n = (i + 1) % frames.length; if (!map.hasLayer(layers[n]) && recent() >= LIMIT) { timer = setTimeout(tick, 3000); return; } show(n); timer = setTimeout(tick, i === frames.length - 1 ? 1500 : 700); }
            const run = after => { clearTimeout(timer); if (playing && !asleep && kind === 'rain' && frames.length > 1) timer = setTimeout(tick, after); };
            play.onclick = () => { playing = !playing; play.textContent = playing ? '❚❚' : '▶'; run(0); };
            function awake(on) { asleep = !on; run(400); }
            slider.oninput = () => { playing = false; play.textContent = '▶'; clearTimeout(timer); show(+slider.value); };
            // Moving the map would load every frame again at once: only the one on screen stays, the others come back as they play.
            map.on('movestart zoomstart', () => { layers.forEach((l, k) => { if (k !== i && map.hasLayer(l)) map.removeLayer(l); }); });

            // Temperature and wind: numbers from the forecast on a grid, with a soft colour between them.
            let field = null, spots = L.layerGroup().addTo(map), due = 0;
            const ramp = { temperature: [[-15,142,124,255],[0,90,200,250],[10,52,199,89],[20,255,214,10],[28,255,159,10],[38,255,69,58]], wind: [[0,70,130,200],[20,60,190,170],[40,240,200,40],[65,250,120,40],[100,220,50,90]] };
            function colour(k, v) { const r = ramp[k]; if (v <= r[0][0]) return r[0].slice(1); for (let j = 1; j < r.length; j++) if (v <= r[j][0]) { const t = (v - r[j-1][0]) / (r[j][0] - r[j-1][0]); return [1,2,3].map(c => r[j-1][c] + (r[j][c] - r[j-1][c]) * t); } return r[r.length-1].slice(1); }
            const up = a => Math.log(Math.tan(Math.PI / 4 + a * Math.PI / 360)), down = y => (Math.atan(Math.exp(y)) * 2 - Math.PI / 2) * 180 / Math.PI;
            function clear() { if (field) map.removeLayer(field); field = null; spots.clearLayers(); }
            function ask() { if (kind === 'rain') return; const b = map.getBounds(); post(['grid', kind, b.getSouth(), b.getWest(), b.getNorth(), b.getEast()].join('|')); }
            function grid(k, g) {
              if (k !== kind) return; clear(); const W = (g.cols - 1) * 16, H = (g.rows - 1) * 16, c = document.createElement('canvas'); c.width = W; c.height = H; const x = c.getContext('2d'), im = x.createImageData(W, H), n = g.south + (g.rows - 1) * g.step, e = g.west + (g.cols - 1) * g.step, top = up(n), low = up(g.south);
              for (let r = 0; r < H; r++) { const la = (down(top + (low - top) * (r + .5) / H) - g.south) / g.step, a = Math.min(g.rows - 2, Math.max(0, Math.floor(la))), fa = la - a;
                for (let q = 0; q < W; q++) { const lo = (q + .5) / 16, b = Math.min(g.cols - 2, Math.floor(lo)), fb = lo - b, v = (y, z) => g.v[y * g.cols + z][0]; const all = [v(a,b), v(a,b+1), v(a+1,b), v(a+1,b+1)], o = (r * W + q) * 4; if (all.some(z => z === null)) continue;
                  const p = colour(k, (all[0] * (1-fb) + all[1] * fb) * (1-fa) + (all[2] * (1-fb) + all[3] * fb) * fa); im.data[o] = p[0]; im.data[o+1] = p[1]; im.data[o+2] = p[2]; im.data[o+3] = 255; } }
              x.putImageData(im, 0, 0); field = L.imageOverlay(c.toDataURL(), [[g.south, g.west], [n, e]], { opacity: .5, attribution: '<a href="https://open-meteo.com/">Open-Meteo</a> (CC BY 4.0)' }).addTo(map);
              g.v.forEach((p, j) => { if (p[0] === null) return; const at = [g.south + Math.floor(j / g.cols) * g.step, g.west + (j % g.cols) * g.step]; L.marker(at, { interactive: false, keyboard: false, icon: L.divIcon({ className: 'spot', iconSize: [64, 20], html: (k === 'wind' && p[2] !== null ? '<i style="transform:rotate(' + (p[2] + 180) + 'deg)">↑</i>' : '') + p[1] }) }).addTo(spots); });
              if (g.v.every(p => p[0] === null)) note('There is no forecast for this part of the map.');
            }
            map.on('moveend', () => { clearTimeout(due); if (kind !== 'rain') due = setTimeout(ask, 500); });
            document.querySelectorAll('#kinds button').forEach(b => b.onclick = () => { kind = b.dataset.k; document.querySelectorAll('#kinds button').forEach(o => o.setAttribute('aria-pressed', o === b)); clear(); document.getElementById('bar').style.display = kind === 'rain' ? 'flex' : 'none'; if (frames.length) show(i); run(400); ask(); });
            show(i); run(800);
            </script></body></html>
            """;
    }
}

/// <summary>The forecast now on a regular grid over a piece of the map (Open-Meteo, many places in one request).</summary>
static class MapGrid
{
    static readonly Dictionary<(double Step, int Lat, int Lon), (DateTimeOffset At, double T, double W, double D)> Kept = new();
    static readonly double[] Steps = [0.1, 0.25, 0.5, 1, 2, 4, 8, 15];
    internal static void Forget() => Kept.Clear();
    public static async Task<string> Json(double s, double w, double n, double e, bool wind, Units u)
    {
        if (!(e > w) || !(n > s)) throw new ArgumentException("empty"); s = Math.Max(-80, s); n = Math.Min(80, n); if (e - w > 360) { double mid = (e + w) / 2; (w, e) = (mid - 180, mid + 180); }
        double step = Steps.FirstOrDefault(x => (e - w) / x <= 6.5 && (n - s) / x <= 6.5, 30); int a0 = (int)Math.Floor(s / step), a1 = (int)Math.Ceiling(n / step), o0 = (int)Math.Floor(w / step), o1 = (int)Math.Ceiling(e / step); int cols = o1 - o0 + 1, rows = a1 - a0 + 1;
        double Lon(int o) { double x = (o * step + 180) % 360; return (x < 0 ? x + 360 : x) - 180; } bool Ok(int a) => Math.Abs(a * step) <= 85; var now = DateTimeOffset.UtcNow; var missing = new List<(int A, int O)>();
        for (int a = a0; a <= a1; a++) for (int o = o0; o <= o1; o++) if (Ok(a) && !(Kept.TryGetValue((step, a, o), out var k) && now - k.At < TimeSpan.FromMinutes(30))) missing.Add((a, o));
        if (missing.Count > 0)
        {
            var url = "https://api.open-meteo.com/v1/forecast?latitude=" + string.Join(",", missing.Select(p => ForecastParser.Inv(p.A * step))) + "&longitude=" + string.Join(",", missing.Select(p => ForecastParser.Inv(Lon(p.O)))) + "&current=temperature_2m,wind_speed_10m,wind_direction_10m";
            using var doc = JsonDocument.Parse(await WeatherService.GetTextAsync(url)); var all = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement]; if (all.Count != missing.Count) throw new InvalidDataException("not as many places as asked for");
            if (Kept.Count > 4000) Kept.Clear(); for (int i = 0; i < all.Count; i++) { double V(string name) => all[i].TryGetProperty("current", out var c) && c.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN; Kept[(step, missing[i].A, missing[i].O)] = (now, V("temperature_2m"), V("wind_speed_10m"), V("wind_direction_10m")); }
        }
        var b = new StringBuilder($"{{\"south\":{F(a0 * step)},\"west\":{F(o0 * step)},\"step\":{F(step)},\"rows\":{rows},\"cols\":{cols},\"v\":["); bool first = true;
        for (int a = a0; a <= a1; a++) for (int o = o0; o <= o1; o++) { if (!first) b.Append(','); first = false; var k = Kept.GetValueOrDefault((step, a, o), (default, double.NaN, double.NaN, double.NaN)); double v = wind ? k.Item3 : k.Item2; b.Append($"[{F(v)},\"{(wind ? double.IsFinite(v) ? $"{Math.Round(u.ToWind(v)):0}" : "" : u.Deg(v))}\",{F(k.Item4)}]"); }
        return b.Append("]}").ToString(); static string F(double v) => double.IsFinite(v) ? v.ToString("0.####", CultureInfo.InvariantCulture) : "null";
    }
}
