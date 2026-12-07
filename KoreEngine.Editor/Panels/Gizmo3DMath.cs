using NV = System.Numerics.Vector3;
using NV2 = System.Numerics.Vector2;

namespace KoreEngine;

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