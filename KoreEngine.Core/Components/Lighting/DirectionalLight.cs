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