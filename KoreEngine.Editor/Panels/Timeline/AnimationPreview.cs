using ImGuiNET;
using NVec2 = System.Numerics.Vector2;
using NVec4 = System.Numerics.Vector4;

namespace KoreEngine;

/// <summary>
/// Mini-vue "Animation Preview" : un clone de l'objet cible vit dans une scène privée, rendu dans une RenderTexture.
/// La scène en cours n'est jamais modifiée par le scrub, la lecture ou l'enregistrement.
/// </summary>
public sealed class AnimationPreview
{
    readonly Renderer renderer;
    readonly RenderTexture renderTexture;
    readonly Camera camera = new(512, 512, new Color(38, 38, 44));

    Scene scene = new() { Name = "Animation Preview" };
    Vector2 focus;
    float extent = 1f;       // taille de référence de l'objet, en mètres (cadrage)
    float zoomMul = 1f;      // zoom ajouté à la molette
    int pendingW = 512, pendingH = 512;

    /// <summary>Texte affiché en surimpression (temps, état d'enregistrement).</summary>
    public string Overlay = "";

    /// <summary>Faux pendant l'enregistrement ou quand la cible est verrouillée : la sélection ne change plus la cible.</summary>
    public bool AllowFollow = true;

    public GameObject? Source { get; private set; }
    public GameObject? Root { get; private set; }

    public AnimationPreview(Renderer renderer, int width, int height)
    {
        this.renderer = renderer;
        renderTexture = new RenderTexture(renderer, width, height);
    }

    /// <summary>Clone <paramref name="source"/> (avec ses enfants) dans la scène privée. null vide l'aperçu.</summary>
    public void SetSource(GameObject? source)
    {
        scene = new Scene { Name = "Animation Preview" };   // nouvelle scène : aucune trace de l'ancien clone
        Source = source;
        Root = null;
        zoomMul = 1f;
        if (source == null) return;

        try
        {
            Root = source.Instantiate(scene);
            focus = Root.transform.WorldPosition;

            // Un sprite fait 1 m x l'échelle du Transform : c'est elle qui donne le cadrage
            var s = Root.transform.WorldScale;
            extent = MathF.Max(MathF.Abs(s.X), MathF.Abs(s.Y));
            if (extent < 0.01f) extent = 1f;
        }
        catch (Exception e)
        {
            Logger.Warning($"Animation preview : not able to instantiate « {source.Name} » ({e.Message}).");
            Source = null;
            Root = null;
        }
    }

    /// <summary>
    /// Fait suivre la sélection : la cible devient le dernier objet de la scène sélectionné.
    /// Appelée par la Timeline ET par l'aperçu, pour que la cible soit à jour même si la Timeline est masquée.
    /// </summary>
    public void FollowSelection()
    {
        var sel = EditorSelection.Selected;
        if (AllowFollow && sel != null && !Owns(sel) && !ReferenceEquals(sel, Source))
            SetSource(sel);
    }

    /// <summary>Reclone la cible depuis la scène (reprend ses valeurs actuelles), en gardant le zoom.</summary>
    public void Refresh()
    {
        float zoom = zoomMul;
        SetSource(Source);
        zoomMul = zoom;
    }

    /// <summary>Vrai si <paramref name="go"/> est le clone ou l'un de ses descendants.</summary>
    public bool Owns(GameObject go)
    {
        for (var g = go; g != null; g = g.transform.Parent)
            if (ReferenceEquals(g, Root)) return true;
        return false;
    }

    /// <summary>Faux si le clone a été détruit (par exemple avec Suppr pendant l'enregistrement).</summary>
    public bool IsAlive => Root != null && scene.AllObjects.Contains(Root);

    /// <summary>Conservé pour compatibilité : le redimensionnement et le rendu se font maintenant dans <see cref="Draw"/>.</summary>
    public void ApplyPendingResize() { }

    /// <summary>Conservé pour compatibilité : le rendu se fait maintenant dans <see cref="Draw"/>.</summary>
    public void RenderScene() { }

    // Rend le clone dans la texture. Appelé par Draw, juste avant d'afficher l'image : la texture est donc
    // toujours à jour et à la taille du panneau, sans dépendre d'un appel dans la boucle de EditorWindow.
    void RenderToTexture()
    {
        // Même schéma que ViewportPanel : le setter Scene.Camera change Camera.Main, on le restaure ensuite.
        var current = SceneManager.Current;
        Camera? previous = null;
        try { previous = current?.Camera; } catch (InvalidOperationException) { }

        renderTexture.BeginRender();
        camera.ViewWidth = renderTexture.Width;
        camera.ViewHeight = renderTexture.Height;
        renderer.Clear(camera.Color);

        if (Root != null && IsAlive)
        {
            camera.Zoom = 0.4f * MathF.Min(renderTexture.Width, renderTexture.Height)
                          / (Renderer.PixelsPerUnit * extent) * zoomMul;
            camera.Position = focus;
            scene.Camera = camera;
            renderer.DrawRectOutline(focus.X - 0.5f, focus.Y + 0.5f, 1f, 1f, 80, 80, 95, 255, camera);   // repère de 1 m
            scene.Render(renderer);
        }
        renderTexture.EndRender();

        if (current != null && previous != null) current.Camera = previous;
    }

    public void Draw()
    {
        if (!ImGui.Begin("Animation Preview")) { ImGui.End(); return; }

        FollowSelection();

        var avail = ImGui.GetContentRegionAvail();
        pendingW = Math.Max(16, (int)avail.X);
        pendingH = Math.Max(16, (int)avail.Y);

        renderTexture.Resize(pendingW, pendingH);
        RenderToTexture();

        var imagePos = ImGui.GetCursorScreenPos();
        ImGui.Image(renderTexture.Texture, new NVec2(pendingW, pendingH));

        bool hovered = ImGui.IsItemHovered();
        var io = ImGui.GetIO();

        var mouseScreen = io.MousePos;
        var localMouse = new Vector2(mouseScreen.X - imagePos.X, mouseScreen.Y - imagePos.Y);

        // Gestion unifiée de la caméra (Pan + Zoom lissé)
        if (hovered) HandleCameraInput(io, localMouse);
        StepEditorCamera(io.DeltaTime);

        if (ImGui.IsItemHovered())
        {
            float wheel = ImGui.GetIO().MouseWheel;
            if (wheel != 0f) zoomMul = Math.Clamp(zoomMul * MathF.Pow(1.1f, wheel), 0.1f, 20f);
        }

        var dl = ImGui.GetWindowDrawList();
        uint white = ImGui.GetColorU32(new NVec4(1f, 1f, 1f, 0.8f));
        if (Root == null)
            dl.AddText(imagePos + new NVec2(8, 8), white, "No target selected : Select an object in the hierarchy.");
        if (Overlay.Length > 0)
            dl.AddText(imagePos + new NVec2(8, pendingH - 20), white, Overlay);

        ImGui.End();
    }

    // ---------------------------------------------------------------
    // Caméra éditeur
    // ---------------------------------------------------------------
    private float cameraTargetZoom;
    private Vector2 cameraTargetPosition;
    private Vector2 zoomAnchor;   // point sous lequel on zoome (coordonnées viewport)

    // Vitesse de zoom (facteur multiplicatif par cran de molette).
    const float ZoomStep = 0.1f;
    const float ZoomMin = 0.001f;
    const float ZoomMax = 20f;

    const float ZoomSmoothing = 0.25f;
    const float PanSmoothing = 0.25f;
    static float Damp(float smoothing, float dt) => 1f - MathF.Exp(-smoothing * dt);

    /// <summary>Recentre la caméra éditeur sur un point du monde (touche F, « Frame Selected »...).</summary>
    public void FocusOn(Vector2 worldPos) => cameraTargetPosition = worldPos;

    // Entrées : seulement quand la souris survole le viewport
    const float ScrollPanPixels = 80f;   // distance à l'écran par cran de molette

    void HandleCameraInput(ImGuiIOPtr io, Vector2 mouseViewport)
    {
        if (io.MouseDown[2])
        {
            var delta = new Vector2(-io.MouseDelta.X, io.MouseDelta.Y) / camera.Zoom / Renderer.PixelsPerUnit;
            camera.Position += delta;
            cameraTargetPosition += delta;
        }

        if (io.MouseWheel == 0f && io.MouseWheelH == 0f) return;

        if (io.KeyCtrl)
        {
            float factor = MathF.Pow(1f + ZoomStep, io.MouseWheel);
            cameraTargetZoom = Math.Clamp(cameraTargetZoom * factor, ZoomMin, ZoomMax);
            zoomAnchor = mouseViewport;
        }
        else
        {
            // Pas constant à l'écran, converti en mètres
            float step = ScrollPanPixels / (camera.Zoom * Renderer.PixelsPerUnit);

            float dx = io.MouseWheelH;      // molette horizontale ou pavé tactile
            float dy = io.MouseWheel;
            if (io.KeyShift) { dx -= dy; dy = 0f; }   // Shift + molette : défilement horizontal

            // On déplace la cible : StepEditorCamera lisse le mouvement
            cameraTargetPosition += new Vector2(dx * step, dy * step);
        }
    }

    // Animation : à CHAQUE frame en mode édition, même hors du viewport
    void StepEditorCamera(float dt)
    {
        float diff = cameraTargetZoom - camera.Zoom;
        if (MathF.Abs(diff) > cameraTargetZoom * 0.0005f)
        {
            Vector2 worldBefore = camera.ScreenToWorld(zoomAnchor);
            camera.Zoom += diff * Damp(ZoomSmoothing * 1000, dt);
            Vector2 worldAfter = camera.ScreenToWorld(zoomAnchor);

            Vector2 correction = worldBefore - worldAfter;
            camera.Position += correction;
            cameraTargetPosition += correction;
        }
        else camera.Zoom = cameraTargetZoom;

        camera.Position = Vector2.Lerp(camera.Position, cameraTargetPosition, Damp(PanSmoothing * 1000, dt));
    }

    public void Destroy() => renderTexture.Destroy();
}
