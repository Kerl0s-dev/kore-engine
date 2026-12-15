namespace KoreEngine;

/// <summary>
/// Aperçus de matériaux : une sphère éclairée, dessinée avec le shader du matériau, dans une petite RenderTexture
/// (fond transparent). Un aperçu est rendu à la demande (Get), au plus MaxPerFrame par image, et refait quand le matériau
/// ou son shader change (rechargement à chaud). Update doit être appelé à chaque image, hors de toute passe de rendu.
/// </summary>
public static class MaterialPreview
{
    public const int Size = 128;
    const int MaxPerFrame = 2;

    sealed class Entry
    {
        public RenderTexture? Texture;
        public bool Rendered;
        public bool Requested;      // demandé depuis le dernier Update : seuls les aperçus visibles sont tenus à jour
        public Material? Material;  // ce qui a servi au dernier rendu : un autre objet (rechargement) = à refaire
        public Shader? Shader;
        public readonly MaterialParamSet Params = new();   // valeurs par défaut du matériau, sans surcharge
    }

    static readonly Dictionary<string, Entry> entries = new();
    static EditorCamera? camera;
    static SceneLighting? lighting;

    /// <summary>
    /// Texture de l'aperçu du matériau (à passer à ImGui.Image), ou Zero tant qu'il n'est pas prêt : il le sera dans
    /// une ou deux images. Appeler à chaque image où l'aperçu est affiché.
    /// </summary>
    public static IntPtr Get(string materialPath)
    {
        if (string.IsNullOrEmpty(materialPath)) return IntPtr.Zero;

        if (!entries.TryGetValue(materialPath, out var entry))
            entries[materialPath] = entry = new Entry();

        entry.Requested = true;
        return entry.Rendered && entry.Texture != null ? entry.Texture.Texture : IntPtr.Zero;
    }

    /// <summary>Rend les aperçus demandés qui sont absents ou périmés (au plus MaxPerFrame par image).</summary>
    public static void Update(Renderer renderer)
    {
        int budget = MaxPerFrame;

        foreach (var pair in entries)
        {
            var entry = pair.Value;
            if (!entry.Requested) continue;

            var material = MaterialCache.Get(pair.Key);
            var shader = material?.Shader;

            if (entry.Rendered && ReferenceEquals(entry.Material, material) && ReferenceEquals(entry.Shader, shader))
            {
                entry.Requested = false;
                continue;
            }

            if (budget <= 0) continue;   // reste demandé : à l'image suivante
            budget--;

            entry.Requested = false;
            Render(renderer, entry, material, shader);
        }
    }

    static void Render(Renderer renderer, Entry entry, Material? material, Shader? shader)
    {
        camera ??= CreateCamera();
        lighting ??= CreateLighting();

        // Noté avant de dessiner : un échec ne doit pas relancer le rendu à chaque image
        entry.Material = material;
        entry.Shader = shader;
        entry.Rendered = true;
        entry.Texture ??= new RenderTexture(renderer, Size, Size);

        entry.Texture.BeginRender();
        try
        {
            renderer.SetLighting(lighting);

            if (material != null && shader != null)
            {
                var data = entry.Params.BuildUniforms(material, Size, Size);
                if (data != null) shader.SetUniforms(data);
            }

            // Matériau absent ou inutilisable sur un maillage : la sphère est dessinée normalement
            renderer.DrawMesh(Meshes.Get(PrimitiveMesh.Sphere), System.Numerics.Matrix4x4.Identity, camera, Color.White,
                IntPtr.Zero, 0.6f, castShadows: false, receiveShadows: false, material: shader);
        }
        finally
        {
            entry.Texture.EndRender();
        }
    }

    /// <summary>Caméra en perspective face à la sphère (rayon 0,5), qui en occupe environ les trois quarts de la hauteur.</summary>
    static EditorCamera CreateCamera()
    {
        var cam = new EditorCamera(Size, Size);
        cam.ApplyView(new SceneEditorView { Is3D = true, Pivot = new Vector3(0f, 0f, 0f), Yaw = 0f, Pitch = 0f, Distance = 1.3f });
        return cam;
    }

    /// <summary>Un soleil côté caméra, en haut à gauche, et une ambiante douce. Sans ombres.</summary>
    static SceneLighting CreateLighting() => new()
    {
        Directional = new LightData
        {
            ToLight = new Vector3(-0.5f, 0.6f, -0.6f).Normalize(),
            Color = new Vector3(1f, 1f, 1f),
            Ambient = new Vector3(0.28f, 0.28f, 0.32f)
        },
        AnyLight = true
    };
}
