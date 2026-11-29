namespace KoreEngine;

// Structure pour stocker les infos de l'impact
public struct RaycastHit
{
    public PhysicsBody Body;     // L'objet touché
    public Vector2 Point;        // Le point d'impact exact dans le monde
    public Vector2 Normal;       // La normale de la surface au point d'impact
    public float Distance;       // La distance depuis l'origine du rayon
    public bool HasHit => Body != null;
}
