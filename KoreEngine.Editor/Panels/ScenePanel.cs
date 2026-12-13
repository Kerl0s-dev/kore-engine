using System.Reflection.Metadata;
using ImGuiNET;
using KoreEngine.UI;

namespace KoreEngine;

public partial class ScenePanel
{
    private readonly Renderer renderer;

    private readonly RenderTexture renderTexture;

    private int pendingWidth;

    private int pendingHeight;

    private bool resizeRequested;

    // Caméra éditeur — indépendante de Scene.Camera (caméra de jeu).
    // EditorWindow passe EditorCamera à RenderScene quand Playing == false,
    // et scene.Camera quand Playing == true.
    public EditorCamera EditorCamera { get; private set; }

    enum DragMode { None, MoveX, MoveY, MoveFree, ScaleX, ScaleY, ScaleFree, Rotate }

    DragMode activeDrag = DragMode.None;

    Vector2 dragStartWorldMouse;

    Vector2 dragStartPosition;

    Vector2 dragStartScale;

    float dragStartRotationValue;

    float dragStartMouseAngle;

    const float ArmLength = 50f;

    // en unités monde — l'écran suit automatiquement via WorldToScreen (zoom pris en compte)
    const float HandleSize = 14f;

    // idem, en unités monde
    const float HitPadding = 10f;

    // marge de tolérance de clic, en pixels écran

    public ScenePanel(Renderer renderer, RenderTexture renderTexture)
    {
        this.renderer = renderer;
        this.renderTexture = renderTexture;
        pendingWidth = renderTexture.Width;
        pendingHeight = renderTexture.Height;

        EditorCamera = new EditorCamera(renderTexture.Width, renderTexture.Height);

        cameraTargetZoom = EditorCamera.Zoom;
        cameraTargetPosition = EditorCamera.Position;
    }

    // ---------------------------------------------------------------
    // Resize
    // ---------------------------------------------------------------

    /// <summary>
    /// À appeler en tout DÉBUT de frame, AVANT RenderScene().
    /// Applique la taille mesurée par Draw() la frame précédente,
    /// sur la RenderTexture ET sur la caméra fournie (jeu ou éditeur).
    /// </summary>
    public void ApplyPendingResize(Camera? camera)
    {
        if (resizeRequested)
        {
            renderTexture.Resize(pendingWidth, pendingHeight);
            EditorCamera.ViewWidth = renderTexture.Width;
            EditorCamera.ViewHeight = renderTexture.Height;
            resizeRequested = false;
        }

        // Synchronise toujours la caméra active.
        if (camera != null)
        {
            camera.ViewWidth = renderTexture.Width;
            camera.ViewHeight = renderTexture.Height;
        }

        SceneManager.ViewportWidth = renderTexture.Width;
        SceneManager.ViewportHeight = renderTexture.Height;
    }

    // ---------------------------------------------------------------
    // Rendu
    // ---------------------------------------------------------------
    public void RenderScene(Scene? scene, Camera? camera, bool editorMode = false)
    {
        Camera? previous = null;
        if (scene != null && camera != null)
        {
            previous = scene.Camera;
            scene.Camera = camera;
        }

        // Vue 3D de l'éditeur : fond, grille avant la scène (les maillages la recouvrent), repères après
        bool view3D = editorMode && camera is EditorCamera { Is3D: true };

        renderTexture.BeginRender();
        UIContext.HideUI = true;
        try
        {
            if (view3D)
            {
                renderer.Clear(new Color(48, 48, 54));
                RenderGrid3D(camera!);
            }

            scene?.Render(renderer);

            if (view3D)
            {
                RenderSelection3D(camera!);
                RenderCameraFrustums3D(camera!);
                RenderLightGizmos3D(camera!);
            }
            else
            {
                if (editorMode && camera != null)
                    RenderColliderOverlay(camera);

                RenderGizmos();
            }

            Gizmo.CurrentRenderer = renderer;
            Gizmo.CurrentCamera = camera;
        }
        finally { UIContext.HideUI = false; }   // le Game panel et l'UI Editor rendent juste après
        renderTexture.EndRender();

        if (scene != null && previous != null)
            scene.Camera = previous;
    }

    // ---------------------------------------------------------------
    // ImGui
    // ---------------------------------------------------------------

    /// <summary>
    /// Dessine le panneau ImGui, mesure la taille pour la frame suivante,
    /// convertit la souris en coordonnées viewport, et met à jour l'EditorCamera
    /// (pan / zoom) quand la souris survole le panneau.
    /// Appelé DANS le bloc ImGui, après RenderScene().
    /// </summary>
    public void Draw(bool editorMode)
    {
        if (!EditorPanels.IsOpen("Scene")) return;
        EditorPanels.Begin("Scene");

        System.Numerics.Vector2 avail = ImGui.GetContentRegionAvail();
        int availW = (int)avail.X;
        int availH = (int)avail.Y;

        if (availW > 0 && availH > 0 && (availW != pendingWidth || availH != pendingHeight))
        {
            pendingWidth = availW;
            pendingHeight = availH;
            resizeRequested = true;
        }

        // Position écran du coin haut-gauche de l'image (avant ImGui.Image).
        System.Numerics.Vector2 imageScreenPos = ImGui.GetCursorScreenPos();

        lastImageScreenPos = imageScreenPos;   // lu par la vue 3D (diagnostic, tests)
        ImGui.Image(renderTexture.Texture, avail);

        var io = ImGui.GetIO();
        bool overViewport = ImGui.IsItemHovered();

        // Boutons 2D / 3D en surimpression ; un clic dessus ne doit pas agir sur le viewport
        bool overToolbar = editorMode && DrawViewToolbar(imageScreenPos, avail);
        overViewport &= !overToolbar;
        System.Numerics.Vector2 mouseScreen = io.MousePos;

        // Souris en coordonnées locales au viewport (texture).
        var localMouse = new Vector2(mouseScreen.X - imageScreenPos.X, mouseScreen.Y - imageScreenPos.Y);

        // Contrôles caméra éditeur — uniquement en mode édition et quand
        // la souris est au-dessus du viewport.
        if (editorMode && EditorCamera.Is3D)
        {
            UpdateCamera3D(io, overViewport, Time.deltaTime);
        }
        else
        {
            if (editorMode && overViewport) HandleCameraInput(io, localMouse);
            if (editorMode) StepEditorCamera(Time.deltaTime);
        }

        if (editorMode && EditorCamera.Is3D)
        {
            DrawViewHints(imageScreenPos, overViewport, io);

            // Poignées Move / Rotate / Scale, puis sélection au clic (les gestes de caméra ne sélectionnent rien)
            UpdateGizmo3D(imageScreenPos, io, overViewport);
        }
        else if (editorMode)
        {
            DrawCameraGizmos(imageScreenPos, avail);

            var dragBefore = activeDrag;
            DrawGizmo(imageScreenPos, io, overViewport);

            bool gizmoConsumedClick = dragBefore == DragMode.None && activeDrag != DragMode.None;

            if (!gizmoConsumedClick && overViewport && io.MouseClicked[0])
                TryPickObject(io, imageScreenPos);
        }

        ImGui.End();
    }

    public void Destroy() => renderTexture.Destroy();

    void WorldArc(Camera cam, Vector2 c, float radius, float start, float sweep, byte r, byte g, byte b, byte a)
    {
        int n = Math.Max(8, (int)(MathF.Abs(sweep) / (2f * MathF.PI) * 32f));
        var prev = new Vector2(c.X + MathF.Cos(start) * radius, c.Y + MathF.Sin(start) * radius);
        for (int i = 1; i <= n; i++)
        {
            float ang = start + sweep * i / n;
            var cur = new Vector2(c.X + MathF.Cos(ang) * radius, c.Y + MathF.Sin(ang) * radius);
            renderer.WorldLine(cam, prev, cur, r, g, b, a);
            prev = cur;
        }
    }

    void RenderColliderOverlay(Camera camera)
    {
        var selected = EditorSelection.Selected;
        if (selected == null) return;

        var collider = selected.GetComponent<Collider>();
        if (collider == null) return;

        byte r = 0, g = 255, b = 0;
        var s = collider.GetWorldShape();

        if (s.Type == ColliderShapeType.Box)
        {
            var ex = s.AxisX * s.HalfExtents.X;
            var ey = s.AxisY * s.HalfExtents.Y;
            var p0 = s.Center - ex + ey; var p1 = s.Center + ex + ey;
            var p2 = s.Center + ex - ey; var p3 = s.Center - ex - ey;
            renderer.WorldLine(camera, p0, p1, r, g, b, 255); renderer.WorldLine(camera, p1, p2, r, g, b, 255);
            renderer.WorldLine(camera, p2, p3, r, g, b, 255); renderer.WorldLine(camera, p3, p0, r, g, b, 255);
        }
        else
        {
            var d = s.SegB - s.SegA;
            if (d.LengthSquared() < 1e-8f)
            {
                WorldArc(camera, s.SegA, s.Radius, 0f, 2f * MathF.PI, r, g, b, 255);
            }
            else
            {
                var u = d.Normalize();
                var v = new Vector2(-u.Y, u.X);
                float th = MathF.Atan2(u.Y, u.X);
                renderer.WorldLine(camera, s.SegA + v * s.Radius, s.SegB + v * s.Radius, r, g, b, 255);
                renderer.WorldLine(camera, s.SegA - v * s.Radius, s.SegB - v * s.Radius, r, g, b, 255);
                WorldArc(camera, s.SegB, s.Radius, th + MathF.PI / 2f, -MathF.PI, r, g, b, 255);
                WorldArc(camera, s.SegA, s.Radius, th - MathF.PI / 2f, -MathF.PI, r, g, b, 255);
            }
        }

        // AABB englobant (phase large / CheckGrounded), en transparence si la forme n'y est pas confondue
        if (!s.IsAxisAlignedBox)
        {
            var bb = s.Bounds;
            renderer.DrawRectOutline(bb.X, bb.Y + bb.Height, bb.Width, bb.Height, r, g, b, 90, camera);
        }
    }

    void RenderGizmos()
    {
        // Sécurité si la scène ou la liste est null
        var activeObjects = SceneManager.Current?.ActiveObjects;
        if (activeObjects == null) return;

        GameObject[] gameObjects = activeObjects.ToArray();
        if (gameObjects.Length == 0) return;

        foreach (var gameObject in gameObjects)
        {
            if (gameObject == null) continue;

            gameObject.DispatchGizmo();
        }
    }

    // ---------------------------------------------------------------
    // Gizmo caméra : cadre de ce que voit chaque Camera de la scène
    // ---------------------------------------------------------------

    static uint Col(float r, float g, float b, float a) =>
        ImGui.GetColorU32(new System.Numerics.Vector4(r, g, b, a));

    void DrawCameraGizmos(System.Numerics.Vector2 imageScreenPos, System.Numerics.Vector2 imageSize)
    {
        var scene = SceneManager.Current;
        if (scene == null) return;

        var dl = ImGui.GetWindowDrawList();
        dl.PushClipRect(imageScreenPos, imageScreenPos + imageSize, true);

        foreach (var obj in scene.AllObjects)
        {
            var cam = obj.GetComponent<Camera>();
            if (cam == null || cam.ViewWidth <= 0 || cam.ViewHeight <= 0) continue;

            uint color = Col(1f, 1f, 1f, 1f);
            float thickness = 2f;

            // 1. Récupère les 4 coins de la caméra dans l'espace monde, puis vers l'écran de l'éditeur
            var pTL = WorldToAbsScreen(cam.ScreenToWorld(new Vector2(0, 0)), imageScreenPos);                         // Top-Left
            var pTR = WorldToAbsScreen(cam.ScreenToWorld(new Vector2(cam.ViewWidth, 0)), imageScreenPos);             // Top-Right
            var pBR = WorldToAbsScreen(cam.ScreenToWorld(new Vector2(cam.ViewWidth, cam.ViewHeight)), imageScreenPos); // Bottom-Right
            var pBL = WorldToAbsScreen(cam.ScreenToWorld(new Vector2(0, cam.ViewHeight)), imageScreenPos);             // Bottom-Left

            // 2. Dessine le rectangle orienté de la caméra
            dl.AddQuad(pTL, pTR, pBR, pBL, color, thickness);

            // 3. Position de l'icône / croix au centre de la caméra
            var c = WorldToAbsScreen(cam.Position, imageScreenPos);
            IntPtr icon = EditorIcons.GetExact("camera");

            if (icon != IntPtr.Zero)
            {
                const float iconSize = 36f;   // taille écran fixe, indépendante du zoom
                float h = iconSize * 0.5f;
                dl.AddImage(icon,
                    new System.Numerics.Vector2(c.X - h, c.Y - h),
                    new System.Numerics.Vector2(c.X + h, c.Y + h),
                    new System.Numerics.Vector2(0, 0),
                    new System.Numerics.Vector2(1, 1),
                    color);
            }
            else
            {
                // Repli si camera.png est absent : croix
                dl.AddLine(new(c.X - 6, c.Y), new(c.X + 6, c.Y), color, 1.5f);
                dl.AddLine(new(c.X, c.Y - 6), new(c.X, c.Y + 6), color, 1.5f);
            }
        }

        dl.PopClipRect();
    }

    // ---------------------------------------------------------------
    // Sélection par clic dans le viewport
    // ---------------------------------------------------------------

    Rectangle? GetClickBounds(GameObject obj)
    {
        if (obj.GetComponent<UIElement>() != null) return null;
        if (!obj.ActiveInHierarchy) return null;

        var collider = obj.GetComponent<Collider>();
        if (collider != null) return collider.Bounds;

        var sprite = obj.GetComponent<SpriteRenderer>();
        if (sprite != null)
        {
            var scale = obj.transform.WorldScale;
            float w = scale.X;
            float h = scale.Y;
            var pos = obj.transform.WorldPosition;
            return new Rectangle(pos.X - w / 2f, pos.Y - h / 2f, w, h);
        }

        return null;
    }

    static bool Contains(Rectangle b, Vector2 p)
        => p.X >= b.X && p.X <= b.X + b.Width && p.Y >= b.Y && p.Y <= b.Y + b.Height;

    /// <summary>
    /// Sélectionne l'objet visuellement le plus "au-dessus" sous le curseur
    /// (dernier dessiné = dernier de AllObjects, donc on parcourt à l'envers).
    /// Clic sur du vide → désélectionne, comme dans Unity.
    /// </summary>
    void TryPickObject(ImGuiIOPtr io, System.Numerics.Vector2 imageScreenPos)
    {
        var scene = SceneManager.Current;
        if (scene == null) return;

        Vector2 worldPoint = AbsScreenToWorld(io.MousePos, imageScreenPos);

        GameObject? hit = null;
        foreach (var obj in RenderQueue.TopToBottom(scene))
        {
            var b = GetClickBounds(obj);
            if (b == null) continue;
            if (Contains(b.Value, worldPoint)) { hit = obj; break; }
        }

        EditorSelection.Selected = hit;
    }

    // ---------------------------------------------------------------
    // Caméra éditeur
    // ---------------------------------------------------------------
    private float cameraTargetZoom;

    private Vector2 cameraTargetPosition;

    private Vector2 zoomAnchor;

    // point sous lequel on zoome (coordonnées viewport)

    // Vitesse de zoom (facteur multiplicatif par cran de molette).
    const float ZoomStep = 0.1f;

    const float ZoomMin = 0.05f;

    const float ZoomMax = 20f;

    const float ZoomSmoothing = 2.5f;

    const float PanSmoothing = 2.5f;

    static float Damp(float smoothing, float dt) => 1f - MathF.Exp(-smoothing * dt);

    /// <summary>Recentre la caméra éditeur sur un point du monde (touche F, « Frame Selected »...).</summary>
    public void FocusOn(Vector2 worldPos) => cameraTargetPosition = worldPos;

    /// <summary>Vrai tant que le clic droit est maintenu dans la vue 3D (vol libre) : les raccourcis W/E/R sont alors réservés au déplacement.</summary>
    public bool IsFlying { get; private set; }

    enum Drag3D { None, Pan }
    Drag3D drag3D = Drag3D.None;

    /// <summary>Bouton qui a démarré le geste en cours (0 = gauche, 1 = droit, 2 = molette) : le geste dure tant qu'il est enfoncé.</summary>
    int gestureButton;

    float flySpeed = 6f;   // unités par seconde

    /// <summary>Recentre la caméra éditeur sur l'objet sélectionné (touche F), en 2D comme en 3D.</summary>
    public void FocusSelected()
    {
        var selected = EditorSelection.Selected;
        if (selected == null) return;

        if (EditorCamera.Is3D)
        {
            var scale = selected.transform.WorldScale3;
            float radius = MathF.Max(0.5f, 0.87f * MathF.Max(MathF.Abs(scale.X), MathF.Max(MathF.Abs(scale.Y), MathF.Abs(scale.Z))));
            EditorCamera.Focus(selected.transform.WorldPosition3, radius);
        }
        else
        {
            FocusOn(selected.transform.WorldPosition);
        }
    }

    /// <summary>Bascule 2D / 3D de la Scene view, en gardant le cadrage.</summary>
    void SetView3D(bool enable)
    {
        if (EditorCamera.Is3D == enable) return;

        EditorCamera.SetMode3D(enable);
        drag3D = Drag3D.None;
        IsFlying = false;

        if (!enable)
        {
            // Les cibles de lissage de la vue 2D reprennent l'état de la caméra
            cameraTargetZoom = EditorCamera.Zoom;
            cameraTargetPosition = EditorCamera.Position;
        }
    }

    /// <summary>
    /// Vue 3D, appelée à CHAQUE frame en mode édition. Chaque geste a une version "souris" et une version "trackpad"
    /// (qui n'a ni clic droit ni clic molette maintenus), et le clic gauche seul reste réservé aux poignées et à la sélection :
    ///  orbite : Alt + clic gauche
    ///  regard libre + W A S D (Q / E : bas / haut, Maj : rapide, molette : vitesse) : clic droit, ou Ctrl + clic gauche
    ///  déplacement dans le plan de l'écran : clic molette, ou Alt + Ctrl + clic gauche
    ///  zoom vers le pivot : molette (ou défilement à deux doigts)
    /// Un geste commencé dans le viewport continue même si la souris en sort.
    /// </summary>
    void UpdateCamera3D(ImGuiIOPtr io, bool overViewport, float dt)
    {
        // Début des gestes : seulement au clic dans le viewport, et jamais pendant qu'une poignée est saisie
        if (overViewport && active3D == Handle3D.None)
        {
            if (io.MouseClicked[1])
            {
                IsFlying = true; gestureButton = 1;
                Logger.Log("[Scene 3D] vol libre (clic droit)");
            }
            else if (io.MouseClicked[0] && io.KeyAlt && io.KeyCtrl)
            {
                drag3D = Drag3D.Pan; gestureButton = 0;
                Logger.Log("[Scene 3D] déplacement (Alt + Ctrl + clic gauche)");
            }
            else if (io.MouseClicked[0] && io.KeyCtrl)
            {
                IsFlying = true; gestureButton = 0;
                Logger.Log("[Scene 3D] vol libre (Ctrl + clic gauche)");
            }
            else if (io.MouseClicked[2])
            {
                drag3D = Drag3D.Pan; gestureButton = 2;
                Logger.Log("[Scene 3D] déplacement (clic molette)");
            }
            else if (ImGui.IsWindowHovered() && (io.MouseClicked[0] || io.MouseClicked[1] || io.MouseClicked[2]) && !overViewport)
            {
                Logger.Warning("[Scene 3D] clic ignoré : la souris n'est pas sur la vue (survol refusé par ImGui)");
            }
        }

        if ((IsFlying || drag3D != Drag3D.None) && !io.MouseDown[gestureButton])
        {
            IsFlying = false;
            drag3D = Drag3D.None;
        }

        if (drag3D == Drag3D.Pan) EditorCamera.Pan(io.MouseDelta.X, io.MouseDelta.Y);

        if (IsFlying)
        {
            EditorCamera.Look(io.MouseDelta.X, io.MouseDelta.Y);

            // Pendant le vol, la molette règle la vitesse
            if (io.MouseWheel != 0f) flySpeed = Math.Clamp(flySpeed * MathF.Pow(1.25f, io.MouseWheel), 0.5f, 500f);

            float speed = flySpeed * (io.KeyShift ? 3f : 1f) * dt;
            float forward = (ImGui.IsKeyDown(ImGuiKey.W) ? 1f : 0f) - (ImGui.IsKeyDown(ImGuiKey.S) ? 1f : 0f);
            float right = (ImGui.IsKeyDown(ImGuiKey.D) ? 1f : 0f) - (ImGui.IsKeyDown(ImGuiKey.A) ? 1f : 0f);
            float up = (ImGui.IsKeyDown(ImGuiKey.E) ? 1f : 0f) - (ImGui.IsKeyDown(ImGuiKey.Q) ? 1f : 0f);

            if (forward != 0f || right != 0f || up != 0f)
                EditorCamera.Fly(right * speed, up * speed, forward * speed);
        }
        else if (overViewport && io.MouseWheel != 0f)
        {
            EditorCamera.Dolly(io.MouseWheel);
        }
    }

    // Entrées : seulement quand la souris survole le viewport
    const float ScrollPanPixels = 80f;

    // distance à l'écran par cran de molette

    void HandleCameraInput(ImGuiIOPtr io, Vector2 mouseViewport)
    {
        if (io.MouseDown[2])
        {
            var delta = new Vector2(-io.MouseDelta.X, io.MouseDelta.Y) / EditorCamera.Zoom / Renderer.PixelsPerUnit;
            EditorCamera.Position += delta;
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
            float step = ScrollPanPixels / (EditorCamera.Zoom * Renderer.PixelsPerUnit);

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
        float diff = cameraTargetZoom - EditorCamera.Zoom;
        if (MathF.Abs(diff) > cameraTargetZoom * 0.0005f)
        {
            Vector2 worldBefore = EditorCamera.ScreenToWorld(zoomAnchor);
            EditorCamera.Zoom += diff * Damp(ZoomSmoothing * 10, dt);
            Vector2 worldAfter = EditorCamera.ScreenToWorld(zoomAnchor);

            Vector2 correction = worldBefore - worldAfter;
            EditorCamera.Position += correction;
            cameraTargetPosition += correction;
        }
        else EditorCamera.Zoom = cameraTargetZoom;

        EditorCamera.Position = Vector2.Lerp(EditorCamera.Position, cameraTargetPosition, Damp(PanSmoothing * 10, dt));
    }

    // ---------------------------------------------------------------
    // Gizmos de transform (Move / Rotate / Scale)
    // ---------------------------------------------------------------

    System.Numerics.Vector2 WorldToAbsScreen(Vector2 worldPos, System.Numerics.Vector2 imageScreenPos)
    {
        var local = EditorCamera.WorldToScreen(worldPos);
        return new System.Numerics.Vector2(imageScreenPos.X + local.X, imageScreenPos.Y + local.Y);
    }

    Vector2 AbsScreenToWorld(System.Numerics.Vector2 absScreen, System.Numerics.Vector2 imageScreenPos)
    {
        var local = new Vector2(absScreen.X - imageScreenPos.X, absScreen.Y - imageScreenPos.Y);
        return EditorCamera.ScreenToWorld(local);
    }
}
