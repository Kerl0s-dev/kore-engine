namespace KoreEngine;

/// <summary>
/// Dessine une primitive 3D (cube, sphère, plan, cylindre) avec la matrice monde du Transform.
/// Couleur * texture, éclairée par la DirectionalLight de la scène, avec test de profondeur.
/// </summary>
public class MeshRenderer : RenderableComponent
{
    public PrimitiveMesh Mesh = PrimitiveMesh.Cube;

    public IntPtr Texture;
    public string TexturePath = "";

    public Color Color = Color.White;

    /// <summary>0 = mat (pas de reflet), 1 = poli (reflet très net et fort).</summary>
    [Range(0f, 1f)] public float Smoothness = 0.25f;

    /// <summary>Projette son ombre sur les autres objets.</summary>
    public bool CastShadows = true;

    /// <summary>Reçoit les ombres des autres objets.</summary>
    public bool ReceiveShadows = true;

    public override void Render(Renderer renderer, Camera? camera)
    {
        if (camera == null || gameObject == null) return;

        renderer.DrawMesh(Meshes.Get(Mesh), transform.WorldMatrix, camera, Color, Texture, Smoothness, CastShadows, ReceiveShadows);
    }

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new EnumField
        {
            Label = "Mesh",
            Names = Enum.GetNames<PrimitiveMesh>(),
            Get = () => (int)Mesh,
            Set = i => Mesh = (PrimitiveMesh)i
        };

        yield return new TextureField { Label = "Texture", Get = () => (Texture, TexturePath), Set = (tex, path) => { Texture = tex; TexturePath = path; } };

        yield return new ColorField { Label = "Color", Get = () => Color, Set = c => Color = c };
        yield return new FloatField { Label = "Smoothness", Get = () => Smoothness, Set = v => Smoothness = v, Min = 0f, Max = 1f };
        yield return new BoolField { Label = "Cast Shadows", Get = () => CastShadows, Set = v => CastShadows = v };
        yield return new BoolField { Label = "Receive Shadows", Get = () => ReceiveShadows, Set = v => ReceiveShadows = v };

        yield return new EnumField
        {
            Label = "Sorting Layer",
            Names = SortingLayers.Names.ToArray(),
            Get = () => SortingLayers.IndexOf(SortingLayer),
            Set = i => SortingLayer = SortingLayers.Names[Math.Clamp(i, 0, SortingLayers.Names.Count - 1)]
        };

        yield return new IntField { Label = "Order in Layer", Get = () => SortingOrder, Set = v => SortingOrder = v, Min = -32768, Max = 32767 };
    }
}