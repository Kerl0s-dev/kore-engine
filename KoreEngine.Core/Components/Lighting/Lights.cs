namespace KoreEngine;

/// <summary>
/// Lumière directionnelle (soleil) : éclaire les MeshRenderer dans la direction de l'axe avant (+Z) de l'objet.
/// S'il y en a plusieurs dans la scène, la première activée est utilisée ; sans lumière, un éclairage par défaut s'applique.
/// </summary>
public class DirectionalLight : Component
{
    public Color Color = Color.White;

    [Range(0f, 8f)] public float Intensity = 1f;

    /// <summary>Lumière ambiante : éclaire uniformément les faces non exposées à la lumière directe.</summary>
    public Color Ambient = new Color(64, 64, 72);

    /// <summary>Projette des ombres (carte d'ombre 2048, filtrée) sur la zone visible de la caméra.</summary>
    public bool CastShadows = true;

    [Range(0f, 1f)] public float ShadowStrength = 1f;

    /// <summary>Distance, depuis la caméra, jusqu'où les ombres sont calculées. Plus c'est court, plus elles sont nettes.</summary>
    [Range(5f, 500f)] public float ShadowDistance = 50f;

    /// <summary>Lumière de la scène (première DirectionalLight activée), ou l'éclairage par défaut.</summary>
    public static LightData Find(Scene scene) => SceneLighting.Collect(scene).Directional;

    internal LightData ToData() => new()
    {
        ToLight = (-transform.Forward).Normalize(),
        Color = new Vector3(Color.R / 255f, Color.G / 255f, Color.B / 255f) * Intensity,
        Ambient = new Vector3(Ambient.R / 255f, Ambient.G / 255f, Ambient.B / 255f),
        CastShadows = CastShadows,
        ShadowStrength = ShadowStrength,
        ShadowDistance = ShadowDistance
    };

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new ColorField { Label = "Color", Get = () => Color, Set = c => Color = c };
        yield return new FloatField { Label = "Intensity", Get = () => Intensity, Set = v => Intensity = v, Min = 0f, Max = 8f };
        yield return new ColorField { Label = "Ambient", Get = () => Ambient, Set = c => Ambient = c };
        yield return new BoolField { Label = "Cast Shadows", Get = () => CastShadows, Set = v => CastShadows = v };
        yield return new FloatField { Label = "Shadow Strength", Get = () => ShadowStrength, Set = v => ShadowStrength = v, Min = 0f, Max = 1f };
        yield return new FloatField { Label = "Shadow Distance", Get = () => ShadowDistance, Set = v => ShadowDistance = v, Min = 5f, Max = 500f };
    }
}

/// <summary>Lumière ponctuelle : éclaire dans toutes les directions autour de la position de l'objet, jusqu'à Range.</summary>
public class PointLight : Component
{
    public Color Color = Color.White;

    [Range(0f, 50f)] public float Intensity = 4f;

    /// <summary>Portée en unités monde : l'éclairage s'éteint progressivement jusqu'à cette distance.</summary>
    [Range(0.1f, 200f)] public float Range = 10f;

    /// <summary>
    /// Projette des ombres dans toutes les directions (6 passes de rendu par lumière). Seules les 2 lumières les plus fortes
    /// et les plus proches de la caméra, parmi celles qui ont cette case cochée, projettent réellement leurs ombres.
    /// </summary>
    public bool CastShadows = false;

    [Range(0f, 1f)] public float ShadowStrength = 1f;

    internal LocalLight ToLocal() => new()
    {
        Position = transform.WorldPosition3,
        Range = MathF.Max(Range, 0.01f),
        Color = new Vector3(Color.R / 255f, Color.G / 255f, Color.B / 255f) * Intensity,
        SpotScale = 0f,
        Direction = new Vector3(0f, -1f, 0f),
        CosOuter = -1f,
        CastsShadow = CastShadows,
        ShadowStrength = ShadowStrength
    };

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new ColorField { Label = "Color", Get = () => Color, Set = c => Color = c };
        yield return new FloatField { Label = "Intensity", Get = () => Intensity, Set = v => Intensity = v, Min = 0f, Max = 50f };
        yield return new FloatField { Label = "Range", Get = () => Range, Set = v => Range = v, Min = 0.1f, Max = 200f };
        yield return new BoolField { Label = "Cast Shadows", Get = () => CastShadows, Set = v => CastShadows = v };
        yield return new FloatField { Label = "Shadow Strength", Get = () => ShadowStrength, Set = v => ShadowStrength = v, Min = 0f, Max = 1f };
    }
}

/// <summary>Projecteur : un cône de lumière dirigé selon l'axe avant (+Z) de l'objet, jusqu'à Range.</summary>
public class SpotLight : Component
{
    public Color Color = Color.White;

    [Range(0f, 50f)] public float Intensity = 6f;

    [Range(0.1f, 200f)] public float Range = 12f;

    /// <summary>Demi-angle du cône à pleine intensité, en degrés.</summary>
    [Range(1f, 89f)] public float InnerAngle = 20f;

    /// <summary>Demi-angle du cône où la lumière s'éteint, en degrés (toujours >= InnerAngle).</summary>
    [Range(1f, 89f)] public float OuterAngle = 35f;

    internal LocalLight ToLocal()
    {
        float outer = Math.Clamp(OuterAngle, 1f, 89f);
        float inner = Math.Clamp(InnerAngle, 0.5f, outer - 0.1f);
        float cosOuter = MathF.Cos(outer * Math3D.Deg2Rad);
        float cosInner = MathF.Cos(inner * Math3D.Deg2Rad);

        return new LocalLight
        {
            Position = transform.WorldPosition3,
            Range = MathF.Max(Range, 0.01f),
            Color = new Vector3(Color.R / 255f, Color.G / 255f, Color.B / 255f) * Intensity,
            SpotScale = 1f / MathF.Max(cosInner - cosOuter, 1e-4f),
            Direction = transform.Forward.Normalize(),
            CosOuter = cosOuter
        };
    }

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new ColorField { Label = "Color", Get = () => Color, Set = c => Color = c };
        yield return new FloatField { Label = "Intensity", Get = () => Intensity, Set = v => Intensity = v, Min = 0f, Max = 50f };
        yield return new FloatField { Label = "Range", Get = () => Range, Set = v => Range = v, Min = 0.1f, Max = 200f };
        yield return new FloatField { Label = "Inner Angle", Get = () => InnerAngle, Set = v => InnerAngle = v, Min = 1f, Max = 89f };
        yield return new FloatField { Label = "Outer Angle", Get = () => OuterAngle, Set = v => OuterAngle = v, Min = 1f, Max = 89f };
    }
}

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

    /// <summary>Vrai si la scène contient au moins une lumière. Sans lumière, les sprites restent à pleine luminosité.</summary>
    public bool AnyLight;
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

        result.AnyLight = anyLight;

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
