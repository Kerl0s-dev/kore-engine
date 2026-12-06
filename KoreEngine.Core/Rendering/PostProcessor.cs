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
