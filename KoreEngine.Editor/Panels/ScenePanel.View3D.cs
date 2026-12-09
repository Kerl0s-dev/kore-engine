using ImGuiNET;
using KoreEngine.UI;
using System.Numerics;

namespace KoreEngine;

/// <summary>Vue 3D de la Scene view : bascule 2D/3D, grille, repères de sélection, caméras, sélection au rayon.</summary>
partial class ScenePanel
{
    // ---------------------------------------------------------------
    // Barre d'outils 2D / 3D
    // ---------------------------------------------------------------

    bool ToggleButton(string label, bool active)
    {
        if (active) ImGui.PushStyleColor(ImGuiCol.Button, new System.Numerics.Vector4(0.20f, 0.42f, 0.78f, 1f));
        bool clicked = ImGui.Button(label, new System.Numerics.Vector2(34, 22));
        if (active) ImGui.PopStyleColor();
        return clicked;
    }

    /// <summary>Dessine les boutons 2D / 3D dans le coin du viewport. Retourne vrai si la souris les survole.</summary>
    bool DrawViewToolbar(System.Numerics.Vector2 imageScreenPos, System.Numerics.Vector2 imageSize)
    {
        var start = imageScreenPos + new System.Numerics.Vector2(8, 8);
        ImGui.SetCursorScreenPos(start);

        bool is3D = EditorCamera.Is3D;
        if (ToggleButton("2D", !is3D)) SetView3D(false);
        ImGui.SameLine(0f, 2f);
        if (ToggleButton("3D", is3D)) SetView3D(true);

        var end = ImGui.GetItemRectMax();
        var mouse = ImGui.GetIO().MousePos;
        return mouse.X >= start.X - 2 && mouse.X <= end.X + 2 && mouse.Y >= start.Y - 2 && mouse.Y <= end.Y + 2;
    }

    /// <summary>Affiche en surimpression l'état des entrées reçues par la vue 3D (aide au diagnostic).</summary>
    public static bool ShowViewDiagnostics = false;

    void DrawViewHints(System.Numerics.Vector2 imageScreenPos, bool overViewport, ImGuiIOPtr io)
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = imageScreenPos + new System.Numerics.Vector2(10, 38);
        dl.AddText(pos, Col(1f, 1f, 1f, 0.55f),
            "Alt+clic : orbite   Clic droit ou Ctrl+clic + WASD/QE : vol   Clic molette ou Alt+Ctrl+clic : déplacer   Molette : zoom   F : cadrer");

        if (!ShowViewDiagnostics) return;

        string Flag(bool value) => value ? "1" : "0";
        var cam = EditorCamera;
        string keys = $"{Flag(ImGui.IsKeyDown(ImGuiKey.W))}{Flag(ImGui.IsKeyDown(ImGuiKey.A))}{Flag(ImGui.IsKeyDown(ImGuiKey.S))}{Flag(ImGui.IsKeyDown(ImGuiKey.D))}";

        dl.AddText(pos + new System.Numerics.Vector2(0, 16), Col(0.6f, 1f, 0.6f, 0.9f),
            $"[diag] sur la vue: {Flag(overViewport)}  boutons G/M/D: {Flag(io.MouseDown[0])}{Flag(io.MouseDown[2])}{Flag(io.MouseDown[1])}  Alt: {Flag(io.KeyAlt)}  WASD: {keys}  vol: {Flag(IsFlying)}");
        dl.AddText(pos + new System.Numerics.Vector2(0, 32), Col(0.6f, 1f, 0.6f, 0.9f),
            $"[diag] yaw {cam.Yaw:F1}  pitch {cam.Pitch:F1}  distance {cam.Distance:F2}  pivot ({cam.Pivot.X:F2}, {cam.Pivot.Y:F2}, {cam.Pivot.Z:F2})  taille vue {cam.ViewWidth}x{cam.ViewHeight}");
    }

    // ---------------------------------------------------------------
    // Grille et repères (lignes projetées, sans test de profondeur)
    // ---------------------------------------------------------------

    /// <summary>Grille dans le plan XZ (Y = 0). Le pas s'adapte à la distance : 1, 10, 100... unités.</summary>
    void RenderGrid3D(Camera cam)
    {
        float distance = cam is EditorCamera ec ? ec.Distance : 10f;
        float step = 1;
        step = MathF.Max(step, 0.1f);

        int half = 200;
        float extent = half * step;

        for (int i = -half; i <= half; i++)
        {
            if (i == 0) continue;

            bool major = i % 10 == 0;
            byte alpha = major ? (byte)120 : (byte)55;
            float t = i * step;

            renderer.DrawLine3D(cam, new Vector3(-extent, 0f, t), new Vector3(extent, 0f, t), 150, 150, 160, alpha);
            renderer.DrawLine3D(cam, new Vector3(t, 0f, -extent), new Vector3(t, 0f, extent), 150, 150, 160, alpha);
        }

        // Axes du monde : X rouge, Z bleu
        renderer.DrawLine3D(cam, new Vector3(-extent, 0f, 0f), new Vector3(extent, 0f, 0f), 220, 70, 70, 200);
        renderer.DrawLine3D(cam, new Vector3(0f, 0f, -extent), new Vector3(0f, 0f, extent), 70, 110, 230, 200);
    }

    static readonly Vector3[] BoxCorners =
    {
        new(-0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, -0.5f), new(0.5f, 0.5f, -0.5f), new(-0.5f, 0.5f, -0.5f),
        new(-0.5f, -0.5f,  0.5f), new(0.5f, -0.5f,  0.5f), new(0.5f, 0.5f,  0.5f), new(-0.5f, 0.5f,  0.5f),
    };

    static readonly (int A, int B)[] BoxEdges =
    {
        (0, 1), (1, 2), (2, 3), (3, 0),   // face arrière
        (4, 5), (5, 6), (6, 7), (7, 4),   // face avant
        (0, 4), (1, 5), (2, 6), (3, 7),   // arêtes
    };

    /// <summary>Demi-étendues de la boîte de sélection locale d'un objet (maillage ou sprite), ou null s'il n'en a pas.</summary>
    static Vector3? LocalPickHalfExtents(GameObject obj)
    {
        var mesh = obj.GetComponent<MeshRenderer>();
        if (mesh != null)
            return mesh.Mesh == PrimitiveMesh.Plane ? new Vector3(0.5f, 0.01f, 0.5f) : new Vector3(0.5f);

        if (obj.GetComponent<SpriteRenderer>() != null)
            return new Vector3(0.5f, 0.5f, 0.01f);

        // Caméras et lumières n'ont pas de forme : une petite boîte autour de leur position les rend sélectionnables
        if (obj.GetComponent<Camera>() != null || obj.GetComponent<DirectionalLight>() != null
            || obj.GetComponent<PointLight>() != null || obj.GetComponent<SpotLight>() != null)
            return new Vector3(0.25f, 0.25f, 0.25f);

        return null;
    }

    /// <summary>Boîte orange autour de l'objet sélectionné (les poignées de déplacement sont dessinées par UpdateGizmo3D).</summary>
    void RenderSelection3D(Camera cam)
    {
        var selected = EditorSelection.Selected;
        if (selected == null || !selected.ActiveInHierarchy) return;

        var world = selected.transform.WorldMatrix;
        var origin = selected.transform.WorldPosition3;

        var half = LocalPickHalfExtents(selected);
        if (half != null)
        {
            var corners = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                var local = BoxCorners[i] * (half.Value * 2f);
                corners[i] = System.Numerics.Vector3.Transform(local.ToNumerics(), world).ToKore();
            }

            foreach (var (a, b) in BoxEdges)
                renderer.DrawLine3D(cam, corners[a], corners[b], 255, 160, 40, 255, 1.5f);
        }
    }

    /// <summary>Cercle de rayon "radius" dans le plan (u, v), centré sur "center".</summary>
    void DrawCircle3D(Camera cam, Vector3 center, Vector3 u, Vector3 v, float radius, byte r, byte g, byte b, byte a)
    {
        const int segments = 48;
        var previous = center + u * radius;
        for (int i = 1; i <= segments; i++)
        {
            float phi = 2f * MathF.PI * i / segments;
            var next = center + (u * MathF.Cos(phi) + v * MathF.Sin(phi)) * radius;
            renderer.DrawLine3D(cam, previous, next, r, g, b, a);
            previous = next;
        }
    }

    static (byte R, byte G, byte B) LightColorBytes(Color color) => ((byte)color.R, (byte)color.G, (byte)color.B);

    /// <summary>
    /// Repères des lumières : une petite croix à leur position, et pour l'objet sélectionné leur forme complète
    /// (sphère de portée d'une point light, cône d'un spot, flèche du soleil).
    /// </summary>
    void RenderLightGizmos3D(Camera cam)
    {
        var scene = SceneManager.Current;
        if (scene == null) return;

        foreach (var obj in scene.AllObjects)
        {
            if (!obj.ActiveInHierarchy) continue;

            var point = obj.GetComponent<PointLight>();
            var spot = obj.GetComponent<SpotLight>();
            var sun = obj.GetComponent<DirectionalLight>();
            if (point == null && spot == null && sun == null) continue;

            var color = point?.Color ?? spot?.Color ?? sun!.Color;
            var (cr, cg, cb) = LightColorBytes(color);
            var position = obj.transform.WorldPosition3;
            bool selected = obj == EditorSelection.Selected;

            // Croix d'une taille raisonnable quelle que soit la distance
            float arm = cam.Projection == CameraProjection.Perspective ? Vector3.Distance(cam.Position3, position) * 0.03f : cam.OrthographicHalfHeight * 0.06f;
            arm = MathF.Max(arm, 0.02f);
            renderer.DrawLine3D(cam, position - Vector3.Right * arm, position + Vector3.Right * arm, cr, cg, cb, 255, 2f);
            renderer.DrawLine3D(cam, position - Vector3.Up * arm, position + Vector3.Up * arm, cr, cg, cb, 255, 2f);
            renderer.DrawLine3D(cam, position - new Vector3(0f, 0f, 1f) * arm, position + new Vector3(0f, 0f, 1f) * arm, cr, cg, cb, 255, 2f);

            var forward = obj.transform.Forward;
            var right = obj.transform.Right;
            var up = obj.transform.Up;

            if (point != null && selected)
            {
                // Sphère de portée : trois cercles
                float range = point.Range;
                DrawCircle3D(cam, position, Vector3.Right, Vector3.Up, range, cr, cg, cb, 150);
                DrawCircle3D(cam, position, Vector3.Right, new Vector3(0f, 0f, 1f), range, cr, cg, cb, 150);
                DrawCircle3D(cam, position, Vector3.Up, new Vector3(0f, 0f, 1f), range, cr, cg, cb, 150);
            }

            if (spot != null && selected)
            {
                // Cône : cercles à la portée pour les angles extérieur (plein) et intérieur (atténué), et 4 arêtes
                float range = spot.Range;
                float outerRadius = range * MathF.Tan(spot.OuterAngle * Math3D.Deg2Rad);
                float innerRadius = range * MathF.Tan(MathF.Min(spot.InnerAngle, spot.OuterAngle) * Math3D.Deg2Rad);
                var baseCenter = position + forward * range;

                DrawCircle3D(cam, baseCenter, right, up, outerRadius, cr, cg, cb, 200);
                DrawCircle3D(cam, baseCenter, right, up, innerRadius, cr, cg, cb, 90);
                foreach (var side in new[] { right, -right, up, -up })
                    renderer.DrawLine3D(cam, position, baseCenter + side * outerRadius, cr, cg, cb, 200);
            }

            if (sun != null)
            {
                // Flèche dans le sens de propagation de la lumière
                float length = selected ? 3f : 1.2f;
                var tip = position + forward * length;
                renderer.DrawLine3D(cam, position, tip, cr, cg, cb, 255, 2f);
                renderer.DrawLine3D(cam, tip, tip - forward * 0.3f + right * 0.15f, cr, cg, cb, 255, 2f);
                renderer.DrawLine3D(cam, tip, tip - forward * 0.3f - right * 0.15f, cr, cg, cb, 255, 2f);
            }
        }
    }

    /// <summary>Pyramide (perspective) ou boîte (orthographique) de ce que voit chaque Camera de la scène.</summary>
    void RenderCameraFrustums3D(Camera editorCam)
    {
        var scene = SceneManager.Current;
        if (scene == null) return;

        foreach (var obj in scene.AllObjects)
        {
            var cam = obj.GetComponent<Camera>();
            if (cam == null || cam == editorCam || !obj.ActiveInHierarchy) continue;

            float aspect = cam.ViewHeight > 0 ? (float)cam.ViewWidth / cam.ViewHeight : 16f / 9f;
            var position = cam.Position3;
            var rotation = cam.Rotation3;
            var right = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitX, rotation).ToKore();
            var up = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY, rotation).ToKore();
            var forward = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ, rotation).ToKore();

            const float depth = 1.5f;
            bool perspective = cam.Projection == CameraProjection.Perspective;
            float farHalfH = perspective ? depth * MathF.Tan(cam.FieldOfView * 0.5f * Math3D.Deg2Rad) : cam.OrthographicHalfHeight;
            float nearHalfH = perspective ? 0f : farHalfH;

            Vector3 Corner(float d, float halfH, int sx, int sy) =>
                position + forward * d + right * (sx * halfH * aspect) + up * (sy * halfH);

            var far = new[] { Corner(depth, farHalfH, -1, 1), Corner(depth, farHalfH, 1, 1), Corner(depth, farHalfH, 1, -1), Corner(depth, farHalfH, -1, -1) };
            var near = new[] { Corner(0f, nearHalfH, -1, 1), Corner(0f, nearHalfH, 1, 1), Corner(0f, nearHalfH, 1, -1), Corner(0f, nearHalfH, -1, -1) };

            for (int i = 0; i < 4; i++)
            {
                renderer.DrawLine3D(editorCam, far[i], far[(i + 1) % 4], 255, 255, 255, 255, 1.5f);
                renderer.DrawLine3D(editorCam, near[i], far[i], 255, 255, 255, 255, 1.5f);
                if (!perspective) renderer.DrawLine3D(editorCam, near[i], near[(i + 1) % 4], 255, 255, 255, 255, 1.5f);
            }
        }
    }

    // ---------------------------------------------------------------
    // Sélection au rayon
    // ---------------------------------------------------------------

    /// <summary>Rayon (origine, direction normalisée) passant par un pixel du viewport.</summary>
    static (Vector3 Origin, Vector3 Direction)? ScreenRay(Camera cam, float pixelX, float pixelY)
    {
        if (cam.ViewWidth <= 0 || cam.ViewHeight <= 0) return null;
        if (!Matrix4x4.Invert(cam.ViewProjectionMatrix, out var inverse)) return null;

        float ndcX = pixelX / cam.ViewWidth * 2f - 1f;
        float ndcY = 1f - pixelY / cam.ViewHeight * 2f;

        // Profondeur 0 (plan proche) et 1 (plan lointain), dans la convention 0..1 du moteur
        var near = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(ndcX, ndcY, 0f, 1f), inverse);
        var far = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(ndcX, ndcY, 1f, 1f), inverse);
        var a = new System.Numerics.Vector3(near.X, near.Y, near.Z) / near.W;
        var b = new System.Numerics.Vector3(far.X, far.Y, far.Z) / far.W;

        var direction = System.Numerics.Vector3.Normalize(b - a);
        return (a.ToKore(), direction.ToKore());
    }

    /// <summary>Intersection rayon - boîte alignée sur les axes locaux, centrée sur l'origine (méthode des dalles). t en unités locales.</summary>
    static bool RayBox(Vector3 origin, Vector3 direction, Vector3 half, out float t)
    {
        float tMin = float.NegativeInfinity, tMax = float.PositiveInfinity;
        t = 0f;

        for (int axis = 0; axis < 3; axis++)
        {
            float o = axis == 0 ? origin.X : axis == 1 ? origin.Y : origin.Z;
            float d = axis == 0 ? direction.X : axis == 1 ? direction.Y : direction.Z;
            float h = axis == 0 ? half.X : axis == 1 ? half.Y : half.Z;

            if (MathF.Abs(d) < 1e-8f)
            {
                if (o < -h || o > h) return false;   // parallèle à la dalle et à l'extérieur
                continue;
            }

            float t1 = (-h - o) / d, t2 = (h - o) / d;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);
            if (tMin > tMax) return false;
        }

        if (tMax < 0f) return false;   // boîte derrière l'origine du rayon
        t = tMin >= 0f ? tMin : tMax;
        return true;
    }

    /// <summary>Distance (monde) de l'origine du rayon au point où il touche la boîte de sélection de l'objet, ou null.</summary>
    static float? RayHitDistance(GameObject obj, Vector3 origin, Vector3 direction)
    {
        var half = LocalPickHalfExtents(obj);
        if (half == null) return null;

        var world = obj.transform.WorldMatrix;
        if (!Matrix4x4.Invert(world, out var inverse)) return null;

        // Le rayon est ramené dans le repère local de l'objet : la boîte y est alignée sur les axes
        var localOrigin = System.Numerics.Vector3.Transform(origin.ToNumerics(), inverse).ToKore();
        var localDirection = System.Numerics.Vector3.TransformNormal(direction.ToNumerics(), inverse).ToKore();

        if (!RayBox(localOrigin, localDirection, half.Value, out float t)) return null;

        // Distance réelle, dans le monde, jusqu'au point touché
        var hitLocal = localOrigin + localDirection * t;
        var hitWorld = System.Numerics.Vector3.Transform(hitLocal.ToNumerics(), world).ToKore();
        return Vector3.Distance(origin, hitWorld);
    }

    /// <summary>Sélectionne l'objet le plus proche sous le curseur (maillages et sprites). Clic dans le vide : désélectionne.</summary>
    void TryPickObject3D(System.Numerics.Vector2 imageScreenPos, System.Numerics.Vector2 unused)
    {
        var scene = SceneManager.Current;
        if (scene == null) return;

        var mouse = ImGui.GetIO().MousePos;
        var ray = ScreenRay(EditorCamera, mouse.X - imageScreenPos.X, mouse.Y - imageScreenPos.Y);
        if (ray == null) return;

        var (origin, direction) = ray.Value;
        GameObject? best = null;
        float bestDistance = float.PositiveInfinity;

        foreach (var obj in scene.AllObjects)
        {
            if (!obj.ActiveInHierarchy || obj.GetComponent<UIElement>() != null) continue;

            float? distance = RayHitDistance(obj, origin, direction);
            if (distance != null && distance.Value < bestDistance)
            {
                bestDistance = distance.Value;
                best = obj;
            }
        }

        EditorSelection.Selected = best;
    }
}