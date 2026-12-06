using System.Numerics;

namespace KoreEngine;

/// <summary>
/// Caméra de l'éditeur, indépendante de la caméra de jeu : jamais attachée à un GameObject.
///
/// Deux modes :
///  - 2D (par défaut) : orthographique, vue de face (regarde +Z). Pan et zoom comme avant, pilotés par ScenePanel.
///  - 3D : perspective, qui tourne autour d'un pivot (orbite) ou se déplace librement (vol).
///    L'état est (Pivot, Yaw, Pitch, Distance) : la caméra est placée à Distance derrière le pivot.
/// </summary>
public class EditorCamera : Camera
{
    public bool Is3D { get; private set; }

    /// <summary>Point regardé et centre de l'orbite (monde).</summary>
    public Vector3 Pivot;

    /// <summary>Lacet en degrés (rotation autour de Y).</summary>
    public float Yaw;

    /// <summary>Tangage en degrés : positif = regarde vers le bas (convention Unity).</summary>
    public float Pitch;

    /// <summary>Distance caméra - pivot.</summary>
    public float Distance = 8f;

    public const float PitchLimit = 89f;
    const float MinDistance = 0.05f;
    const float MaxDistance = 5000f;

    public EditorCamera(int viewWidth, int viewHeight) : base(viewWidth, viewHeight)
    {
        FieldOfView = 60f;
        NearClip = 0.05f;
        FarClip = 2000f;
    }

    Quaternion Orientation => Math3D.EulerToQuaternion(new Vector3(Pitch, Yaw, 0f));

    public Vector3 Forward => System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ, Orientation).ToKore();
    public Vector3 Right => System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitX, Orientation).ToKore();
    public Vector3 Up => System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY, Orientation).ToKore();

    float TanHalfFov => MathF.Tan(FieldOfView * 0.5f * Math3D.Deg2Rad);

    public void Reset()
    {
        if (Is3D)
        {
            Pivot = Vector3.Zero;
            Yaw = 0f;
            Pitch = 20f;
            Distance = 8f;
            ApplyOrbit();
        }
        else
        {
            Position = Vector2.Zero;
            Zoom = 1f;
        }
    }

    /// <summary>
    /// Bascule 2D / 3D en gardant le même cadrage : la vue 3D de départ regarde de face, à la distance où la
    /// perspective montre la même hauteur que la vue orthographique ; le retour 2D fait l'inverse.
    /// </summary>
    public void SetMode3D(bool enable)
    {
        if (enable == Is3D) return;

        if (enable)
        {
            float halfHeight = ViewHeight > 0 && Zoom > 0f ? ViewHeight / (2f * Zoom * Renderer.PixelsPerUnit) : OrthographicSize;

            Pivot = new Vector3(Position.X, Position.Y, 0f);
            Distance = Math.Clamp(halfHeight / TanHalfFov, 0.5f, MaxDistance);
            Yaw = 0f;
            Pitch = 0f;
            Projection = CameraProjection.Perspective;
            Is3D = true;
            ApplyOrbit();
        }
        else
        {
            float halfHeight = Distance * TanHalfFov;

            Projection = CameraProjection.Orthographic;
            Is3D = false;
            EulerAngles = Vector3.Zero;
            Position3 = new Vector3(Pivot.X, Pivot.Y, 0f);
            if (ViewHeight > 0 && halfHeight > 0f)
                Zoom = Math.Clamp(ViewHeight / (2f * halfHeight * Renderer.PixelsPerUnit), 0.05f, 20f);
        }
    }

    /// <summary>Place la caméra à partir de (Pivot, Yaw, Pitch, Distance).</summary>
    public void ApplyOrbit()
    {
        Pitch = Math.Clamp(Pitch, -PitchLimit, PitchLimit);
        Distance = Math.Clamp(Distance, MinDistance, MaxDistance);

        EulerAngles = new Vector3(Pitch, Yaw, 0f);
        Position3 = Pivot - Forward * Distance;
    }

    /// <summary>Orbite autour du pivot (Alt + clic gauche) : déplacement de souris en pixels.</summary>
    public void Orbit(float deltaX, float deltaY)
    {
        Yaw += deltaX * 0.25f;
        Pitch += deltaY * 0.25f;
        ApplyOrbit();
    }

    /// <summary>Regard libre (clic droit) : la caméra tourne sur place, le pivot suit.</summary>
    public void Look(float deltaX, float deltaY)
    {
        var position = Position3;
        Yaw += deltaX * 0.15f;
        Pitch = Math.Clamp(Pitch + deltaY * 0.15f, -PitchLimit, PitchLimit);
        Pivot = position + Forward * Distance;
        ApplyOrbit();
    }

    /// <summary>Translation dans le plan de l'écran (clic molette) : le point sous la souris suit le curseur.</summary>
    public void Pan(float deltaX, float deltaY)
    {
        if (ViewHeight <= 0) return;

        float unitsPerPixel = 2f * Distance * TanHalfFov / ViewHeight;
        Pivot += Right * (-deltaX * unitsPerPixel) + Up * (deltaY * unitsPerPixel);
        ApplyOrbit();
    }

    /// <summary>Rapproche ou éloigne la caméra du pivot (molette) : une exponentielle, pour un zoom régulier à toute échelle.</summary>
    public void Dolly(float wheel)
    {
        Distance *= MathF.Pow(0.9f, wheel);
        ApplyOrbit();
    }

    /// <summary>Déplacement en vol : droite / haut (axe Y du monde) / avant, en unités monde.</summary>
    public void Fly(float right, float up, float forward)
    {
        var position = Position3 + Right * right + Vector3.Up * up + Forward * forward;
        Pivot = position + Forward * Distance;
        ApplyOrbit();
    }

    /// <summary>Cadre un objet : le pivot se place dessus, à la distance où sa sphère englobante remplit environ la vue.</summary>
    public void Focus(Vector3 target, float radius)
    {
        Pivot = target;
        Distance = Math.Max(1f, radius / MathF.Sin(FieldOfView * 0.5f * Math3D.Deg2Rad) * 1.2f);
        ApplyOrbit();
    }
}