namespace KoreEngine;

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