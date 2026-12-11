using System.Numerics;
using ImGuiNET;
using NV = System.Numerics.Vector3;
using NV2 = System.Numerics.Vector2;

namespace KoreEngine;

/// <summary>
/// Gizmos Move / Rotate / Scale de la vue 3D (mode choisi par EditorSelection.ActiveGizmoMode, repère par ActiveGizmoSpace).
/// Dessinés en surimpression avec ImGui, de taille constante à l'écran. Un clic sur une poignée la saisit ;
/// un clic ailleurs sélectionne l'objet sous le curseur.
/// </summary>
partial class ScenePanel
{
    enum Handle3D
    {
        None,
        MoveX, MoveY, MoveZ, MoveXY, MoveXZ, MoveYZ,
        RotateX, RotateY, RotateZ,
        ScaleX, ScaleY, ScaleZ, ScaleAll
    }

    enum ShapeKind { Axis, Ring, Quad, Center }

    struct HandleShape
    {
        public Handle3D Id;
        public ShapeKind Kind;
        public NV[] Points;       // monde : axe = [origine, bout], anneau = polyligne, quad = 4 coins, centre = [origine]
        public NV Color;
        public bool Arrow;        // pointe de flèche (Move)
        public bool Box;          // carré au bout (Scale)
    }

    /// <summary>Coin haut-gauche de l'image du viewport, en coordonnées écran ImGui, à la dernière image dessinée.</summary>
    NV2 lastImageScreenPos;

    const float GizmoArmPixels = 90f;
    const float GizmoHitPixels = 9f;

    Handle3D hover3D = Handle3D.None;
    Handle3D active3D = Handle3D.None;

    // État du glisser, figé au clic : tout est recalculé depuis cet état à chaque image (pas de dérive cumulée)
    NV dragOrigin, dragAxis, dragPlaneNormal;
    float dragParam0, dragAngle0, dragLength, dragMouseDistance0;
    NV dragStartHit, dragStartWorldPosition, dragStartScale3;
    Quaternion dragStartWorldRotation;

    static readonly NV AxisRed = new(0.95f, 0.25f, 0.25f);
    static readonly NV AxisGreen = new(0.35f, 0.85f, 0.35f);
    static readonly NV AxisBlue = new(0.30f, 0.50f, 1.00f);

    // ---------------------------------------------------------------
    // Projection
    // ---------------------------------------------------------------

    /// <summary>Monde -> position absolue à l'écran (coordonnées ImGui). false si le point est derrière la caméra.</summary>
    static bool ProjectToScreen(Camera cam, NV world, NV2 imageScreenPos, out NV2 screen)
    {
        var clip = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(world, 1f), cam.ViewProjectionMatrix);
        if (clip.W <= 1e-4f)
        {
            screen = default;
            return false;
        }

        screen = imageScreenPos + new NV2(
            (clip.X / clip.W * 0.5f + 0.5f) * cam.ViewWidth,
            (0.5f - clip.Y / clip.W * 0.5f) * cam.ViewHeight);
        return true;
    }

    /// <summary>Longueur monde d'une poignée pour qu'elle mesure GizmoArmPixels à l'écran, à la distance de l'objet.</summary>
    static float GizmoLength(Camera cam, NV origin)
    {
        if (cam.ViewHeight <= 0) return 1f;

        float unitsPerPixel = cam.Projection == CameraProjection.Perspective
            ? 2f * NV.Distance(cam.Position3.ToNumerics(), origin) * MathF.Tan(cam.FieldOfView * 0.5f * Math3D.Deg2Rad) / cam.ViewHeight
            : 2f * cam.OrthographicHalfHeight / cam.ViewHeight;

        return MathF.Max(GizmoArmPixels * unitsPerPixel, 1e-4f);
    }

    // ---------------------------------------------------------------
    // Géométrie des poignées
    // ---------------------------------------------------------------

    /// <summary>Axes du gizmo : repère monde ou local (le Scale utilise toujours les axes locaux).</summary>
    static NV[] GizmoAxes(Transform t, bool local)
    {
        if (!local) return [NV.UnitX, NV.UnitY, NV.UnitZ];

        var rotation = t.WorldRotation3;
        return
        [
            NV.Normalize(NV.Transform(NV.UnitX, rotation)),
            NV.Normalize(NV.Transform(NV.UnitY, rotation)),
            NV.Normalize(NV.Transform(NV.UnitZ, rotation))
        ];
    }

    static List<HandleShape> BuildShapes(GizmoMode mode, NV origin, NV[] axes, float length)
    {
        var shapes = new List<HandleShape>();
        NV[] colors = [AxisRed, AxisGreen, AxisBlue];

        switch (mode)
        {
            case GizmoMode.Move:
                {
                    Handle3D[] ids = [Handle3D.MoveX, Handle3D.MoveY, Handle3D.MoveZ];
                    for (int i = 0; i < 3; i++)
                        shapes.Add(new HandleShape { Id = ids[i], Kind = ShapeKind.Axis, Points = [origin, origin + axes[i] * length], Color = colors[i], Arrow = true });

                    // Carrés de déplacement dans un plan : entre 25 % et 55 % de la longueur des deux axes concernés
                    (int A, int B, Handle3D Id, NV Color)[] planes =
                    [
                        (0, 1, Handle3D.MoveXY, AxisBlue), (0, 2, Handle3D.MoveXZ, AxisGreen), (1, 2, Handle3D.MoveYZ, AxisRed)
                    ];
                    foreach (var (a, b, id, color) in planes)
                    {
                        var u = axes[a] * length; var v = axes[b] * length;
                        shapes.Add(new HandleShape
                        {
                            Id = id,
                            Kind = ShapeKind.Quad,
                            Color = color,
                            Points = [origin + u * 0.25f + v * 0.25f, origin + u * 0.55f + v * 0.25f, origin + u * 0.55f + v * 0.55f, origin + u * 0.25f + v * 0.55f]
                        });
                    }
                    break;
                }

            case GizmoMode.Rotate:
                {
                    Handle3D[] ids = [Handle3D.RotateX, Handle3D.RotateY, Handle3D.RotateZ];
                    for (int i = 0; i < 3; i++)
                    {
                        var (e1, e2) = Gizmo3DMath.PlaneBasis(axes[i]);
                        var ring = new NV[49];
                        for (int s = 0; s <= 48; s++)
                        {
                            float phi = 2f * MathF.PI * s / 48f;
                            ring[s] = origin + (e1 * MathF.Cos(phi) + e2 * MathF.Sin(phi)) * (length * 0.85f);
                        }
                        shapes.Add(new HandleShape { Id = ids[i], Kind = ShapeKind.Ring, Points = ring, Color = colors[i] });
                    }
                    break;
                }

            case GizmoMode.Scale:
                {
                    Handle3D[] ids = [Handle3D.ScaleX, Handle3D.ScaleY, Handle3D.ScaleZ];
                    for (int i = 0; i < 3; i++)
                        shapes.Add(new HandleShape { Id = ids[i], Kind = ShapeKind.Axis, Points = [origin, origin + axes[i] * length], Color = colors[i], Box = true });

                    shapes.Add(new HandleShape { Id = Handle3D.ScaleAll, Kind = ShapeKind.Center, Points = [origin], Color = new NV(1f, 1f, 1f) });
                    break;
                }
        }

        return shapes;
    }

    /// <summary>Poignée sous la souris (distance écran minimale), ou None.</summary>
    static Handle3D HitTest(List<HandleShape> shapes, Camera cam, NV2 imageScreenPos, NV2 mouse)
    {
        var best = Handle3D.None;
        float bestScore = float.MaxValue;

        foreach (var shape in shapes)
        {
            var screen = new NV2[shape.Points.Length];
            bool visible = true;
            for (int i = 0; i < screen.Length; i++)
                visible &= ProjectToScreen(cam, shape.Points[i], imageScreenPos, out screen[i]);
            if (!visible) continue;

            float distance = float.MaxValue;
            float bias = 0f;

            switch (shape.Kind)
            {
                case ShapeKind.Axis:
                    distance = Gizmo3DMath.DistanceToSegment(mouse, screen[0], screen[1]);
                    break;

                case ShapeKind.Ring:
                    for (int i = 0; i + 1 < screen.Length; i++)
                        distance = MathF.Min(distance, Gizmo3DMath.DistanceToSegment(mouse, screen[i], screen[i + 1]));
                    break;

                case ShapeKind.Quad:
                    // À l'intérieur du carré : saisi, mais un axe tout proche garde la priorité
                    if (Gizmo3DMath.PointInQuad(mouse, screen[0], screen[1], screen[2], screen[3]))
                    {
                        distance = 0f;
                        bias = GizmoHitPixels * 0.6f;
                    }
                    break;

                case ShapeKind.Center:
                    // Dans le carré central (8 px), il l'emporte sur les axes qui partent tous de l'origine
                    if (NV2.Distance(mouse, screen[0]) <= 8f)
                    {
                        distance = 0f;
                        bias = -GizmoHitPixels;
                    }
                    break;
            }

            if (distance > GizmoHitPixels) continue;

            float score = distance + bias;
            if (score < bestScore)
            {
                bestScore = score;
                best = shape.Id;
            }
        }

        return best;
    }

    // ---------------------------------------------------------------
    // Dessin
    // ---------------------------------------------------------------

    static uint ToColor(NV color, float alpha = 1f) => ImGui.GetColorU32(new System.Numerics.Vector4(color.X, color.Y, color.Z, alpha));

    void DrawShapes(List<HandleShape> shapes, Camera cam, NV2 imageScreenPos)
    {
        var dl = ImGui.GetWindowDrawList();
        var highlight = new NV(1f, 0.9f, 0.2f);

        foreach (var shape in shapes)
        {
            bool lit = shape.Id == active3D || (active3D == Handle3D.None && shape.Id == hover3D);
            var color = lit ? highlight : shape.Color;
            uint line = ToColor(color, lit ? 1f : 0.95f);

            var screen = new NV2[shape.Points.Length];
            bool visible = true;
            for (int i = 0; i < screen.Length; i++)
                visible &= ProjectToScreen(cam, shape.Points[i], imageScreenPos, out screen[i]);
            if (!visible) continue;

            switch (shape.Kind)
            {
                case ShapeKind.Axis:
                    {
                        var direction = NV2.Normalize(screen[1] - screen[0]);
                        var perpendicular = new NV2(-direction.Y, direction.X);

                        if (shape.Arrow)
                        {
                            const float head = 12f;
                            dl.AddLine(screen[0], screen[1] - direction * head, line, 3f);
                            dl.AddTriangleFilled(screen[1], screen[1] - direction * head + perpendicular * (head * 0.4f),
                                screen[1] - direction * head - perpendicular * (head * 0.4f), line);
                        }
                        else
                        {
                            dl.AddLine(screen[0], screen[1], line, 3f);
                            if (shape.Box)
                                dl.AddRectFilled(screen[1] - new NV2(5f, 5f), screen[1] + new NV2(5f, 5f), line);
                        }
                        break;
                    }

                case ShapeKind.Ring:
                    for (int i = 0; i + 1 < screen.Length; i++)
                        dl.AddLine(screen[i], screen[i + 1], line, lit ? 3.5f : 2.5f);
                    break;

                case ShapeKind.Quad:
                    dl.AddQuadFilled(screen[0], screen[1], screen[2], screen[3], ToColor(color, lit ? 0.55f : 0.3f));
                    dl.AddQuad(screen[0], screen[1], screen[2], screen[3], line, 1.5f);
                    break;

                case ShapeKind.Center:
                    dl.AddRectFilled(screen[0] - new NV2(6f, 6f), screen[0] + new NV2(6f, 6f), ToColor(color, lit ? 0.9f : 0.7f));
                    break;
            }
        }
    }

    // ---------------------------------------------------------------
    // Glisser
    // ---------------------------------------------------------------

    static int AxisIndex(Handle3D id) => id switch
    {
        Handle3D.MoveX or Handle3D.RotateX or Handle3D.ScaleX => 0,
        Handle3D.MoveY or Handle3D.RotateY or Handle3D.ScaleY => 1,
        _ => 2
    };

    /// <summary>Normale du plan d'un carré de déplacement : l'axe qui n'est pas dans le plan.</summary>
    static int PlaneNormalIndex(Handle3D id) => id switch
    {
        Handle3D.MoveXY => 2,
        Handle3D.MoveXZ => 1,
        _ => 0
    };

    void BeginDrag3D(Handle3D id, Transform t, NV[] axes, float length, (NV Origin, NV Direction) ray, NV2 mouse, NV2 imageScreenPos)
    {
        active3D = id;
        dragOrigin = t.WorldPosition3.ToNumerics();
        dragStartWorldPosition = dragOrigin;
        dragStartWorldRotation = t.WorldRotation3;
        dragStartScale3 = t.LocalScale.ToNumerics();
        dragLength = length;

        var rayO = ray.Origin;
        var rayD = ray.Direction;

        switch (id)
        {
            case Handle3D.MoveX or Handle3D.MoveY or Handle3D.MoveZ or Handle3D.ScaleX or Handle3D.ScaleY or Handle3D.ScaleZ:
                dragAxis = axes[AxisIndex(id)];
                Gizmo3DMath.ClosestParamOnLine(rayO, rayD, dragOrigin, dragAxis, out dragParam0);
                break;

            case Handle3D.MoveXY or Handle3D.MoveXZ or Handle3D.MoveYZ:
                dragPlaneNormal = axes[PlaneNormalIndex(id)];
                Gizmo3DMath.RayPlane(rayO, rayD, dragOrigin, dragPlaneNormal, out dragStartHit);
                break;

            case Handle3D.RotateX or Handle3D.RotateY or Handle3D.RotateZ:
                dragAxis = axes[AxisIndex(id)];
                if (Gizmo3DMath.RayPlane(rayO, rayD, dragOrigin, dragAxis, out var hit))
                    dragAngle0 = Gizmo3DMath.AngleInPlane(hit - dragOrigin, dragAxis);
                break;

            case Handle3D.ScaleAll:
                if (ProjectToScreen(EditorCamera, dragOrigin, imageScreenPos, out var originScreen))
                    dragMouseDistance0 = NV2.Distance(mouse, originScreen);
                break;
        }
    }

    /// <summary>Applique une position monde à un Transform (converti dans le repère du parent).</summary>
    static void SetWorldPosition(Transform t, NV world)
    {
        if (t.Parent != null && Matrix4x4.Invert(t.Parent.transform.WorldMatrix, out var inverse))
            world = NV.Transform(world, inverse);

        t.LocalPosition = world.ToKore();
    }

    void UpdateDrag3D(Transform t, (NV Origin, NV Direction) ray, NV2 mouse, NV2 imageScreenPos)
    {
        var rayO = ray.Origin;
        var rayD = ray.Direction;

        switch (active3D)
        {
            case Handle3D.MoveX or Handle3D.MoveY or Handle3D.MoveZ:
                if (Gizmo3DMath.ClosestParamOnLine(rayO, rayD, dragOrigin, dragAxis, out float param))
                    SetWorldPosition(t, dragStartWorldPosition + dragAxis * (param - dragParam0));
                break;

            case Handle3D.MoveXY or Handle3D.MoveXZ or Handle3D.MoveYZ:
                if (Gizmo3DMath.RayPlane(rayO, rayD, dragOrigin, dragPlaneNormal, out var hit))
                    SetWorldPosition(t, dragStartWorldPosition + (hit - dragStartHit));
                break;

            case Handle3D.RotateX or Handle3D.RotateY or Handle3D.RotateZ:
                if (Gizmo3DMath.RayPlane(rayO, rayD, dragOrigin, dragAxis, out var ringHit))
                {
                    float delta = Gizmo3DMath.WrapAngle(Gizmo3DMath.AngleInPlane(ringHit - dragOrigin, dragAxis) - dragAngle0);
                    var world = Quaternion.Concatenate(dragStartWorldRotation, Quaternion.CreateFromAxisAngle(dragAxis, delta));

                    // Monde -> local : local * parent = monde, donc local = monde * parent^-1
                    t.LocalRotation = t.Parent == null
                        ? world
                        : Quaternion.Concatenate(world, Quaternion.Inverse(t.Parent.transform.WorldRotation3));
                }
                break;

            case Handle3D.ScaleX or Handle3D.ScaleY or Handle3D.ScaleZ:
                if (Gizmo3DMath.ClosestParamOnLine(rayO, rayD, dragOrigin, dragAxis, out float scaleParam))
                {
                    // Glisser d'une longueur de bras double l'échelle sur cet axe
                    float factor = 1f + (scaleParam - dragParam0) / dragLength;
                    int axis = AxisIndex(active3D);
                    var scale = dragStartScale3;
                    float value = (axis == 0 ? scale.X : axis == 1 ? scale.Y : scale.Z) * factor;
                    value = MathF.Max(0.001f, value);
                    if (axis == 0) scale.X = value; else if (axis == 1) scale.Y = value; else scale.Z = value;
                    t.LocalScale = scale.ToKore();
                }
                break;

            case Handle3D.ScaleAll:
                if (ProjectToScreen(EditorCamera, dragOrigin, imageScreenPos, out var originScreen))
                {
                    // Comme les axes : s'éloigner du centre de la longueur d'un bras (en pixels) double l'échelle, s'en approcher la réduit
                    float factor = 1f + (NV2.Distance(mouse, originScreen) - dragMouseDistance0) / GizmoArmPixels;
                    t.LocalScale = (dragStartScale3 * MathF.Max(0.001f, factor)).ToKore();
                }
                break;
        }
    }

    // ---------------------------------------------------------------
    // Boucle
    // ---------------------------------------------------------------

    /// <summary>Appelée à chaque image dans la vue 3D : survol, saisie, glisser, dessin des poignées, puis sélection au clic.</summary>
    void UpdateGizmo3D(NV2 imageScreenPos, ImGuiIOPtr io, bool overViewport)
    {
        var cam = EditorCamera;
        var selected = EditorSelection.Selected;
        var mouse = io.MousePos;
        bool cameraGesture = IsFlying || drag3D != Drag3D.None || io.KeyAlt || io.KeyCtrl;
        bool leftClick = overViewport && io.MouseClicked[0] && !cameraGesture;
        bool startedDrag = false;

        if (active3D != Handle3D.None && !io.MouseDown[0]) active3D = Handle3D.None;

        if (selected != null && selected.ActiveInHierarchy)
        {
            var t = selected.transform;
            var origin = t.WorldPosition3.ToNumerics();
            float length = GizmoLength(cam, origin);

            var mode = EditorSelection.ActiveGizmoMode;
            bool local = mode == GizmoMode.Scale || EditorSelection.ActiveGizmoSpace == GizmoSpace.Local;
            var axes = GizmoAxes(t, local);
            var shapes = BuildShapes(mode, origin, axes, length);

            var ray = ScreenRay(cam, mouse.X - imageScreenPos.X, mouse.Y - imageScreenPos.Y);

            if (active3D == Handle3D.None)
                hover3D = overViewport && !cameraGesture ? HitTest(shapes, cam, imageScreenPos, mouse) : Handle3D.None;

            if (leftClick && hover3D != Handle3D.None && ray != null)
            {
                var r = ray.Value;
                BeginDrag3D(hover3D, t, axes, length, (r.Origin.ToNumerics(), r.Direction.ToNumerics()), mouse, imageScreenPos);
                startedDrag = true;
            }

            if (active3D != Handle3D.None && ray != null)
            {
                var r = ray.Value;
                UpdateDrag3D(t, (r.Origin.ToNumerics(), r.Direction.ToNumerics()), mouse, imageScreenPos);
            }

            DrawShapes(shapes, cam, imageScreenPos);
        }
        else
        {
            hover3D = Handle3D.None;
            active3D = Handle3D.None;
        }

        // Clic dans le vide ou sur un autre objet : sélection (les gestes de caméra et les saisies de poignée n'en font pas)
        if (leftClick && !startedDrag && hover3D == Handle3D.None && active3D == Handle3D.None)
            TryPickObject3D(imageScreenPos, io.DisplaySize);
    }
}

/// <summary>Géométrie des gizmos 3D : rayons, plans, angles, distances écran. Pas de dépendance à ImGui ni au GPU.</summary>
public static class Gizmo3DMath
{
    /// <summary>
    /// Paramètre t du point de la droite (lineP + t * lineA, lineA unitaire) le plus proche du rayon (rayO + s * rayD, rayD unitaire).
    /// Sert à déplacer un objet le long d'un axe : la souris "attrape" le point de l'axe le plus proche de son rayon.
    /// Retourne false si le rayon est quasi parallèle à l'axe (déplacement indéterminé).
    /// </summary>
    public static bool ClosestParamOnLine(NV rayO, NV rayD, NV lineP, NV lineA, out float t)
    {
        var w0 = rayO - lineP;
        float b = NV.Dot(rayD, lineA);
        float d = NV.Dot(rayD, w0);
        float e = NV.Dot(lineA, w0);
        float denominator = 1f - b * b;

        if (denominator < 1e-5f)
        {
            t = 0f;
            return false;
        }

        float s = (b * e - d) / denominator;
        t = e + b * s;
        return true;
    }

    /// <summary>Intersection rayon - plan (point planePoint, normale planeNormal). false si parallèle ou derrière l'origine.</summary>
    public static bool RayPlane(NV rayO, NV rayD, NV planePoint, NV planeNormal, out NV hit)
    {
        float denominator = NV.Dot(rayD, planeNormal);
        hit = default;
        if (MathF.Abs(denominator) < 1e-6f) return false;

        float s = NV.Dot(planePoint - rayO, planeNormal) / denominator;
        if (s < 0f) return false;

        hit = rayO + rayD * s;
        return true;
    }

    /// <summary>Base orthonormée (e1, e2) du plan perpendiculaire à "axis", avec e2 = axis x e1 : un angle croissant tourne dans le sens du quaternion autour de +axis.</summary>
    public static (NV E1, NV E2) PlaneBasis(NV axis)
    {
        var helper = MathF.Abs(axis.Y) < 0.9f ? NV.UnitY : NV.UnitX;
        var e1 = NV.Normalize(NV.Cross(helper, axis));
        var e2 = NV.Cross(axis, e1);
        return (e1, e2);
    }

    /// <summary>Angle (radians) du vecteur v, projeté dans le plan perpendiculaire à "axis".</summary>
    public static float AngleInPlane(NV v, NV axis)
    {
        var (e1, e2) = PlaneBasis(axis);
        return MathF.Atan2(NV.Dot(v, e2), NV.Dot(v, e1));
    }

    /// <summary>Différence d'angles ramenée dans [-PI, PI] (franchit le saut +-PI sans à-coup).</summary>
    public static float WrapAngle(float angle)
    {
        while (angle > MathF.PI) angle -= 2f * MathF.PI;
        while (angle < -MathF.PI) angle += 2f * MathF.PI;
        return angle;
    }

    /// <summary>Distance (pixels) d'un point au segment [a, b].</summary>
    public static float DistanceToSegment(NV2 p, NV2 a, NV2 b)
    {
        var ab = b - a;
        float lengthSquared = ab.LengthSquared();
        if (lengthSquared < 1e-6f) return NV2.Distance(p, a);

        float t = Math.Clamp(NV2.Dot(p - a, ab) / lengthSquared, 0f, 1f);
        return NV2.Distance(p, a + ab * t);
    }

    /// <summary>Le point est-il dans le quadrilatère convexe (a, b, c, d) ? Indépendant du sens de parcours.</summary>
    public static bool PointInQuad(NV2 p, NV2 a, NV2 b, NV2 c, NV2 d)
    {
        static float Cross(NV2 o, NV2 u, NV2 v) => (u.X - o.X) * (v.Y - o.Y) - (u.Y - o.Y) * (v.X - o.X);

        float s1 = Cross(a, b, p), s2 = Cross(b, c, p), s3 = Cross(c, d, p), s4 = Cross(d, a, p);
        bool hasNegative = s1 < 0 || s2 < 0 || s3 < 0 || s4 < 0;
        bool hasPositive = s1 > 0 || s2 > 0 || s3 > 0 || s4 > 0;
        return !(hasNegative && hasPositive);
    }
}
