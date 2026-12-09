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
        ImGui.Begin("Scene");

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
}