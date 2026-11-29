namespace KoreEngine;

public enum ColliderShapeType
{
    Box,
    Circle,
    Capsule
}

/// <summary>
/// Forme d'un collider dans l'espace monde (mètres, Y vers le haut).
/// Box = rectangle orienté (OBB). Circle/Capsule = segment [SegA, SegB] épaissi de Radius
/// (un cercle est une capsule dont le segment est réduit à un point).
/// </summary>
public struct WorldShape
{
    public ColliderShapeType Type;
    public Vector2 Center;
    public Vector2 AxisX, AxisY;   // axes locaux exprimés en monde (unitaires, anti-horaire)
    public Vector2 HalfExtents;    // Box uniquement
    public Vector2 SegA, SegB;     // Circle / Capsule
    public float Radius;           // Circle / Capsule (0 pour Box)

    /// <summary>Vrai pour une Box dont les axes sont alignés sur le monde (rotation multiple de 90°).</summary>
    public bool IsAxisAlignedBox => Type == ColliderShapeType.Box && MathF.Abs(AxisX.X * AxisX.Y) < 1e-5f;

    /// <summary>AABB englobant (broadphase, CheckGrounded, sélection dans l'éditeur).</summary>
    public Rectangle Bounds
    {
        get
        {
            if (Type == ColliderShapeType.Box)
            {
                float ex = MathF.Abs(AxisX.X) * HalfExtents.X + MathF.Abs(AxisY.X) * HalfExtents.Y;
                float ey = MathF.Abs(AxisX.Y) * HalfExtents.X + MathF.Abs(AxisY.Y) * HalfExtents.Y;
                return new Rectangle(Center.X - ex, Center.Y - ey, ex * 2f, ey * 2f);
            }

            float minX = MathF.Min(SegA.X, SegB.X) - Radius;
            float maxX = MathF.Max(SegA.X, SegB.X) + Radius;
            float minY = MathF.Min(SegA.Y, SegB.Y) - Radius;
            float maxY = MathF.Max(SegA.Y, SegB.Y) + Radius;
            return new Rectangle(minX, minY, maxX - minX, maxY - minY);
        }
    }

    internal Core GetCore()
    {
        var c = new Core();
        if (Type == ColliderShapeType.Box)
        {
            Vector2 ex = AxisX * HalfExtents.X;
            Vector2 ey = AxisY * HalfExtents.Y;
            c.Count = 4;                       // sens anti-horaire
            c.V0 = Center - ex - ey;
            c.V1 = Center + ex - ey;
            c.V2 = Center + ex + ey;
            c.V3 = Center - ex + ey;
        }
        else if (SegA == SegB)
        {
            c.Count = 1;
            c.V0 = SegA;
        }
        else
        {
            c.Count = 2;
            c.V0 = SegA;
            c.V1 = SegB;
        }
        return c;
    }
}
