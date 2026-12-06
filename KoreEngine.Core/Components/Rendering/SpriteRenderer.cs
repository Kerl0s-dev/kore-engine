using SDL3;

namespace KoreEngine;

public enum FilteringMode
{
    Nearest = 0,
    PixelArt = 1,
    Linear = 2
}

public class SpriteRenderer : RenderableComponent
{
    public IntPtr Texture;
    public string TexturePath = "";

    public int Frame = -1;                    // -1 = texture entière ; >= 0 : frame de la grille FrameSize (ligne par ligne)
    public Color Color = Color.White;         // teinte et opacité (0-255)

    /// <summary>Nombre de colonnes de la grille de frames (largeur de texture / FrameSize.X).</summary>
    public int Columns
    {
        get
        {
            if (Texture == IntPtr.Zero) return 1;
            GpuTexture.GetSize(Texture, out int tw, out _);
            return Math.Max(1, (int)(tw / Math.Max(1f, FrameSize.X)));
        }
    }

    // Taille d'une frame sur la texture (en pixels)
    public Vector2 FrameSize = new Vector2(16, 16);

    Vector2 Size = Vector2.One; // Taille en mètres (pour le rendu)

    /// <summary>Matériau (.kmat) appliqué au sprite ; vide = rendu normal.</summary>
    public string MaterialPath = "";

    /// <summary>Surcharges des paramètres du matériau pour cet objet : "Nom=v1/v2|Nom2=v" (vide = valeurs du matériau).</summary>
    public string MaterialParams = "";

    // Décodage des surcharges, valeurs prêtes pour le GPU et champs d'Inspector : voir MaterialParamSet
    MaterialParamSet? paramSet;

    MaterialParamSet ParamSet
    {
        get
        {
            paramSet ??= new MaterialParamSet { Changed = value => MaterialParams = value };
            paramSet.Text = MaterialParams;   // se resynchronise si le champ a changé (chargement de scène, annulation...)
            return paramSet;
        }
    }

    public bool FlipX = false;
    public bool FlipY = false;

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new TextureField { Label = "Texture", Get = () => (Texture, TexturePath), Set = (tex, path) => { Texture = tex; TexturePath = path; } };

        yield return new ColorField { Label = "Color", Get = () => Color, Set = c => Color = c };

        yield return new Bool2Field { Label = "Flip", GetFirst = () => FlipX, GetSecond = () => FlipY, Set = (x, y) => { FlipX = x; FlipY = y; } };

        yield return new Vector2Field { Label = "Frame Size (px)", Get = () => FrameSize, Set = v => FrameSize = v, Min = 1, Max = float.MaxValue };

        yield return new IntField { Label = "Frame", Get = () => Frame, Set = v => Frame = v, Min = -1, Max = int.MaxValue };

        yield return new EnumField
        {
            Label = "Sorting Layer",
            Names = SortingLayers.Names.ToArray(),
            Get = () => SortingLayers.IndexOf(SortingLayer),
            Set = i => SortingLayer = SortingLayers.Names[Math.Clamp(i, 0, SortingLayers.Names.Count - 1)]
        };

        yield return new IntField { Label = "Order in Layer", Get = () => SortingOrder, Set = v => SortingOrder = v, Min = -32768, Max = 32767 };

        yield return new AssetPathField { Label = "Material", Extensions = new[] { ".kmat" }, Get = () => MaterialPath, Set = v => MaterialPath = v };

        var material = string.IsNullOrEmpty(MaterialPath) ? null : MaterialCache.Get(MaterialPath);
        if (material == null) yield break;

        foreach (var field in ParamSet.CreateFields(material))
            yield return field;
    }

    public override bool TryGetWorldBounds(out System.Drawing.RectangleF bounds)
    {
        bounds = default;
        if (Texture == IntPtr.Zero || gameObject == null) return false;

        var pos = gameObject.transform.WorldPosition;
        var scale = gameObject.transform.WorldScale;
        float w = Size.X * scale.X, h = Size.Y * scale.Y;

        // Cercle englobant : le rectangle reste valable quelle que soit la rotation
        float r = 0.5f * MathF.Sqrt(w * w + h * h);
        bounds = new System.Drawing.RectangleF(pos.X - r, pos.Y - r, 2f * r, 2f * r);
        return true;
    }

    public override void Render(Renderer renderer, Camera? camera)
    {
        if (Texture == IntPtr.Zero) return;

        // Position et échelle monde (en MÈTRES)
        var pos = gameObject.transform.WorldPosition;
        var scale = gameObject.transform.WorldScale;

        // Dimensions finales en mètres
        float w = Size.X * scale.X;
        float h = Size.Y * scale.Y;

        // Calcul du centre en mètres
        float x = pos.X;
        float y = pos.Y;

        double angle = -gameObject.transform.WorldRotation;

        var material = string.IsNullOrEmpty(MaterialPath) ? null : MaterialCache.Get(MaterialPath);
        var shader = material?.Shader;
        if (shader != null)
        {
            var data = ParamSet.BuildUniforms(material!, camera?.ViewWidth ?? 0, camera?.ViewHeight ?? 0);
            if (data != null) shader.SetUniforms(data);
            renderer.SetShader(shader);
            renderer.ClearSdlError();
        }

        if (Frame >= 0)
        {
            int fw = Math.Max(1, (int)FrameSize.X), fh = Math.Max(1, (int)FrameSize.Y);
            int cols = Columns;
            var src = new Rectangle((Frame % cols) * fw, (Frame / cols) * fh, fw, fh);

            if (camera != null) renderer.DrawTexturePart(Texture, src, x, y, w, h, Color, FlipX, FlipY, angle, camera);
            else renderer.DrawTexturePart(Texture, src, x, y, w, h, Color, FlipX, FlipY, angle);
        }
        else
        {
            if (camera != null)
                renderer.DrawTexture(Texture, x, y, w, h, Color, FlipX, FlipY, angle, camera);
            else
                renderer.DrawTexture(Texture, x, y, w, h, Color, FlipX, FlipY, angle);
        }

        if (shader != null)
        {
            // Les uniforms sont capturés par le batch au moment du draw : pas de flush forcé, les sprites partageant
            // le même shader et les mêmes valeurs restent regroupés dans un seul draw call.
            renderer.SetShader(null);
        }
    }
}