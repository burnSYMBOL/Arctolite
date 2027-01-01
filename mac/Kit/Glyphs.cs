namespace Arctolite.UI
{
/// <summary>Segoe Fluent Icons / MDL2 code points.</summary>
public static class Glyph
{
    public const string Search = "", Settings = "", Power = "", Close = "", Add = "", Undo = "", Redo = "",
        Delete = "", Edit = "", Folder = "", FolderOpen = "", Lock = "", Sleep = "", Restart = "", SignOut = "",
        Hibernate = "", Wifi = "", Ethernet = "", Bluetooth = "", Volume = "", Mute = "", Brightness = "",
        Keyboard = "", Mic = "", Star = "", StarFill = "", Admin = "", Rename = "", Picture = "",
        Info = "", Copy = "", Sort = "", Check = "", Back = "", Forward = "", ChevronRight = "", ChevronLeft = "",
        Home = "", Globe = "", Document = "", Code = "", Game = "", Network = "", Personalize = "",
        Monitor = "", Speed = "", Accessibility = "", Download = "", Upload = "", Repair = "", Apps = "",
        Page = "", Hide = "", View = "", Open = "", Touch = "", Play = "", Animation = "", Remote = "",
        Minus = "", Library = "", History = "", Battery = "", Charging = "", More = "", Layout = "", Pin = "",
        Shield = "", Refresh = "", Grid = "",
        TaskView = "\uE7C4", Center = "\uE91C", NewWindow = "\uE78B", Smart = "\uE945", Dock = "\uE8A9";

    public static string BatteryLevel(int percent, bool charging)
    {
        int step = Math.Clamp((int)Math.Round(percent / 10.0), 0, 10);
        return ((char)((charging ? 0xEBAB : 0xEBA0) + step)).ToString();
    }
}

    /// <summary>
    /// The Windows apps name icons by their place in Segoe Fluent Icons, a font only Windows has. Here each is one of Apple's
    /// SF Symbols, drawn by macOS. An app may add or change entries, and "sf:name" works wherever a glyph does.
    /// </summary>
    public static class Symbols
    {
        public static readonly Dictionary<char, string> Map = new()
        {
        ['\uE000'] = "circle",
        ['\uE14C'] = "list.bullet.indent",
        ['\uE700'] = "line.3.horizontal",
        ['\uE701'] = "wifi",
        ['\uE706'] = "sun.max",
        ['\uE707'] = "mappin",
        ['\uE708'] = "moon",
        ['\uE709'] = "airplane",
        ['\uE70B'] = "square.and.pencil",
        ['\uE70D'] = "chevron.down",
        ['\uE70E'] = "chevron.up",
        ['\uE70F'] = "pencil",
        ['\uE710'] = "plus",
        ['\uE711'] = "xmark",
        ['\uE712'] = "ellipsis",
        ['\uE713'] = "gearshape",
        ['\uE714'] = "video",
        ['\uE715'] = "envelope",
        ['\uE716'] = "person.2",
        ['\uE71A'] = "stop.fill",
        ['\uE71B'] = "link",
        ['\uE71C'] = "line.3.horizontal.decrease",
        ['\uE71F'] = "minus.magnifyingglass",
        ['\uE720'] = "mic",
        ['\uE721'] = "magnifyingglass",
        ['\uE722'] = "camera",
        ['\uE723'] = "paperclip",
        ['\uE724'] = "paperplane.fill",
        ['\uE727'] = "eye.slash",
        ['\uE72A'] = "arrow.right",
        ['\uE72B'] = "arrow.left",
        ['\uE72C'] = "arrow.clockwise",
        ['\uE72D'] = "square.and.arrow.up",
        ['\uE72E'] = "lock",
        ['\uE734'] = "star",
        ['\uE735'] = "star.fill",
        ['\uE736'] = "book",
        ['\uE739'] = "square",
        ['\uE73A'] = "checkmark.square",
        ['\uE73E'] = "checkmark",
        ['\uE73F'] = "arrow.down.right.and.arrow.up.left",
        ['\uE740'] = "arrow.up.left.and.arrow.down.right",
        ['\uE745'] = "tv.and.mediabox",
        ['\uE749'] = "printer",
        ['\uE74A'] = "arrow.up",
        ['\uE74B'] = "arrow.down",
        ['\uE74D'] = "trash",
        ['\uE74E'] = "square.and.arrow.down",
        ['\uE74F'] = "speaker.slash",
        ['\uE762'] = "checklist",
        ['\uE765'] = "keyboard",
        ['\uE767'] = "speaker.wave.2",
        ['\uE768'] = "play.fill",
        ['\uE769'] = "pause.fill",
        ['\uE76B'] = "chevron.left",
        ['\uE76C'] = "chevron.right",
        ['\uE76F'] = "line.3.horizontal",
        ['\uE774'] = "globe",
        ['\uE777'] = "arrow.counterclockwise",
        ['\uE77B'] = "person",
        ['\uE77F'] = "doc.on.clipboard",
        ['\uE783'] = "exclamationmark.circle",
        ['\uE787'] = "calendar",
        ['\uE789'] = "megaphone",
        ['\uE790'] = "paintpalette",
        ['\uE792'] = "square.and.arrow.down.on.square",
        ['\uE793'] = "circle.lefthalf.filled",
        ['\uE7A6'] = "arrow.uturn.forward",
        ['\uE7A7'] = "arrow.uturn.backward",
        ['\uE7A8'] = "crop",
        ['\uE7AC'] = "arrow.up.forward.app",
        ['\uE7AD'] = "rotate.right",
        ['\uE7B3'] = "eye",
        ['\uE7B5'] = "circle",
        ['\uE7BA'] = "exclamationmark.triangle",
        ['\uE7BC'] = "text.book.closed",
        ['\uE7BE'] = "graduationcap",
        ['\uE7C3'] = "doc",
        ['\uE7C8'] = "record.circle",
        ['\uE7ED'] = "bell.slash",
        ['\uE7F0'] = "captions.bubble",
        ['\uE7F4'] = "tv",
        ['\uE80A'] = "square.grid.3x3",
        ['\uE80F'] = "house",
        ['\uE81D'] = "location",
        ['\uE823'] = "clock",
        // Calculator, Clock, Reminders, Calendar
        ['\uE738'] = "minus", ['\uE81C'] = "clock.arrow.circlepath", ['\uE916'] = "stopwatch", ['\uE7BF'] = "cart", ['\uE8BF'] = "calendar.circle", ['\uE7C1'] = "flag", ['\uE7EE'] = "person.crop.circle", ['\uE913'] = "road.lanes", ['\uE719'] = "bag", ['\uE825'] = "building.columns", ['\uE821'] = "briefcase", ['\uE82F'] = "bubble.left", ['\uE7FC'] = "gamecontroller", ['\uE8C9'] = "exclamationmark",
        ['\uE82D'] = "book.closed",
        ['\uE890'] = "eye",
        ['\uE892'] = "backward.end.fill",
        ['\uE893'] = "forward.end.fill",
        ['\uE894'] = "xmark.circle",
        ['\uE895'] = "arrow.triangle.2.circlepath",
        ['\uE896'] = "arrow.down.circle",
        ['\uE897'] = "questionmark.circle",
        ['\uE898'] = "arrow.up.circle",
        ['\uE89A'] = "rectangle.split.2x1",
        ['\uE89E'] = "arrow.triangle.2.circlepath.camera",
        ['\uE8A1'] = "doc.text.magnifyingglass",
        ['\uE8A3'] = "plus.magnifyingglass",
        ['\uE8A4'] = "bookmark",
        ['\uE8A5'] = "doc.text",
        ['\uE8A7'] = "arrow.up.right.square",
        ['\uE8A9'] = "square.grid.2x2",
        ['\uE8AB'] = "arrow.left.arrow.right",
        ['\uE8AC'] = "character.cursor.ibeam",
        ['\uE8B1'] = "shuffle",
        ['\uE8B5'] = "square.and.arrow.down",
        ['\uE8B7'] = "folder",
        ['\uE8B9'] = "photo",
        ['\uE8BD'] = "text.bubble",
        ['\uE8C1'] = "character.book.closed",
        ['\uE8C3'] = "rectangle.and.text.magnifyingglass",
        ['\uE8C6'] = "scissors",
        ['\uE8C8'] = "doc.on.doc",
        ['\uE8CB'] = "arrow.up.arrow.down",
        ['\uE8D2'] = "textformat",
        ['\uE8D6'] = "music.note",
        ['\uE8DA'] = "folder",
        ['\uE8E1'] = "hand.thumbsup",
        ['\uE8E5'] = "folder",
        ['\uE8E9'] = "textformat.size",
        ['\uE8EC'] = "tag",
        ['\uE8ED'] = "repeat.1",
        ['\uE8EE'] = "repeat",
        ['\uE8EF'] = "function",
        ['\uE8F1'] = "books.vertical",
        ['\uE8F2'] = "bubble.left.and.bubble.right",
        ['\uE8FB'] = "checkmark",
        ['\uE8FD'] = "list.bullet",
        ['\uE909'] = "globe.americas",
        ['\uE90B'] = "music.note.list",
        ['\uE90F'] = "wrench.adjustable",
        ['\uE91B'] = "photo",
        ['\uE921'] = "minus",
        ['\uE93C'] = "square.stack",
        ['\uE943'] = "chevron.left.forwardslash.chevron.right",
        ['\uE945'] = "sparkles",
        ['\uE946'] = "info.circle",
        ['\uE950'] = "cpu",
        ['\uE964'] = "moon.stars",
        ['\uE993'] = "speaker.wave.1",
        ['\uE9A6'] = "arrow.up.left.and.down.right.magnifyingglass",
        ['\uE9F5'] = "gearshape.2",
        ['\uEA1F'] = "bolt.slash",
        ['\uEA35'] = "circle.grid.cross",
        ['\uEA37'] = "rectangle.grid.1x2",
        ['\uEA80'] = "lightbulb",
        ['\uEA8F'] = "bell",
        ['\uEA99'] = "broom",
        ['\uEB51'] = "heart",
        ['\uEB52'] = "heart.fill",
        ['\uEC15'] = "dial.low",
        ['\uEC4F'] = "music.note",
        ['\uEC54'] = "waveform",
        ['\uED14'] = "qrcode",
        ['\uED3C'] = "gobackward.10",
        ['\uED3D'] = "goforward.10",
        ['\uEDE1'] = "square.and.arrow.up.on.square",
        ['\uF0E2'] = "square.grid.2x2",
        ['\uF8FF'] = "apple.logo",
        };
        static readonly Dictionary<(string, int), Avalonia.Media.Imaging.Bitmap?> Cache = new();
        public static string? NameOf(string? glyph) => string.IsNullOrEmpty(glyph) ? null : glyph.StartsWith("sf:") ? glyph[3..] : glyph.Length == 1 && glyph[0] >= '\uE000' && glyph[0] <= '\uF8FF' ? Map.GetValueOrDefault(glyph[0], "questionmark.square.dashed") : null;
        /// <summary>The symbol as a white picture with the shape in its alpha.</summary>
        public static Avalonia.Media.Imaging.Bitmap? Picture(string name, int px)
        {
            if (Cache.TryGetValue((name, px), out var hit)) return hit;
            Avalonia.Media.Imaging.Bitmap? b = null;
            try { if (Arctolite.Services.Mac.Symbol(name, px) is { } d) { var w = new Avalonia.Media.Imaging.WriteableBitmap(new PixelSize(px, px), new Vector(96, 96), Avalonia.Platform.PixelFormat.Rgba8888, Avalonia.Platform.AlphaFormat.Premul); using (var f = w.Lock()) for (int y = 0; y < px; y++) System.Runtime.InteropServices.Marshal.Copy(d, y * px * 4, f.Address + y * f.RowBytes, px * 4); b = w; } else Arctolite.Services.Log.Note("No symbol called " + name); }
            catch (Exception e) { Arctolite.Services.Log.Note($"Symbol {name}: {e.Message}"); }
            return Cache[(name, px)] = b;
        }
    }
}

namespace Arctolite.UI.Apps.Music
{
    /// <summary>Icons used by Music and other apps.</summary>
    public static class G
{
    public const string Play = "\uE768", Pause = "\uE769", Next = "\uE893", Prev = "\uE892", Shuffle = "\uE8B1", Repeat = "\uE8EE", RepeatOne = "\uE8ED",
        Volume = "\uE767", Mute = "\uE74F", VolumeLow = "\uE993", Note = "\uE8D6", Album = "\uE93C", Artist = "\uE77B", List = "\uE8FD", Lyrics = "\uE8BD",
        Down = "\uE70D", Up = "\uE70E", More = "\uE712", Add = "\uE710", Search = "\uE721", Settings = "\uE713", Folder = "\uE8B7", Refresh = "\uE72C",
        Delete = "\uE74D", Tag = "\uE8EC", MoveUp = "\uE74A", MoveDown = "\uE74B", Import = "\uE8B5", Share = "\uE72D", Save = "\uE74E", Back = "\uE72B",
        Library = "\uE8F1", Open = "\uE8E5", Rename = "\uE8AC", Queue = "\uE90B", Close = "\uE711", Clock = "\uE823", Camera = "\uE722", Video = "\uE714",
        Flash = "\uE945", FlashOff = "\uEA1F", SwitchCam = "\uE89E", Grid = "\uE80A", Qr = "\uED14", Copy = "\uE8C8", Link = "\uE71B", Globe = "\uE774",
        Book = "\uE82D", Bookmark = "\uE8A4", Bookmarks = "\uE8A4", FontSize = "\uE8E9", ZoomIn = "\uE8A3", ZoomOut = "\uE71F", Page = "\uE7C3",
        Brightness = "\uE706", Text = "\uE8D2", Info = "\uE946", Check = "\uE73E", Fit = "\uE9A6", Scroll = "\uE8CB", Mirror = "\uE8AB", Stop = "\uE71A",
        Contents = "\uE14C", Picture = "\uE91B";
}


}
