using System;

namespace Microsoft.Xna.Framework;

/// <summary>FNA's Vector2 and Point as the bots' core uses them, the same float arithmetic.</summary>
internal struct Vector2 : IEquatable<Vector2>
{
    public float X, Y;
    public Vector2(float x, float y) { X = x; Y = y; }
    public static Vector2 Zero => default;
    public readonly float Length() => (float)Math.Sqrt(X * X + Y * Y);
    public readonly float LengthSquared() => X * X + Y * Y;
    public static Vector2 Normalize(Vector2 v) { float k = 1f / (float)Math.Sqrt(v.X * v.X + v.Y * v.Y); return new Vector2(v.X * k, v.Y * k); }
    public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vector2 operator -(Vector2 a) => new(-a.X, -a.Y);
    public static Vector2 operator *(Vector2 a, float k) => new(a.X * k, a.Y * k);
    public static Vector2 operator *(float k, Vector2 a) => new(a.X * k, a.Y * k);
    public static Vector2 operator /(Vector2 a, float k) { float f = 1f / k; return new(a.X * f, a.Y * f); }
    public static bool operator ==(Vector2 a, Vector2 b) => a.X == b.X && a.Y == b.Y;
    public static bool operator !=(Vector2 a, Vector2 b) => !(a == b);
    public readonly bool Equals(Vector2 o) => this == o;
    public override readonly bool Equals(object? o) => o is Vector2 v && this == v;
    public override readonly int GetHashCode() => HashCode.Combine(X, Y);
    public override readonly string ToString() => FormattableString.Invariant($"{X:0.##},{Y:0.##}");
}

internal struct Point : IEquatable<Point>
{
    public int X, Y;
    public Point(int x, int y) { X = x; Y = y; }
    public static bool operator ==(Point a, Point b) => a.X == b.X && a.Y == b.Y;
    public static bool operator !=(Point a, Point b) => !(a == b);
    public readonly bool Equals(Point o) => this == o;
    public override readonly bool Equals(object? o) => o is Point p && this == p;
    public override readonly int GetHashCode() => X * 31 + Y;
}
