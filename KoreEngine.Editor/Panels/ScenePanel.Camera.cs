using ImGuiNET;
using System.Reflection.Metadata;

namespace KoreEngine;

partial class ScenePanel
{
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