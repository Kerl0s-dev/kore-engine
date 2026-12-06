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

    /// <summary>Lumière de la scène (première DirectionalLight activée), ou l'éclairage par défaut.</summary>
    public static LightData Find(Scene scene)
    {
        foreach (var obj in scene.AllObjects)
        {
            if (!obj.Enabled) continue;

            var light = obj.GetComponent<DirectionalLight>();
            if (light != null) return light.ToData();
        }
        return LightData.Default;
    }

    LightData ToData() => new()
    {
        ToLight = (-transform.Forward).Normalize(),
        Color = new Vector3(Color.R / 255f, Color.G / 255f, Color.B / 255f) * Intensity,
        Ambient = new Vector3(Ambient.R / 255f, Ambient.G / 255f, Ambient.B / 255f)
    };

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new ColorField { Label = "Color", Get = () => Color, Set = c => Color = c };
        yield return new FloatField { Label = "Intensity", Get = () => Intensity, Set = v => Intensity = v, Min = 0f, Max = 8f };
        yield return new ColorField { Label = "Ambient", Get = () => Ambient, Set = c => Ambient = c };
    }
}