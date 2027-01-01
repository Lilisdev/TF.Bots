using System;

namespace TF.Bots.Core;

/// <summary>What src/TfBotEngine/Nova.cs takes from the game and from BotSpecials, so that these checks need neither.
/// The same float arithmetic as FNA's Vector2.</summary>
internal struct Vector2
{
    public float X, Y;
    public Vector2(float x, float y) { X = x; Y = y; }
    public static readonly Vector2 Zero = default;
    public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vector2 operator *(Vector2 a, float k) => new(a.X * k, a.Y * k);
    public static bool operator ==(Vector2 a, Vector2 b) => a.X == b.X && a.Y == b.Y;
    public static bool operator !=(Vector2 a, Vector2 b) => !(a == b);
    public override readonly bool Equals(object? o) => o is Vector2 v && this == v;
    public override readonly int GetHashCode() => HashCode.Combine(X, Y);
}

internal enum ArrowKind { Normal, Bomb, SuperBomb, Laser, Bramble, Drill, Bolt, Toy, Feather, Trigger, Prism }
