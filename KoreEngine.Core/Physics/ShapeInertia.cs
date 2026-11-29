namespace KoreEngine;

/// <summary>Moment d'inertie (autour du centre de la forme) d'un solide homogène de masse donnée.</summary>
public static class ShapeInertia
{
    public static float Compute(in WorldShape s, float mass)
    {
        switch (s.Type)
        {
            case ColliderShapeType.Box:
                {
                    float w = s.HalfExtents.X * 2f, h = s.HalfExtents.Y * 2f;
                    return mass * (w * w + h * h) / 12f;
                }
            case ColliderShapeType.Circle:
                return 0.5f * mass * s.Radius * s.Radius;
            default:
                {
                    float r = s.Radius;
                    float L = Vector2.Distance(s.SegA, s.SegB);
                    float areaRect = L * 2f * r;
                    float areaDisk = MathF.PI * r * r;
                    float mRect = mass * areaRect / (areaRect + areaDisk);
                    float mDisk = mass - mRect;
                    float iRect = mRect * (L * L + 4f * r * r) / 12f;
                    float d = 4f * r / (3f * MathF.PI);
                    float iDisk = mDisk * (0.5f * r * r + L * L * 0.25f + L * d);
                    return iRect + iDisk;
                }
        }
    }
}
