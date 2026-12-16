using System.Drawing;
using KoreEngine.UI;
using SDL3;

namespace KoreEngine;

/// <summary>
/// Façade de rendu 2D sur SDL_GPU. Les primitives (rectangles, textures, lignes, texte) alimentent
/// un SpriteBatch, envoyé au GPU sur la cible courante (écran ou RenderTexture) à chaque Flush.
/// Un Shader utilisateur remplace le fragment shader du batch (pipeline dédié) pour les quads qui suivent SetShader.
/// </summary>
public class Renderer
{
    /// <summary>Socle SDL_GPU (device, swapchain, command buffer de la frame).</summary>
    public GpuContext Gpu { get; }

    /// <summary>Obsolète : il n'y a plus de SDL_Renderer. Reste à Zero tant que Shader/PostProcessor ne sont pas portés (étape 3).</summary>
    public IntPtr Handle => IntPtr.Zero;

    public bool AutoFlush = false;

    public static float PixelsPerUnit = 100f;   // 1 unité = 100 pixels

    public string DriverName { get; private set; } = "";

    /// <summary>Rendu avec les effets plein écran de la caméra (voir PostProcessing).</summary>
    public PostProcessor PostProcess { get; private set; } = null!;

    /// <summary>Vrai : le rendu 2D passe par SDL_GPU, shaders utilisateur et post-processing disponibles.</summary>
    public bool IsGpu => true;

    readonly SpriteBatch batch;
    readonly MeshPass meshPass;
    SkyboxPass? skybox;       // créée au premier usage : une skybox absente ne coûte rien
    bool skyboxFailed;
    bool meshFailed;
    readonly TargetDepth screenDepth = new();
    SceneLighting lighting = SceneLighting.Default;

    // Sprites éclairés : état posé par SetSpriteShader, consommé par Quad (position monde des coins)
    float[]? spriteLights;
    bool litSprites;
    Camera? litCamera;

    /// <summary>Batch 2D : utilisé par Shader pour créer ses pipelines.</summary>
    internal SpriteBatch Batch => batch;

    RenderTexture? currentTarget;

    /// <summary>Render texture actuellement ciblée par les draws (null = écran). Changer de cible vide le batch.</summary>
    internal RenderTexture? CurrentTarget
    {
        get => currentTarget;
        set
        {
            FlushBatch();
            currentTarget = value;
        }
    }

    float renderScale = 1f;

    /// <summary>
    /// Échelle logique -> pixels de la cible (remplace SDL_SetRenderScale). Utilisée par le Game view,
    /// qui dessine en 1920x1080 logiques dans une texture de taille quelconque.
    /// </summary>
    public float RenderScale
    {
        get => renderScale;
        set
        {
            if (value == renderScale) return;
            FlushBatch();
            renderScale = value;
        }
    }

    public Renderer(IntPtr window)
    {
        Gpu = new GpuContext(window);
        batch = new SpriteBatch(Gpu);
        meshPass = new MeshPass(Gpu);
        DriverName = "SDL_GPU";
        Logger.Log($"Renderer : {DriverName}");

        ShaderCache.Init(this);
        PostProcess = new PostProcessor(this);
    }

    /// <summary>À appeler une fois par frame, avant tout rendu. False = fenêtre minimisée.</summary>
    public bool BeginFrame()
    {
        batch.Discard();
        meshPass.Discard();
        screenDepth.Cleared = false;
        lighting = SceneLighting.Default;
        spriteLights = null;
        litSprites = false;
        batch.SetState(IntPtr.Zero, null);
        currentTarget = null;
        renderScale = 1f;
        return Gpu.BeginFrame();
    }

    /// <summary>
    /// Applique "shader" aux quads dessinés ensuite (null = shader par défaut). opaque = sans mélange alpha,
    /// pour les effets plein écran. Les uniforms sont ceux du dernier Shader.SetUniforms au moment de l'appel.
    /// </summary>
    public void SetShader(Shader? shader, bool opaque = false)
    {
        litSprites = false;

        if (shader == null)
            batch.SetState(IntPtr.Zero, null);
        else
            batch.SetState(opaque ? shader.OpaquePipeline : shader.Pipeline, shader.CurrentUniforms);
    }

    /// <summary>
    /// Shader (null = rendu normal) des sprites suivants, avec ou non l'éclairage de la scène (lit).
    /// L'éclairage ne s'applique que si la scène contient une lumière (sinon le rendu est inchangé) et si le shader peut
    /// l'être. À défaire après le dessin avec SetShader(null).
    /// </summary>
    public void SetSpriteShader(Shader? shader, bool lit)
    {
        if (lit && lighting.AnyLight)
        {
            IntPtr pipeline = shader != null ? shader.LitPipeline : batch.LitPipeline;
            if (pipeline != IntPtr.Zero)
            {
                spriteLights ??= SpriteLighting.Pack(lighting);
                batch.SetState(pipeline, shader?.CurrentUniforms, spriteLights);
                litSprites = true;
                return;
            }
        }

        SetShader(shader);
    }

    readonly HashSet<string> reportedSdlErrors = new();

    public void ClearSdlError() => SDL.ClearError();

    public void ReportSdlError(string context)
    {
        string err = SDL.GetError();
        if (string.IsNullOrEmpty(err)) return;
        SDL.ClearError();
        if (reportedSdlErrors.Add(context + err))
            Logger.Warning($"[SDL] {context} : {err}");
    }

    /// <summary>Efface la cible courante (render texture si une est liée, sinon l'écran).</summary>
    public void Clear(Color? color)
    {
        FlushBatch(); // ce qui a été dessiné avant l'effacement doit atterrir avant lui

        var c = new SDL.FColor
        {
            R = (color?.R ?? 0) / 255f,
            G = (color?.G ?? 0) / 255f,
            B = (color?.B ?? 0) / 255f,
            A = 1f
        };

        if (currentTarget != null) currentTarget.Clear(c);
        else
        {
            Gpu.ClearSwapchain(c);
            screenDepth.Cleared = false;   // la profondeur sera effacée avec la prochaine passe 3D
        }
    }

    /// <summary>
    /// Dessine la skybox de la scène derrière le monde. Caméra en perspective uniquement, et seulement si les 6 faces sont renseignées.
    /// À appeler après Clear et avant les renderers : le ciel ne touche pas à la profondeur.
    /// </summary>
    public void DrawSkybox(Camera camera, SceneEnvironment environment)
    {
        if (skyboxFailed || camera.Projection != CameraProjection.Perspective || !environment.HasSkybox) return;

        FlushBatch();   // ce qui a été dessiné avant doit atterrir avant le ciel
        if (!Gpu.InFrame) return;

        IntPtr colorTarget = currentTarget != null ? currentTarget.Texture : Gpu.SwapchainTexture;
        if (colorTarget == IntPtr.Zero) return;

        try
        {
            skybox ??= new SkyboxPass(Gpu);
            skybox.Draw(colorTarget, camera.ViewProjectionMatrix, environment);
        }
        catch (Exception ex)
        {
            // Mieux vaut un fond uni et une erreur lisible qu'un éditeur qui plante à chaque image
            skyboxFailed = true;
            Logger.Error($"[Skybox] Désactivée pour cette session : {ex.GetType().Name} : {ex.Message}");
        }
    }

    /// <summary>Soumet la frame (équivalent de l'ancien Present).</summary>
    public void Present()
    {
        FlushBatch();
        Gpu.EndFrame();
    }

    public void Flush() => FlushBatch();

    public void ResetClipRect() { }

    /// <summary>Envoie au GPU tout ce qui est en attente : quads 2D puis maillages 3D (l'ordre de dessin est garanti par les appels).</summary>
    void FlushBatch()
    {
        FlushQuads();
        FlushMeshes();
    }

    void FlushMeshes()
    {
        if (!meshPass.HasDraws) return;

        if (!Gpu.InFrame)
        {
            meshPass.Discard();
            return;
        }

        var depth = currentTarget != null ? currentTarget.Depth : screenDepth;
        IntPtr colorTarget = currentTarget != null ? currentTarget.Texture : Gpu.SwapchainTexture;
        int width = currentTarget?.Width ?? Gpu.SwapchainWidth;
        int height = currentTarget?.Height ?? Gpu.SwapchainHeight;

        if (meshFailed)
        {
            meshPass.Discard();
            return;
        }

        try
        {
            var depthTexture = depth.Ensure(Gpu, width, height);
            meshPass.Flush(colorTarget, depthTexture, clearDepth: !depth.Cleared);
            depth.Cleared = true;
        }
        catch (Exception ex)
        {
            // Mieux vaut une vue 3D vide et une erreur lisible qu'un éditeur qui plante à chaque image
            meshFailed = true;
            meshPass.Discard();
            Logger.Error($"[Rendu 3D] Désactivé pour cette session : {ex.GetType().Name} : {ex.Message}");
        }
    }

    void FlushQuads()
    {
        if (!batch.HasQuads) return;

        if (!Gpu.InFrame)
        {
            batch.Discard(); // fenêtre minimisée : pas de swapchain, rien à dessiner
            return;
        }

        if (currentTarget != null)
            batch.Flush(currentTarget.Texture, currentTarget.Width, currentTarget.Height, renderScale);
        else
            batch.Flush(Gpu.SwapchainTexture, Gpu.SwapchainWidth, Gpu.SwapchainHeight, renderScale);
    }

    // ---------------------------------------------------------------
    // Primitives
    // ---------------------------------------------------------------

    static float N(int v) => v / 255f;

    /// <summary>
    /// Quad centré sur (cx, cy), tourné de angleDeg degrés (sens horaire à l'écran, comme SDL_RenderTextureRotated).
    /// </summary>
    void Quad(IntPtr texture, float cx, float cy, float w, float h, double angleDeg,
        float u0, float v0, float u1, float v1, float r, float g, float b, float a)
    {
        if (texture == IntPtr.Zero) return;
        if (meshPass.HasDraws) FlushMeshes();
        if (batch.IsFull) FlushQuads();

        float hw = w * 0.5f, hh = h * 0.5f;

        if (angleDeg == 0.0)
        {
            AddQuadLit(texture,
                cx - hw, cy - hh, cx + hw, cy - hh,
                cx - hw, cy + hh, cx + hw, cy + hh,
                u0, v0, u1, v1, r, g, b, a);
            return;
        }

        float rad = (float)(angleDeg * Math.PI / 180.0);
        float cos = MathF.Cos(rad), sin = MathF.Sin(rad);

        // Rotation autour du centre : x' = x cos - y sin ; y' = x sin + y cos (axe Y vers le bas = sens horaire)
        void Corner(float px, float py, out float ox, out float oy)
        {
            ox = cx + px * cos - py * sin;
            oy = cy + px * sin + py * cos;
        }

        Corner(-hw, -hh, out float x0, out float y0);
        Corner(hw, -hh, out float x1, out float y1);
        Corner(-hw, hh, out float x2, out float y2);
        Corner(hw, hh, out float x3, out float y3);

        AddQuadLit(texture, x0, y0, x1, y1, x2, y2, x3, y3, u0, v0, u1, v1, r, g, b, a);
    }

    /// <summary>Ajoute le quad au batch ; pour un sprite éclairé, avec la position monde de chaque coin.</summary>
    void AddQuadLit(IntPtr texture,
        float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3,
        float u0, float v0, float u1, float v1, float r, float g, float b, float a)
    {
        if (litSprites && litCamera != null)
        {
            var w0 = litCamera.ScreenToWorld(new Vector2(x0, y0));
            var w1 = litCamera.ScreenToWorld(new Vector2(x1, y1));
            var w2 = litCamera.ScreenToWorld(new Vector2(x2, y2));
            var w3 = litCamera.ScreenToWorld(new Vector2(x3, y3));
            batch.AddQuad(texture, x0, y0, x1, y1, x2, y2, x3, y3, u0, v0, u1, v1, r, g, b, a,
                w0.X, w0.Y, w1.X, w1.Y, w2.X, w2.Y, w3.X, w3.Y);
            return;
        }

        batch.AddQuad(texture, x0, y0, x1, y1, x2, y2, x3, y3, u0, v0, u1, v1, r, g, b, a);
    }

    /// <summary>Rectangle plein aux coordonnées écran (x, y = coin haut-gauche).</summary>
    void FillRect(float x, float y, float w, float h, float r, float g, float b, float a)
    {
        if (w <= 0f || h <= 0f) return;
        Quad(batch.WhiteTexture, x + w * 0.5f, y + h * 0.5f, w, h, 0.0, 0f, 0f, 1f, 1f, r, g, b, a);
    }

    public void DrawRectOutline(float x, float y, float w, float h, byte r, byte g, byte b, byte a)
    {
        float fr = N(r), fg = N(g), fb = N(b), fa = N(a);

        // Contour de 1 pixel, à l'intérieur du rectangle (comme SDL_RenderRect)
        FillRect(x, y, w, 1f, fr, fg, fb, fa);
        FillRect(x, y + h - 1f, w, 1f, fr, fg, fb, fa);
        FillRect(x, y + 1f, 1f, h - 2f, fr, fg, fb, fa);
        FillRect(x + w - 1f, y + 1f, 1f, h - 2f, fr, fg, fb, fa);
    }

    public void DrawRectOutline(float x, float y, float w, float h, byte r, byte g, byte b, byte a, Camera camera)
    {
        if (camera.Projection == CameraProjection.Perspective) return;
        var screen = camera.WorldToScreen(new Vector2(x, y));
        DrawRectOutline(
            screen.X, screen.Y,
            w * PixelsPerUnit * camera.Zoom,
            h * PixelsPerUnit * camera.Zoom,
            r, g, b, a);
    }

    public void DrawRect(float x, float y, float w, float h, Color color, byte a)
    {
        FillRect(x, y, w, h, N(color.R), N(color.G), N(color.B), N(a));
    }

    public void DrawRect(float x, float y, float w, float h, Color color, byte a, Camera camera)
    {
        if (camera.Projection == CameraProjection.Perspective) return;
        var screen = camera.WorldToScreen(new Vector2(x, y));
        DrawRect(
            screen.X, screen.Y,
            w * PixelsPerUnit * camera.Zoom,
            h * PixelsPerUnit * camera.Zoom,
            color, a);
    }

    // ---------------------------------------------------------------
    // 3D
    // ---------------------------------------------------------------

    /// <summary>Éclairage appliqué aux maillages dessinés ensuite (directionnelle, points, spots : voir SceneLighting.Collect).</summary>
    public void SetLighting(SceneLighting data)
    {
        lighting = data;
        spriteLights = null;   // recalculé au prochain sprite éclairé
    }

    /// <summary>Compatibilité : remplace uniquement la lumière directionnelle.</summary>
    public void SetDirectionalLight(LightData data)
    {
        lighting = new SceneLighting { Directional = data };
        spriteLights = null;
    }

    /// <summary>
    /// Dessine un maillage avec test de profondeur. "model" = matrice monde de l'objet ;
    /// la vue et la projection viennent de la caméra (perspective ou orthographique).
    /// </summary>
    public void DrawMesh(Mesh mesh, Matrix4x4 model, Camera camera, Color color, IntPtr texture = default, float smoothness = 0.25f,
        bool castShadows = true, bool receiveShadows = true, Shader? material = null)
    {
        if (batch.HasQuads) FlushQuads(); // les sprites déjà demandés doivent passer avant ce maillage

        // Sphère englobante approchée : le demi-diagonal d'un cube unité (0,87) fois la plus grande échelle
        var center = model.Translation.ToKore();
        float scale = MathF.Max(model.M11 * model.M11 + model.M12 * model.M12 + model.M13 * model.M13,
                      MathF.Max(model.M21 * model.M21 + model.M22 * model.M22 + model.M23 * model.M23,
                                model.M31 * model.M31 + model.M32 * model.M32 + model.M33 * model.M33));
        float radius = 0.87f * MathF.Sqrt(scale);

        meshPass.Add(mesh, model, camera.ViewProjectionMatrix,
            N(color.R), N(color.G), N(color.B), N(color.A),
            texture != IntPtr.Zero ? texture : batch.WhiteTexture,
            lighting, camera.Position3, Math.Clamp(smoothness, 0f, 1f), center, radius, castShadows, receiveShadows, material);
    }

    /// <summary>Charge une image (.png / .bmp) en texture GPU. Le handle retourné est un GpuTexture.Handle.</summary>
    public IntPtr LoadTexture(string path) => GpuTexture.FromFile(Gpu, path).Handle;

    /// <summary>
    /// Dessine une texture centrée sur (x, y). Avec une caméra, (x, y) est en unités monde et la taille (w, h)
    /// en unités ; sans caméra, tout est en pixels écran.
    /// </summary>
    public void DrawTexture(IntPtr texture, float x, float y, float w, float h, Color color,
        bool flipX = false, bool flipY = false, double angle = 0.0, Camera? camera = null)
    {
        if (camera?.Projection == CameraProjection.Perspective) return; // sprites 2D : pas encore placés en perspective
        Place(ref x, ref y, ref w, ref h, ref angle, camera);
        litCamera = camera;

        float u0 = flipX ? 1f : 0f, u1 = flipX ? 0f : 1f;
        float v0 = flipY ? 1f : 0f, v1 = flipY ? 0f : 1f;

        Quad(texture, x, y, w, h, angle, u0, v0, u1, v1, N(color.R), N(color.G), N(color.B), N(color.A));
    }

    /// <summary>Comme DrawTexture, mais seule la zone "src" (en pixels de la texture) est dessinée.</summary>
    public void DrawTexturePart(IntPtr texture, Rectangle src, float x, float y, float w, float h, Color color,
        bool flipX = false, bool flipY = false, double angle = 0.0, Camera? camera = null)
    {
        if (!GpuTexture.GetSize(texture, out int tw, out int th) || tw <= 0 || th <= 0) return;
        if (camera?.Projection == CameraProjection.Perspective) return;

        Place(ref x, ref y, ref w, ref h, ref angle, camera);
        litCamera = camera;

        float uA = src.X / tw, uB = (src.X + src.Width) / tw;
        float vA = src.Y / th, vB = (src.Y + src.Height) / th;

        float u0 = flipX ? uB : uA, u1 = flipX ? uA : uB;
        float v0 = flipY ? vB : vA, v1 = flipY ? vA : vB;

        Quad(texture, x, y, w, h, angle, u0, v0, u1, v1, N(color.R), N(color.G), N(color.B), N(color.A));
    }

    /// <summary>Convertit centre / taille / angle monde -> écran quand une caméra est fournie.</summary>
    static void Place(ref float x, ref float y, ref float w, ref float h, ref double angle, Camera? camera)
    {
        if (camera == null) return;

        var screenCenter = camera.WorldToScreen(new Vector2(x, y));
        x = screenCenter.X;
        y = screenCenter.Y;

        w *= PixelsPerUnit * camera.Zoom;
        h *= PixelsPerUnit * camera.Zoom;

        angle += camera.Rotation;
    }

    // ---------------------------------------------------------------
    // Lignes
    // ---------------------------------------------------------------

    /// <summary>Ligne de 1 pixel d'épaisseur (un quad fin orienté).</summary>
    public void DrawLine(float x1, float y1, float x2, float y2, byte r, byte g, byte b, byte a, float thickness = 1f)
    {
        float dx = x2 - x1, dy = y2 - y1;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len <= 0.0001f) return;
        if (meshPass.HasDraws) FlushMeshes();
        if (batch.IsFull) FlushQuads();

        // Demi-épaisseur, perpendiculaire à la ligne
        float nx = -dy / len * 0.5f * thickness, ny = dx / len * 0.5f * thickness;

        batch.AddQuad(batch.WhiteTexture,
            x1 + nx, y1 + ny, x2 + nx, y2 + ny,
            x1 - nx, y1 - ny, x2 - nx, y2 - ny,
            0f, 0f, 1f, 1f, N(r), N(g), N(b), N(a));
    }

    /// <summary>
    /// Ligne entre deux points 3D, projetée par la caméra (perspective ou orthographique) et dessinée à l'écran.
    /// Pas de test de profondeur : à dessiner AVANT les maillages pour qu'ils la recouvrent (grille), ou APRÈS pour une surimpression.
    /// </summary>
    public void DrawLine3D(Camera cam, Vector3 p, Vector3 q, byte r, byte g, byte b, byte a, float thickness = 1f)
    {
        if (cam.ViewWidth <= 0 || cam.ViewHeight <= 0) return;

        var viewProjection = cam.ViewProjectionMatrix;
        var ca = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(p.X, p.Y, p.Z, 1f), viewProjection);
        var cb = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(q.X, q.Y, q.Z, 1f), viewProjection);

        // Découpe contre le plan proche : un point derrière la caméra (w <= 0) ne se projette pas
        const float epsilon = 1e-4f;
        if (ca.W < epsilon && cb.W < epsilon) return;
        if (ca.W < epsilon) ca = System.Numerics.Vector4.Lerp(ca, cb, (epsilon - ca.W) / (cb.W - ca.W));
        else if (cb.W < epsilon) cb = System.Numerics.Vector4.Lerp(cb, ca, (epsilon - cb.W) / (ca.W - cb.W));

        float x1 = (ca.X / ca.W * 0.5f + 0.5f) * cam.ViewWidth, y1 = (0.5f - ca.Y / ca.W * 0.5f) * cam.ViewHeight;
        float x2 = (cb.X / cb.W * 0.5f + 0.5f) * cam.ViewWidth, y2 = (0.5f - cb.Y / cb.W * 0.5f) * cam.ViewHeight;
        DrawLine(x1, y1, x2, y2, r, g, b, a, thickness);
    }

    public void WorldLine(Camera cam, Vector2 p, Vector2 q, byte r, byte g, byte b, byte a)
    {
        if (cam.Projection == CameraProjection.Perspective) return; // primitives 2D : pas de sens en perspective
        var s0 = cam.WorldToScreen(p);
        var s1 = cam.WorldToScreen(q);
        DrawLine(s0.X, s0.Y, s1.X, s1.Y, r, g, b, a);
    }
}

/// <summary>
/// Liste de rendu d'une caméra, comme le pipeline de Unity : rassembler les renderers, éliminer ceux qui sont
/// hors champ ou masqués par le Culling Mask, trier, puis dessiner.
/// Ordre : Sorting Layer, puis Order in Layer, puis ordre de la hiérarchie (départage les égalités).
/// </summary>
public sealed class RenderQueue
{
    struct Entry
    {
        public RenderableComponent Renderer;
        public int Layer;
        public int Order;
        public int Sequence;
    }

    readonly List<Entry> entries = new();

    /// <summary>Nombre de renderers dessinés lors du dernier rendu.</summary>
    public int DrawnCount { get; private set; }

    /// <summary>Nombre de renderers éliminés (hors champ) lors du dernier rendu.</summary>
    public int CulledCount { get; private set; }

    public void RenderWorld(Scene scene, Renderer renderer, Camera camera)
    {
        entries.Clear();
        CulledCount = 0;

        RectangleF view = camera.BoundsMeters;
        int sequence = 0;

        foreach (var root in scene.RootObjects)
            Gather(root, camera, view, ref sequence);

        entries.Sort(Compare);

        foreach (var entry in entries)
            entry.Renderer.Render(renderer, camera);

        DrawnCount = entries.Count;
    }

    void Gather(GameObject obj, Camera camera, RectangleF view, ref int sequence)
    {
        if (!obj.Enabled) return;

        // Le layer s'applique à l'objet lui-même : ses enfants peuvent être sur un autre layer
        bool layerVisible = (camera.CullingMask & (1 << (obj.Layer & 31))) != 0;
        if (layerVisible)
        {
            foreach (var component in obj.Components)
            {
                if (component is not RenderableComponent renderer) continue;

                if (renderer.TryGetWorldBounds(out var bounds) && !bounds.IntersectsWith(view))
                {
                    CulledCount++;
                    continue;
                }

                entries.Add(new Entry
                {
                    Renderer = renderer,
                    Layer = SortingLayers.IndexOf(renderer.SortingLayer),
                    Order = renderer.SortingOrder,
                    Sequence = sequence++
                });
            }
        }

        foreach (var child in obj.children)
            Gather(child, camera, view, ref sequence);
    }

    static int Compare(Entry a, Entry b)
    {
        int c = a.Layer.CompareTo(b.Layer);
        if (c != 0) return c;
        c = a.Order.CompareTo(b.Order);
        if (c != 0) return c;
        return a.Sequence.CompareTo(b.Sequence);
    }

    // ---------------------------------------------------------------
    // Sélection à la souris (éditeur) : de l'objet le plus au-dessus au plus en dessous
    // ---------------------------------------------------------------

    /// <summary>
    /// Objets de la scène du plus visible au moins visible, dans le même ordre que le rendu :
    /// l'UI (dessinée en overlay) d'abord, puis les renderers du monde du plus haut Sorting Layer / Order au plus bas.
    /// </summary>
    public static IEnumerable<GameObject> TopToBottom(Scene scene)
    {
        var list = new List<(GameObject Object, int Layer, int Order, int Sequence)>();
        int sequence = 0;

        foreach (var obj in scene.AllObjects)
        {
            var (layer, order) = SortKey(obj);
            list.Add((obj, layer, order, sequence++));
        }

        list.Sort((a, b) =>
        {
            int c = b.Layer.CompareTo(a.Layer);
            if (c != 0) return c;
            c = b.Order.CompareTo(a.Order);
            if (c != 0) return c;
            return b.Sequence.CompareTo(a.Sequence);
        });

        return list.Select(t => t.Object);
    }

    static (int Layer, int Order) SortKey(GameObject obj)
    {
        if (obj.GetComponent<UIElement>() != null)
            return (int.MaxValue, 0);

        foreach (var component in obj.Components)
            if (component is RenderableComponent renderer)
                return (SortingLayers.IndexOf(renderer.SortingLayer), renderer.SortingOrder);

        return (0, 0);
    }
}

/// <summary>Noms des 32 layers d'objets (GameObject.Layer), utilisés par le Culling Mask des caméras.</summary>
public static class LayerNames
{
    public static readonly string[] All = Enumerable.Range(0, 32)
        .Select(i => i == 0 ? "Default" : $"Layer {i}")
        .ToArray();
}

/// <summary>
/// Liste ordonnée des Sorting Layers du projet, lue dans Assets/SortingLayers.txt (un nom par ligne,
/// du plus loin au plus proche). "Default" existe toujours : s'il n'est pas dans le fichier, il passe en premier.
/// Un nom inconnu est traité comme "Default".
/// </summary>
public static class SortingLayers
{
    static readonly List<string> names = new() { "Default" };
    static readonly Dictionary<string, int> indices = new() { ["Default"] = 0 };
    static string? loadedFrom;

    public static IReadOnlyList<string> Names
    {
        get { EnsureLoaded(); return names; }
    }

    public static int IndexOf(string? name)
    {
        EnsureLoaded();
        return name != null && indices.TryGetValue(name, out int i) ? i : indices["Default"];
    }

    /// <summary>Force la relecture du fichier au prochain accès.</summary>
    public static void Reload() => loadedFrom = null;

    static void EnsureLoaded()
    {
        string file = Path.Combine(SceneManager.AssetsDirectory ?? "", "SortingLayers.txt");
        if (loadedFrom == file) return;
        loadedFrom = file;

        names.Clear();
        indices.Clear();

        if (File.Exists(file))
        {
            foreach (var raw in File.ReadAllLines(file))
            {
                string name = raw.Trim();
                if (name.Length > 0 && !names.Contains(name))
                    names.Add(name);
            }
        }

        if (!names.Contains("Default"))
            names.Insert(0, "Default");

        for (int i = 0; i < names.Count; i++)
            indices[names[i]] = i;
    }
}
