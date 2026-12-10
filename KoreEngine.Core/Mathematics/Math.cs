namespace KoreEngine;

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
