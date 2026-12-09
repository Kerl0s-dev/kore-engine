namespace KoreEngine;

/// <summary>
/// Géométrie des ombres : cadrage de la carte du soleil, six faces d'une lumière ponctuelle, choix des lumières à ombre.
/// Pur calcul, sans GPU : le shader refait exactement les mêmes projections (même ordre de faces, mêmes matrices).
/// </summary>
public static class ShadowMath
{
    /// <summary>Champ de vision d'une face de lumière ponctuelle : un peu plus de 90° pour que les voisins du bord restent dans l'image.</summary>
    public const float PointFieldOfView = 92f * Math3D.Deg2Rad;
    public const float PointNear = 0.05f;

    static readonly System.Numerics.Vector3[] FaceDirections =
    {
        System.Numerics.Vector3.UnitX, -System.Numerics.Vector3.UnitX,
        System.Numerics.Vector3.UnitY, -System.Numerics.Vector3.UnitY,
        System.Numerics.Vector3.UnitZ, -System.Numerics.Vector3.UnitZ
    };

    static readonly System.Numerics.Vector3[] FaceUps =
    {
        System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitY,
        -System.Numerics.Vector3.UnitZ, System.Numerics.Vector3.UnitZ,
        System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitY
    };

    /// <summary>Face (0 = +X, 1 = -X, 2 = +Y, 3 = -Y, 4 = +Z, 5 = -Z) vers laquelle pointe la direction : celle de son axe dominant.</summary>
    public static int FaceOf(Vector3 direction)
    {
        float ax = MathF.Abs(direction.X), ay = MathF.Abs(direction.Y), az = MathF.Abs(direction.Z);
        if (ax >= ay && ax >= az) return direction.X > 0f ? 0 : 1;
        if (ay >= az) return direction.Y > 0f ? 2 : 3;
        return direction.Z > 0f ? 4 : 5;
    }

    /// <summary>Matrice vue * projection d'une face de la lumière ponctuelle (repère main gauche, profondeur 0..1).</summary>
    public static Matrix4x4 PointFaceViewProjection(Vector3 lightPosition, int face, float range)
    {
        var position = lightPosition.ToNumerics();
        var view = Matrix4x4.CreateLookAtLeftHanded(position, position + FaceDirections[face], FaceUps[face]);
        var projection = Matrix4x4.CreatePerspectiveFieldOfViewLeftHanded(PointFieldOfView, 1f, PointNear, MathF.Max(range, PointNear * 2f));
        return view * projection;
    }

    /// <summary>
    /// Sphère englobant la partie visible de la caméra, entre son plan (distance 0) et "maxDistance" devant elle :
    /// la zone que l'ombre du soleil doit couvrir. Mesurée depuis la position de la caméra, ce qui convient aussi à une
    /// projection orthographique (dont le plan proche est très en arrière, voir Camera.ProjectionMatrix).
    /// </summary>
    public static (Vector3 Center, float Radius) FrustumSphere(Matrix4x4 viewProjection, Vector3 cameraPosition, float maxDistance)
    {
        if (!Matrix4x4.Invert(viewProjection, out var inverse)) return (cameraPosition, MathF.Max(maxDistance, 1f));

        var camera = cameraPosition.ToNumerics();
        var forward = System.Numerics.Vector3.Normalize(Unproject(inverse, 0f, 0f, 1f) - Unproject(inverse, 0f, 0f, 0f));

        var points = new List<System.Numerics.Vector3>(8);
        foreach (var (sx, sy) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
        {
            var origin = Unproject(inverse, sx, sy, 0f);
            var direction = System.Numerics.Vector3.Normalize(Unproject(inverse, sx, sy, 1f) - origin);
            float along = System.Numerics.Vector3.Dot(direction, forward);
            if (along < 1e-4f) continue;

            // Point du rayon situé à la distance d devant la caméra, mesurée le long de l'axe de visée
            foreach (float d in new[] { 0f, maxDistance })
            {
                float s = (d - System.Numerics.Vector3.Dot(origin - camera, forward)) / along;
                points.Add(origin + direction * s);
            }
        }

        if (points.Count == 0) return (cameraPosition, MathF.Max(maxDistance, 1f));

        var center = System.Numerics.Vector3.Zero;
        foreach (var p in points) center += p;
        center /= points.Count;

        float radius = 0f;
        foreach (var p in points) radius = MathF.Max(radius, System.Numerics.Vector3.Distance(center, p));

        return (center.ToKore(), MathF.Max(radius, 0.5f));
    }

    static System.Numerics.Vector3 Unproject(Matrix4x4 inverse, float x, float y, float z)
    {
        var v = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(x, y, z, 1f), inverse);
        return new System.Numerics.Vector3(v.X, v.Y, v.Z) / v.W;
    }

    public struct DirectionalFit
    {
        public Matrix4x4 ViewProjection;   // monde -> clip de la lumière (orthographique, profondeur linéaire 0..1)
        public float DepthRange;           // longueur monde couverte par la profondeur 0..1
        public float TexelWorld;           // taille d'un texel de la carte, en unités monde
    }

    /// <summary>
    /// Boîte orthographique de la lumière autour de la sphère (sphereCenter, sphereRadius) :
    /// assez profonde pour contenir les ombreurs situés entre la lumière et la sphère, et calée sur la grille des texels
    /// (le centre ne bouge que par multiples d'un texel : les bords des ombres ne scintillent pas quand la caméra bouge).
    /// Retourne false si aucun ombreur ne tombe dans la zone.
    /// </summary>
    public static bool FitDirectional(Vector3 toLight, IReadOnlyList<(Vector3 Center, float Radius)> casters,
        Vector3 sphereCenter, float sphereRadius, int mapSize, out DirectionalFit fit)
    {
        fit = default;

        var l = System.Numerics.Vector3.Normalize(toLight.ToNumerics());
        var center = sphereCenter.ToNumerics();
        float radius = MathF.Max(sphereRadius, 0.1f);

        // Ombreurs retenus : ceux dont la boule croise le cylindre d'axe "vers la lumière" passant par la sphère
        float top = radius, bottom = -radius;
        int kept = 0;
        foreach (var (c, r) in casters)
        {
            var offset = c.ToNumerics() - center;
            float along = System.Numerics.Vector3.Dot(offset, l);
            float lateral = (offset - l * along).Length();
            if (lateral > radius + r) continue;

            top = MathF.Max(top, along + r);
            bottom = MathF.Min(bottom, along - r);
            kept++;
        }
        if (kept == 0) return false;

        var up = MathF.Abs(l.Y) > 0.99f ? System.Numerics.Vector3.UnitX : System.Numerics.Vector3.UnitY;
        float eyeDistance = top + 1f;
        float depthRange = eyeDistance - bottom + 1f;
        float texel = 2f * radius / mapSize;

        // Calage sur la grille : les axes X et Y de la lumière ne dépendent que de sa direction (pas de la zone), donc la grille
        // des texels est fixe dans le monde. On exprime le centre dans ces axes, on l'arrondit au texel, on revient au monde.
        var axes = Matrix4x4.CreateLookAtLeftHanded(l, System.Numerics.Vector3.Zero, up);
        var right = new System.Numerics.Vector3(axes.M11, axes.M21, axes.M31);
        var upAxis = new System.Numerics.Vector3(axes.M12, axes.M22, axes.M32);

        float centerX = System.Numerics.Vector3.Dot(center, right);
        float centerY = System.Numerics.Vector3.Dot(center, upAxis);
        float snappedX = MathF.Round(centerX / texel) * texel;
        float snappedY = MathF.Round(centerY / texel) * texel;
        var snappedCenter = center + right * (snappedX - centerX) + upAxis * (snappedY - centerY);

        var view = Matrix4x4.CreateLookAtLeftHanded(snappedCenter + l * eyeDistance, snappedCenter, up);
        var projection = Matrix4x4.CreateOrthographicLeftHanded(2f * radius, 2f * radius, 0f, depthRange);

        fit = new DirectionalFit { ViewProjection = view * projection, DepthRange = depthRange, TexelWorld = texel };
        return true;
    }

    /// <summary>
    /// Indices (dans "locals") des lumières ponctuelles qui projettent des ombres, au plus "max" :
    /// les plus fortes et les plus proches de la caméra d'abord (les spots n'ont pas d'ombre pour l'instant).
    /// </summary>
    public static List<int> ChoosePointLights(IReadOnlyList<LocalLight> locals, Vector3 cameraPosition, int max)
    {
        var scored = new List<(int Index, float Score)>();

        for (int i = 0; i < locals.Count; i++)
        {
            var light = locals[i];
            if (!light.CastsShadow || light.IsSpot) continue;

            float ratio = Vector3.Distance(cameraPosition, light.Position) / MathF.Max(light.Range, 1e-3f);
            scored.Add((i, light.Strength / (1f + ratio * ratio)));
        }

        scored.Sort((a, b) => b.Score.CompareTo(a.Score));
        return scored.Take(max).Select(s => s.Index).ToList();
    }
}