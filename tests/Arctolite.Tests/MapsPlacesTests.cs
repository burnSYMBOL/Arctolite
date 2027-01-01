using System.Text.Json.Nodes;
using Arctolite.Core.Apps.Maps;

namespace Arctolite.Tests;

public class MapsPlaceListTests
{
    [Fact]
    public void Lists_names_membership_and_delete()
    {
        var lib = new MapsLibrary();
        var a = lib.CreateList("Trip");
        var b = lib.CreateList("trip");
        Assert.Equal("trip 2", b.Name);
        var p = lib.Save("Café", "Café de Flore, Paris");
        lib.SetInList(p, a.Id, true);
        lib.SetInList(p, a.Id, true);
        lib.SetInList(p, "missing", true);
        Assert.Equal(new[] { a.Id }, p.ListIds);
        Assert.Single(lib.PlacesIn(a.Id));
        lib.SetInList(p, a.Id, false);
        Assert.Empty(lib.PlacesIn(a.Id));
        lib.SetInList(p, b.Id, true);
        Assert.True(lib.DeleteList(b.Id));
        Assert.Empty(p.ListIds);
        Assert.Single(lib.Places); // the place stays saved
    }

    [Fact]
    public void Normalize_tidies_lists_notes_and_photos()
    {
        var lib = new MapsLibrary();
        lib.Lists.Add(new PlaceList { Id = "x", Name = "" });
        lib.Lists.Add(new PlaceList { Id = "x", Name = "Dup" });
        lib.Places.Add(new SavedPlace { Name = "A", Query = "a", Notes = null!, Photos = new() { "ok.jpg", "..\\evil.jpg", "../x.png", "..", "ok.jpg" }, ListIds = new() { "x", "gone" } });
        lib.Normalize();
        Assert.Equal(2, lib.Lists.Select(l => l.Id).Distinct().Count());
        Assert.Equal("List", lib.Lists[0].Name);
        var p = lib.Places[0];
        Assert.Equal("", p.Notes);
        Assert.Equal(new[] { "ok.jpg" }, p.Photos);
        Assert.Equal(new[] { "x" }, p.ListIds);
    }
}

public class PlacesGeoJsonTests
{
    [Fact]
    public void Export_is_geojson_with_links()
    {
        var lib = new MapsLibrary();
        var p = lib.Save("Tour Eiffel", null, 48.8583701, 2.2944813);
        p.Notes = "Go at night";
        var q = lib.Save("Louvre", "Musée du Louvre, Paris");
        var json = PlacesGeoJson.Export(new[] { p, q }, "Paris");
        var o = JsonNode.Parse(json)!;
        Assert.Equal("FeatureCollection", o["type"]!.GetValue<string>());
        Assert.Equal("Paris", o["name"]!.GetValue<string>());
        var f = o["features"]!.AsArray();
        Assert.Equal(2, f.Count);
        Assert.Equal(2.2944813, f[0]!["geometry"]!["coordinates"]![0]!.GetValue<double>());
        Assert.Equal(48.8583701, f[0]!["geometry"]!["coordinates"]![1]!.GetValue<double>());
        Assert.Equal("Go at night", f[0]!["properties"]!["notes"]!.GetValue<string>());
        Assert.Equal("https://www.google.com/maps/search/?api=1&query=48.8583701,2.2944813", f[0]!["properties"]!["google_maps_url"]!.GetValue<string>());
        Assert.StartsWith("https://www.openstreetmap.org/?mlat=48.8583701&mlon=2.2944813#map=17/", f[0]!["properties"]!["osm_url"]!.GetValue<string>());
        Assert.Null(f[1]!["geometry"]);
        Assert.Equal("Musée du Louvre, Paris", f[1]!["properties"]!["address"]!.GetValue<string>());
        Assert.Contains("Musée", json); // readable, not \u-escaped
    }

    [Fact]
    public void Round_trip()
    {
        var lib = new MapsLibrary();
        var p = lib.Save("Tour Eiffel", null, 48.85837, 2.29448);
        p.Notes = "Night";
        lib.Save("Louvre", "Musée du Louvre, Paris");
        var (name, places) = PlacesGeoJson.Import(PlacesGeoJson.Export(lib.Places, "Paris"));
        Assert.Equal("Paris", name);
        Assert.Equal(2, places.Count);
        var eiffel = places.Single(x => x.Name == "Tour Eiffel");
        Assert.Equal(48.85837, eiffel.Latitude);
        Assert.Equal("Night", eiffel.Notes);
        Assert.Equal("Musée du Louvre, Paris", places.Single(x => x.Name == "Louvre").Address);
    }

    [Fact]
    public void Reads_google_takeout_saved_places()
    {
        const string json = """
            {"type":"FeatureCollection","features":[
              {"geometry":{"coordinates":[-9.1393,38.7223],"type":"Point"},
               "properties":{"date":"2024-05-01T10:00:00Z","google_maps_url":"http://maps.google.com/?cid=1",
                 "location":{"address":"Praça do Comércio, Lisboa","name":"Praça do Comércio"},"Comment":"Sunset"},"type":"Feature"},
              {"geometry":{"coordinates":[0,0],"type":"Point"},
               "properties":{"location":{"address":"Rua Augusta 1, Lisboa","name":"Somewhere"}},"type":"Feature"},
              {"geometry":{"coordinates":[[0,0],[1,1]],"type":"LineString"},"properties":{"name":"A line"},"type":"Feature"}
            ]}
            """;
        var (_, places) = PlacesGeoJson.Import(json);
        Assert.Equal(2, places.Count);
        Assert.Equal("Praça do Comércio", places[0].Name);
        Assert.Equal("Sunset", places[0].Notes);
        Assert.Equal(38.7223, places[0].Latitude);
        // Takeout's 0,0 for places it has only an address for: kept as an address.
        Assert.Null(places[1].Latitude);
        Assert.Equal("Rua Augusta 1, Lisboa", places[1].Address);
    }

    [Fact]
    public void Rejects_non_geojson()
    {
        Assert.Throws<InvalidDataException>(() => PlacesGeoJson.Import("not json"));
        Assert.Throws<InvalidDataException>(() => PlacesGeoJson.Import("""{"type":"Topology"}"""));
    }

    [Fact]
    public void Import_into_makes_a_list_without_duplicates()
    {
        var lib = new MapsLibrary();
        var existing = lib.Save("Louvre", "Musée du Louvre, Paris");
        var places = new List<ImportedPlace>
        {
            new("The Louvre", "musée du louvre, paris", "Big", null, null),
            new("Pin", "", "", 48.1, 2.1),
        };
        var (list, added) = PlacesGeoJson.ImportInto(lib, null, places, "export");
        Assert.Equal("export", list.Name);
        Assert.Equal(1, added);
        Assert.Equal(2, lib.Places.Count);
        Assert.Contains(list.Id, existing.ListIds);
        Assert.Equal("Big", existing.Notes);
        Assert.Equal(2, lib.PlacesIn(list.Id).Count());
        var (again, _) = PlacesGeoJson.ImportInto(lib, null, places, "export");
        Assert.Equal("export 2", again.Name);
        Assert.Equal(2, lib.Places.Count);
    }

    [Fact]
    public void Share_text_and_links()
    {
        var lib = new MapsLibrary();
        var p = lib.Save("Pin", null, 1.5, -2.25);
        p.Notes = "Gate B";
        var text = PlacesGeoJson.ShareText(new[] { p }, "Trip");
        Assert.Contains("Trip", text);
        Assert.Contains("https://www.google.com/maps/search/?api=1&query=1.5,-2.25", text);
        Assert.Contains("Gate B", text);
        Assert.Equal("geo:1.5,-2.25?q=1.5,-2.25(Caf%C3%A9)", PlaceLinks.Geo(1.5, -2.25, "Café"));
        Assert.Equal("https://www.openstreetmap.org/?mlat=1.5&mlon=-2.25#map=19/1.5/-2.25", PlaceLinks.OpenStreetMap(1.5, -2.25, 25));
    }
}
