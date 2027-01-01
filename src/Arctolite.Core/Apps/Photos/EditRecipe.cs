using System.Text.Json;
using System.Text.Json.Serialization;
using Arctolite.Core.Persistence;

namespace Arctolite.Core.Apps.Photos;

/// <summary>A crop rectangle in 0–1 units of the turned (quarter turns + flip) picture.</summary>
public readonly record struct CropRect(double X, double Y, double W, double H)
{
    public static readonly CropRect Full = new(0, 0, 1, 1);
    [JsonIgnore] public double Right => X + W;
    [JsonIgnore] public double Bottom => Y + H;
    [JsonIgnore] public bool IsFull => Math.Abs(X) < 1e-6 && Math.Abs(Y) < 1e-6 && Math.Abs(W - 1) < 1e-6 && Math.Abs(H - 1) < 1e-6;
}

/// <summary>
/// Arctolite Photos' non-destructive edit: geometry (quarter turns, flip, straighten, crop) and the light and colour
/// sliders. The original file is never touched; the recipe is kept in a sidecar file and only baked in by "Save" or
/// "Save as copy".
/// <para>Geometry order (forward, from the upright original): flip horizontally (when <see cref="FlipH"/>), turn
/// <see cref="QuarterTurns"/> × 90° clockwise, then turn <see cref="Straighten"/> degrees clockwise about the centre;
/// the crop is taken from that, in units of the turned picture's width and height.</para>
/// </summary>
public sealed record EditRecipe
{
    public int Version { get; init; } = 1;
    public int QuarterTurns { get; init; }
    public bool FlipH { get; init; }
    /// <summary>−45…45 degrees, clockwise.</summary>
    public double Straighten { get; init; }
    public CropRect Crop { get; init; } = CropRect.Full;
    /// <summary>The aspect preset the crop was made with (kept so the editor shows it again).</summary>
    public CropAspect Aspect { get; init; } = CropAspect.Free;

    /// <summary>Stops, −2…2.</summary>
    public double Exposure { get; init; }
    /// <summary>The sliders below go −100…100.</summary>
    public double Brightness { get; init; }
    public double Contrast { get; init; }
    public double Highlights { get; init; }
    public double Shadows { get; init; }
    public double Saturation { get; init; }
    public double Vibrance { get; init; }
    public double Warmth { get; init; }
    public double Tint { get; init; }

    // ───────── since Arctolite for Mac 1.2 (written only when used, so older versions read the file as before) ─────────

    /// <summary>A ready-made look (<see cref="PhotoLook.Filters"/>); null: none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Filter { get; init; }
    /// <summary>How much less than the whole filter: 0 (all of it) … 100 (nothing).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double FilterLess { get; init; }
    /// <summary>−100…100: above 0 dark parts go to black, below 0 black turns grey.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double BlackPoint { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double WhitePoint { get; init; }
    /// <summary>Curves as "x,y;x,y…" (0–255), for all colours together and for each. Null: straight.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Curve { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? CurveRed { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? CurveGreen { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? CurveBlue { get; init; }
    /// <summary>0…100.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Sharpen { get; init; }
    /// <summary>−100…100: the contrast of larger parts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Definition { get; init; }
    /// <summary>0…100.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Noise { get; init; }
    /// <summary>−100…100: above 0 the corners get darker.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Vignette { get; init; }
    /// <summary>Repaired places: "x,y,r,dx,dy;…": middle (0–1 of width and height), radius and where the good part is taken from (in parts of the longer side), on the original.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Spots { get; init; }
    /// <summary>Red eyes: "x,y,r;…".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? RedEyes { get; init; }
    /// <summary>Straightens lines that run together (−100…100), along the original's own width and height.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double PerspectiveX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double PerspectiveY { get; init; }
    /// <summary>What was drawn and written on it (<see cref="PhotoDrawing"/>); on top of everything, in its own colours.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Drawing { get; init; }

    public static readonly EditRecipe None = new();

    [JsonIgnore] public int Turns => ((QuarterTurns % 4) + 4) % 4;
    [JsonIgnore] public bool HasGeometry => Turns != 0 || FlipH || Math.Abs(Straighten) > 0.01 || !Crop.IsFull;
    [JsonIgnore] public bool HasColour => Math.Abs(Exposure) > 0.001 || new[] { Brightness, Contrast, Highlights, Shadows, Saturation, Vibrance, Warmth, Tint }.Any(v => Math.Abs(v) > 0.01);
    [JsonIgnore] public bool HasLook => Filter is not null && FilterLess < 100 || Curve is not null || CurveRed is not null || CurveGreen is not null || CurveBlue is not null || new[] { BlackPoint, WhitePoint, Sharpen, Definition, Noise, Vignette }.Any(v => Math.Abs(v) > 0.01);
    /// <summary>Something is changed on the original itself, before turning and cropping.</summary>
    [JsonIgnore] public bool HasRepairs => Spots is not null || RedEyes is not null || HasPerspective;
    [JsonIgnore] public bool HasPerspective => Math.Abs(PerspectiveX) > 0.01 || Math.Abs(PerspectiveY) > 0.01;
    [JsonIgnore] public bool IsIdentity => !HasGeometry && !HasColour && !HasLook && !HasRepairs && Drawing is null;

    /// <summary>Only the light and colour sliders (geometry reset).</summary>
    [JsonIgnore] public EditRecipe ColourOnly => None with { Exposure = Exposure, Brightness = Brightness, Contrast = Contrast, Highlights = Highlights, Shadows = Shadows, Saturation = Saturation, Vibrance = Vibrance, Warmth = Warmth, Tint = Tint };
    [JsonIgnore] public EditRecipe GeometryOnly => None with { QuarterTurns = QuarterTurns, FlipH = FlipH, Straighten = Straighten, Crop = Crop, Aspect = Aspect };

    /// <summary>What "Paste edits" takes along: light, colour, filter and detail, but nothing that belongs to one picture (crop, turns, repairs, drawings).</summary>
    [JsonIgnore] public EditRecipe Style => this with { QuarterTurns = 0, FlipH = false, Straighten = 0, Crop = CropRect.Full, Aspect = CropAspect.Free, Spots = null, RedEyes = null, PerspectiveX = 0, PerspectiveY = 0, Drawing = null };
    /// <summary>Another picture's <see cref="Style"/> on this one's crop, turns and repairs.</summary>
    public EditRecipe WithStyle(EditRecipe other) => other.Style with { QuarterTurns = QuarterTurns, FlipH = FlipH, Straighten = Straighten, Crop = Crop, Aspect = Aspect, Spots = Spots, RedEyes = RedEyes, PerspectiveX = PerspectiveX, PerspectiveY = PerspectiveY, Drawing = Drawing };

    /// <summary>The picture's size after the quarter turns.</summary>
    public (int w, int h) TurnedSize(int w, int h) => Turns % 2 == 1 ? (h, w) : (w, h);

    /// <summary>The finished picture's size in pixels for an upright original of w × h.</summary>
    public (int w, int h) OutputSize(int w, int h)
    {
        var (tw, th) = TurnedSize(w, h);
        return (Math.Max(1, (int)Math.Round(Crop.W * tw)), Math.Max(1, (int)Math.Round(Crop.H * th)));
    }

    // ───────── what the buttons do (as seen on screen) ─────────

    /// <summary>Turns the picture 90° clockwise (or anticlockwise for −1) on screen; the crop turns with it.</summary>
    public EditRecipe RotateOnScreen(int quarterTurns)
    {
        var r = this;
        int n = ((quarterTurns % 4) + 4) % 4;
        for (int i = 0; i < n; i++)
        {
            var c = r.Crop;
            // Clockwise: the left edge becomes the top edge.
            r = r with { QuarterTurns = (r.Turns + 1) % 4, Crop = new CropRect(1 - c.Y - c.H, c.X, c.H, c.W), Aspect = CropAspects.Swapped(r.Aspect) };
        }
        return r;
    }

    /// <summary>Mirrors the picture left-to-right as seen on screen.</summary>
    public EditRecipe FlipHorizontalOnScreen()
    {
        var c = Crop;
        // Fh · R(q) · Fh^f = R(−q) · Fh^(f+1), and a mirrored straighten turns the other way.
        return this with { QuarterTurns = (4 - Turns) % 4, FlipH = !FlipH, Straighten = -Straighten, Crop = new CropRect(1 - c.X - c.W, c.Y, c.W, c.H) };
    }

    /// <summary>Mirrors the picture top-to-bottom as seen on screen.</summary>
    public EditRecipe FlipVerticalOnScreen()
    {
        var c = Crop;
        // Fv = R(180°) · Fh, so Fv · R(q) · Fh^f = R(2 − q) · Fh^(f+1).
        return this with { QuarterTurns = (6 - Turns) % 4, FlipH = !FlipH, Straighten = -Straighten, Crop = new CropRect(c.X, 1 - c.Y - c.H, c.W, c.H) };
    }

    // ───────── sidecar ─────────

    public string ToJson() => JsonSerializer.Serialize(this, Json.Options);

    public static EditRecipe? FromJson(string json)
    {
        try
        {
            var r = JsonSerializer.Deserialize<EditRecipe>(json, Json.Options);
            return r?.Sanitized();
        }
        catch { return null; }
    }

    /// <summary>Every value inside its range (a hand-edited or damaged sidecar can't break the picture).</summary>
    public EditRecipe Sanitized()
    {
        static double S(double v, double lo, double hi) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : 0;
        var c = Crop;
        double x = S(c.X, 0, 0.99), y = S(c.Y, 0, 0.99);
        double w = Math.Clamp(double.IsFinite(c.W) ? c.W : 1, 0.01, 1 - x), h = Math.Clamp(double.IsFinite(c.H) ? c.H : 1, 0.01, 1 - y);
        return this with
        {
            QuarterTurns = Turns, Straighten = S(Straighten, -45, 45), Crop = new CropRect(x, y, w, h),
            Exposure = S(Exposure, -2, 2), Brightness = S(Brightness, -100, 100), Contrast = S(Contrast, -100, 100),
            Highlights = S(Highlights, -100, 100), Shadows = S(Shadows, -100, 100), Saturation = S(Saturation, -100, 100),
            Vibrance = S(Vibrance, -100, 100), Warmth = S(Warmth, -100, 100), Tint = S(Tint, -100, 100),
            Filter = PhotoLook.Find(Filter)?.Key, FilterLess = S(FilterLess, 0, 100), BlackPoint = S(BlackPoint, -100, 100), WhitePoint = S(WhitePoint, -100, 100),
            Curve = ToneCurves.Clean(Curve), CurveRed = ToneCurves.Clean(CurveRed), CurveGreen = ToneCurves.Clean(CurveGreen), CurveBlue = ToneCurves.Clean(CurveBlue),
            Sharpen = S(Sharpen, 0, 100), Definition = S(Definition, -100, 100), Noise = S(Noise, 0, 100), Vignette = S(Vignette, -100, 100),
            Spots = PhotoRepair.Clean(Spots, 5), RedEyes = PhotoRepair.Clean(RedEyes, 3), PerspectiveX = S(PerspectiveX, -100, 100), PerspectiveY = S(PerspectiveY, -100, 100), Drawing = PhotoDrawing.Clean(Drawing),
        };
    }
}

/// <summary>Where a photo's edit recipe lives: "photo.jpg.arctolite-edit.json" next to it, or in Arctolite's data folder
/// when the photo's folder can't be written (a camera card, a read-only share).</summary>
public static class EditSidecar
{
    public const string Suffix = ".arctolite-edit.json";

    public static string BesidePath(string photo) => photo + Suffix;

    public static string FallbackPath(string photo, string fallbackDir)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(photo.ToLowerInvariant())))[..24];
        return Path.Combine(fallbackDir, hash + ".json");
    }

    public static EditRecipe? Load(string photo, string fallbackDir)
    {
        foreach (var p in new[] { BesidePath(photo), FallbackPath(photo, fallbackDir) })
        {
            try { if (File.Exists(p) && EditRecipe.FromJson(File.ReadAllText(p)) is { } r) return r; }
            catch { }
        }
        return null;
    }

    public static bool Exists(string photo, string fallbackDir) => File.Exists(BesidePath(photo)) || File.Exists(FallbackPath(photo, fallbackDir));

    /// <summary>Saves the recipe (an identity recipe removes the sidecar). Returns where it went, or null.</summary>
    public static string? Save(string photo, EditRecipe recipe, string fallbackDir)
    {
        if (recipe.IsIdentity) { Delete(photo, fallbackDir); return null; }
        var json = recipe.ToJson();
        try
        {
            File.WriteAllText(BesidePath(photo), json);
            try { File.SetAttributes(BesidePath(photo), File.GetAttributes(BesidePath(photo)) | FileAttributes.Hidden); } catch { }
            TryDelete(FallbackPath(photo, fallbackDir));
            return BesidePath(photo);
        }
        catch
        {
            try
            {
                Directory.CreateDirectory(fallbackDir);
                File.WriteAllText(FallbackPath(photo, fallbackDir), json);
                return FallbackPath(photo, fallbackDir);
            }
            catch { return null; }
        }
    }

    public static void Delete(string photo, string fallbackDir)
    {
        TryDelete(BesidePath(photo));
        TryDelete(FallbackPath(photo, fallbackDir));
    }

    static void TryDelete(string p)
    {
        try
        {
            if (!File.Exists(p)) return;
            File.SetAttributes(p, FileAttributes.Normal);
            File.Delete(p);
        }
        catch { }
    }
}
