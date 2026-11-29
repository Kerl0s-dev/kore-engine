namespace KoreEngine;

public static class Physics
{
    public static float gravity = -9.81f;

    public static bool Raycast(Vector2 origin, Vector2 direction, float maxDistance, out RaycastHit hit)
    {
        hit = default;
        Vector2 dirNormalized = direction.Normalize();

        float closestDistance = maxDistance;
        bool hasHit = false;

        // CORRECTION : Utilisation d'une liste pour collecter dynamiquement les PhysicsBody
        var bodies = new List<PhysicsBody>();

        var activeObjects = SceneManager.Current?.ActiveObjects;
        if (activeObjects != null)
        {
            foreach (GameObject go in activeObjects)
            {
                var body = go.GetComponent<PhysicsBody>();
                if (body != null)
                    bodies.Add(body);
            }
        }

        foreach (PhysicsBody body in bodies)
        {
            var collider = body.gameObject.GetComponent<Collider>();
            if (collider == null) continue;

            WorldShape shape = collider.GetWorldShape();

            if (ShapeRaycast.Test(in shape, origin, dirNormalized, closestDistance, out float dist, out Vector2 normal))
            {
                if (dist < closestDistance)
                {
                    closestDistance = dist;
                    hit.Body = body;
                    hit.Distance = dist;
                    hit.Point = origin + dirNormalized * dist;
                    hit.Normal = normal;
                    hasHit = true;
                }
            }
        }

        return hasHit;
    }

    // Surcharge simplifiée qui réutilise l'autre méthode pour éviter la duplication
    public static bool Raycast(Vector2 origin, Vector2 direction, float maxDistance)
    {
        return Raycast(origin, direction, maxDistance, out _);
    }

    internal static void CalculatePhysics(PhysicsBody body, float deltaTime)
    {
        if (body.IsStatic) return;

        // Gravité appliquée correctement par unité de temps
        float force = gravity * body.GravityScale;
        body.Velocity.Y += force * deltaTime;

        if (body.Friction > 0)
            body.Velocity.X *= MathF.Pow(1f - body.Friction, deltaTime);
    }
}
