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

    public override void Render(Renderer renderer, Camera? camera)
    {
        if (camera == null || gameObject == null) return;

        renderer.DrawMesh(Meshes.Get(Mesh), transform.WorldMatrix, camera, Color, Texture);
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