namespace KoreEngine;

/// <summary>Lumière locale (point ou spot) prête à être envoyée au shader.</summary>
public struct LocalLight
{
    public Vector3 Position;
    public float Range;        // distance au-delà de laquelle la lumière n'a plus d'effet
    public Vector3 Color;      // couleur * intensité
    public float SpotScale;    // 0 = point ; sinon 1 / (cos(angle intérieur) - cos(angle extérieur))
    public Vector3 Direction;  // spot : sens de propagation de la lumière (normalisé)
    public float CosOuter;     // spot : cos(angle extérieur)
    public bool CastsShadow;   // point light seulement pour l'instant
    public float ShadowStrength;

    public readonly bool IsSpot => SpotScale > 0f;

    /// <summary>Intensité perçue (sert à classer les lumières quand il y en a plus que le maximum).</summary>
    public readonly float Strength => MathF.Max(Color.X, MathF.Max(Color.Y, Color.Z));
}

/// <summary>
/// Éclairage d'une scène pour un rendu : la lumière directionnelle, et les lumières locales (point et spot).
/// Chaque maillage reçoit au plus MaxLocalLights lumières, choisies parmi celles qui l'atteignent.
/// </summary>
public sealed class SceneLighting
{
    public const int MaxLocalLights = 8;

    public LightData Directional = LightData.Default;
    public readonly List<LocalLight> Locals = new();

    /// <summary>Scène sans aucune lumière : un soleil par défaut évite un rendu entièrement noir.</summary>
    public static SceneLighting Default => new();

    /// <summary>
    /// Rassemble les lumières actives de la scène. Sans lumière du tout : soleil par défaut.
    /// Avec des lumières locales mais sans DirectionalLight : pas de soleil, ambiante faible.
    /// </summary>
    public static SceneLighting Collect(Scene scene)
    {
        var result = new SceneLighting();
        bool anyLight = false, foundDirectional = false;

        foreach (var obj in scene.AllObjects)
        {
            if (!obj.ActiveInHierarchy) continue;

            var directional = obj.GetComponent<DirectionalLight>();
            if (directional != null)
            {
                anyLight = true;
                if (!foundDirectional)
                {
                    result.Directional = directional.ToData();
                    foundDirectional = true;
                }
            }

            var point = obj.GetComponent<PointLight>();
            if (point != null)
            {
                anyLight = true;
                result.Locals.Add(point.ToLocal());
            }

            var spot = obj.GetComponent<SpotLight>();
            if (spot != null)
            {
                anyLight = true;
                result.Locals.Add(spot.ToLocal());
            }
        }

        if (!foundDirectional && anyLight)
            result.Directional = LightData.NoSun;

        return result;
    }

    /// <summary>
    /// Choisit au plus MaxLocalLights lumières qui atteignent la sphère (center, radius), les plus fortes d'abord.
    /// Retourne le nombre de lumières écrites dans "chosen" (indices dans Locals).
    /// </summary>
    public int SelectFor(Vector3 center, float radius, Span<int> chosen)
    {
        Span<float> scores = stackalloc float[MaxLocalLights];
        int count = 0;

        for (int i = 0; i < Locals.Count; i++)
        {
            var light = Locals[i];
            float distance = Vector3.Distance(center, light.Position);
            if (distance - radius > light.Range) continue;   // la sphère de l'objet est hors de portée

            // Plus la lumière est forte et proche (relativement à sa portée), plus elle compte
            float ratio = distance / MathF.Max(light.Range, 1e-3f);
            float score = light.Strength / (1f + ratio * ratio);

            // Insertion triée (décroissante), en ignorant ce qui dépasse le maximum
            int position = count;
            while (position > 0 && scores[position - 1] < score) position--;
            if (position >= MaxLocalLights) continue;

            int last = Math.Min(count, MaxLocalLights - 1);
            for (int k = last; k > position; k--)
            {
                scores[k] = scores[k - 1];
                chosen[k] = chosen[k - 1];
            }
            scores[position] = score;
            chosen[position] = i;
            if (count < MaxLocalLights) count++;
        }

        return count;
    }
}