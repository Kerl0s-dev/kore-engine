using System.ComponentModel;
using System.Runtime.InteropServices;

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

public class Collider : Component
{
    public ColliderShapeType Shape = ColliderShapeType.Box;

    // Dimensions locales en MÈTRES (avant échelle du Transform).
    //   Box     : Width x Height
    //   Circle  : diamètre = min(Width, Height)
    //   Capsule : boîte englobante Width x Height ; verticale si Height >= Width, sinon horizontale
    public float Width = 1f, Height = 1f;

    // Décalage en MÈTRES dans le repère de l'objet : il suit la rotation du Transform.
    public float OffsetX = 0f, OffsetY = 0f;

    public string Tag = ""; // "player", "enemy", "trigger"...
    public bool IsTrigger = false; // trigger = détecte sans résoudre

    // Les événements renvoient désormais vers le GameObject
    // Masqué dans Visual Studio pour ne pas polluer l'autocomplétion de l'utilisateur
    [EditorBrowsable(EditorBrowsableState.Never)]
    public override void OnCollision(Collider other)
    {
        gameObject.DispatchCollision(other);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public override void OnTrigger(Collider other)
    {
        gameObject.DispatchTrigger(other);
    }

    /// <summary>Forme réelle du collider dans le monde (position, rotation et échelle du Transform appliquées).</summary>
    public WorldShape GetWorldShape()
    {
        var t = gameObject.transform;
        var pos = t.WorldPosition;
        var scale = t.WorldScale;

        float w = MathF.Abs(Width * scale.X);
        float h = MathF.Abs(Height * scale.Y);

        float rad = t.WorldRotation * (MathF.PI / 180f);
        float cos = MathF.Cos(rad), sin = MathF.Sin(rad);
        var ax = new Vector2(cos, sin);   // axe X local (anti-horaire, Y vers le haut)
        var ay = new Vector2(-sin, cos);  // axe Y local

        var center = pos + ax * OffsetX + ay * OffsetY;
        var s = new WorldShape { Type = Shape, Center = center, AxisX = ax, AxisY = ay };

        switch (Shape)
        {
            case ColliderShapeType.Circle:
                s.Radius = MathF.Min(w, h) * 0.5f;
                s.SegA = s.SegB = center;
                break;

            case ColliderShapeType.Capsule:
                if (h >= w)
                {
                    s.Radius = w * 0.5f;
                    float half = (h - w) * 0.5f;
                    s.SegA = center - ay * half;
                    s.SegB = center + ay * half;
                }
                else
                {
                    s.Radius = h * 0.5f;
                    float half = (w - h) * 0.5f;
                    s.SegA = center - ax * half;
                    s.SegB = center + ax * half;
                }
                break;

            default:
                s.HalfExtents = new Vector2(w * 0.5f, h * 0.5f);
                break;
        }
        return s;
    }

    /// <summary>Moment d'inertie (kg·m²) d'un solide homogène de cette masse, autour du centre du collider.</summary>
    public float ComputeInertia(float mass) => ShapeInertia.Compute(GetWorldShape(), mass);

    /// <summary>AABB englobant la forme (exact pour une Box alignée sur les axes).</summary>
    public Rectangle Bounds => GetWorldShape().Bounds;
}

public class PhysicsBody : Component
{
    [HideInInspector] public Vector2 PreviousPosition;
    public Vector2 Velocity = Vector2.Zero;
    public bool IsStatic = false;
    public float GravityScale = 1f;
    public float Friction = 0f;
    public float Mass = 1f;
    public float Restitution = 0f; // 0 = pas de rebond, 1 = rebond parfait
    public float MaxFallSpeed = 50f;
    public bool FreezeRotation = false;   // true = aucune rotation
    public float AngularVelocity = 0f;   // °/s, positif = anti-horaire
    public float AngularDrag = 0.05f;
    public float SurfaceFriction = 0.4f; // coefficient de Coulomb

    public override void Update()
    {
        if (IsStatic) return;

        PreviousPosition = gameObject.transform.Position;

        // 1. Appel de la physique (assurez-vous que l'accélération y est bien multipliée par Time.deltaTime)
        Physics.CalculatePhysics(this, Time.deltaTime);

        // 2. Clamp de la vitesse de chute (Monde Y-haut : la chute va vers les Y négatifs)
        if (GravityScale > 0)
        {
            Velocity.Y = MathF.Max(Velocity.Y, -MaxFallSpeed);
        }

        // 3. Intégration de la position
        gameObject.transform.Position += Velocity * Time.deltaTime;

        // 4. Gestion de la rotation
        if (!FreezeRotation)
        {
            AngularVelocity /= 1f + AngularDrag * Time.deltaTime;
            if (MathF.Abs(AngularVelocity) > 0.0001f)
            {
                RotateAroundCenterOfMass(AngularVelocity * Time.deltaTime);
            }
        }
        else
        {
            AngularVelocity = 0f;
        }
    }

    void RotateAroundCenterOfMass(float deltaDeg)
    {
        var t = gameObject.transform;
        var collider = gameObject.GetComponent<Collider>();

        if (collider != null)
        {
            Vector2 com = collider.GetWorldShape().Center;

            // CORRECTION SYNTAXE 1 : Multiplication au lieu d'appeler deltaDeg comme une méthode
            float rad = deltaDeg * (MathF.PI / 180f);
            float c = MathF.Cos(rad), s = MathF.Sin(rad);
            Vector2 d = t.Position - com;

            t.Position = com + new Vector2(d.X * c - d.Y * s, d.X * s + d.Y * c);
        }

        t.Rotation += deltaDeg;
    }

    public void ApplyForce(Vector2 force) => Velocity += (force / Mass) * Time.deltaTime; // Assurez-vous d'appliquer les forces de manière cohérente
    public void ApplyImpulse(Vector2 impulse) => Velocity += impulse / Mass;
}

/// <summary>
/// Relie le ContactSolver (pur, en SI) aux PhysicsBody / Collider du moteur.
/// Cycle par frame : Begin() -> Add(...) pour chaque contact SAT -> SolveAndApply().
/// </summary>
internal sealed class RigidBodyBridge
{
    const float Deg2Rad = MathF.PI / 180f;
    const float Rad2Deg = 180f / MathF.PI;

    public int Iterations = 10;

    readonly ContactSolver solver = new();
    readonly Dictionary<PhysicsBody, SolverBody> bodies = new();
    readonly List<SolverBody> pool = new();
    int poolUsed;

    public void Begin()
    {
        solver.Clear();
        bodies.Clear();
        poolUsed = 0;
    }

    SolverBody Get(Collider c, PhysicsBody p)
    {
        if (bodies.TryGetValue(p, out var sb)) return sb;

        if (poolUsed == pool.Count) pool.Add(new SolverBody());
        sb = pool[poolUsed++];
        sb.Source = p;
        sb.IsStatic = p.IsStatic;

        if (p.IsStatic)
        {
            sb.Velocity = Vector2.Zero;
            sb.AngularVelocity = 0f;
            sb.InvMass = 0f;
            sb.InvInertia = 0f;
        }
        else
        {
            sb.Velocity = p.Velocity;
            sb.AngularVelocity = p.AngularVelocity * Deg2Rad;
            sb.InvMass = 1f / MathF.Max(p.Mass, 1e-4f);
            float inertia = p.FreezeRotation ? 0f : c.ComputeInertia(p.Mass);
            sb.InvInertia = inertia > 1e-6f ? 1f / inertia : 0f;
        }

        bodies[p] = sb;
        return sb;
    }

    /// <param name="normal">Direction de repoussage de A (de B vers A).</param>
    public void Add(Collider ca, PhysicsBody pa, Collider cb, PhysicsBody pb,
                    in WorldShape sa, in WorldShape sb, Vector2 normal, in ContactManifold manifold)
    {
        float restitution = MathF.Max(pa.Restitution, pb.Restitution);
        float mu = MathF.Sqrt(MathF.Max(pa.SurfaceFriction, 0f) * MathF.Max(pb.SurfaceFriction, 0f));

        solver.Add(Get(ca, pa), Get(cb, pb), normal, manifold, sa.Center, sb.Center, restitution, mu);
    }

    public void SolveAndApply()
    {
        if (solver.Count == 0) return;
        solver.Solve(Iterations);

        foreach (var kv in bodies)
        {
            var sb = kv.Value;
            if (sb.IsStatic) continue;
            kv.Key.Velocity = sb.Velocity;
            kv.Key.AngularVelocity = sb.AngularVelocity * Rad2Deg;
        }
    }
}

/// <summary>État d'un corps pendant la résolution des contacts (unités SI : m/s, rad/s).</summary>
public sealed class SolverBody
{
    public Vector2 Velocity;
    public float AngularVelocity;   // rad/s, positif = anti-horaire
    public float InvMass;           // 0 = masse infinie (corps statique)
    public float InvInertia;        // 0 = rotation bloquée
    public object? Source;          // objet d'origine (PhysicsBody) pour la réécriture des vitesses
    public bool IsStatic;
}

/// <summary>
/// Résolution séquentielle d'impulsions (friction de Coulomb + contact normal + restitution)
/// avec accumulation et clamp des impulsions. Les positions sont corrigées ailleurs
/// (CollisionSystem) : ce solveur ne touche qu'aux vitesses.
/// </summary>
public sealed class ContactSolver
{
    /// <summary>Sous cette vitesse d'impact (m/s), pas de rebond : évite les rebonds infinitésimaux au repos.</summary>
    public const float RestitutionThreshold = 1.0f;

    struct Point
    {
        public Vector2 RA, RB;
        public float NormalMass, TangentMass;
        public float Jn, Jt;
        public float Bias;
    }

    struct Constraint
    {
        public SolverBody A, B;
        public Vector2 N, T;
        public float Friction;
        public int Count;
        public Point P0, P1;
    }

    readonly List<Constraint> constraints = new();

    public int Count => constraints.Count;

    public void Clear() => constraints.Clear();

    static Vector2 VelocityAt(SolverBody b, Vector2 r)
        => new(b.Velocity.X - b.AngularVelocity * r.Y, b.Velocity.Y + b.AngularVelocity * r.X);

    static void Prepare(ref Point p, SolverBody a, SolverBody b, Vector2 n, Vector2 t, Vector2 contact,
                        Vector2 centerA, Vector2 centerB, float restitution)
    {
        p.RA = contact - centerA;
        p.RB = contact - centerB;

        float rnA = Vector2.Cross(p.RA, n), rnB = Vector2.Cross(p.RB, n);
        float kN = a.InvMass + b.InvMass + a.InvInertia * rnA * rnA + b.InvInertia * rnB * rnB;
        p.NormalMass = kN > 0f ? 1f / kN : 0f;

        float rtA = Vector2.Cross(p.RA, t), rtB = Vector2.Cross(p.RB, t);
        float kT = a.InvMass + b.InvMass + a.InvInertia * rtA * rtA + b.InvInertia * rtB * rtB;
        p.TangentMass = kT > 0f ? 1f / kT : 0f;

        Vector2 vrel = VelocityAt(a, p.RA) - VelocityAt(b, p.RB);
        float vn = Vector2.Dot(vrel, n);
        p.Bias = vn < -RestitutionThreshold ? -restitution * vn : 0f;
        p.Jn = 0f;
        p.Jt = 0f;
    }

    /// <param name="normal">Direction de repoussage de A (de B vers A), unitaire.</param>
    /// <param name="centerA">Centre de masse de A au moment du contact (monde).</param>
    public void Add(SolverBody a, SolverBody b, Vector2 normal, in ContactManifold m,
                    Vector2 centerA, Vector2 centerB, float restitution, float friction)
    {
        var c = new Constraint
        {
            A = a,
            B = b,
            N = normal,
            T = new Vector2(-normal.Y, normal.X),
            Friction = friction,
            Count = m.Count
        };
        Prepare(ref c.P0, a, b, c.N, c.T, m.P0, centerA, centerB, restitution);
        if (m.Count > 1)
            Prepare(ref c.P1, a, b, c.N, c.T, m.P1, centerA, centerB, restitution);
        constraints.Add(c);
    }

    static void ApplyImpulse(SolverBody a, SolverBody b, Vector2 ra, Vector2 rb, Vector2 impulse)
    {
        a.Velocity += impulse * a.InvMass;
        a.AngularVelocity += a.InvInertia * Vector2.Cross(ra, impulse);
        b.Velocity -= impulse * b.InvMass;
        b.AngularVelocity -= b.InvInertia * Vector2.Cross(rb, impulse);
    }

    static void SolvePoint(ref Constraint c, ref Point p)
    {
        SolverBody a = c.A, b = c.B;

        // Normale (l'impulsion accumulée ne peut pas devenir attractive)
        Vector2 vrel = VelocityAt(a, p.RA) - VelocityAt(b, p.RB);
        float vn = Vector2.Dot(vrel, c.N);
        float jn = -(vn - p.Bias) * p.NormalMass;
        float newJn = MathF.Max(p.Jn + jn, 0f);
        jn = newJn - p.Jn;
        p.Jn = newJn;
        ApplyImpulse(a, b, p.RA, p.RB, c.N * jn);

        // Friction (borne de Coulomb : |jt| <= mu * jn accumulé), après la normale pour utiliser son impulsion à jour
        vrel = VelocityAt(a, p.RA) - VelocityAt(b, p.RB);
        float vt = Vector2.Dot(vrel, c.T);
        float jt = -vt * p.TangentMass;
        float maxF = c.Friction * p.Jn;
        float newJt = Math.Clamp(p.Jt + jt, -maxF, maxF);
        jt = newJt - p.Jt;
        p.Jt = newJt;
        ApplyImpulse(a, b, p.RA, p.RB, c.T * jt);
    }

    public void Solve(int iterations)
    {
        Span<Constraint> span = CollectionsMarshal.AsSpan(constraints);
        for (int it = 0; it < iterations; it++)
        {
            for (int i = 0; i < span.Length; i++)
            {
                ref Constraint c = ref span[i];
                SolvePoint(ref c, ref c.P0);
                if (c.Count > 1) SolvePoint(ref c, ref c.P1);
            }
        }
    }
}
