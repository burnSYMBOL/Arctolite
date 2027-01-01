using System.Diagnostics;

namespace Arctolite.Checks;

/// <summary>Makes a small music library of tones with ffmpeg: discs, a compilation, umlauts and emoji, missing tags, lyrics, every kind of file, a broken one.</summary>
static class TestMusic
{
    static void Ff(params string[] a) { var i = new ProcessStartInfo("/opt/homebrew/bin/ffmpeg") { UseShellExecute = false }; foreach (var x in new[] { "-v", "error", "-y", "-nostdin" }.Concat(a)) i.ArgumentList.Add(x); using var p = Process.Start(i)!; p.WaitForExit(); if (p.ExitCode != 0) Console.WriteLine("ffmpeg failed: " + string.Join(' ', a)); }
    public static void Song(string file, double seconds, int hz, string? cover, params string[] tags)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!); var a = new List<string> { "-f", "lavfi", "-i", FormattableString.Invariant($"aevalsrc=0.4*sin(2*PI*{hz}*t)|0.4*sin(2*PI*{hz}*t):s=44100:d={seconds}") }; if (cover is not null) a.AddRange(["-i", cover, "-map", "0", "-map", "1", "-c:v", "copy", "-disposition:v", "attached_pic"]);
        foreach (var t in tags) { a.Add("-metadata"); a.Add(t); } if (file.EndsWith(".mp3")) a.AddRange(["-id3v2_version", "3"]); if (file.EndsWith(".aiff")) a.AddRange(["-write_id3v2", "1"]); if (file.EndsWith("alac.m4a")) a.AddRange(["-c:a", "alac"]); if (file.EndsWith(".ogg")) a.AddRange(["-c:a", "vorbis", "-strict", "-2"]); a.Add(file); Ff([.. a]);
    }
    public static void Cover(string file, string from, string to) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); Ff("-f", "lavfi", "-i", $"gradients=s=700x700:c0={from}:c1={to}:x0=0:y0=0:x1=700:y1=700:n=2", "-frames:v", "1", file); }

    public static void Make(string at)
    {
        var c = Path.GetFullPath(Path.Combine(at, "..", "covers")); string[] cs = ["sunset", "sea", "forest", "paper", "night"]; (string, string)[] cols = [("0xFF7A3C", "0x8A1C5C"), ("0x18C6E8", "0x1B2F8F"), ("0x7BC043", "0x0B4D3A"), ("0xFFFFFF", "0xF4E7C8"), ("0x33304E", "0x0A0A14")]; Parallel.For(0, 5, i => Cover(Path.Combine(c, cs[i] + ".jpg"), cols[i].Item1, cols[i].Item2)); string C(string n) => Path.Combine(c, n + ".jpg");
        var jobs = new List<Action>(); void S(string f, double s, int hz, string? cover, params string[] t) => jobs.Add(() => Song(Path.Combine(at, f), s, hz, cover, t));
        // Two discs under one album artist, short songs that follow each other.
        for (int d = 1; d <= 2; d++) for (int n = 1; n <= 3; n++) S($"The Lanterns/Evening Roads/{(d == 1 ? "Disc 1" : "Disc 2")}/0{n} Road.{(n == 1 ? "flac" : n == 2 ? "m4a" : "mp3")}", 3, 200 + 100 * n, C("sunset"), $"title={new[] { "First Light", "Second Turning", "Third Mile", "Fourth Bridge", "Fifth Lamp", "Sixth Door" }[(d - 1) * 3 + n - 1]}", "artist=The Lanterns", "album_artist=The Lanterns", "album=Evening Roads", $"track={n}/3", $"disc={d}/2", "date=2019", "genre=Rock");
        // A compilation without an album artist; another album of the same name elsewhere.
        for (int n = 1; n <= 3; n++) S($"Compilations/Greatest Hits/{n}.m4a", 40, 220 + n, C("sea"), $"title=Summer Song {n}", $"artist={new[] { "Ada Fields", "Ben Harbour", "Cleo & the Tides" }[n - 1]}", "album=Greatest Hits", $"track={n}", "date=2005", "genre=Pop");
        S("Old Band/Greatest Hits/1.mp3", 20, 330, C("night"), "title=Only One", "artist=Old Band", "album=Greatest Hits", "track=1", "date=1981", "genre=Rock");
        S("Ångström/Über Nacht/01.flac", 90, 262, C("forest"), "title=Lüneburger Mond 🌙", "artist=Ångström", "album_artist=Ångström", "album=Über Nacht", "track=1", "date=2021", "genre=Electronic");
        S("Ångström/Über Nacht/02.mp3", 95, 294, C("forest"), "title=A Very Long Title That Goes On and On Because Somebody Could Not Decide Where the Song Should Really End (Extended Live Version, Remastered)", "artist=Ångström feat. The Grand Municipal Orchestra of a Rather Small Northern Town", "album_artist=Ångström", "album=Über Nacht", "track=2", "date=2021", "genre=Electronic");
        S("White/Paper.alac.m4a", 15, 294, C("paper"), "title=Paper Boats", "artist=A Quiet Room", "album=Paper", "track=1", "date=2023", "genre=Folk");
        // Kinds macOS reads itself, kinds it doesn't, and no tags at all.
        S("Odd Kinds/ogg.ogg", 12, 262, null, "title=An Ogg Song", "artist=Odd Kinds", "album=Odd Kinds", "track=1"); S("Odd Kinds/opus.opus", 12, 262, null, "title=An Opus Song", "artist=Odd Kinds", "album=Odd Kinds", "track=2"); S("Odd Kinds/wma.wma", 12, 262, null, "title=A WMA Song", "artist=Odd Kinds", "album=Odd Kinds", "track=3"); S("Odd Kinds/wavpack.wv", 12, 262, null, "title=A WavPack Song", "artist=Odd Kinds", "album=Odd Kinds", "track=4"); S("Odd Kinds/aiff.aiff", 12, 262, null, "title=An AIFF Song"); S("untitled demo.wav", 6, 262, null);
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, j => j());
        File.Copy(C("night"), Path.Combine(at, "Odd Kinds", "cover.jpg"), true);
        File.WriteAllText(Path.Combine(at, "Ångström/Über Nacht/01.lrc"), "[ar:Ångström]\n[00:00.00]♪\n[00:01.00]The harbour lights are going out\n[00:02.20]One by one by one\n[00:03.40]Der Mond steht über allem\n[00:20.00]And nobody is left to count them\n[00:30.00]\n[00:40.00]Sleep now, little town, the tide will keep the time for everyone who ever stood here waiting\n[01:00.00]Gute Nacht\n");
        using (var f = TagLib.File.Create(Path.Combine(at, "Ångström/Über Nacht/02.mp3"))) { f.Tag.Lyrics = "Plain words without any times\nJust to be read\nLine by line"; f.Save(); }
        using (var f = TagLib.File.Create(Path.Combine(at, "Old Band/Greatest Hits/1.mp3"))) { ((TagLib.Id3v2.Tag)f.GetTag(TagLib.TagTypes.Id3v2, true)).AddFrame(new TagLib.Id3v2.SynchronisedLyricsFrame("", "eng", TagLib.Id3v2.SynchedTextType.Lyrics) { Format = TagLib.Id3v2.TimestampFormat.AbsoluteMilliseconds, Text = [new(500, "Timed inside the file"), new(61500, "Second line")] }); f.Save(); }
        var junk = new byte[60000]; new Random(4).NextBytes(junk); File.WriteAllBytes(Path.Combine(at, "Old Band", "Greatest Hits", "2 broken.mp3"), junk); File.WriteAllText(Path.Combine(at, "protected.m4p"), "x"); Directory.CreateDirectory(Path.Combine(at, "Music Library.musiclibrary")); File.Copy(Path.Combine(at, "untitled demo.wav"), Path.Combine(at, "Music Library.musiclibrary", "inside.wav"), true);
    }
}
