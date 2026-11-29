using ImGuiNET;
using KoreEngine.UI;

namespace KoreEngine;

partial class ScenePanel
{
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
}
