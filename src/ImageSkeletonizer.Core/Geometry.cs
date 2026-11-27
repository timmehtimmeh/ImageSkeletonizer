namespace ImageSkeletonizer.Core;

/// <summary>A 2D point / vector in image pixel coordinates.</summary>
public readonly record struct Vec2(double X, double Y)
{
    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator *(Vec2 a, double s) => new(a.X * s, a.Y * s);
    public static Vec2 operator *(double s, Vec2 a) => new(a.X * s, a.Y * s);
    public static Vec2 operator /(Vec2 a, double s) => new(a.X / s, a.Y / s);

    public double Length => Math.Sqrt(X * X + Y * Y);
    public double LengthSquared => X * X + Y * Y;
    public static double Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;
    public static double Distance(Vec2 a, Vec2 b) => (a - b).Length;

    public Vec2 Normalized()
    {
        var l = Length;
        return l < 1e-12 ? new Vec2(0, 0) : this / l;
    }
}

/// <summary>
/// One continuous cut path. The cutter follows it from the first point to the
/// last without lifting; a closed stroke returns to its first point.
/// </summary>
public sealed class Stroke
{
    public Stroke(List<Vec2> points, bool closed)
    {
        Points = points;
        Closed = closed;
    }

    public List<Vec2> Points { get; set; }
    public bool Closed { get; set; }

    public double Length
    {
        get
        {
            double len = 0;
            for (int i = 1; i < Points.Count; i++) len += Vec2.Distance(Points[i - 1], Points[i]);
            if (Closed && Points.Count > 1) len += Vec2.Distance(Points[^1], Points[0]);
            return len;
        }
    }

    public Stroke Reversed()
    {
        var p = new List<Vec2>(Points);
        p.Reverse();
        return new Stroke(p, Closed);
    }
}
