namespace KoreEngine;

// Outils de calcul courants dans un jeu
public static partial class Math
{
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
