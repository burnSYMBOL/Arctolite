using Arctolite.Checks;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Music;

// Mostly pictures: dark, OLED with a colour, white artwork, long titles, small and narrow windows, an empty library.
string music = "";
return Drive.Run("music", args, Arctolite.Program.Window, async d =>
{
    var w = (MusicWindow)d.W; var p = w.Player; string F(string s) => Path.Combine(music, s); double At() => p.Position.TotalSeconds; await d.Pic("34-empty"); d.Is(d.Sees("No music yet") && d.Named("Add a Folder") is not null, "an empty library says what to do");
    Pick.Answer = _ => music; await d.Click("Add a Folder"); d.Is(await d.Until(() => w.Library.Tracks.Count >= 19 && w.Library.Albums.Count > 5, 15000), "a folder added"); d.Is(w.Settings.Folders.SequenceEqual([music]), "and remembered"); await d.Pump(300); var road = w.Library.Albums.First(a => a.Title == "Evening Roads"); p.PlayList([F("Odd Kinds/aiff.aiff")], 0, autoplay: false);
    // Dark, and OLED with a colour.
    w.SetLook(AppLook.Dark); await d.Key(Key.D1, RawInputModifiers.Meta); await d.Pic("30-dark-albums", 600); w.ShowAlbum(road); await d.Pic("31-dark-album", 600); await d.Key(Key.D3, RawInputModifiers.Meta); await d.Click("More"); await d.Pic("32-dark-menu"); await d.Key(Key.Escape); SharedSettings.Now.Accent = "blue"; w.SetLook(AppLook.Oled); await d.Pump(300); await d.Click("More for An AIFF Song"); await d.Pic("33-oled-blue-menu"); await d.Key(Key.Escape); SharedSettings.Now.Accent = "black"; w.SetLook(AppLook.Light);
    // White artwork, long titles, a small window.
    p.PlayList(w.Library.Albums.First(a => a.Title == "Über Nacht").Tracks.Select(t => t.Path).ToList(), 1); await d.Until(() => At() > 0.1); w.NowPlaying.Show(1); await d.Pic("22-long-plain-lyrics", 900); d.Is(d.Sees("Just to be read"), "lyrics from the tags"); d.Is(MusicLibrary.LoadLyrics(F("Old Band/Greatest Hits/1.mp3")) == "[00:00.500]Timed inside the file\n[01:01.500]Second line", "timed lyrics from the tags"); w.NowPlaying.SetPanel(0); p.PlayList([F("White/Paper.alac.m4a")], 0); await d.Pic("23-white", 900); w.Width = 700; w.Height = 520; await d.Pic("24-small-nowplaying", 700); w.NowPlaying.SetPanel(2); await d.Pic("25-small-upnext"); await d.Key(Key.Escape); await d.Pic("26-small-album", 600); await d.Key(Key.D1, RawInputModifiers.Meta); await d.Pic("27-small-albums"); w.Width = 420; w.Height = 700; await d.Pic("28-narrow", 500); w.NowPlaying.Show(0); await d.Pic("29-narrow-nowplaying", 700); await d.Key(Key.Escape); w.Width = 1180; w.Height = 800;
}, d => { music = Path.Combine(d.Dir, "Music"); TestMusic.Make(music); MusicLibrary.MusicFolder = Path.Combine(d.Dir, "Nothing here"); Directory.CreateDirectory(MusicLibrary.MusicFolder); });
