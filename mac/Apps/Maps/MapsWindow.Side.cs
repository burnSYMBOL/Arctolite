using System.Globalization;
using System.Text.Json.Nodes;

namespace Arctolite.UI.Apps.Maps;

/// <summary>The card beside the OpenStreetMap map: what was found, a route, a track, a measured distance. And the search in the map's own data.</summary>
public sealed partial class MapsWindow
{
    readonly Border _side = new() { IsVisible = false, CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Margin = new Thickness(12), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 12, 6, 12) };
    string _sideKind = ""; Action? _again; readonly Dictionary<string, object> _laid = new(); readonly Dictionary<string, (double Lat, double Lon)> _known = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>What the page needs beyond Windows': lines for routes, tracks and measuring, marks for what was found, names that can be clicked, buildings with height, a scale.</summary>
    const string MoreScript = """
        (()=>{const map=window.arcMap;if(!map)return;const host=window.chrome.webview,post=m=>host.postMessage(m),q=new URLSearchParams(location.search),dark=q.get('theme')==='dark',accent=q.get('accent')||'#2f7cf6',none={type:'FeatureCollection',features:[]};
        const data={track:none,alts:none,way:none,measure:none,found:none};let measuring=false,tall=false,scale=null,paper=false;
        const vector=()=>Object.entries(map.getStyle()?.sources||{}).find(([,s])=>s.type==='vector')?.[0];
        function add(){for(const k in data)if(!map.getSource(k))map.addSource(k,{type:'geojson',data:data[k]});
          const under=map.getLayer('pois-dot')?'pois-dot':undefined,put=(l,b)=>{if(!map.getLayer(l.id))map.addLayer(l,b)},round={'line-cap':'round','line-join':'round'},v=vector();
          if(tall&&v)put({id:'arc-tall',type:'fill-extrusion',source:v,'source-layer':'building',minzoom:14,paint:{'fill-extrusion-color':dark&&!paper?'#4a4d55':'#d5cfc4','fill-extrusion-height':['coalesce',['get','render_height'],6],'fill-extrusion-base':['coalesce',['get','render_min_height'],0],'fill-extrusion-opacity':0.82}},under);
          put({id:'arc-alts',type:'line',source:'alts',layout:round,paint:{'line-color':dark?'#a9afba':'#7c828e','line-width':6,'line-opacity':0.75}},under);
          put({id:'arc-way-edge',type:'line',source:'way',layout:round,paint:{'line-color':'#ffffff','line-width':9}},under);put({id:'arc-way',type:'line',source:'way',layout:round,paint:{'line-color':accent,'line-width':6}},under);
          put({id:'arc-track-edge',type:'line',source:'track',layout:round,paint:{'line-color':'#ffffff','line-width':7}},under);put({id:'arc-track',type:'line',source:'track',layout:round,paint:{'line-color':'#d6336c','line-width':4}},under);
          put({id:'arc-measure-fill',type:'fill',source:'measure',filter:['==',['geometry-type'],'Polygon'],paint:{'fill-color':accent,'fill-opacity':0.12}});put({id:'arc-measure-edge',type:'line',source:'measure',filter:['==',['geometry-type'],'LineString'],layout:round,paint:{'line-color':'#ffffff','line-width':6}});put({id:'arc-measure',type:'line',source:'measure',filter:['==',['geometry-type'],'LineString'],layout:round,paint:{'line-color':accent,'line-width':3}});
          put({id:'arc-measure-dot',type:'circle',source:'measure',filter:['==',['geometry-type'],'Point'],paint:{'circle-radius':6,'circle-color':'#ffffff','circle-stroke-color':accent,'circle-stroke-width':3}});
          put({id:'arc-found',type:'circle',source:'found',paint:{'circle-radius':['case',['has','mark'],13,11],'circle-color':'#d6336c','circle-stroke-color':'#ffffff','circle-stroke-width':3}});
          put({id:'arc-found-mark',type:'symbol',source:'found',filter:['has','mark'],layout:{'text-field':['get','mark'],'text-font':['Noto Sans Bold'],'text-size':14,'text-allow-overlap':true},paint:{'text-color':'#ffffff'}});
          put({id:'arc-found-name',type:'symbol',source:'found',filter:['has','name'],layout:{'text-field':['get','name'],'text-font':['Noto Sans Bold'],'text-size':14,'text-offset':[0,1.4],'text-anchor':'top','text-optional':true},paint:{'text-color':dark&&!paper?'#ffffff':'#111114','text-halo-color':dark&&!paper?'#000000':'#ffffff','text-halo-width':1.8}});}
        const hit=(p,r,layers)=>map.queryRenderedFeatures([[p.x-r,p.y-r],[p.x+r,p.y+r]],layers?{layers:layers.filter(l=>map.getLayer(l))}:undefined);
        map.on('load',add);map.on('styledata',()=>{if(map.isStyleLoaded())add()});if(map.isStyleLoaded())add();
        map.on('click',e=>{if(measuring){post({type:'measure',lat:e.lngLat.lat,lon:e.lngLat.lng});return}
          const f=hit(e.point,14,['arc-found'])[0];if(f){post({type:'found',id:String(f.properties.id)});return}if(hit(e.point,22,['pins-dot','pois-dot']).length)return;
          const a=hit(e.point,8,['arc-alts'])[0];if(a){post({type:'way',id:String(a.properties.id)});return}
          const n=hit(e.point,6).find(x=>x.layer.type==='symbol'&&['poi','place','mountain_peak','aerodrome_label','park','water_name'].includes(x.sourceLayer)&&x.properties.name);
          if(n){const g=n.geometry,c=g.type==='Point'?g.coordinates:[e.lngLat.lng,e.lngLat.lat];post({type:'named',name:String(n.properties.name),kind:String(n.properties.subclass||n.properties.class||n.sourceLayer),lat:c[1],lon:c[0]})}});
        map.on('mousemove',e=>{map.getCanvas().style.cursor=measuring?'crosshair':hit(e.point,3,['arc-found','arc-alts','pins-dot','pois-dot']).length?'pointer':''});
        function rise(on){tall=on;if(on){map.dragRotate.enable();map.touchZoomRotate.enableRotation();if(map.isStyleLoaded())add();map.easeTo({pitch:55,duration:600})}else{map.dragRotate.disable();map.touchZoomRotate.disableRotation();if(map.getLayer('arc-tall'))map.removeLayer('arc-tall');if(map.getPitch()||map.getBearing())map.easeTo({pitch:0,bearing:0,duration:600})}}
        const anew=then=>map.once('idle',()=>{map.fire('styledata');add();if(then){map.triggerRepaint();map.once('idle',then)}});
        host.addEventListener('message',ev=>{const m=ev.data||{};switch(m.cmd){
          case 'lay':data[m.kind]=m.data||none;map.getSource(m.kind)?.setData(data[m.kind]);break;
          case 'round':map.fitBounds([[m.bounds[0],m.bounds[1]],[m.bounds[2],m.bounds[3]]],{padding:{left:Math.min(m.left,map.getContainer().clientWidth*0.6),top:60,right:60,bottom:60},duration:600,maxZoom:16});break;
          case 'measuring':measuring=m.on;m.on?map.doubleClickZoom.disable():map.doubleClickZoom.enable();map.getCanvas().style.cursor=m.on?'crosshair':'';break;
          case 'tall':if(m.on!==tall)rise(m.on);break;
          case 'units':if(scale)map.removeControl(scale);scale=new maplibregl.ScaleControl({maxWidth:120,unit:m.unit});map.addControl(scale,'bottom-left');break;
          case 'paper':paper=true;map.setStyle(new URL('style/light.json',location.href).href);anew(()=>post({type:'paper'}));break;
          case 'screen':paper=false;map.setStyle(new URL('style/'+(dark?'dark':'light')+'.json',location.href).href+'?'+Date.now());anew();break;
        }});})()
        """;

    /// <summary>Puts lines or marks on the map; kept, so they're there again when the map is drawn anew.</summary>
    void Lay(string kind, IReadOnlyList<object> f) { var data = Features(f); if (f.Count == 0) _laid.Remove(kind); else _laid[kind] = data; if (_osmReady) Post(new { cmd = "lay", kind, data }); }
    void SendMore() { Post(new { cmd = "units", unit = Miles ? "imperial" : "metric" }); foreach (var (kind, data) in _laid) Post(new { cmd = "lay", kind, data }); if (D.Buildings) Post(new { cmd = "tall", on = true }); if (_measure is not null) Post(new { cmd = "measuring", on = true }); }
    static object LineOf(IEnumerable<double[]> line, object props) => new { type = "Feature", geometry = new { type = "LineString", coordinates = line.ToArray() }, properties = props };
    double[]? _roundWhenReady;
    /// <summary>Everything of a line or some places in sight, beside the card.</summary>
    void Round(IEnumerable<(double Lat, double Lon)> pts) { var l = pts.ToList(); if (l.Count == 0) return; double e = 0.0015; double[] b = [l.Min(p => p.Lon) - e, l.Min(p => p.Lat) - e, l.Max(p => p.Lon) + e, l.Max(p => p.Lat) + e]; if (_osm && _osmReady) Post(new { cmd = "round", bounds = b, left = _side.IsVisible ? _side.Width + 50 : 60 }); else { _roundWhenReady = b; if (!_osm) OpenOsm(at: ((b[1] + b[3]) / 2, (b[0] + b[2]) / 2, 12)); } }

    // ───────── kilometres or miles ─────────
    static bool Miles => D.Miles ?? RegionInfo.CurrentRegion.TwoLetterISORegionName is "US" or "GB" or "LR" or "MM";
    /// <summary>A length as people here say it.</summary>
    internal static string Dist(double m)
    {
        var c = CultureInfo.CurrentCulture; if (!Miles) return m < 950 ? $"{(m < 100 ? Math.Round(m) : Math.Round(m / 10) * 10):0} m" : (m / 1000).ToString(m < 99_500 ? "0.0" : "#,0", c) + " km";
        double ft = m * 3.28084, mi = m / 1609.344; return mi < 0.1 ? $"{Math.Round(ft / 10) * 10:0} ft" : mi.ToString(mi < 99.5 ? "0.0" : "#,0", c) + " mi";
    }
    static string Lasts(double seconds) { int min = Math.Max(1, (int)Math.Round(seconds / 60)); return min < 60 ? $"{min} min" : min < 1440 ? min % 60 == 0 ? $"{min / 60} h" : $"{min / 60} h {min % 60} min" : $"{min / 1440} d {min % 1440 / 60} h"; }

    // ───────── the card ─────────
    /// <param name="again">Draws the card anew (another look, another size).</param>
    void ShowSide(string kind, string title, string? sub, Control body, Action again, params GlassButton[] tools)
    {
        if (_measure is not null && kind != "measure") EndMeasure(); _sideKind = kind; _again = again; _side.Background = Skin.Surface; _side.BorderBrush = P.Line; _side.BoxShadow = Ui.Shadow(30, 10); var d = new DockPanel(); var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) }; var x = new GlassButton(Glyph.Close, null, circle: true) { Width = 40, Height = 40, ToolTip = "Close (Esc)", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 0, 2, 0) }; AutomationProperties.SetName(x, "Close the card"); x.SetRest(Brushes.Transparent); x.Click += CloseSide; DockPanel.SetDock(x, Dock.Right); top.Children.Add(x);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; words.Children.Add(Ui.Text(title, 18, Skin.Text, FontWeight.Bold, wrap: true)); if (!string.IsNullOrEmpty(sub)) { var t = Ui.Text(sub, 13, Skin.SubText, wrap: true); t.Margin = new Thickness(0, 2, 0, 0); words.Children.Add(t); } top.Children.Add(words); DockPanel.SetDock(top, Dock.Top); d.Children.Add(top);
        if (tools.Length > 0) { var w = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) }; foreach (var b in tools) { b.MinHeight = 40; b.Margin = new Thickness(0, 0, 8, 8); w.Children.Add(b); } DockPanel.SetDock(w, Dock.Top); d.Children.Add(w); }
        body.Margin = new Thickness(0, 0, 10, 0); d.Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); _side.Child = d; _side.IsVisible = true; FitSide();
    }
    void FitSide() { double w = Math.Max(200, _mapCell.Bounds.Width), h = Math.Max(200, _mapCell.Bounds.Height); _side.Width = Math.Min(360, w - 24); _side.MaxHeight = h - 24 - 30; }
    void HideSide() { _side.IsVisible = false; _side.Child = null; _sideKind = ""; _again = null; _measure = null; _found = []; _laid.Clear(); }
    internal void CloseSide() { if (!_side.IsVisible) return; EndMeasure(); foreach (var k in _laid.Keys.ToList()) Lay(k, []); HideSide(); }
    void EndMeasure() { if (_measure is null) return; _measure = null; Lay("measure", []); Post(new { cmd = "measuring", on = false }); }
    /// <summary>A row of the card: a picture, two lines, a click.</summary>
    static Control Row(string icon, string title, string sub, Action go, IBrush? mark = null) { var r = PlaceRow(icon, title, sub, go, mark: mark); foreach (var t in Texts((GlassButton)((DockPanel)r).Children[^1])) t.TextWrapping = TextWrapping.Wrap; return r; static IEnumerable<TextBlock> Texts(GlassButton b) => ((DockPanel)b.Child!).Children.OfType<StackPanel>().SelectMany(s => s.Children.OfType<TextBlock>()); }
    static TextBlock Credit(string text) { var t = Ui.Text(text, 11.5, Skin.SubText, wrap: true); t.Margin = new Thickness(4, 8, 4, 0); return t; }
    static Control FixLink() { var b = new GlassButton(null, "Report a mistake in the map") { MinHeight = 36, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) }; b.Click += () => OpenOutside(OsmServices.FixTheMap); return b; }

    // ───────── searching ─────────
    List<FoundPlace> _found = []; CancellationTokenSource? _looking; readonly Debouncer _type = new(TimeSpan.FromMilliseconds(130)); StackPanel? _localRows; CancellationTokenSource? _typing;
    (double Lat, double Lon)? Middle => _osmView is { } v ? (v.Lat, v.Lon) : null;
    static Task<List<FoundPlace>> Local(string text, (double, double)? near, int most, CancellationToken ct) { var store = MapsApp.Offline; return Task.Run(() => { try { return TilePlaces.Search(store, text, near, most, ct); } catch (OperationCanceledException) { return []; } }); }
    /// <summary>While typing on the OpenStreetMap map: names from the map's own data on this Mac. Nothing is sent.</summary>
    void SuggestLocal(string text)
    {
        _typing?.Cancel(); var rows = _localRows = new StackPanel(); _suggestList.Children.Add(rows); if (text.Length < 2 || MapsUrls.TryParseLatLng(text, out _, out _)) return; var stop = _typing = new();
        _type.Run(async () => { if (stop.IsCancellationRequested) return; var l = await Local(text, Middle, 8, stop.Token); if (stop.IsCancellationRequested || !_searching || rows != _localRows) return; rows.Children.Clear(); foreach (var p in l) rows.Children.Add(PlaceRow(IconOf(p), p.Name, p.Detail, () => { EndSearch(); SetSearchText(p.Name); ShowFound(p); })); });
    }
    static string IconOf(FoundPlace p) { var k = p.Detail.Split(" · ")[0]; return k switch { "Street" or "Ferry" or "Railway" => "sf:road.lanes", "Address" => "sf:house", "City" or "Town" or "Village" or "Hamlet" or "Neighbourhood" or "Country" or "Region" => "sf:building.2", "Restaurant" or "Fast food" => "sf:fork.knife", "Café" => "sf:cup.and.saucer", "Hotel" => "sf:bed.double", "Park" => "sf:tree", "Water" => "sf:drop", _ when k.StartsWith("Mountain") => "sf:mountain.2", _ when k.StartsWith("Airport") => "sf:airplane", _ => "sf:mappin" }; }

    /// <summary>May words go to OpenStreetMap's search? Asked once; Settings can take it back.</summary>
    async Task<bool> MaySearch()
    {
        if (D.OsmSearch) return true; if (Sheets.IsOpen && !_asking) return false; if (!await Sheets.Confirm("Search OpenStreetMap online?", "What you search for and the part of the map on screen go to Nominatim, OpenStreetMap's free search service, each time you press Return, never while you type. You can turn this off in Settings.", "Turn on", cancel: "Not now")) return false; D.OsmSearch = true; MapsApp.Save(); FillHint(); return true;
    }
    bool _asking;
    /// <summary>Return in the search bar on the OpenStreetMap map: first what's on this Mac, then OpenStreetMap's search if it's allowed, else Google Maps as before.</summary>
    async Task SearchHere(string text, bool online = false)
    {
        _looking?.Cancel(); var stop = _looking = new(); var l = online ? [] : await Local(text, Middle, 25, stop.Token); if (stop.IsCancellationRequested || _closed || !_osm) return;
        if (l.Count == 0 || online)
        {
            if (!Online) { Toast($"You're offline, and “{Short(Plain(text))}” isn't in the maps on this Mac. Searching further and directions need the internet."); return; }
            if (online && !await MaySearch()) return; if (!D.OsmSearch) { Navigate(MapsUrls.Search(text)); return; } Toast("Searching…");
            try { l = await OsmServices.Search(text, _osmView?.Bounds, stop.Token); } catch (OperationCanceledException) { return; } catch (HttpRequestException e) { if (!stop.IsCancellationRequested) Toast("Couldn't search: " + Plain(e.Message), "Google Maps", () => Navigate(MapsUrls.Search(text))); return; }
            if (stop.IsCancellationRequested || !_osm || _closed) return; Toasts.Hide(); online = true; if (l.Count == 0) { Toast($"OpenStreetMap doesn't know “{Short(Plain(text))}”", "Google Maps", () => Navigate(MapsUrls.Search(text))); return; }
        }
        if (l.Count == 1 || !online && TilePlaces.Fold(l[0].Name) == TilePlaces.Fold(text) && l.Count(p => TilePlaces.Fold(p.Name) == TilePlaces.Fold(text)) == 1) ShowFound(l[0]); else ShowResults(text, l, online);
    }
    void ShowResults(string text, List<FoundPlace> l, bool online)
    {
        var s = new StackPanel(); foreach (var p in l) s.Children.Add(Row(IconOf(p), p.Name, p.Detail + (Middle is { } m ? " · " + Dist(TileMath.DistanceM(m.Lat, m.Lon, p.Lat, p.Lon)) : ""), () => ShowFound(p, () => ShowResults(text, l, online)))); if (!online) { if (Online) s.Children.Add(Row("sf:globe", "Search OpenStreetMap online", D.OsmSearch ? "" : "Asks before anything is sent", () => _ = SearchHere(text, true))); s.Children.Add(Credit("Found in the map data on this Mac. © OpenStreetMap contributors")); } else s.Children.Add(Credit("Search by Nominatim. © OpenStreetMap contributors"));
        if (Online) s.Children.Add(Row(Glyph.Search, "Search Google Maps", "", () => Navigate(MapsUrls.Search(text)))); ShowSide("results", $"“{Plain(text, 60)}”", Places(l.Count), s, () => ShowResults(text, l, online)); _found = l; Lay("way", []); Lay("alts", []); Lay("track", []); Lay("found", [.. l.Select((p, i) => Dot(p.Lat, p.Lon, new { id = i.ToString(), name = Plain(p.Name, 60) }))]); Round(l.Take(12).Select(p => (p.Lat, p.Lon)));
    }
    /// <summary>One place: its card, a mark on the map, and what can be done with it.</summary>
    internal void ShowFound(FoundPlace p, Action? back = null, bool move = true)
    {
        _known[p.Name] = (p.Lat, p.Lon); var s = new StackPanel(); var saved = Lib.Places.FirstOrDefault(x => x.HasPoint && x.Name == Plain(p.Name) && TileMath.DistanceM(x.Latitude!.Value, x.Longitude!.Value, p.Lat, p.Lon) < 40); void Again() => ShowFound(p, back, false); var where = MapsUrls.Coord(Math.Round(p.Lat, 5)) + ", " + MapsUrls.Coord(Math.Round(p.Lon, 5));
        s.Children.Add(Row("sf:mappin.and.ellipse", "What's nearby", "Food, shops and more around here", () => _ = ShowNearby(p.Lat, p.Lon))); if (p.Address is null && Online) s.Children.Add(Row("sf:envelope.open", "Look up the address", D.OsmSearch ? "" : "Asks before anything is sent", () => _ = AddressOf(p, back)));
        s.Children.Add(Row("sf:ruler", "Measure from here", "", () => StartMeasure((p.Lat, p.Lon)))); if (Online) s.Children.Add(Row("sf:globe", "See it on Google Maps", "Photos, reviews, Street View", () => LeaveOsm(p.Detail.Split(" · ")[0] is "Address" or "Street" || p.Name.StartsWith("Spot ") ? MapsUrls.Pin(p.Lat, p.Lon) : $"{MapsUrls.Home}/search/{Uri.EscapeDataString(p.Name)}/@{MapsUrls.Coord(p.Lat)},{MapsUrls.Coord(p.Lon)},17z"))); s.Children.Add(Row(Glyph.Copy, "Copy coordinates", where, () => Copy(where, "Coordinates copied"))); if (back is not null) s.Children.Add(Row("sf:chevron.left", "Back to the results", "", back)); s.Children.Add(Credit("© OpenStreetMap contributors")); s.Children.Add(FixLink());
        var save = Button(saved is null ? Glyph.Star : Glyph.StarFill, saved is null ? "Save" : "Saved", () => { if (saved is not null) { _ = ShowPlace(saved); return; } var n = Lib.Save(Plain(p.Name), null, p.Lat, p.Lon); if (n.Notes.Length == 0 && p.Address is { } a) n.Notes = Plain(a, 500); Saved(); Toast($"Saved “{n.Name}”", "Details", () => _ = ShowPlace(n)); Again(); });
        ShowSide("place", Plain(p.Name), Plain(p.Address is { } full ? p.Detail.Split(" · ")[0] + "\n" + full : p.Detail, 400), s, Again, Button("sf:arrow.triangle.turn.up.right.diamond", "Directions", () => _ = Directions(p.Name), true), save, Button("sf:square.and.arrow.up", "Share…", () => ShareLink(PlaceLinks.OpenStreetMap(p.Lat, p.Lon), p.Name)));
        _found = [p]; Lay("way", []); Lay("alts", []); Lay("track", []); Lay("found", [Dot(p.Lat, p.Lon, new { id = "0", name = Plain(p.Name, 60) })]); if (!move) return; if (_osm) OsmGo(p.Lat, p.Lon, Math.Max(_osmView?.Zoom ?? 0, p.Detail.Split(" · ")[0] switch { "Country" => 5, "Region" => 7, "City" => 11, "Town" => 13, "Village" or "Neighbourhood" or "Island" => 14, _ => 16.5 })); else OpenOsm(at: (p.Lat, p.Lon, 16));
    }
    async Task AddressOf(FoundPlace p, Action? back)
    {
        if (!await MaySearch()) return; Toast("Looking it up…"); try { var a = await OsmServices.At(p.Lat, p.Lon, default); if (_closed || !_osm) return; Toasts.Hide(); if (a is null) { Toast("There's no address here"); return; } ShowFound(p.Name.StartsWith("Spot ") ? a : p with { Address = a.Address }, back, false); } catch (HttpRequestException e) { Toast("Couldn't look it up: " + Plain(e.Message)); }
    }
    /// <summary>"What's here?": the street and house number from the map's data, else the spot itself.</summary>
    async Task WhatsHere(double lat, double lon) { var store = MapsApp.Offline; var p = await Task.Run(() => TilePlaces.At(store, lat, lon)); ShowFound(p is null ? new($"Spot {MapsUrls.Coord(Math.Round(lat, 4))}, {MapsUrls.Coord(Math.Round(lon, 4))}", "", lat, lon) : p, move: false); }

    void OnMore(string? type, JsonObject m, Func<string, double> N, Func<string, string?> S)
    {
        switch (type)
        {
            case "measure": if (_measure is not null && MapsUrls.ValidLatLng(N("lat"), N("lon")) && _measure.Count < 500) { _measure.Add((N("lat"), N("lon"))); FillMeasure(); } break;
            case "found": if (int.TryParse(S("id"), out var i) && i >= 0 && i < _found.Count && !Sheets.IsOpen) { var again = _sideKind == "results" ? _again : null; ShowFound(_found[i], again, false); } break;
            case "way": if (int.TryParse(S("id"), out var w)) ChooseWay(w); break;
            case "named": if (!Sheets.IsOpen && _measure is null && S("name") is { Length: > 0 } name && MapsUrls.ValidLatLng(N("lat"), N("lon"))) ShowFound(new(Plain(name), TilePlaces.KindOf(Plain(S("kind") ?? "", 60)), N("lat"), N("lon")), move: false); break;
            case "paper": _paper?.TrySetResult(true); break;
        }
    }

    // ───────── measuring ─────────
    List<(double Lat, double Lon)>? _measure;
    /// <summary>Click points on the map; the card adds up. On Google's map this moves to the OpenStreetMap map at the same spot.</summary>
    internal void StartMeasure((double Lat, double Lon)? from = null) { EndSearch(); if (!_osm) { if (!Online && !MapsApp.Offline.HasAreas) { Toast("Measuring needs a map: connect to the internet or download an area first"); return; } OpenOsm(); } foreach (var k in _laid.Keys.ToList()) Lay(k, []); _measure = from is { } f ? [f] : []; FillMeasure(); Post(new { cmd = "measuring", on = true }); }
    void FillMeasure()
    {
        if (_measure is not { } l) return; double all = 0, last = 0; for (int i = 1; i < l.Count; i++) all += last = TileMath.DistanceM(l[i - 1].Lat, l[i - 1].Lon, l[i].Lat, l[i].Lon); var s = new StackPanel(); var big = Ui.Text(Dist(all), 30, Skin.Text, FontWeight.Bold); big.Margin = new Thickness(2, 0, 0, 4); AutomationProperties.SetName(big, "Distance " + Dist(all)); s.Children.Add(big);
        s.Children.Add(Note(l.Count == 0 ? "Click the map where you want to start." : l.Count == 1 ? "Click the next point." : $"{l.Count} points · last part {Dist(last)}" + (l.Count > 2 ? $"\nArea inside, if closed: {Area(l)}" : ""))); var undo = Button("sf:arrow.uturn.backward", "Undo", () => { if (l.Count > 0) { l.RemoveAt(l.Count - 1); FillMeasure(); } }); var clear = Button(Glyph.Delete, "Clear", () => { l.Clear(); FillMeasure(); }); undo.IsEnabled = clear.IsEnabled = l.Count > 0; undo.Opacity = clear.Opacity = l.Count > 0 ? 1 : 0.45; var export = Button(Glyph.Upload, "Export GPX", () => _ = SaveGpx("Measured line", [], [new Track("Measured line", [.. l.Select(p => new TrackPoint(p.Lat, p.Lon, null, null))])])); export.IsEnabled = l.Count > 1; export.Opacity = l.Count > 1 ? 1 : 0.45;
        ShowSide("measure", "Measure distance", "In a straight line between the points", s, FillMeasure, undo, clear, export); var f = new List<object>(); if (l.Count > 2) f.Add(new { type = "Feature", geometry = new { type = "Polygon", coordinates = new[] { l.Append(l[0]).Select(p => new[] { p.Lon, p.Lat }).ToArray() } }, properties = new { } }); if (l.Count > 1) f.Add(LineOf(l.Select(p => new[] { p.Lon, p.Lat }), new { })); f.AddRange(l.Select(p => Dot(p.Lat, p.Lon, new { }))); Lay("measure", f);
    }
    /// <summary>The area inside the points, on a ball as big as the Earth.</summary>
    static string Area(List<(double Lat, double Lon)> l) { double a = 0; for (int i = 0; i < l.Count; i++) { var (p, q) = (l[i], l[(i + 1) % l.Count]); double r = Math.PI / 180; a += (q.Lon - p.Lon) * r * (2 + Math.Sin(p.Lat * r) + Math.Sin(q.Lat * r)); } a = Math.Abs(a * 6371008.8 * 6371008.8 / 2); var c = CultureInfo.CurrentCulture; return Miles ? a < 2_600_000 ? (a / 4046.856).ToString("#,0.0", c) + " acres" : (a / 2_589_988).ToString("#,0.0", c) + " sq mi" : a < 100_000 ? a.ToString("#,0", c) + " m²" : (a / 1e6).ToString("#,0.0#", c) + " km²"; }

    // ───────── sharing ─────────
    void ShareLink(string url, string? title) { if (!ShareMenu.Address(this, url, title)) Copy(url, "Link copied"); }
    void ShareNow()
    {
        if (_osm) { if (_sideKind == "place" && _found is [{ } p]) ShareLink(PlaceLinks.OpenStreetMap(p.Lat, p.Lon), p.Name); else if (_sideKind == "route") ShareRoute(); else if (_osmView is { } o) ShareLink(PlaceLinks.OpenStreetMap(o.Lat, o.Lon, (int)Math.Round(o.Zoom + 1)), null); return; }
        if (!MapsUrls.IsMapsUrl(Source)) { Toast("Nothing to share yet"); return; } ShareLink(MapsUrls.ShareLink(Source!), MapsUrls.Describe(Source).Title is { Length: > 0 } t ? Plain(t) : null);
    }
}
