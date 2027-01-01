namespace Arctolite.UI.Apps.Camera;

/// <summary>What the picture can look like. The numbers are the library's (Native/ArctoliteCamera.m, dress:effect:best:) and are kept in the settings.</summary>
public static class CameraEffects
{
    public const int None = 0, BlurBehind = 40, OwnBehind = 41;
    public static readonly (int Id, string Name)[] All =
    [
        (None, "None"), (BlurBehind, "Blur background"), (OwnBehind, "Your background"),
        (1, "Black & white"), (2, "Noir"), (3, "Sepia"), (4, "Chrome"), (5, "Instant"), (6, "Warm"), (7, "Cool"), (8, "Glow"), (9, "Comic"), (10, "Pencil"), (11, "Pop art"), (12, "Heat"), (13, "X-ray"), (14, "Negative"),
        (20, "Bulge"), (21, "Dent"), (22, "Twirl"), (23, "Squeeze"), (24, "Mirror"), (25, "Tunnel"), (26, "Fish eye"), (27, "Stretch"), (28, "Kaleidoscope"), (29, "Pixels"), (30, "Print dots"),
    ];
    public static string Name(int id) => All.FirstOrDefault(e => e.Id == id).Name ?? "None";
}
