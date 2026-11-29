using ImGuiNET;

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
