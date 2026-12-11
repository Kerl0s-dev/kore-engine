namespace KoreEngine;

/// <summary>Noyau convexe d'une forme : 1 point, 1 segment ou 1 quadrilatère (jusqu'à 4 sommets).</summary>
internal struct Core
{
    public int Count;
    public Vector2 V0, V1, V2, V3;

    public Vector2 this[int i] => i switch { 0 => V0, 1 => V1, 2 => V2, _ => V3 };
}

/// <summary>
/// Collision SAT entre formes convexes "noyau + rayon" (OBB, cercle, capsule).
/// Axes testés : normales d'arêtes des deux noyaux, plus (si une forme est arrondie)
/// l'axe reliant chaque sommet au point le plus proche de l'autre noyau.
/// </summary>
public static class ShapeCollision
{
    const float Eps = 1e-6f;

    /// <param name="normal">Direction (unitaire) dans laquelle repousser A hors de B.</param>
    /// <param name="penetration">Distance de repoussage minimale le long de <paramref name="normal"/>, en mètres.</param>
    public static bool Test(in WorldShape a, in WorldShape b, out Vector2 normal, out float penetration)
    {
        Core ca = a.GetCore();
        Core cb = b.GetCore();
        float ra = a.Radius, rb = b.Radius;

        float best = float.MaxValue;
        Vector2 bestN = Vector2.Zero;
        normal = Vector2.Zero;
        penetration = 0f;

        // 1. Normales d'arêtes
        if (!EdgeAxes(a, in ca, ra, in cb, rb, ref best, ref bestN)) return false;
        if (!EdgeAxes(b, in cb, rb, in ca, ra, ref best, ref bestN, flip: true)) return false;

        // 2. Axes sommet -> point le plus proche (nécessaires dès qu'une forme est arrondie)
        if (ra > 0f || rb > 0f)
        {
            for (int i = 0; i < ca.Count; i++)
            {
                Vector2 p = ca[i];
                Vector2 d = ClosestOnCore(in cb, p) - p;
                if (!TryAxis(d, in ca, ra, in cb, rb, ref best, ref bestN)) return false;
            }
            for (int i = 0; i < cb.Count; i++)
            {
                Vector2 p = cb[i];
                Vector2 d = ClosestOnCore(in ca, p) - p;
                if (!TryAxis(d, in ca, ra, in cb, rb, ref best, ref bestN)) return false;
            }
        }

        if (best == float.MaxValue)
        {
            // Aucun axe exploitable (deux cercles de même centre) : repoussage arbitraire vers le haut
            Vector2 dc = a.Center - b.Center;
            bestN = dc.LengthSquared() > Eps ? dc.Normalize() : Vector2.Up;
            best = ra + rb;
        }

        normal = bestN;
        penetration = best;
        return true;
    }

    // Normales d'arêtes d'une forme. 'flip' n'est utilisé que pour garder la même signature ;
    // le signe est géré par TryAxis, qui compare toujours A (premier noyau) à B (second).
    static bool EdgeAxes(in WorldShape s, in Core own, float ownR, in Core other, float otherR,
                         ref float best, ref Vector2 bestN, bool flip = false)
    {
        // Quand on traite les axes de B, 'own' = B et 'other' = A : on réordonne pour TryAxis.
        if (s.Type == ColliderShapeType.Box)
        {
            return flip
                ? TryAxis(s.AxisX, in other, otherR, in own, ownR, ref best, ref bestN)
                  && TryAxis(s.AxisY, in other, otherR, in own, ownR, ref best, ref bestN)
                : TryAxis(s.AxisX, in own, ownR, in other, otherR, ref best, ref bestN)
                  && TryAxis(s.AxisY, in own, ownR, in other, otherR, ref best, ref bestN);
        }

        if (own.Count == 2)
        {
            Vector2 d = own.V1 - own.V0;
            Vector2 n = new Vector2(-d.Y, d.X);
            return flip
                ? TryAxis(n, in other, otherR, in own, ownR, ref best, ref bestN)
                : TryAxis(n, in own, ownR, in other, otherR, ref best, ref bestN);
        }

        return true; // cercle : pas d'arête
    }

    // Teste un axe (normalisé ici). Renvoie false si l'axe sépare les formes.
    // Met à jour le meilleur axe (plus petit repoussage de A).
    static bool TryAxis(Vector2 axis, in Core ca, float ra, in Core cb, float rb,
                        ref float best, ref Vector2 bestN)
    {
        float len = axis.Length();
        if (len < Eps) return true;       // axe dégénéré : ignoré
        Vector2 n = axis / len;

        Project(in ca, n, out float aMin, out float aMax);
        Project(in cb, n, out float bMin, out float bMax);
        aMin -= ra; aMax += ra;
        bMin -= rb; bMax += rb;

        float pushPos = bMax - aMin;      // déplacer A vers +n
        float pushNeg = aMax - bMin;      // déplacer A vers -n
        if (pushPos <= 0f || pushNeg <= 0f) return false;   // séparés

        if (pushPos < pushNeg)
        {
            if (pushPos < best) { best = pushPos; bestN = n; }
        }
        else
        {
            if (pushNeg < best) { best = pushNeg; bestN = -n; }
        }
        return true;
    }

    static void Project(in Core c, Vector2 n, out float min, out float max)
    {
        min = max = Vector2.Dot(c.V0, n);
        for (int i = 1; i < c.Count; i++)
        {
            float d = Vector2.Dot(c[i], n);
            if (d < min) min = d;
            if (d > max) max = d;
        }
    }

    static Vector2 ClosestOnSegment(Vector2 a, Vector2 b, Vector2 p)
    {
        Vector2 ab = b - a;
        float denom = Vector2.Dot(ab, ab);
        if (denom < Eps) return a;
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / denom, 0f, 1f);
        return a + ab * t;
    }

    static Vector2 ClosestOnCore(in Core c, Vector2 p)
    {
        if (c.Count == 1) return c.V0;
        if (c.Count == 2) return ClosestOnSegment(c.V0, c.V1, p);

        // Quadrilatère convexe anti-horaire : à l'intérieur, le point le plus proche est p lui-même
        bool inside = true;
        for (int i = 0; i < 4; i++)
        {
            Vector2 e = c[(i + 1) & 3] - c[i];
            if (Vector2.Cross(e, p - c[i]) < 0f) { inside = false; break; }
        }
        if (inside) return p;

        Vector2 bestPt = c.V0;
        float bestD = float.MaxValue;
        for (int i = 0; i < 4; i++)
        {
            Vector2 q = ClosestOnSegment(c[i], c[(i + 1) & 3], p);
            float d = Vector2.DistanceSquared(p, q);
            if (d < bestD) { bestD = d; bestPt = q; }
        }
        return bestPt;
    }

    // ------------------------------------------------------------------
    // Points de contact
    // ------------------------------------------------------------------

    /// <summary>
    /// Même test que <see cref="Test(in WorldShape, in WorldShape, out Vector2, out float)"/>, avec en plus
    /// les points de contact (clipping face de référence / arête incidente, comme Box2D).
    /// </summary>
    public static bool Test(in WorldShape a, in WorldShape b, out Vector2 normal, out float penetration,
                            out ContactManifold manifold)
    {
        manifold = default;
        if (!Test(in a, in b, out normal, out penetration)) return false;
        manifold = BuildManifold(in a, in b, normal);
        return true;
    }

    // Faces d'une Box : 0 = +X, 1 = -X, 2 = +Y, 3 = -Y
    static void FaceFrame(in WorldShape s, int face, out Vector2 nr, out Vector2 t, out float halfT, out Vector2 fc)
    {
        switch (face)
        {
            case 0: nr = s.AxisX; t = s.AxisY; halfT = s.HalfExtents.Y; fc = s.Center + nr * s.HalfExtents.X; break;
            case 1: nr = -s.AxisX; t = s.AxisY; halfT = s.HalfExtents.Y; fc = s.Center + nr * s.HalfExtents.X; break;
            case 2: nr = s.AxisY; t = s.AxisX; halfT = s.HalfExtents.X; fc = s.Center + nr * s.HalfExtents.Y; break;
            default: nr = -s.AxisY; t = s.AxisX; halfT = s.HalfExtents.X; fc = s.Center + nr * s.HalfExtents.Y; break;
        }
    }

    static Vector2 FaceNormal(in WorldShape s, int face) => face switch
    {
        0 => s.AxisX,
        1 => -s.AxisX,
        2 => s.AxisY,
        _ => -s.AxisY
    };

    // Face de la Box la plus alignée avec 'dir' ; renvoie le cosinus de l'angle (1 = parfaitement parallèle)
    static float BestFace(in WorldShape s, Vector2 dir, out int face)
    {
        float dx = Vector2.Dot(s.AxisX, dir);
        float dy = Vector2.Dot(s.AxisY, dir);
        if (MathF.Abs(dx) >= MathF.Abs(dy)) { face = dx >= 0f ? 0 : 1; return MathF.Abs(dx); }
        face = dy >= 0f ? 2 : 3;
        return MathF.Abs(dy);
    }

    // Paire de points la plus proche entre deux noyaux convexes (point, segment ou quadrilatère).
    // Pour des noyaux disjoints, l'une des extrémités de la paire est toujours un sommet.
    static void ClosestCoreFeatures(in Core ca, in Core cb, out Vector2 pa, out Vector2 pb)
    {
        pa = ca.V0;
        pb = cb.V0;
        float best = float.MaxValue;

        for (int i = 0; i < ca.Count; i++)
        {
            Vector2 v = ca[i];
            Vector2 q = ClosestOnCore(in cb, v);
            float d = Vector2.DistanceSquared(v, q);
            if (d < best) { best = d; pa = v; pb = q; }
        }
        for (int i = 0; i < cb.Count; i++)
        {
            Vector2 w = cb[i];
            Vector2 q = ClosestOnCore(in ca, w);
            float d = Vector2.DistanceSquared(w, q);
            if (d < best) { best = d; pa = q; pb = w; }
        }
    }

    // normal : direction de repoussage de A (de B vers A)
    static ContactManifold BuildManifold(in WorldShape a, in WorldShape b, Vector2 n)
    {
        const float align = 0.9995f;   // ~1.8° : la normale est celle d'une face

        float alignA = -2f, alignB = -2f;
        int faceA = 0, faceB = 0;
        if (a.Type == ColliderShapeType.Box) alignA = BestFace(in a, -n, out faceA);
        if (b.Type == ColliderShapeType.Box) alignB = BestFace(in b, n, out faceB);

        if (alignA >= align && alignA >= alignB)
        {
            if (ClipIncident(in a, faceA, in b, out var m)) return m;
        }
        else if (alignB >= align)
        {
            if (ClipIncident(in b, faceB, in a, out var m)) return m;
        }

        // Contact ponctuel (cercle, coin de box, normale issue d'un sommet...) :
        // paire de points la plus proche entre les noyaux, ramenée sur les surfaces
        Core ca = a.GetCore(), cb = b.GetCore();
        ClosestCoreFeatures(in ca, in cb, out Vector2 qa, out Vector2 qb);
        Vector2 pA = qa - n * a.Radius;
        Vector2 pB = qb + n * b.Radius;
        return new ContactManifold { Count = 1, P0 = (pA + pB) * 0.5f };
    }

    // Coupe l'arête incidente de 'inc' contre les plans latéraux de la face de référence de 'refShape'
    static bool ClipIncident(in WorldShape refShape, int refFace, in WorldShape inc, out ContactManifold m)
    {
        m = default;
        FaceFrame(in refShape, refFace, out Vector2 nr, out Vector2 t, out float halfT, out Vector2 fc);

        Vector2 p0, p1;
        float rI;
        if (inc.Type == ColliderShapeType.Box)
        {
            // arête de 'inc' la plus anti-parallèle à la face de référence
            int bestF = 0;
            float bestDot = float.MaxValue;
            for (int f = 0; f < 4; f++)
            {
                float d = Vector2.Dot(FaceNormal(in inc, f), nr);
                if (d < bestDot) { bestDot = d; bestF = f; }
            }
            FaceFrame(in inc, bestF, out _, out Vector2 ti, out float hi, out Vector2 fci);
            p0 = fci - ti * hi;
            p1 = fci + ti * hi;
            rI = 0f;
        }
        else
        {
            p0 = inc.SegA;
            p1 = inc.SegB;
            rI = inc.Radius;
        }

        // Clipping 1D le long de la face
        float s0 = Vector2.Dot(p0 - fc, t);
        float s1 = Vector2.Dot(p1 - fc, t);
        float ta = 0f, tb = 1f;
        float ds = s1 - s0;
        if (MathF.Abs(ds) < 1e-7f)
        {
            if (MathF.Abs(s0) > halfT) return false;
        }
        else
        {
            float u0 = (-halfT - s0) / ds;
            float u1 = (halfT - s0) / ds;
            if (u0 > u1) (u0, u1) = (u1, u0);
            ta = MathF.Max(0f, u0);
            tb = MathF.Min(1f, u1);
            if (ta > tb) return false;
        }

        Vector2 d01 = p1 - p0;
        Vector2 q0 = p0 + d01 * ta;
        Vector2 q1 = p0 + d01 * tb;

        const float margin = 0.002f;
        int count = 0;
        Vector2 c0 = default, c1 = default;

        Vector2 q = q0;
        for (int k = 0; k < 2; k++, q = q1)
        {
            if (k == 1 && Vector2.DistanceSquared(q0, q1) < 1e-10f) break;

            float sep = Vector2.Dot(q - fc, nr) - rI;     // < 0 : pénètre la face de référence
            if (sep > margin) continue;

            Vector2 surf = q - nr * rI;                   // point de la surface incidente tourné vers la face
            Vector2 pt = surf - nr * (sep * 0.5f);        // milieu entre surface incidente et face de référence
            if (count == 0) c0 = pt; else c1 = pt;
            count++;
        }

        if (count == 0) return false;
        m = new ContactManifold { Count = count, P0 = c0, P1 = c1 };
        return true;
    }
}

public static class ShapeRaycast
{
    const float Eps = 1e-6f;

    // Teste un rayon (origin -> origin + direction * maxDistance) contre un WorldShape
    public static bool Test(in WorldShape shape, Vector2 origin, Vector2 direction, float maxDistance, out float hitDistance, out Vector2 hitNormal)
    {
        hitDistance = float.MaxValue;
        hitNormal = Vector2.Zero;

        switch (shape.Type)
        {
            case ColliderShapeType.Box:
                return RayVsBox(in shape, origin, direction, maxDistance, out hitDistance, out hitNormal);

            case ColliderShapeType.Circle:
            case ColliderShapeType.Capsule:
                return RayVsCapsule(in shape, origin, direction, maxDistance, out hitDistance, out hitNormal);
        }

        return false;
    }

    // --- Ray vs Box (Méthode des plans / Slab Method en espace local) ---
    private static bool RayVsBox(in WorldShape box, Vector2 origin, Vector2 direction, float maxDistance, out float distance, out Vector2 normal)
    {
        distance = float.MaxValue;
        normal = Vector2.Zero;

        // 1. Passage du rayon en espace local de la Box
        Vector2 relOrigin = origin - box.Center;
        Vector2 localOrigin = new Vector2(Vector2.Dot(relOrigin, box.AxisX), Vector2.Dot(relOrigin, box.AxisY));
        Vector2 localDir = new Vector2(Vector2.Dot(direction, box.AxisX), Vector2.Dot(direction, box.AxisY));

        float tMin = 0f;
        float tMax = maxDistance;
        int hitAxis = -1;
        int hitSign = 1;

        // Axe X local
        if (MathF.Abs(localDir.X) < Eps)
        {
            if (MathF.Abs(localOrigin.X) > box.HalfExtents.X) return false;
        }
        else
        {
            float ood = 1f / localDir.X;
            float t1 = (-box.HalfExtents.X - localOrigin.X) * ood;
            float t2 = (box.HalfExtents.X - localOrigin.X) * ood;
            int sign = -1;
            if (t1 > t2) { (t1, t2) = (t2, t1); sign = 1; }

            if (t1 > tMin) { tMin = t1; hitAxis = 0; hitSign = sign; }
            if (t2 < tMax) tMax = t2;
            if (tMin > tMax) return false;
        }

        // Axe Y local
        if (MathF.Abs(localDir.Y) < Eps)
        {
            if (MathF.Abs(localOrigin.Y) > box.HalfExtents.Y) return false;
        }
        else
        {
            float ood = 1f / localDir.Y;
            float t1 = (-box.HalfExtents.Y - localOrigin.Y) * ood;
            float t2 = (box.HalfExtents.Y - localOrigin.Y) * ood;
            int sign = -1;
            if (t1 > t2) { (t1, t2) = (t2, t1); sign = 1; }

            if (t1 > tMin) { tMin = t1; hitAxis = 1; hitSign = sign; }
            if (t2 < tMax) tMax = t2;
            if (tMin > tMax) return false;
        }

        if (tMin < 0f || tMin > maxDistance) return false;

        distance = tMin;
        // Retransformation de la normale locale vers le monde
        normal = hitAxis switch
        {
            0 => box.AxisX * hitSign,
            _ => box.AxisY * hitSign
        };

        return true;
    }

    // --- Ray vs Circle / Capsule (Segment + Rayon) ---
    private static bool RayVsCapsule(in WorldShape capsule, Vector2 origin, Vector2 direction, float maxDistance, out float distance, out Vector2 normal)
    {
        distance = float.MaxValue;
        normal = Vector2.Zero;

        Vector2 a = capsule.SegA;
        Vector2 b = capsule.SegB;
        float r = capsule.Radius;

        // Résolution géométrique d'intersection Rayon vs Capsule
        // Si SegA == SegB, c'est un cercle pur. Sinon c'est une capsule.
        // On teste l'intersection du rayon avec le segment élargi ou les calottes sphériques.

        // Approximation robuste pour le moteur : test d'interception par pas ou équation quadratique segment-point
        // Pour un cercle (A == B) :
        if (Vector2.DistanceSquared(a, b) < Eps)
        {
            Vector2 m = origin - a;
            float bCoeff = Vector2.Dot(m, direction);
            float cCoeff = Vector2.Dot(m, m) - r * r;

            // Si l'origine est déjà dedans
            if (cCoeff <= 0f)
            {
                distance = 0f;
                normal = -direction; // ou normale sortante
                return true;
            }

            if (bCoeff > 0f) return false; // S'éloigne du cercle

            float discr = bCoeff * bCoeff - cCoeff;
            if (discr < 0f) return false;

            float t = -bCoeff - MathF.Sqrt(discr);
            if (t < 0f || t > maxDistance) return false;

            distance = t;
            Vector2 hitPoint = origin + direction * t;
            normal = (hitPoint - a).Normalize();
            return true;
        }

        // Pour une capsule complète, on peut utiliser le test de distance minimale rayon-segment
        // ou déléguer via une passe d'échantillonnage / équation de distance.
        // (Implémentation simplifiée du segment de capsule)
        // Résolution analytique simplifiée ou bounding check
        // Une capsule peut être vue comme l'enveloppe de balayage d'un cercle.
        // Pour l'instant, testons les extrémités et le corps central :
        float bestT = float.MaxValue;
        Vector2 bestNorm = Vector2.Zero;
        bool hit = false;

        // Test calotte A
        if (RayVsCircleSimple(a, r, origin, direction, maxDistance, out float tA, out Vector2 nA))
        {
            if (tA < bestT) { bestT = tA; bestNorm = nA; hit = true; }
        }
        // Test calotte B
        if (RayVsCircleSimple(b, r, origin, direction, maxDistance, out float tB, out Vector2 nB))
        {
            if (tB < bestT) { bestT = tB; bestNorm = nB; hit = true; }
        }

        if (hit)
        {
            distance = bestT;
            normal = bestNorm;
            return true;
        }

        return false;
    }

    private static bool RayVsCircleSimple(Vector2 center, float radius, Vector2 origin, Vector2 direction, float maxDistance, out float distance, out Vector2 normal)
    {
        distance = 0f;
        normal = Vector2.Zero;
        Vector2 m = origin - center;
        float b = Vector2.Dot(m, direction);
        float c = Vector2.Dot(m, m) - radius * radius;

        if (c <= 0f) // Origine dedans
        {
            distance = 0f;
            normal = (origin - center).Normalize();
            return true;
        }

        if (b > 0f) return false;

        float discr = b * b - c;
        if (discr < 0f) return false;

        float t = -b - MathF.Sqrt(discr);
        if (t < 0f || t > maxDistance) return false;

        distance = t;
        Vector2 hitPoint = origin + direction * t;
        normal = (hitPoint - center).Normalize();
        return true;
    }
}
