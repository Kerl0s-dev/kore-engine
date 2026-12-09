namespace KoreEngine;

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