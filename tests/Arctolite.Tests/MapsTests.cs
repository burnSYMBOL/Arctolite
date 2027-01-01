using Arctolite.Core.Apps.Maps;

namespace Arctolite.Tests;

public class MapsUrlTests
{
    [Fact]
    public void Search_uses_documented_url_and_escapes()
    {
        Assert.Equal("https://www.google.com/maps/search/?api=1&query=pizza%20near%20Caf%C3%A9%20%26%20Bar", MapsUrls.Search("  pizza near Café & Bar "));
    }

    [Fact]
    public void At_and_pin_are_invariant_and_clamped()
    {
        var old = System.Threading.Thread.CurrentThread.CurrentCulture;
        try
        {
            System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("https://www.google.com/maps/@48.8583701,2.2944813,17z", MapsUrls.At(48.85837009, 2.29448129, 17));
            Assert.Equal("https://www.google.com/maps/@-33.9,151.2,21z", MapsUrls.At(-33.9, 151.2, 40));
            Assert.Equal("https://www.google.com/maps/place/1.5,-2.25/@1.5,-2.25,17z", MapsUrls.Pin(1.5, -2.25));
        }
        finally { System.Threading.Thread.CurrentThread.CurrentCulture = old; }
    }

    [Theory]
    [InlineData(TravelMode.Drive, "driving")]
    [InlineData(TravelMode.Walk, "walking")]
    [InlineData(TravelMode.Transit, "transit")]
    [InlineData(TravelMode.Bike, "bicycling")]
    public void Directions_modes(TravelMode mode, string name)
    {
        Assert.Equal($"https://www.google.com/maps/dir/?api=1&origin=Home%20St%201&destination=Central%20Park&travelmode={name}",
            MapsUrls.Directions("Home St 1", "Central Park", mode));
    }

    [Fact]
    public void Directions_without_origin_leaves_it_to_google()
    {
        Assert.Equal("https://www.google.com/maps/dir/?api=1&destination=40.7%2C-74&travelmode=walking",
            MapsUrls.Directions(null, MapsUrls.LatLng(40.7, -74), TravelMode.Walk));
    }

    [Fact]
    public void Layers_and_street_view()
    {
        Assert.Equal("https://www.google.com/maps/@?api=1&map_action=map&center=10.5%2C20.25&zoom=14&basemap=satellite&layer=traffic",
            MapsUrls.Layers(BaseMap.Satellite, MapOverlay.Traffic, new MapView(10.5, 20.25, 13.6)));
        Assert.Equal("https://www.google.com/maps/@?api=1&map_action=map&basemap=terrain&layer=none", MapsUrls.Layers(BaseMap.Terrain, MapOverlay.None, null));
        Assert.Equal("https://www.google.com/maps/@?api=1&map_action=pano&viewpoint=48.858%2C2.294", MapsUrls.StreetView(48.858, 2.294));
    }

    [Fact]
    public void Parses_views()
    {
        Assert.Equal(new MapView(48.8583701, 2.2944813, 17), MapsUrls.ParseView("https://www.google.com/maps/place/Eiffel+Tower/@48.8583701,2.2944813,17z/data=!3m1"));
        var sat = MapsUrls.ParseView("https://www.google.com/maps/@40.7,-74.0,1000m/data=!3m1!1e3")!.Value;
        Assert.InRange(sat.Zoom, 15, 15.5);
        Assert.Equal(18, MapsUrls.ParseView("https://www.google.com/maps/@40.7,-74.0,3a,75y,90t/data=")!.Value.Zoom);
        Assert.Equal(new MapView(1, 2, 9), MapsUrls.ParseView("https://www.google.com/maps/@?api=1&map_action=map&center=1%2C2&zoom=9"));
        Assert.Null(MapsUrls.ParseView("https://www.google.com/maps"));
        Assert.Null(MapsUrls.ParseView("https://www.google.com/maps/@99,0,3z"));
    }

    [Fact]
    public void Zoom_by_steps_from_the_address()
    {
        Assert.Equal("https://www.google.com/maps/@1,2,16z", MapsUrls.ZoomBy("https://www.google.com/maps/@1,2,15.4z", 1));
        Assert.Equal("https://www.google.com/maps/@1,2,1z", MapsUrls.ZoomBy("https://www.google.com/maps/@1,2,1z", -1));
        Assert.Null(MapsUrls.ZoomBy("https://www.google.com/maps", 1));
    }

    [Fact]
    public void Describes_places_searches_and_routes()
    {
        var p = MapsUrls.Describe("https://www.google.com/maps/place/Eiffel+Tower/@48.8583701,2.2944813,17z/data=!3m1!4b1");
        Assert.Equal("Eiffel Tower", p.Title);
        Assert.Equal("Eiffel Tower", p.Query);
        Assert.NotNull(p.View);
        Assert.Equal("cafés", MapsUrls.Describe("https://www.google.com/maps/search/caf%C3%A9s/@1,2,14z").Title);
        Assert.Equal("Oslo", MapsUrls.Describe("https://www.google.com/maps/search/?api=1&query=Oslo").Query);
        Assert.True(MapsUrls.Describe("https://www.google.com/maps/dir/A/B/").IsDirections);
        var pin = MapsUrls.Describe("https://www.google.com/maps/place/1.5,-2.25/@1.5,-2.25,17z");
        Assert.Equal("1.5,-2.25", pin.Query);
        Assert.Null(MapsUrls.Describe("https://www.google.com/maps/@1,2,3z").Title);
    }

    [Theory]
    [InlineData("https://www.google.com/maps/place/x", MapsNav.Stay)]
    [InlineData("https://www.google.de/maps", MapsNav.Stay)]
    [InlineData("https://maps.google.co.uk/?q=x", MapsNav.Stay)]
    [InlineData("https://maps.app.goo.gl/abc", MapsNav.Stay)]
    [InlineData("https://consent.google.com/m?continue=x", MapsNav.Stay)]
    [InlineData("https://consent.google.com.au/ml", MapsNav.Stay)]
    [InlineData("https://accounts.google.com/ServiceLogin", MapsNav.Stay)]
    [InlineData("https://www.google.com/sorry/index", MapsNav.Stay)]
    [InlineData("https://www.google.com/search?q=x", MapsNav.Outside)]
    [InlineData("https://www.example.com/", MapsNav.Outside)]
    [InlineData("https://google.com.evil.example/maps", MapsNav.Outside)]
    [InlineData("https://www.google.xyz/maps", MapsNav.Outside)]
    [InlineData("https://maps.google.top/", MapsNav.Outside)]
    [InlineData("https://www.google.cat/maps", MapsNav.Stay)]
    [InlineData("tel:+123", MapsNav.Outside)]
    [InlineData("about:blank", MapsNav.Stay)]
    public void Classifies_navigation(string url, MapsNav expected) => Assert.Equal(expected, MapsUrls.Classify(url));

    [Fact]
    public void Consent_detection()
    {
        Assert.True(MapsUrls.IsConsent("https://consent.google.com/m?continue=https://www.google.com/maps"));
        Assert.True(MapsUrls.IsConsent("https://consent.google.de/ml"));
        Assert.False(MapsUrls.IsConsent("https://www.google.com/maps"));
        Assert.False(MapsUrls.IsConsent("https://consent.example.com/"));
    }

    [Fact]
    public void Share_link_drops_tracking()
    {
        Assert.Equal("https://www.google.com/maps/place/X/@1,2,3z?hl=en",
            MapsUrls.ShareLink("https://www.google.com/maps/place/X/@1,2,3z?entry=ttu&g_ep=EgoyMDI0&hl=en"));
        Assert.Equal("https://www.google.com/maps/@1,2,3z", MapsUrls.ShareLink("https://www.google.com/maps/@1,2,3z?entry=ttu"));
        Assert.Equal("https://www.google.com/maps", MapsUrls.ShareLink("https://www.google.com/maps"));
    }
}

public class MapsArgumentTests
{
    [Fact]
    public void Nothing_is_null()
    {
        Assert.Null(MapsArgument.Parse(null));
        Assert.Null(MapsArgument.Parse("   "));
        Assert.Null(MapsArgument.Parse("geo:0,0"));
    }

    [Fact]
    public void Geo_point_with_zoom()
    {
        var t = MapsArgument.Parse("geo:37.786971,-122.399677;u=35?z=12")!;
        Assert.Equal(MapsTargetKind.Point, t.Kind);
        Assert.Equal(37.786971, t.Latitude);
        Assert.Equal(-122.399677, t.Longitude);
        Assert.Equal(12, t.Zoom);
        Assert.Equal("https://www.google.com/maps/place/37.786971,-122.399677/@37.786971,-122.399677,12z", t.ToUrl());
    }

    [Fact]
    public void Geo_with_altitude()
    {
        var t = MapsArgument.Parse("geo:-33.86,151.21,40")!;
        Assert.Equal(MapsTargetKind.Point, t.Kind);
        Assert.Equal(-33.86, t.Latitude);
    }

    [Fact]
    public void Geo_query_is_a_search()
    {
        var t = MapsArgument.Parse("geo:0,0?q=1600+Amphitheatre+Parkway%2C+Mountain+View")!;
        Assert.Equal(MapsTargetKind.Search, t.Kind);
        Assert.Equal("1600 Amphitheatre Parkway, Mountain View", t.Query);
        Assert.Equal("https://www.google.com/maps/search/?api=1&query=1600%20Amphitheatre%20Parkway%2C%20Mountain%20View", t.ToUrl());
    }

    [Fact]
    public void Geo_labelled_point()
    {
        var t = MapsArgument.Parse("geo:0,0?q=48.8584,2.2945(Eiffel Tower)")!;
        Assert.Equal(MapsTargetKind.Point, t.Kind);
        Assert.Equal("Eiffel Tower", t.Label);
        Assert.Equal("Eiffel Tower", t.RecentText);
    }

    [Fact]
    public void Maps_links_open_as_they_are()
    {
        var t = MapsArgument.Parse("\"https://maps.app.goo.gl/xyz\"")!;
        Assert.Equal(MapsTargetKind.Url, t.Kind);
        Assert.Equal("https://maps.app.goo.gl/xyz", t.ToUrl());
        Assert.Equal(MapsTargetKind.Url, MapsArgument.Parse("https://www.google.com/maps/place/X")!.Kind);
        Assert.Equal("https://maps.google.com/?q=x", MapsArgument.Parse("maps.google.com/?q=x")!.ToUrl());
        var other = MapsArgument.Parse("https://example.com/")!;
        Assert.Equal(MapsTargetKind.Unsupported, other.Kind);
        Assert.Null(other.ToUrl());
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(" my LOCATION ", true)]
    [InlineData("Your location", true)]
    [InlineData("Main St", false)]
    public void My_location(string text, bool expected) => Assert.Equal(expected, MapsArgument.IsMyLocation(text));

    [Fact]
    public void Coordinates_and_addresses()
    {
        var p = MapsArgument.Parse(" 51.5007, -0.1246 ")!;
        Assert.Equal(MapsTargetKind.Point, p.Kind);
        Assert.Equal("51.5007,-0.1246", p.RecentText);
        var s = MapsArgument.Parse("10 Downing Street, London")!;
        Assert.Equal(MapsTargetKind.Search, s.Kind);
        Assert.Equal("10 Downing Street, London", s.RecentText);
        Assert.Equal(MapsTargetKind.Search, MapsArgument.Parse("123, 456")!.Kind); // not on Earth: a search
    }
}

public class MapsLibraryTests
{
    [Fact]
    public void Recent_is_unique_newest_first_and_capped()
    {
        var lib = new MapsLibrary();
        lib.AddRecent("Paris");
        lib.AddRecent("berlin");
        lib.AddRecent("paris ");
        Assert.Equal(new[] { "paris", "berlin" }, lib.Recent);
        for (int i = 0; i < 40; i++) lib.AddRecent("q" + i);
        Assert.Equal(MapsLibrary.MaxRecent, lib.Recent.Count);
        Assert.Equal("q39", lib.Recent[0]);
        lib.AddRecent("  ");
        Assert.Equal("q39", lib.Recent[0]);
        Assert.True(lib.RemoveRecent("Q39"));
        lib.ClearRecent();
        Assert.Empty(lib.Recent);
    }

    [Fact]
    public void Save_dedupes_and_renames()
    {
        var lib = new MapsLibrary();
        var a = lib.Save("Tower", "Eiffel Tower");
        var b = lib.Save("The tower", "eiffel tower");
        Assert.Same(a, b);
        Assert.Equal("The tower", a.Name);
        var pin = lib.Save("", null, 1.5, 2.5);
        Assert.Equal("1.5, 2.5", pin.Name);
        Assert.True(lib.IsSaved(null, 1.500001, 2.5));
        Assert.Equal(2, lib.Saved.Count());
        Assert.True(lib.Rename(pin.Id, "Spot"));
        Assert.False(lib.Rename(pin.Id, " "));
        Assert.True(lib.Remove(pin.Id));
        Assert.Single(lib.Places);
    }

    [Fact]
    public void Home_and_work_replace_themselves()
    {
        var lib = new MapsLibrary();
        lib.SetSpecial(PlaceKind.Home, "1 Old Road");
        lib.SetSpecial(PlaceKind.Home, "2 New Road");
        lib.SetSpecial(PlaceKind.Work, null, 3, 4);
        Assert.Equal("2 New Road", lib.Home!.Query);
        Assert.Equal("Home", lib.Home.Name);
        Assert.Equal("3,4", lib.Work!.RouteText);
        Assert.Equal(2, lib.Places.Count);
        Assert.Empty(lib.Saved);
        Assert.Throws<ArgumentException>(() => lib.SetSpecial(PlaceKind.Place, "x"));
    }

    [Fact]
    public void Saved_place_urls()
    {
        Assert.Equal(MapsUrls.Search("Oslo"), new SavedPlace { Query = "Oslo" }.Url);
        Assert.Equal(MapsUrls.Pin(1, 2), new SavedPlace { Latitude = 1, Longitude = 2 }.Url);
    }

    [Fact]
    public void Suggestions()
    {
        var lib = new MapsLibrary();
        lib.SetSpecial(PlaceKind.Home, "1 Main St");
        lib.Save("Gym", "Fit Club, Main St");
        lib.AddRecent("main square");
        lib.AddRecent("pizza");
        var empty = lib.Suggest("");
        Assert.Equal(SuggestionKind.Home, empty[0].Kind);
        Assert.Contains(empty, s => s.Kind == SuggestionKind.Recent && s.Text == "pizza");
        Assert.Contains(empty, s => s.Kind == SuggestionKind.Saved && s.Text == "Gym");
        var main = lib.Suggest("main");
        Assert.Equal(new[] { SuggestionKind.Home, SuggestionKind.Saved, SuggestionKind.Recent }, main.Select(s => s.Kind));
        Assert.Equal(MapsUrls.Search("main square"), main[2].Url);
        Assert.Equal(2, lib.Suggest("", max: 2).Count);
    }

    [Fact]
    public void Normalize_tidies_a_loaded_file()
    {
        var lib = new MapsLibrary
        {
            Places =
            {
                new SavedPlace { Id = "a", Kind = PlaceKind.Home, Query = "x" },
                new SavedPlace { Id = "a", Kind = PlaceKind.Home, Query = "y" },
                new SavedPlace { Id = "", Name = "", Query = "z" },
                new SavedPlace { Name = "broken" },
                new SavedPlace { Name = "far", Latitude = 200, Longitude = 0, Query = "q" },
                new SavedPlace { Kind = (PlaceKind)9, Query = "k" },
            },
            Recent = { "a", " ", "A", "b" },
        };
        lib.Normalize();
        Assert.Equal(4, lib.Places.Count);
        Assert.Equal("x", lib.Home!.Query);
        Assert.Equal(lib.Places.Count, lib.Places.Select(p => p.Id).Distinct().Count());
        Assert.All(lib.Places, p => Assert.False(string.IsNullOrEmpty(p.Id)));
        Assert.Equal("z", lib.Places.First(p => p.Query == "z").Name);
        Assert.Null(lib.Places.First(p => p.Name == "far").Latitude);
        Assert.Equal(PlaceKind.Place, lib.Places.First(p => p.Query == "k").Kind);
        Assert.Equal(new[] { "a", "b" }, lib.Recent);
    }

    [Fact]
    public void Round_trips_as_json()
    {
        var lib = new MapsLibrary();
        lib.Save("Spot", null, 1, 2);
        lib.AddRecent("x");
        var json = System.Text.Json.JsonSerializer.Serialize(lib);
        var back = System.Text.Json.JsonSerializer.Deserialize<MapsLibrary>(json)!;
        Assert.Equal("Spot", back.Places[0].Name);
        Assert.Equal(1, back.Places[0].Latitude);
        Assert.Equal("x", back.Recent[0]);
    }
}
