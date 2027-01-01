namespace Arctolite.UI.Whiteboard;

/// <summary>WPF's empty rectangle for Avalonia's <see cref="Rect"/>: "nothing", which joins with anything.</summary>
static class Rects
{
    static readonly Rect Nothing = new(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);

    extension(Rect)
    {
        public static Rect Empty => Nothing;
    }

    extension(Rect r)
    {
        public bool IsEmpty => r.Width < 0;

        /// <summary>The smallest rectangle around both (either may be empty).</summary>
        public Rect With(Rect o)
        {
            if (r.IsEmpty) return o;
            if (o.IsEmpty) return r;
            double x = Math.Min(r.X, o.X), y = Math.Min(r.Y, o.Y);
            return new Rect(x, y, Math.Max(r.Right, o.Right) - x, Math.Max(r.Bottom, o.Bottom) - y);
        }
    }

    public static Rect Around(this IEnumerable<Rect> all) { var r = Rect.Empty; foreach (var x in all) r = r.With(x); return r; }
}
