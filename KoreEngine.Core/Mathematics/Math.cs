// Types mathématiques 3D de System.Numerics. Alias (et non "using System.Numerics") pour ne pas entrer
// en collision avec KoreEngine.Vector2 / Vector3, qui restent les types du moteur.
global using Quaternion = System.Numerics.Quaternion;
global using Matrix4x4 = System.Numerics.Matrix4x4;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using System;

namespace KoreEngine;

public class Color
{
    public int R, G, B, A;

    public Color(int red = 255, int green = 255, int blue = 255, int alpha = 255)
    {
        R = red;
        G = green;
        B = blue;
        A = alpha;
    }

    public Color(int red = 255, int green = 255, int blue = 255)
    {
        R = red;
        G = green;
        B = blue;
        A = 255;
    }

    public static Color Black => new(0, 0, 0, 255);
    public static Color White => new(255, 255, 255, 255);
    public static Color Red => new(255, 0, 0, 255);
    public static Color Green => new(0, 255, 0, 255);
    public static Color Blue => new(0, 0, 255, 255);

    public static Color Lerp(Color col1, Color col2, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new Color(
            (int)(col1.R + (col2.R - col1.R) * t),
            (int)(col1.G + (col2.G - col1.G) * t),
            (int)(col1.B + (col2.B - col1.B) * t)
        );
    }
}

public struct Rectangle
{
    public float X, Y, Width, Height;

    public Rectangle(float x, float y, float width, float height)
    {
        X = x; Y = y; Width = width; Height = height;
    }

    public float Left => X;
    public float Right => X + Width;
    public float Top => Y;
    public float Bottom => Y + Height;

    public bool Intersects(Rectangle other)
    {
        return Left < other.Right &&
               Right > other.Left &&
               Top < other.Bottom &&
               Bottom > other.Top;
    }
}

public struct Vector2 : IEquatable<Vector2>
{
    public float X;
    public float Y;

    public Vector2(float x, float y) { X = x; Y = y; }
    public Vector2(float v) { X = v; Y = v; }

    // Unary operators
    public static Vector2 operator +(Vector2 a) => a;
    public static Vector2 operator -(Vector2 a) => new(-a.X, -a.Y);

    // Vector Arithmetic
    public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vector2 operator *(Vector2 a, Vector2 b) => new(a.X * b.X, a.Y * b.Y);
    public static Vector2 operator /(Vector2 a, Vector2 b) => new(a.X / b.X, a.Y / b.Y);

    // Scalar Arithmetic
    public static Vector2 operator *(Vector2 a, float s) => new(a.X * s, a.Y * s);
    public static Vector2 operator *(float s, Vector2 a) => new(a.X * s, a.Y * s);
    public static Vector2 operator /(Vector2 a, float s) => new(a.X / s, a.Y / s);

    // Direction Constants
    public static Vector2 Zero => new(0f, 0f);
    public static Vector2 One => new(1f, 1f);
    public static Vector2 NegativeOne => new(-1f, -1f);
    public static Vector2 Up => new(0f, 1f);
    public static Vector2 Down => new(0f, -1f);
    public static Vector2 Left => new(-1f, 0f);
    public static Vector2 Right => new(1f, 0f);

    // Length / Distance
    public float Length() => MathF.Sqrt(X * X + Y * Y);
    public float LengthSquared() => X * X + Y * Y;

    public Vector2 Normalize()
    {
        float len = Length();
        return len > 0.00001f ? new Vector2(X / len, Y / len) : Zero;
    }

    public static float Distance(Vector2 a, Vector2 b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    public static float DistanceSquared(Vector2 a, Vector2 b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        return dx * dx + dy * dy;
    }

    // Vector Products
    public static float Dot(Vector2 a, Vector2 b) => a.X * b.X + a.Y * b.Y;

    // 2D Cross product returns a scalar representing the Z-component of 3D cross product
    public static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    // Interpolation
    public static Vector2 Lerp(Vector2 a, Vector2 b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new Vector2(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t
        );
    }

    public static Vector2 LerpUnclamped(Vector2 a, Vector2 b, float t)
    {
        return new Vector2(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t
        );
    }

    // Equality & Overrides
    public static bool operator ==(Vector2 a, Vector2 b) => a.X == b.X && a.Y == b.Y;
    public static bool operator !=(Vector2 a, Vector2 b) => !(a == b);

    public bool Equals(Vector2 other) => X == other.X && Y == other.Y;
    public override bool Equals(object? obj) => obj is Vector2 other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(X, Y);

    public override string ToString() => $"({X}, {Y})";
}

public struct Vector3 : IEquatable<Vector3>
{
    public float X;
    public float Y;
    public float Z;

    public Vector3(float x, float y, float z) { X = x; Y = y; Z = z; }
    public Vector3(float v) { X = v; Y = v; Z = v; }

    // Unary operators
    public static Vector3 operator +(Vector3 a) => a;
    public static Vector3 operator -(Vector3 a) => new(-a.X, -a.Y, -a.Z);

    // Vector Arithmetic
    public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vector3 operator *(Vector3 a, Vector3 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
    public static Vector3 operator /(Vector3 a, Vector3 b) => new(a.X / b.X, a.Y / b.Y, a.Z / b.Z);

    // Scalar Arithmetic
    public static Vector3 operator *(Vector3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vector3 operator *(float s, Vector3 a) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vector3 operator /(Vector3 a, float s) => new(a.X / s, a.Y / s, a.Z / s);

    // Direction Constants
    public static Vector3 Zero => new(0f, 0f, 0f);
    public static Vector3 One => new(1f, 1f, 1f);
    public static Vector3 NegativeOne => new(-1f, -1f, -1f);
    public static Vector3 Up => new(0f, 1f, 0f);
    public static Vector3 Down => new(0f, -1f, 0f);
    public static Vector3 Left => new(-1f, 0f, 0f);
    public static Vector3 Right => new(1f, 0f, 0f);

    // Length / Distance
    public float Length() => MathF.Sqrt(X * X + Y * Y + Z * Z);
    public float LengthSquared() => X * X + Y * Y + Z * Z;

    public Vector3 Normalize()
    {
        float len = Length();
        return len > 0.00001f ? new Vector3(X / len, Y / len, Z / len) : Zero;
    }

    public static float Distance(Vector3 a, Vector3 b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        float dz = b.Z - a.Z;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    public static float DistanceSquared(Vector3 a, Vector3 b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        float dz = b.Z - a.Z;
        return dx * dx + dy * dy + dz * dz;
    }

    // Vector Products
    public static float Dot(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    // 3D Cross product returns a vector representing the cross product
    public static Vector3 Cross(Vector3 a, Vector3 b)
    {
        return new Vector3(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X
        );
    }

    // Interpolation
    public static Vector3 Lerp(Vector3 a, Vector3 b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new Vector3(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            a.Z + (b.Z - a.Z) * t
        );
    }

    public static Vector3 LerpUnclamped(Vector3 a, Vector3 b, float t)
    {
        return new Vector3(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            a.Z + (b.Z - a.Z) * t
        );
    }

    // Equality & Overrides
    public static bool operator ==(Vector3 a, Vector3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
    public static bool operator !=(Vector3 a, Vector3 b) => !(a == b);

    public bool Equals(Vector3 other) => X == other.X && Y == other.Y && Z == other.Z;
    public override bool Equals(object? obj) => obj is Vector3 other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(X, Y, Z);

    public override string ToString() => $"({X}, {Y}, {Z})";
}

/// <summary>
/// Fonctions mathématiques du moteur. Cette classe MASQUE System.Math dans tout code qui utilise le namespace
/// KoreEngine (moteur et scripts de jeu) : elle doit donc offrir tout ce qu'on attend de Math. Les fonctions
/// de System.Math sont reprises dans Math.Functions.cs, les outils de jeu dans Math.cs et Math.Game.cs.
/// </summary>
public static partial class Math
{
    public static float Lerp(float start, float end, float t)
    {
        return start + t * (end - start);
    }

    #region Max
    public static float Max(float val1, float val2)
    {
        if (val1 != val2)
        {
            if (!float.IsNaN(val1))
            {
                return val2 < val1 ? val1 : val2;
            }

            return val1;
        }

        return float.IsNegative(val2) ? val1 : val2;
    }

    public static byte Max(byte val1, byte val2)
    {
        return (val1 >= val2) ? val1 : val2;
    }

    public static double Max(double val1, double val2)
    {
        if (val1 != val2)
        {
            if (!double.IsNaN(val1))
            {
                return val2 < val1 ? val1 : val2;
            }

            return val1;
        }

        return double.IsNegative(val2) ? val1 : val2;
    }

    public static short Max(short val1, short val2)
    {
        return (val1 >= val2) ? val1 : val2;
    }

    public static int Max(int val1, int val2)
    {
        return (val1 >= val2) ? val1 : val2;
    }

    public static long Max(long val1, long val2)
    {
        return (val1 >= val2) ? val1 : val2;
    }
    #endregion

    #region Clamp
    public static double Clamp(double value, double min, double max)
    {
        if (value < min)
        {
            return min;
        }
        else if (value > max)
        {
            return max;
        }

        return value;
    }

    public static short Clamp(short value, short min, short max)
    {
        if (value < min)
        {
            return min;
        }
        else if (value > max)
        {
            return max;
        }

        return value;
    }

    public static int Clamp(int value, int min, int max)
    {
        if (value < min)
        {
            return min;
        }
        else if (value > max)
        {
            return max;
        }

        return value;
    }

    public static long Clamp(long value, long min, long max)
    {
        if (value < min)
        {
            return min;
        }
        else if (value > max)
        {
            return max;
        }

        return value;
    }

    public static float Clamp(float value, float min, float max)
    {
        if (value < min)
        {
            return min;
        }
        else if (value > max)
        {
            return max;
        }

        return value;
    }
    #endregion

    // Reprise de System.Math : sans ça, Math.Min / Math.Abs / Math.Sin... ne compilent pas dans le code du jeu,
    // car KoreEngine.Math masque System.Math. Les versions float s'appuient sur MathF (pas de conversion en double).
    public const double PI = System.Math.PI;
    public const double E = System.Math.E;
    public const double Tau = System.Math.Tau;

    #region Min
    public static byte Min(byte a, byte b) => System.Math.Min(a, b);
    public static short Min(short a, short b) => System.Math.Min(a, b);
    public static int Min(int a, int b) => System.Math.Min(a, b);
    public static long Min(long a, long b) => System.Math.Min(a, b);
    public static float Min(float a, float b) => System.Math.Min(a, b);
    public static double Min(double a, double b) => System.Math.Min(a, b);
    #endregion

    #region Abs / Sign
    public static short Abs(short value) => System.Math.Abs(value);
    public static int Abs(int value) => System.Math.Abs(value);
    public static long Abs(long value) => System.Math.Abs(value);
    public static float Abs(float value) => System.Math.Abs(value);
    public static double Abs(double value) => System.Math.Abs(value);
    public static int Sign(int value) => System.Math.Sign(value);
    public static int Sign(long value) => System.Math.Sign(value);
    public static int Sign(float value) => System.Math.Sign(value);
    public static int Sign(double value) => System.Math.Sign(value);
    #endregion

    #region Puissances, racines, exponentielles
    public static float Sqrt(float value) => MathF.Sqrt(value);
    public static double Sqrt(double value) => System.Math.Sqrt(value);
    public static float Pow(float x, float y) => MathF.Pow(x, y);
    public static double Pow(double x, double y) => System.Math.Pow(x, y);
    public static float Exp(float value) => MathF.Exp(value);
    public static double Exp(double value) => System.Math.Exp(value);
    public static float Log(float value) => MathF.Log(value);
    public static double Log(double value) => System.Math.Log(value);
    public static float Log(float value, float newBase) => MathF.Log(value, newBase);
    public static double Log(double value, double newBase) => System.Math.Log(value, newBase);
    public static float Log10(float value) => MathF.Log10(value);
    public static double Log10(double value) => System.Math.Log10(value);
    #endregion

    #region Trigonométrie (radians)
    public static float Sin(float value) => MathF.Sin(value);
    public static double Sin(double value) => System.Math.Sin(value);
    public static float Cos(float value) => MathF.Cos(value);
    public static double Cos(double value) => System.Math.Cos(value);
    public static float Tan(float value) => MathF.Tan(value);
    public static double Tan(double value) => System.Math.Tan(value);
    public static float Asin(float value) => MathF.Asin(value);
    public static double Asin(double value) => System.Math.Asin(value);
    public static float Acos(float value) => MathF.Acos(value);
    public static double Acos(double value) => System.Math.Acos(value);
    public static float Atan(float value) => MathF.Atan(value);
    public static double Atan(double value) => System.Math.Atan(value);
    public static float Atan2(float y, float x) => MathF.Atan2(y, x);
    public static double Atan2(double y, double x) => System.Math.Atan2(y, x);
    #endregion

    #region Arrondis
    public static float Floor(float value) => MathF.Floor(value);
    public static double Floor(double value) => System.Math.Floor(value);
    public static float Ceiling(float value) => MathF.Ceiling(value);
    public static double Ceiling(double value) => System.Math.Ceiling(value);
    public static float Round(float value) => MathF.Round(value);
    public static double Round(double value) => System.Math.Round(value);
    public static float Truncate(float value) => MathF.Truncate(value);
    public static double Truncate(double value) => System.Math.Truncate(value);
    #endregion

    // Outils de calcul courants dans un jeu
    public const float Deg2Rad = (float)(System.Math.PI / 180.0);
    public const float Rad2Deg = (float)(180.0 / System.Math.PI);

    /// <summary>Limite la valeur à l'intervalle [0, 1].</summary>
    public static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

    /// <summary>Position de value entre a et b (0 en a, 1 en b), sans limiter le résultat.</summary>
    public static float InverseLerp(float a, float b, float value) => a == b ? 0f : (value - a) / (b - a);

    /// <summary>Convertit value de l'intervalle [fromMin, fromMax] vers [toMin, toMax].</summary>
    public static float Remap(float value, float fromMin, float fromMax, float toMin, float toMax)
        => Lerp(toMin, toMax, InverseLerp(fromMin, fromMax, value));

    /// <summary>Rapproche current de target d'au plus maxDelta, sans le dépasser.</summary>
    public static float MoveTowards(float current, float target, float maxDelta)
        => Abs(target - current) <= maxDelta ? target : current + Sign(target - current) * maxDelta;

    /// <summary>Compare deux flottants en tolérant les erreurs d'arrondi.</summary>
    public static bool Approximately(float a, float b, float tolerance = 1e-5f) => Abs(a - b) <= tolerance;
}

public static class Math3D
{
    public const float Deg2Rad = MathF.PI / 180f;
    public const float Rad2Deg = 180f / MathF.PI;

    /// <summary>Euler (degrés) -> quaternion. Z (roulis) d'abord, puis X (tangage), puis Y (lacet).</summary>
    [EditorBrowsable(EditorBrowsableState.Never), Browsable(false)]
    public static Quaternion EulerToQuaternion(Vector3 eulerDegrees)
    {
        System.Numerics.Quaternion q = System.Numerics.Quaternion.CreateFromYawPitchRoll(
            eulerDegrees.Y * Deg2Rad,
            eulerDegrees.X * Deg2Rad,
            eulerDegrees.Z * Deg2Rad);

        return new Quaternion(q.X, q.Y, q.Z, q.W);
    }

    /// <summary>
    /// Quaternion -> Euler (degrés), X dans [-90, 90], Y et Z dans [-180, 180].
    /// Au blocage de cardan (X = ±90°), Z est ramené à 0 et Y porte toute la rotation.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never), Browsable(false)]
    public static Vector3 QuaternionToEuler(Quaternion q)
    {
        var m = Matrix4x4.CreateFromQuaternion(System.Numerics.Quaternion.Normalize(new System.Numerics.Quaternion(q.X, q.Y, q.Z, q.W)));

        // System.Numerics est en convention vecteur-ligne : la matrice "colonne" R = Ry * Rx * Rz est la transposée de m.
        float sx = Math.Clamp(-m.M32, -1f, 1f);
        float x = MathF.Asin(sx);
        float y, z;

        if (MathF.Abs(sx) < 0.999999f)
        {
            y = MathF.Atan2(m.M31, m.M33);
            z = MathF.Atan2(m.M12, m.M22);
        }
        else
        {
            y = MathF.Atan2(-m.M13, m.M11);
            z = 0f;
        }

        return new Vector3(x * Rad2Deg, y * Rad2Deg, z * Rad2Deg);
    }

    [EditorBrowsable(EditorBrowsableState.Never), Browsable(false)]
    public static System.Numerics.Quaternion ToNumerics(this Quaternion q) => new(q.X, q.Y, q.Z, q.W);
    [EditorBrowsable(EditorBrowsableState.Never), Browsable(false)]
    public static Quaternion ToKore(this System.Numerics.Quaternion q) => new(q.X, q.Y, q.Z, q.W);

    [EditorBrowsable(EditorBrowsableState.Never), Browsable(false)]
    public static System.Numerics.Vector3 ToNumerics(this Vector3 v) => new(v.X, v.Y, v.Z);

    [EditorBrowsable(EditorBrowsableState.Never), Browsable(false)]
    public static Vector3 ToKore(this System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}
