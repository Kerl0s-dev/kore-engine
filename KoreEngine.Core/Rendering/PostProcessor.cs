using SDL3;

namespace KoreEngine;

/// <summary>
/// Rendu avec effets plein écran. La scène est dessinée dans une texture intermédiaire (même taille en pixels
/// que la cible courante), puis chaque effet est appliqué en redessinant la texture précédente avec son shader,
/// le dernier effet écrivant dans la cible d'origine (écran ou texture du panneau Game).
/// Sans effet actif (ou sans driver "gpu"), la scène est dessinée directement, comme avant.
/// </summary>
public sealed class PostProcessor
{
    readonly Renderer renderer;
    RenderTexture? bufferA, bufferB;
    bool running;

    public PostProcessor(Renderer renderer) => this.renderer = renderer;

    /// <summary>
    /// "drawScene" doit inclure l'effacement du fond (Renderer.Clear) : il est exécuté dans la texture
    /// intermédiaire pour que les effets voient aussi la couleur de fond de la caméra.
    /// </summary>
    public void Render(Camera? camera, Action drawScene)
    {
        List<(Material Material, MaterialParamSet Params)>? effects = null;
        if (!running && renderer.IsGpu && camera?.gameObject != null)
            effects = camera.gameObject.GetComponent<PostProcessing>()?.GetActiveEffects();

        if (effects == null || effects.Count == 0)
        {
            drawScene();
            return;
        }

        running = true;
        try { Run(effects, drawScene); }
        finally { running = false; }
    }

    void Run(List<(Material Material, MaterialParamSet Params)> effects, Action drawScene)
    {
        renderer.Flush();

        // Cible d'origine (null = écran) et échelle posée par l'appelant (GamePanel : hauteur de la texture / 1080)
        var finalTarget = renderer.CurrentTarget;
        float scale = renderer.RenderScale;

        int width = finalTarget?.Width ?? renderer.Gpu.SwapchainWidth;
        int height = finalTarget?.Height ?? renderer.Gpu.SwapchainHeight;

        if (width <= 0 || height <= 0)
        {
            drawScene();
            return;
        }

        // Textures intermédiaires, à la taille en pixels de la cible
        bufferA ??= new RenderTexture(renderer, width, height);
        bufferA.Resize(width, height);
        if (effects.Count > 1)
        {
            bufferB ??= new RenderTexture(renderer, width, height);
            bufferB.Resize(width, height);
        }

        // 1. Scène -> bufferA, avec l'échelle de l'appelant. drawScene inclut Renderer.Clear (fond de la caméra).
        renderer.CurrentTarget = bufferA;
        bufferA.Clear(new SDL.FColor { R = 0, G = 0, B = 0, A = 0 });
        renderer.RenderScale = scale;
        drawScene();
        renderer.Flush();

        // 2. Effets : pixels de la cible = pixels de la texture, donc échelle 1 sur chaque cible utilisée
        var source = bufferA;
        for (int i = 0; i < effects.Count; i++)
        {
            bool last = i == effects.Count - 1;
            var destination = source == bufferA ? bufferB : bufferA;

            renderer.CurrentTarget = last ? finalTarget : destination;
            renderer.RenderScale = 1f;

            var (material, parameters) = effects[i];
            var shader = material.Shader!;

            var data = parameters.BuildUniforms(material, width, height);
            if (data != null) shader.SetUniforms(data);

            // Pas de mélange (pipeline opaque) : le shader écrit directement chaque pixel de la cible
            renderer.SetShader(shader, opaque: true);
            renderer.DrawTexture(source.Texture, width * 0.5f, height * 0.5f, width, height, Color.White);
            renderer.Flush();
            renderer.SetShader(null);

            if (!last) source = destination!;
        }

        // 3. La cible d'origine est déjà liée par le dernier effet ; on rétablit l'échelle de l'appelant
        renderer.RenderScale = scale;
    }
}

/// <summary>
/// Effets plein écran appliqués à la sortie d'une caméra, dans l'ordre de la liste.
/// À ajouter sur le même GameObject que la Camera. Chaque effet est un matériau (.kmat) dont le shader
/// lit la scène avec SampleMainTex(uv). Visible dans la vue Game et dans le jeu exporté, pas dans la vue Scene.
/// </summary>
public class PostProcessing : Component
{
    /// <summary>
    /// Effets sérialisés : "activé?matériau?surcharges" séparés par '*' (ces caractères sont interdits dans un nom de fichier).
    /// Ne PAS marquer ce champ [HideInInspector] : le sérialiseur ignore les champs ainsi marqués, et les effets
    /// seraient perdus au chargement de la scène (donc absents d'un build). Il n'apparaît pas dans l'Inspector
    /// de toute façon, puisque GetInspectorFields est redéfini.
    /// </summary>
    public string Effects = "";

    sealed class Entry
    {
        public bool Enabled = true;
        public string MaterialPath = "";
        public MaterialParamSet Params = new();
    }

    readonly List<Entry> entries = new();
    string? parsedFrom;

    Entry NewEntry()
    {
        var entry = new Entry();
        entry.Params.Changed = _ => Save();
        return entry;
    }

    void Sync()
    {
        if (parsedFrom == Effects) return;

        entries.Clear();
        if (!string.IsNullOrEmpty(Effects))
        {
            foreach (var raw in Effects.Split('*', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = raw.Split('?');
                var entry = NewEntry();
                entry.Enabled = parts[0] != "0";
                entry.MaterialPath = parts.Length > 1 ? parts[1] : "";
                entry.Params.Text = parts.Length > 2 ? parts[2] : "";
                entries.Add(entry);
            }
        }
        parsedFrom = Effects;
    }

    void Save()
    {
        Effects = string.Join("*", entries.Select(e => $"{(e.Enabled ? 1 : 0)}?{e.MaterialPath}?{e.Params.Text}"));
        parsedFrom = Effects;
    }

    /// <summary>Effets activés dont le matériau et le shader sont valides, dans l'ordre d'application.</summary>
    public List<(Material Material, MaterialParamSet Params)> GetActiveEffects()
    {
        Sync();

        var list = new List<(Material, MaterialParamSet)>();
        foreach (var entry in entries)
        {
            if (!entry.Enabled || string.IsNullOrEmpty(entry.MaterialPath)) continue;

            var material = MaterialCache.Get(entry.MaterialPath);
            if (material?.Shader == null) continue;

            list.Add((material, entry.Params));
        }
        return list;
    }

    void Move(int index, int delta)
    {
        int target = index + delta;
        if (index < 0 || index >= entries.Count || target < 0 || target >= entries.Count) return;
        (entries[index], entries[target]) = (entries[target], entries[index]);
        Save();
    }

    IEnumerable<InspectorField> ItemFields(int index)
    {
        var entry = entries[index];

        yield return new BoolField { Label = $"##{index}##Enabled", Get = () => entry.Enabled, Set = v => { entry.Enabled = v; Save(); } };

        yield return new AssetPathField
        {
            Label = $"##{index}##Material",
            Extensions = new[] { ".kmat" },
            Get = () => entry.MaterialPath,
            Set = v => { entry.MaterialPath = v; entry.Params.Text = ""; Save(); }
        };

        var material = string.IsNullOrEmpty(entry.MaterialPath) ? null : MaterialCache.Get(entry.MaterialPath);
        if (material != null)
            foreach (var field in entry.Params.CreateFields(material))
                yield return field;
    }

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new ListField
        {
            Label = "Effects",
            Count = () => { Sync(); return entries.Count; },
            ItemHeader = i =>
            {
                var e = entries[i];
                string name = string.IsNullOrEmpty(e.MaterialPath) ? "(none)" : Path.GetFileNameWithoutExtension(e.MaterialPath);
                return e.Enabled ? name : name + " (off)";
            },
            ItemFields = ItemFields,
            AddItem = () => { Sync(); entries.Add(NewEntry()); Save(); },
            RemoveItem = i => { entries.RemoveAt(i); Save(); },
            ItemContextActions = i => new (string, Action)[]
            {
                ("Move up", () => Move(i, -1)),
                ("Move down", () => Move(i, 1))
            }
        };
    }
}
