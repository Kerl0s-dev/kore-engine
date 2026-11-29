using ImGuiNET;
using KoreEngine.UI;

namespace KoreEngine;

partial class ScenePanel
{
    static float Dot(Vector2 a, Vector2 b) => a.X * b.X + a.Y * b.Y;

    static float AngleTo(Vector2 from, Vector2 to)
        => MathF.Atan2(to.Y - from.Y, to.X - from.X) * 180f / MathF.PI;

    static bool IsNear(System.Numerics.Vector2 a, System.Numerics.Vector2 b, float threshold)
        => (a - b).Length() <= threshold;

    static void DrawSquare(ImDrawListPtr dl, System.Numerics.Vector2 center, float size, uint color)
    {
        float h = size * 0.5f;
        dl.AddRectFilled(
            new System.Numerics.Vector2(center.X - h, center.Y - h),
            new System.Numerics.Vector2(center.X + h, center.Y + h),
            color);
    }

    Vector2 GetAxisDir(GameObject obj, bool xAxis)
    {
        if (EditorSelection.ActiveGizmoSpace == GizmoSpace.World)
            return xAxis ? new Vector2(1, 0) : new Vector2(0, 1);

        float rad = obj.transform.WorldRotation * MathF.PI / 180f;
        float cos = MathF.Cos(rad), sin = MathF.Sin(rad);
        return xAxis ? new Vector2(cos, sin) : new Vector2(-sin, cos);
    }

    void StartDrag(DragMode mode, GameObject obj, ImGuiIOPtr io, System.Numerics.Vector2 imageScreenPos)
    {
        activeDrag = mode;
        dragStartWorldMouse = AbsScreenToWorld(io.MousePos, imageScreenPos);
        dragStartPosition = obj.transform.Position;
        dragStartScale = obj.transform.Scale;
        dragStartRotationValue = obj.transform.Rotation;
        dragStartMouseAngle = AngleTo(obj.transform.WorldPosition, dragStartWorldMouse);
    }

    void DrawGizmo(System.Numerics.Vector2 imageScreenPos, ImGuiIOPtr io, bool overViewport)
    {
        var obj = EditorSelection.Selected;
        if (obj == null)
        {
            activeDrag = DragMode.None;
            return;
        }

        if (obj.transform is RectTransform) { activeDrag = DragMode.None; return; }

        var dl = ImGui.GetWindowDrawList();
        Vector2 originWorld = obj.transform.WorldPosition;
        System.Numerics.Vector2 originScreen = WorldToAbsScreen(originWorld, imageScreenPos);

        switch (EditorSelection.ActiveGizmoMode)
        {
            case GizmoMode.Move:
                DrawMoveGizmo(obj, dl, originWorld, originScreen, imageScreenPos, io, overViewport);
                break;
            case GizmoMode.Scale:
                DrawScaleGizmo(obj, dl, originWorld, originScreen, imageScreenPos, io, overViewport);
                break;
            case GizmoMode.Rotate:
                DrawRotateGizmo(obj, dl, originScreen, imageScreenPos, io, overViewport);
                break;
        }

        if (activeDrag != DragMode.None && !io.MouseDown[0])
            activeDrag = DragMode.None;
    }

    // ---------------------------------------------------------------
    // Gizmos de transform (Style Moderne Unity/Unreal)
    // ---------------------------------------------------------------

    void DrawMoveGizmo(GameObject obj, ImDrawListPtr dl, Vector2 originWorld,
        System.Numerics.Vector2 originScreen, System.Numerics.Vector2 imageScreenPos,
        ImGuiIOPtr io, bool overViewport)
    {
        bool isDraggingX = activeDrag == DragMode.MoveX;
        bool isDraggingY = activeDrag == DragMode.MoveY;
        bool isDraggingFree = activeDrag == DragMode.MoveFree;

        uint colorX = isDraggingX ? ImGui.GetColorU32(new System.Numerics.Vector4(1f, 0.9f, 0.2f, 1f)) : ImGui.GetColorU32(new System.Numerics.Vector4(0.95f, 0.25f, 0.25f, 1f));
        uint colorY = isDraggingY ? ImGui.GetColorU32(new System.Numerics.Vector4(1f, 0.9f, 0.2f, 1f)) : ImGui.GetColorU32(new System.Numerics.Vector4(0.35f, 0.85f, 0.35f, 1f));
        uint colorCenter = isDraggingFree ? ImGui.GetColorU32(new System.Numerics.Vector4(1f, 0.9f, 0.2f, 1f)) : ImGui.GetColorU32(new System.Numerics.Vector4(1f, 1f, 1f, 0.9f));

        // Directions des axes converties à l'écran
        Vector2 xDirWorld = GetAxisDir(obj, true);
        Vector2 yDirWorld = GetAxisDir(obj, false);

        var xTipScreenTarget = WorldToAbsScreen(new Vector2(originWorld.X + xDirWorld.X, originWorld.Y + xDirWorld.Y), imageScreenPos);
        var yTipScreenTarget = WorldToAbsScreen(new Vector2(originWorld.X + yDirWorld.X, originWorld.Y + yDirWorld.Y), imageScreenPos);

        System.Numerics.Vector2 xScreenDir = System.Numerics.Vector2.Normalize(xTipScreenTarget - originScreen);
        System.Numerics.Vector2 yScreenDir = System.Numerics.Vector2.Normalize(yTipScreenTarget - originScreen);

        System.Numerics.Vector2 xTipScreen = originScreen + xScreenDir * ArmLength;
        System.Numerics.Vector2 yTipScreen = originScreen + yScreenDir * ArmLength;

        System.Numerics.Vector2 xPerp = new System.Numerics.Vector2(-xScreenDir.Y, xScreenDir.X);
        System.Numerics.Vector2 yPerp = new System.Numerics.Vector2(-yScreenDir.Y, yScreenDir.X);

        float arrowSize = 12f;
        // Lignes et triangles basés sur les pixels écran
        dl.AddLine(originScreen, xTipScreen - xScreenDir * arrowSize, colorX, 2.5f);
        dl.AddLine(originScreen, yTipScreen - yScreenDir * arrowSize, colorY, 2.5f);

        dl.AddTriangleFilled(xTipScreen, xTipScreen - xScreenDir * arrowSize + xPerp * (arrowSize * 0.4f), xTipScreen - xScreenDir * arrowSize - xPerp * (arrowSize * 0.4f), colorX);
        dl.AddTriangleFilled(yTipScreen, yTipScreen - yScreenDir * arrowSize + yPerp * (arrowSize * 0.4f), yTipScreen - yScreenDir * arrowSize - yPerp * (arrowSize * 0.4f), colorY);

        // Carré central
        float quadSize = 10f;
        System.Numerics.Vector2 q1 = originScreen + xScreenDir * quadSize;
        System.Numerics.Vector2 q2 = originScreen + xScreenDir * quadSize + yScreenDir * quadSize;
        System.Numerics.Vector2 q3 = originScreen + yScreenDir * quadSize;

        uint quadFill = isDraggingFree ? ImGui.GetColorU32(new System.Numerics.Vector4(1f, 0.9f, 0.2f, 0.5f)) : ImGui.GetColorU32(new System.Numerics.Vector4(1f, 1f, 1f, 0.2f));
        dl.AddQuadFilled(originScreen, q1, q2, q3, quadFill);
        dl.AddQuad(originScreen, q1, q2, q3, colorCenter, 1.5f);

        // Interactions et Drag (reste basé sur le déplacement monde via delta souris)
        if (overViewport && activeDrag == DragMode.None && io.MouseClicked[0])
        {
            if (IsNear(io.MousePos, xTipScreen, HandleSize + HitPadding)) StartDrag(DragMode.MoveX, obj, io, imageScreenPos);
            else if (IsNear(io.MousePos, yTipScreen, HandleSize + HitPadding)) StartDrag(DragMode.MoveY, obj, io, imageScreenPos);
            else if (IsNear(io.MousePos, originScreen + (q2 - originScreen) * 0.5f, quadSize + HitPadding)) StartDrag(DragMode.MoveFree, obj, io, imageScreenPos);
        }

        if (activeDrag is DragMode.MoveX or DragMode.MoveY or DragMode.MoveFree)
        {
            Vector2 mouseWorldNow = AbsScreenToWorld(io.MousePos, imageScreenPos);
            Vector2 delta = new Vector2(mouseWorldNow.X - dragStartWorldMouse.X, mouseWorldNow.Y - dragStartWorldMouse.Y);

            Vector2 worldDelta = activeDrag switch
            {
                DragMode.MoveX => new Vector2(xDirWorld.X * Dot(delta, xDirWorld), xDirWorld.Y * Dot(delta, xDirWorld)),
                DragMode.MoveY => new Vector2(yDirWorld.X * Dot(delta, yDirWorld), yDirWorld.Y * Dot(delta, yDirWorld)),
                _ => delta
            };

            obj.transform.Position = new Vector2(
                dragStartPosition.X + worldDelta.X,
                dragStartPosition.Y + worldDelta.Y);
        }
    }

    void DrawScaleGizmo(GameObject obj, ImDrawListPtr dl, Vector2 originWorld,
    System.Numerics.Vector2 originScreen, System.Numerics.Vector2 imageScreenPos,
    ImGuiIOPtr io, bool overViewport)
    {
        bool isDraggingX = activeDrag == DragMode.ScaleX;
        bool isDraggingY = activeDrag == DragMode.ScaleY;
        bool isDraggingFree = activeDrag == DragMode.ScaleFree;

        uint colorX = isDraggingX ? ImGui.GetColorU32(new System.Numerics.Vector4(1f, 0.9f, 0.2f, 1f)) : ImGui.GetColorU32(new System.Numerics.Vector4(0.95f, 0.25f, 0.25f, 1f));
        uint colorY = isDraggingY ? ImGui.GetColorU32(new System.Numerics.Vector4(1f, 0.9f, 0.2f, 1f)) : ImGui.GetColorU32(new System.Numerics.Vector4(0.35f, 0.85f, 0.35f, 1f));
        uint colorCenter = isDraggingFree ? ImGui.GetColorU32(new System.Numerics.Vector4(1f, 0.9f, 0.2f, 1f)) : ImGui.GetColorU32(new System.Numerics.Vector4(1f, 1f, 1f, 0.9f));

        // Directions des axes converties à l'écran
        Vector2 xDirWorld = GetAxisDir(obj, true);
        Vector2 yDirWorld = GetAxisDir(obj, false);

        var xTipScreenTarget = WorldToAbsScreen(new Vector2(originWorld.X + xDirWorld.X, originWorld.Y + xDirWorld.Y), imageScreenPos);
        var yTipScreenTarget = WorldToAbsScreen(new Vector2(originWorld.X + yDirWorld.X, originWorld.Y + yDirWorld.Y), imageScreenPos);

        System.Numerics.Vector2 xScreenDir = System.Numerics.Vector2.Normalize(xTipScreenTarget - originScreen);
        System.Numerics.Vector2 yScreenDir = System.Numerics.Vector2.Normalize(yTipScreenTarget - originScreen);

        System.Numerics.Vector2 xTipScreen = originScreen + xScreenDir * ArmLength;
        System.Numerics.Vector2 yTipScreen = originScreen + yScreenDir * ArmLength;

        float boxSize = 8f;

        // Lignes des axes
        dl.AddLine(originScreen, xTipScreen + xScreenDir * boxSize, colorX, 2.5f);
        dl.AddLine(originScreen, yTipScreen + yScreenDir * boxSize, colorY, 2.5f);

        // Formes au bout des axes (Carrés pour le Scale, ou Triangles si vous préférez)
        DrawSquare(dl, xTipScreen, boxSize, colorX);
        DrawSquare(dl, yTipScreen, boxSize, colorY);

        // Carré central
        float quadSize = 10f;
        System.Numerics.Vector2 q1 = originScreen + xScreenDir * quadSize;
        System.Numerics.Vector2 q2 = originScreen + xScreenDir * quadSize + yScreenDir * quadSize;
        System.Numerics.Vector2 q3 = originScreen + yScreenDir * quadSize;

        uint quadFill = isDraggingFree ? ImGui.GetColorU32(new System.Numerics.Vector4(1f, 0.9f, 0.2f, 0.5f)) : ImGui.GetColorU32(new System.Numerics.Vector4(1f, 1f, 1f, 0.2f));
        dl.AddQuadFilled(originScreen, q1, q2, q3, quadFill);
        dl.AddQuad(originScreen, q1, q2, q3, colorCenter, 1.5f);

        // Interactions et Drag
        if (overViewport && activeDrag == DragMode.None && io.MouseClicked[0])
        {
            if (IsNear(io.MousePos, xTipScreen, HandleSize + HitPadding)) StartDrag(DragMode.ScaleX, obj, io, imageScreenPos);
            else if (IsNear(io.MousePos, yTipScreen, HandleSize + HitPadding)) StartDrag(DragMode.ScaleY, obj, io, imageScreenPos);
            else if (IsNear(io.MousePos, originScreen + (q2 - originScreen) * 0.5f, quadSize + HitPadding)) StartDrag(DragMode.ScaleFree, obj, io, imageScreenPos);
        }

        if (activeDrag is DragMode.ScaleX or DragMode.ScaleY or DragMode.ScaleFree)
        {
            Vector2 mouseWorldNow = AbsScreenToWorld(io.MousePos, imageScreenPos);
            Vector2 delta = new Vector2(mouseWorldNow.X - dragStartWorldMouse.X, mouseWorldNow.Y - dragStartWorldMouse.Y);

            // Projection du delta souris sur les axes locaux (exactement comme le MoveGizmo)
            float armWorld = ArmLength / (EditorCamera.Zoom * Renderer.PixelsPerUnit);   // longueur du bras, en mètres
            float dx = Dot(delta, xDirWorld) / armWorld;
            float dy = Dot(delta, yDirWorld) / armWorld;

            Vector2 newScale = dragStartScale;

            if (activeDrag == DragMode.ScaleX)
            {
                // Modifie uniquement X
                newScale = new Vector2(MathF.Max(0.01f, dragStartScale.X + dx), dragStartScale.Y);
            }
            else if (activeDrag == DragMode.ScaleY)
            {
                // Modifie uniquement Y
                newScale = new Vector2(dragStartScale.X, MathF.Max(0.01f, dragStartScale.Y + dy));
            }
            else if (activeDrag == DragMode.ScaleFree)
            {
                // Échelle proportionnelle globale (uniforme)
                float uniform = MathF.Max(0.01f, dragStartScale.X + dx);
                float ratio = dragStartScale.X > 0.0001f ? dragStartScale.Y / dragStartScale.X : 1f;
                newScale = new Vector2(uniform, uniform * ratio);
            }

            obj.transform.Scale = newScale;
        }
    }

    void DrawRotateGizmo(GameObject obj, ImDrawListPtr dl,
    System.Numerics.Vector2 originScreen, System.Numerics.Vector2 imageScreenPos,
    ImGuiIOPtr io, bool overViewport)
    {
        bool isDragging = activeDrag == DragMode.Rotate;

        uint ringColor = isDragging
            ? ImGui.GetColorU32(new System.Numerics.Vector4(1f, 0.9f, 0.2f, 1f))
            : ImGui.GetColorU32(new System.Numerics.Vector4(0.2f, 0.6f, 1f, 0.9f));

        // Utilisation directe de ArmLength en pixels écran pour garantir un cercle stable
        float radiusScreen = ArmLength;

        // 1. Anneau principal
        dl.AddCircle(originScreen, radiusScreen, ringColor, 64, 2f);

        // 2. Petit repère au centre
        dl.AddCircleFilled(originScreen, 3f, ringColor);

        if (overViewport && activeDrag == DragMode.None && io.MouseClicked[0])
        {
            float distToCenter = (io.MousePos - originScreen).Length();
            if (MathF.Abs(distToCenter - radiusScreen) <= HitPadding * 2f)
                StartDrag(DragMode.Rotate, obj, io, imageScreenPos);
        }

        if (activeDrag == DragMode.Rotate)
        {
            Vector2 mouseWorldNow = AbsScreenToWorld(io.MousePos, imageScreenPos);
            float angleNow = AngleTo(obj.transform.WorldPosition, mouseWorldNow);
            float deltaAngle = angleNow - dragStartMouseAngle;
            obj.transform.Rotation = dragStartRotationValue + deltaAngle;

            // Visualisation de l'angle sur le cercle
            System.Numerics.Vector2 mouseDir = io.MousePos - originScreen;
            if (mouseDir.LengthSquared() > 0.001f)
            {
                mouseDir = System.Numerics.Vector2.Normalize(mouseDir);
            }
            System.Numerics.Vector2 snappedMouseScreen = originScreen + mouseDir * radiusScreen;

            dl.AddLine(originScreen, snappedMouseScreen, ringColor, 2f);
        }
    }
}
