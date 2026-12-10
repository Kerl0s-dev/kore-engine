namespace KoreEngine;

/// <summary>Points de contact (1 ou 2) entre deux formes, en monde. La normale est fournie par <see cref="ShapeCollision.Test(in WorldShape, in WorldShape, out Vector2, out float, out ContactManifold)"/>.</summary>
public struct ContactManifold
{
    public int Count;
    public Vector2 P0, P1;

    public Vector2 this[int i] => i == 0 ? P0 : P1;
}

// Structure pour stocker les infos de l'impact
public struct RaycastHit
{
    public PhysicsBody Body;     // L'objet touché
    public Vector2 Point;        // Le point d'impact exact dans le monde
    public Vector2 Normal;       // La normale de la surface au point d'impact
    public float Distance;       // La distance depuis l'origine du rayon
    public bool HasHit => Body != null;
}
