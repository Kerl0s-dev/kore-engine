namespace KoreEngine;

/// <summary>
/// Conventions 3D du moteur : axes Y vers le haut, repère main gauche (comme Unity).
/// Angles d'Euler en degrés, appliqués dans l'ordre Unity : Z, puis X, puis Y.
/// </summary>
public static class Math3D
{
    public const float Deg2Rad = MathF.PI / 180f;
    public const float Rad2Deg = 180f / MathF.PI;

    public static System.Numerics.Vector3 ToNumerics(this Vector3 v) => new(v.X, v.Y, v.Z);

    public static Vector3 ToKore(this System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>Euler (degrés) -> quaternion. Z (roulis) d'abord, puis X (tangage), puis Y (lacet).</summary>
    public static Quaternion EulerToQuaternion(Vector3 eulerDegrees) =>
        Quaternion.CreateFromYawPitchRoll(
            eulerDegrees.Y * Deg2Rad,
            eulerDegrees.X * Deg2Rad,
            eulerDegrees.Z * Deg2Rad);

    /// <summary>
    /// Quaternion -> Euler (degrés), X dans [-90, 90], Y et Z dans [-180, 180].
    /// Au blocage de cardan (X = ±90°), Z est ramené à 0 et Y porte toute la rotation.
    /// </summary>
    public static Vector3 QuaternionToEuler(Quaternion q)
    {
        var m = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q));

        // System.Numerics est en convention vecteur-ligne : la matrice "colonne" R = Ry * Rx * Rz est la transposée de m.
        float sx = Math.Clamp(-m.M32, -1f, 1f);
        float x = MathF.Asin(sx);
        float y, z;

        if (MathF.Abs(sx) < 0.999999f)
        {
            y = MathF.Atan2(m.M31, m.M33);
            z = MathF.Atan2(m.M12, m.M22);
        }
        else
        {
            y = MathF.Atan2(-m.M13, m.M11);
            z = 0f;
        }

        return new Vector3(x * Rad2Deg, y * Rad2Deg, z * Rad2Deg);
    }
}