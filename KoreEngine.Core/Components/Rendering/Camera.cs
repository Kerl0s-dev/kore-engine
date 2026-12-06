using System.Drawing;

namespace KoreEngine;

public enum CameraProjection
{
    Orthographic = 0,
    Perspective = 1
}

public class Camera : Component
{
    /// <summary>Orthographique (2D, par défaut) ou perspective (3D).</summary>
    public CameraProjection Projection = CameraProjection.Orthographic;

    /// <summary>Champ de vision vertical en degrés (projection perspective).</summary>
    [Range(1f, 179f)] public float FieldOfView = 60f;

    /// <summary>Plans de découpe : distance minimale et maximale visibles, en unités monde (axe avant de la caméra).</summary>
    public float NearClip = 0.1f;
    public float FarClip = 1000f;

    /// <summary>Demi-hauteur visible en unités monde, comme l'Orthographic Size de Unity (5.4 = 1080 px à 100 px/unité).</summary>
    [Range(0.1f, 100f)] public float OrthographicSize = 5.4f;

    /// <summary>Layers d'objets visibles par cette caméra : le bit i correspond au layer i (-1 = tous).</summary>
    public int CullingMask = -1;

    float? explicitZoom;

    /// <summary>
    /// Échelle écran. Pour une caméra de jeu elle est DÉRIVÉE de OrthographicSize et de la hauteur de vue :
    /// la hauteur visible en unités reste la même quelle que soit la résolution, seule la largeur change.
    /// Les caméras d'outils (éditeur, UI) l'assignent directement : elle devient alors fixe.
    /// </summary>
    [HideInInspector]   // calculé : ne doit pas être sérialisé (sinon il se fixe au chargement de la scène)
    public float Zoom
    {
        get
        {
            if (explicitZoom.HasValue) return explicitZoom.Value;
            return ViewHeight > 0 && OrthographicSize > 0f
                ? ViewHeight / (2f * OrthographicSize * Renderer.PixelsPerUnit)
                : 1f;
        }
        set => explicitZoom = value;
    }

    /// <summary>Rotation d'une caméra sans GameObject (éditeur), en degrés : X = tangage, Y = lacet, Z = roulis.</summary>
    protected Vector3 _euler;

    public virtual float Rotation
    {
        get => gameObject != null ? gameObject.transform.WorldRotation : _euler.Z;
        set
        {
            if (gameObject != null) gameObject.transform.Rotation = value;
            else _euler.Z = value;
        }
    }

    [HideInInspector] public int ViewWidth;
    [HideInInspector] public int ViewHeight;

    public Color Color;

    /// <summary>Position d'une caméra sans GameObject (éditeur), en unités monde.</summary>
    protected Vector3 _position3;

    public virtual Vector2 Position
    {
        get => gameObject != null ? gameObject.transform.WorldPosition : new Vector2(_position3.X, _position3.Y);
        set
        {
            if (gameObject != null) gameObject.transform.Position = value;
            else { _position3.X = value.X; _position3.Y = value.Y; }
        }
    }

    // ---------------------------------------------------------------
    // 3D : position, orientation, matrices (repère main gauche, Y vers le haut, la caméra regarde vers +Z)
    // ---------------------------------------------------------------

    public virtual Vector3 Position3
    {
        get => gameObject != null ? gameObject.transform.WorldPosition3 : _position3;
        set
        {
            if (gameObject != null) gameObject.transform.LocalPosition = value;
            else _position3 = value;
        }
    }

    /// <summary>Angles d'Euler monde (degrés).</summary>
    public virtual Vector3 EulerAngles
    {
        get => gameObject != null ? gameObject.transform.WorldEulerAngles : _euler;
        set
        {
            if (gameObject != null) gameObject.transform.LocalEulerAngles = value;
            else _euler = value;
        }
    }

    public Quaternion Rotation3 => Math3D.EulerToQuaternion(EulerAngles);

    /// <summary>Demi-hauteur visible en unités monde (projection orthographique) : suit le Zoom des caméras d'outils.</summary>
    public float OrthographicHalfHeight =>
        ViewHeight > 0 && Zoom > 0f ? ViewHeight / (2f * Zoom * Renderer.PixelsPerUnit) : OrthographicSize;

    /// <summary>Monde -> caméra. Même résultat que WorldToScreen pour une caméra orthographique sans rotation.</summary>
    public Matrix4x4 ViewMatrix
    {
        get
        {
            var rotation = Rotation3;
            var position = Position3.ToNumerics();
            var forward = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ, rotation);
            var up = System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY, rotation);
            return Matrix4x4.CreateLookAtLeftHanded(position, position + forward, up);
        }
    }

    /// <summary>Caméra -> écran (profondeur 0..1).</summary>
    public Matrix4x4 ProjectionMatrix
    {
        get
        {
            float aspect = ViewHeight > 0 ? (float)ViewWidth / ViewHeight : 1f;

            if (Projection == CameraProjection.Perspective)
                return Matrix4x4.CreatePerspectiveFieldOfViewLeftHanded(
                    FieldOfView * Math3D.Deg2Rad, aspect, MathF.Max(NearClip, 0.001f), MathF.Max(FarClip, NearClip + 0.01f));

            // Orthographique : le plan proche est derrière la caméra pour que les objets à Z < 0 restent visibles
            float halfHeight = OrthographicHalfHeight;
            return Matrix4x4.CreateOrthographicLeftHanded(2f * halfHeight * aspect, 2f * halfHeight, -FarClip, FarClip);
        }
    }

    public Matrix4x4 ViewProjectionMatrix => ViewMatrix * ProjectionMatrix;

    static Camera? main;
    public static Camera Main
    {
        get => main!;
        internal set => main = value;
    }

    public Camera() : this(1920, 1080, Color.Black) { }
    public Camera(int viewWidth = 1920, int viewHeight = 1080, Color? backgroundColor = null)
    {
        ViewWidth = viewWidth;
        ViewHeight = viewHeight;
        Color = backgroundColor ?? Color.Black;
    }

    public Vector2 WorldToScreen(Vector2 worldPosMeters)
    {
        // 1. Convertit la distance en mètres par rapport à la caméra en pixels
        float deltaX = (worldPosMeters.X - Position.X) * Renderer.PixelsPerUnit;
        float deltaY = (Position.Y - worldPosMeters.Y) * Renderer.PixelsPerUnit; // Y inversé

        // 2. Applique la rotation de la caméra
        float rad = Rotation * MathF.PI / 180f;
        float cos = MathF.Cos(rad);
        float sin = MathF.Sin(rad);

        float rotatedX = deltaX * cos - deltaY * sin;
        float rotatedY = deltaX * sin + deltaY * cos;

        // 3. Applique le zoom et centre sur l'écran
        return new Vector2(
            rotatedX * Zoom + ViewWidth * 0.5f,
            rotatedY * Zoom + ViewHeight * 0.5f
        );
    }

    public Vector2 ScreenToWorld(Vector2 screenPosPixels)
    {
        // 1. Retire le centrage et annule le zoom
        float pixelOffsetX = (screenPosPixels.X - ViewWidth * 0.5f) / Zoom;
        float pixelOffsetY = (screenPosPixels.Y - ViewHeight * 0.5f) / Zoom;

        // 2. Annule la rotation de la caméra (matrice inverse)
        float rad = Rotation * MathF.PI / 180f;
        float cos = MathF.Cos(rad);
        float sin = MathF.Sin(rad);

        float worldPixelX = pixelOffsetX * cos + pixelOffsetY * sin;
        float worldPixelY = -pixelOffsetX * sin + pixelOffsetY * cos;

        // 3. Convertit les pixels en mètres et ajoute la position de la caméra
        float worldX = Position.X + (worldPixelX / Renderer.PixelsPerUnit);
        float worldY = Position.Y - (worldPixelY / Renderer.PixelsPerUnit);

        return new Vector2(worldX, worldY);
    }

    public RectangleF BoundsMeters
    {
        get
        {
            if (MathF.Abs(Rotation) < 0.0001f)
            {
                return new RectangleF(
                    Position.X - (ViewWidth * 0.5f / Zoom) / Renderer.PixelsPerUnit,
                    Position.Y - (ViewHeight * 0.5f / Zoom) / Renderer.PixelsPerUnit,
                    (ViewWidth / Zoom) / Renderer.PixelsPerUnit,
                    (ViewHeight / Zoom) / Renderer.PixelsPerUnit
                );
            }

            // Si la caméra est pivotée, projette les 4 coins
            Vector2 tl = ScreenToWorld(new Vector2(0, 0));
            Vector2 tr = ScreenToWorld(new Vector2(ViewWidth, 0));
            Vector2 bl = ScreenToWorld(new Vector2(0, ViewHeight));
            Vector2 br = ScreenToWorld(new Vector2(ViewWidth, ViewHeight));

            float minX = MathF.Min(MathF.Min(tl.X, tr.X), MathF.Min(bl.X, br.X));
            float maxX = MathF.Max(MathF.Max(tl.X, tr.X), MathF.Max(bl.X, br.X));
            float minY = MathF.Min(MathF.Min(tl.Y, tr.Y), MathF.Min(bl.Y, br.Y));
            float maxY = MathF.Max(MathF.Max(tl.Y, tr.Y), MathF.Max(bl.Y, br.Y));

            return new RectangleF(minX, minY, maxX - minX, maxY - minY);
        }
    }
}