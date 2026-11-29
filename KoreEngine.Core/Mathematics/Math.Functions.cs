namespace KoreEngine;

// Reprise de System.Math : sans ça, Math.Min / Math.Abs / Math.Sin... ne compilent pas dans le code du jeu,
// car KoreEngine.Math masque System.Math. Les versions float s'appuient sur MathF (pas de conversion en double).
public static partial class Math
{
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
}
