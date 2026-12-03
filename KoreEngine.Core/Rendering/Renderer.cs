using SDL3;

namespace KoreEngine;

/// <summary>
/// Façade de rendu 2D sur SDL_GPU. Les primitives (rectangles, textures, lignes, texte) alimentent
/// un SpriteBatch, envoyé au GPU sur la cible courante (écran ou RenderTexture) à chaque Flush.
/// Shaders et post-processing reviennent à l'étape 3 (IsGpu reste donc false).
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

    /// <summary>Faux jusqu'à l'étape 3 : les shaders .shader reposaient sur SDL_GPURenderState.</summary>
    public bool IsGpu => false;

    readonly SpriteBatch batch;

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
        DriverName = "SDL_GPU (shaders : étape 3)";
        Logger.Log($"Renderer : {DriverName}");

        ShaderCache.Init(this);
        PostProcess = new PostProcessor(this);
    }

    /// <summary>À appeler une fois par frame, avant tout rendu. False = fenêtre minimisée.</summary>
    public bool BeginFrame()
    {
        batch.Discard();
        currentTarget = null;
        renderScale = 1f;
        return Gpu.BeginFrame();
    }

    public void SetShader(Shader? shader) { }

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
        else Gpu.ClearSwapchain(c);
    }

    /// <summary>Soumet la frame (équivalent de l'ancien Present).</summary>
    public void Present()
    {
        FlushBatch();
        Gpu.EndFrame();
    }

    public void Flush() => FlushBatch();

    public void ResetClipRect() { }

    void FlushBatch()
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
        if (batch.IsFull) FlushBatch();

        float hw = w * 0.5f, hh = h * 0.5f;

        if (angleDeg == 0.0)
        {
            batch.AddQuad(texture,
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
        var screen = camera.WorldToScreen(new Vector2(x, y));
        DrawRect(
            screen.X, screen.Y,
            w * PixelsPerUnit * camera.Zoom,
            h * PixelsPerUnit * camera.Zoom,
            color, a);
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
        Place(ref x, ref y, ref w, ref h, ref angle, camera);

        float u0 = flipX ? 1f : 0f, u1 = flipX ? 0f : 1f;
        float v0 = flipY ? 1f : 0f, v1 = flipY ? 0f : 1f;

        Quad(texture, x, y, w, h, angle, u0, v0, u1, v1, N(color.R), N(color.G), N(color.B), N(color.A));
    }

    /// <summary>Comme DrawTexture, mais seule la zone "src" (en pixels de la texture) est dessinée.</summary>
    public void DrawTexturePart(IntPtr texture, Rectangle src, float x, float y, float w, float h, Color color,
        bool flipX = false, bool flipY = false, double angle = 0.0, Camera? camera = null)
    {
        if (!GpuTexture.GetSize(texture, out int tw, out int th) || tw <= 0 || th <= 0) return;

        Place(ref x, ref y, ref w, ref h, ref angle, camera);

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
    public void DrawLine(float x1, float y1, float x2, float y2, byte r, byte g, byte b, byte a)
    {
        float dx = x2 - x1, dy = y2 - y1;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len <= 0.0001f) return;
        if (batch.IsFull) FlushBatch();

        // Demi-épaisseur = 0.5 px, perpendiculaire à la ligne
        float nx = -dy / len * 0.5f, ny = dx / len * 0.5f;

        batch.AddQuad(batch.WhiteTexture,
            x1 + nx, y1 + ny, x2 + nx, y2 + ny,
            x1 - nx, y1 - ny, x2 - nx, y2 - ny,
            0f, 0f, 1f, 1f, N(r), N(g), N(b), N(a));
    }

    public void WorldLine(Camera cam, Vector2 p, Vector2 q, byte r, byte g, byte b, byte a)
    {
        var s0 = cam.WorldToScreen(p);
        var s1 = cam.WorldToScreen(q);
        DrawLine(s0.X, s0.Y, s1.X, s1.Y, r, g, b, a);
    }
}