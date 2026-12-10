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
