using System.ComponentModel;
using System.Globalization;
using KoreEngine.UI;

namespace KoreEngine;

/// <summary>
/// Sur un champ string : l'Inspector affiche un sélecteur de fichiers du projet
/// (Assets + Packages) limité à ces extensions. Auto-draw uniquement.
///   [AssetPath(".ttf", ".otf")] public string FontPath = "";
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class AssetPathAttribute : Attribute
{
    public string[] Extensions { get; }

    public AssetPathAttribute(params string[] extensions)
    {
        Extensions = extensions;
    }

    public override string ToString() => $"{string.Join(", ", Extensions)}";
}

/// <summary>
/// Empêche un champ public d'apparaître dans l'inspector de l'éditeur.
/// Fonctionne uniquement avec l'auto-draw par réflexion — n'a pas d'effet
/// si le composant surcharge DrawInspector() manuellement.
///
/// Utilisation :
///   [HideInInspector]
///   public float internalValue;
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class HideInInspectorAttribute : Attribute { }

/// <summary>
/// Limite un champ numérique (float, int, byte) à [Min, Max] et l'affiche
/// sous forme de slider dans l'inspector. Fonctionne avec l'auto-draw par
/// réflexion, pas avec un GetInspectorFields() manuel (voir plus bas).
///
/// Utilisation :
///   [Range(0, 1)]
///   public float Volume = 1f;
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class RangeAttribute : Attribute
{
    public float Min { get; }
    public float Max { get; }

    public RangeAttribute(float min, float max)
    {
        Min = min;
        Max = max;
    }
}

/// <summary>
/// <see cref="UnremovableComponentAttribute"/> est un attribut qui peut être appliqué à une classe dérivée de <see cref="Component"/> pour indiquer que ce composant ne doit pas être supprimé par l'utilisateur dans l'éditeur.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class UnremovableComponentAttribute : Attribute { }

public abstract class Component
{
    public GameObject gameObject { get; internal set; } = null!;
    public Transform transform => gameObject.transform;

    public virtual void Start() { }
    public virtual void Update() { }
    public virtual void OnDestroy() { }

    public virtual void OnCollision(Collider other) { }
    public virtual void OnTrigger(Collider other) { }

    public virtual void OnGizmo() { }


    [EditorBrowsable(EditorBrowsableState.Never)]
    public virtual void Render(Renderer renderer, Camera? camera) { }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public virtual IEnumerable<InspectorField> GetInspectorFields()
        => Enumerable.Empty<InspectorField>();

    [EditorBrowsable(EditorBrowsableState.Never)]
    public virtual IEnumerable<string> Serialize()
        => Enumerable.Empty<string>();

    [EditorBrowsable(EditorBrowsableState.Never)]
    public virtual void Deserialize(List<string> extraLines) { }
}

public partial class GameObject
{
    static int nameCounter = 0;

    public string Name { get; set; } = "";

    public bool Enabled { get; set; } = true;

    /// <summary>Layer de l'objet (0-31), utilisé par le Culling Mask des caméras.</summary>
    public int Layer { get; set; } = 0;

    public bool ActiveInHierarchy
    {
        get
        {
            for (var o = this; o != null; o = o.transform.Parent)
                if (!o.Enabled) return false;
            return true;
        }
    }


    // ---------------------------------------------------------------
    // Transform hiérarchique
    // ---------------------------------------------------------------

    public Transform transform => GetComponent<Transform>() ?? throw new InvalidOperationException($"GameObject '{Name}' n'a pas de composant Transform.");

    // ---------------------------------------------------------------
    // Hiérarchie parent / enfants
    // ---------------------------------------------------------------

    public readonly List<GameObject> children = new();

    // ---------------------------------------------------------------
    // Composants
    // ---------------------------------------------------------------
    [EditorBrowsable(EditorBrowsableState.Never)]
    public List<Component> Components = new();

    [EditorBrowsable(EditorBrowsableState.Never)]
    internal Scene? Scene;

    public GameObject(string? name = null)
    {
        Name = name + (nameCounter == 0 ? "" : $"({++nameCounter})") ?? $"GameObject ({++nameCounter})";
        // On ajoute le Transform par défaut SEULEMENT s'il n'existe pas déjà
        if (!Components.OfType<Transform>().Any())
        {
            Components.Add(new Transform { gameObject = this });
        }
    }

    public GameObject() { }

    public static GameObject CreateUI(string? name = null)
    {
        var go = new GameObject(name);
        go.SetTransform(new RectTransform());
        return go;
    }

    internal Transform SetTransform(Transform t)
    {
        var old = GetComponent<Transform>();
        if (ReferenceEquals(old, t)) return t;

        int index = old != null ? Components.IndexOf(old) : 0;
        if (old != null) { t.AdoptFrom(old); Components.RemoveAt(index); }

        t.gameObject = this;
        Components.Insert(index, t);
        return t;
    }

    public T AddComponent<T>(T component) where T : Component
    {
        if (component is Transform t)
        {
            var cur = GetComponent<Transform>();
            if (cur != null && cur.GetType() == t.GetType()) return (T)(object)cur;
            return (T)(object)SetTransform(t);   // Transform -> RectTransform
        }

        component.gameObject = this;
        Components.Add(component);

        // Comme Unity : un élément UI force un RectTransform
        if (component is UIElement && transform is not RectTransform)
            SetTransform(new RectTransform());

        return component;
    }

    public T AddComponent<T>() where T : Component => AddComponent(Activator.CreateInstance<T>());

    public void RemoveComponent<T>(T component) where T : Component
    {
        component.OnDestroy();
        Components.Remove(component);
        component.gameObject = null!;
    }

    public void RemoveComponent(Component component)
    {
        component.OnDestroy();
        Components.Remove(component);
        component.gameObject = null!;
    }

    public T? GetComponent<T>() where T : Component => Components.OfType<T>().FirstOrDefault();

    // Surcharge non générique — utilisée par le picker de l'inspector
    // pour filtrer les objets par type de composant sans generics.
    public Component? GetComponent(Type type) => Components.FirstOrDefault(c => type.IsAssignableFrom(c.GetType()));

    // ---------------------------------------------------------------
    // Update / Render (récursifs)
    // ---------------------------------------------------------------

    public virtual void Update()
    {
        if (!Enabled) return;

        foreach (var c in Components) c.Update();
        foreach (var child in children) child.Update();
    }

    internal virtual void Render(Renderer renderer, Camera? camera)
    {
        if (!Enabled) return;

        foreach (var c in Components) c.Render(renderer, camera);
        foreach (var child in children) child.Render(renderer, camera);
    }

    /// <summary>
    /// Passe overlay : dessine seulement les composants qui ne sont pas des RenderableComponent (UI...),
    /// dans l'ordre de la hiérarchie. Les renderers du monde passent par la RenderQueue.
    /// </summary>
    internal void RenderOverlay(Renderer renderer, Camera? camera)
    {
        if (!Enabled) return;

        foreach (var c in Components)
            if (c is not RenderableComponent)
                c.Render(renderer, camera);

        foreach (var child in children) child.RenderOverlay(renderer, camera);
    }

    // Appelle directement la méthode virtuelle sans réflexion
    internal void DispatchCollision(Collider other)
    {
        for (int i = 0; i < Components.Count; i++)
        {
            if (Components[i] is Collider) continue;

            Components[i].OnCollision(other);
        }
    }

    internal void DispatchTrigger(Collider other)
    {
        for (int i = 0; i < Components.Count; i++)
        {
            if (Components[i] is Collider) continue;

            Components[i].OnTrigger(other);
        }
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public void DispatchGizmo()
    {
        for (int i = 0; i < Components.Count; i++)
        {
            Components[i]?.OnGizmo();
        }
    }

    // ---------------------------------------------------------------
    // Clonage / instanciation runtime
    // ---------------------------------------------------------------
    public GameObject Instantiate(Scene targetScene, Vector2? position = null)
    {
        string data = SceneSerializer.SerializeObjectTree(this);
        var clone = SceneSerializer.DeserializeObjectTree(data, targetScene)
            ?? throw new InvalidOperationException($"Échec de l'instanciation de '{Name}'.");

        clone.transform.Position = position ?? clone.transform.Position;
        return clone;
    }

    public void Destroy()
    {
        foreach (var c in Components) c.OnDestroy();
        foreach (var child in children.ToList()) child.Destroy();
        Scene?.Remove(this);
    }
}

/// <summary>
/// Transform 3D (repère main gauche, Y vers le haut). Les données locales sont LocalPosition, LocalEulerAngles
/// (degrés, ordre Z-X-Y comme Unity) et LocalScale ; le quaternion en est dérivé (LocalRotation, WorldRotation3).
///
/// L'API 2D historique reste disponible comme VUE sur ces données, pour que le code existant (physique, UI, sprites,
/// animations) continue de fonctionner sans changement :
///   Position = (X, Y) de LocalPosition, Rotation = Z de LocalEulerAngles, Scale = (X, Y) de LocalScale.
/// WorldPosition / WorldRotation / WorldScale (2D) gardent leur calcul d'origine ; leurs équivalents 3D portent le suffixe 3.
/// </summary>
[UnremovableComponent]
public class Transform : Component
{
    public GameObject? Parent { get; private set; }

    // =========================================================================
    // Données locales 3D (sérialisées dans les scènes)
    // =========================================================================

    public Vector3 LocalPosition;

    /// <summary>Rotation locale en degrés (X = tangage, Y = lacet, Z = roulis ; appliqués dans l'ordre Z, X, Y).</summary>
    public Vector3 LocalEulerAngles;

    public Vector3 LocalScale = Vector3.One;

    // =========================================================================
    // Vue 2D historique (non sérialisée : les scènes stockent les champs 3D)
    // =========================================================================

    [HideInInspector]
    public Vector2 Position
    {
        get => new(LocalPosition.X, LocalPosition.Y);
        set { LocalPosition.X = value.X; LocalPosition.Y = value.Y; }
    }

    /// <summary>Rotation locale 2D en degrés = roulis (Z).</summary>
    [HideInInspector]
    public float Rotation
    {
        get => LocalEulerAngles.Z;
        set => LocalEulerAngles.Z = value;
    }

    [HideInInspector]
    public Vector2 Scale
    {
        get => new(LocalScale.X, LocalScale.Y);
        set { LocalScale.X = value.X; LocalScale.Y = value.Y; }
    }

    public virtual Vector2 WorldPosition
    {
        get
        {
            if (Parent == null) return Position;

            var parentTransform = Parent.transform;
            var scaledLocal = Position * parentTransform.WorldScale;
            var rotatedLocal = RotateVector(scaledLocal, parentTransform.WorldRotation);

            return parentTransform.WorldPosition + rotatedLocal;
        }
    }

    public virtual float WorldRotation
    {
        get => Parent != null ? Parent.transform.WorldRotation + Rotation : Rotation;
    }

    public virtual Vector2 WorldScale
    {
        get => Parent != null
            ? Parent.transform.WorldScale * Scale
            : Scale;
    }

    // =========================================================================
    // 3D : rotation, matrices, repère monde
    // =========================================================================

    /// <summary>Rotation locale sous forme de quaternion (dérivée de LocalEulerAngles).</summary>
    public Quaternion LocalRotation
    {
        get => Math3D.EulerToQuaternion(LocalEulerAngles);
        set => LocalEulerAngles = Math3D.QuaternionToEuler(value);
    }

    /// <summary>Matrice locale (convention vecteur-ligne de System.Numerics : échelle * rotation * translation).</summary>
    public Matrix4x4 LocalMatrix =>
        Matrix4x4.CreateScale(LocalScale.ToNumerics())
        * Matrix4x4.CreateFromQuaternion(LocalRotation)
        * Matrix4x4.CreateTranslation(LocalPosition.ToNumerics());

    /// <summary>Matrice locale -> monde, en composant toute la hiérarchie.</summary>
    public Matrix4x4 WorldMatrix =>
        Parent == null ? LocalMatrix : LocalMatrix * Parent.transform.WorldMatrix;

    public Vector3 WorldPosition3 => WorldMatrix.Translation.ToKore();

    public Quaternion WorldRotation3 =>
        Parent == null ? LocalRotation : Quaternion.Concatenate(LocalRotation, Parent.transform.WorldRotation3);

    public Vector3 WorldEulerAngles => Math3D.QuaternionToEuler(WorldRotation3);

    /// <summary>Échelle monde approchée (produit des échelles de la hiérarchie, comme lossyScale d'Unity).</summary>
    public Vector3 WorldScale3 =>
        Parent == null ? LocalScale : Parent.transform.WorldScale3 * LocalScale;

    /// <summary>Axe avant (+Z), droite (+X) et haut (+Y) de l'objet, dans le repère monde.</summary>
    public Vector3 Forward => System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ, WorldRotation3).ToKore();
    public Vector3 Right => System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitX, WorldRotation3).ToKore();
    public Vector3 Up => System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY, WorldRotation3).ToKore();

    // =========================================================================
    // Hiérarchie
    // =========================================================================

    public void SetParent(GameObject? newParent, Scene? scene = null)
    {
        if (newParent == gameObject) return;
        if (newParent != null && newParent.transform.IsDescendantOf(gameObject)) return;

        // Preserve current world position, rotation, and scale
        var worldPos = WorldPosition;
        var worldRot = WorldRotation;
        var worldScale = WorldScale;

        // Hiérarchies "à plat" (rien hors du plan XY, rotation Z seule) : la logique 2D historique est exacte.
        // Dès qu'un maillon utilise Z, une rotation X/Y ou une échelle Z, on conserve la transformation monde 3D complète.
        bool use3D = !IsFlatChain(this) || (newParent != null && !IsFlatChain(newParent.transform));
        Matrix4x4 world3 = use3D ? WorldMatrix : Matrix4x4.Identity;

        // Detach from current parent or scene root
        if (Parent != null)
            Parent.children.Remove(gameObject);
        else if (scene != null)
            scene.RootObjects.Remove(gameObject);

        Parent = newParent;

        // Attach to new parent or scene root
        if (newParent != null)
        {
            newParent.children.Add(gameObject);

            // Recalculate local transforms relative to the new parent
            var parentTransform = newParent.transform;
            var parentScale = parentTransform.WorldScale;

            // Avoid divide-by-zero if parent scale is 0
            var safeParentScale = new Vector2(
                parentScale.X != 0f ? parentScale.X : 0.0001f,
                parentScale.Y != 0f ? parentScale.Y : 0.0001f
            );

            Position = ComputeLocalPosition(worldPos, parentTransform, safeParentScale);
        }
        else
        {
            if (scene != null && !scene.RootObjects.Contains(gameObject))
                scene.RootObjects.Add(gameObject);

            Position = worldPos;
            Rotation = worldRot;
            Scale = worldScale;
        }

        if (use3D) ApplyWorldMatrix(world3);
    }

    /// <summary>Recalcule les valeurs locales pour que l'objet garde la matrice monde donnée sous son parent actuel.</summary>
    void ApplyWorldMatrix(Matrix4x4 world)
    {
        Matrix4x4 local = world;

        if (Parent != null)
        {
            if (!Matrix4x4.Invert(Parent.transform.WorldMatrix, out var inverseParent)) return;
            local = world * inverseParent;
        }

        // Échoue sur une matrice dégénérée (échelle nulle...) : on garde alors le résultat 2D déjà calculé.
        if (!Matrix4x4.Decompose(local, out var scale, out var rotation, out var translation)) return;

        LocalPosition = translation.ToKore();
        LocalRotation = rotation;
        LocalScale = scale.ToKore();
    }

    /// <summary>Vrai si ce transform et tous ses ancêtres restent dans le plan XY (ou si un RectTransform est en jeu : UI, logique 2D).</summary>
    static bool IsFlatChain(Transform t)
    {
        for (var c = t; c != null; c = c.Parent?.transform)
        {
            if (c is KoreEngine.UI.RectTransform) return true;
            if (c.LocalPosition.Z != 0f || c.LocalEulerAngles.X != 0f || c.LocalEulerAngles.Y != 0f || c.LocalScale.Z != 1f)
                return false;
        }
        return true;
    }

    protected virtual Vector2 ComputeLocalPosition(Vector2 worldPos, Transform parentTransform, Vector2 safeParentScale)
    {
        var deltaPos = worldPos - parentTransform.WorldPosition;
        var unrotatedPos = RotateVector(deltaPos, -parentTransform.WorldRotation);
        return unrotatedPos / safeParentScale;
    }

    /// Reprend la hiérarchie et les valeurs locales d'un Transform remplacé.
    internal void AdoptFrom(Transform old)
    {
        Parent = old.Parent;
        LocalPosition = old.LocalPosition;
        LocalEulerAngles = old.LocalEulerAngles;
        LocalScale = old.LocalScale;
    }

    public bool IsDescendantOf(GameObject ancestor)
    {
        var p = Parent;
        while (p != null)
        {
            if (p == ancestor) return true;
            p = p.transform.Parent;
        }
        return false;
    }

    public void Translate(Vector2 translation)
    {
        Position += translation;
    }

    public void Translate(Vector3 translation)
    {
        LocalPosition += translation;
    }

    public void Rotate(float angle)
    {
        Rotation += angle;
    }

    private static Vector2 RotateVector(Vector2 v, float angleDegrees)
    {
        float radians = angleDegrees * (MathF.PI / 180f);
        float cos = MathF.Cos(radians);
        float sin = MathF.Sin(radians);
        return new Vector2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
    }

    /// <summary>
    /// Relie parent/enfant sans modifier Position/Rotation/Scale. Réservé au chargement de scène.
    /// </summary>
    internal void AttachToParentKeepLocal(GameObject parent, Scene scene)
    {
        if (parent == gameObject || parent.transform.IsDescendantOf(gameObject)) return;

        if (Parent != null) Parent.children.Remove(gameObject);
        else scene.RootObjects.Remove(gameObject);

        Parent = parent;
        parent.children.Add(gameObject);
    }

    // =========================================================================
    // Scènes : lecture des anciens fichiers (Position / Rotation / Scale en 2D)
    // =========================================================================

    /// <summary>
    /// Les scènes et prefabs enregistrés avant la 3D contiennent "Position: x, y", "Rotation: r" et "Scale: x, y".
    /// Ces clés ne correspondent plus à un champ sérialisé : le sérialiseur nous les remet ici.
    /// </summary>
    public override void Deserialize(List<string> extraLines)
    {
        foreach (var line in extraLines)
        {
            int colon = line.IndexOf(':');
            if (colon < 0) continue;

            string key = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();

            switch (key)
            {
                case "Position" when TryParseVector2(value, out var p): Position = p; break;
                case "Scale" when TryParseVector2(value, out var s): Scale = s; break;
                case "Rotation" when float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var r): Rotation = r; break;
            }
        }
    }

    static bool TryParseVector2(string value, out Vector2 result)
    {
        result = default;
        var parts = value.Split(',');
        if (parts.Length < 2) return false;

        var inv = CultureInfo.InvariantCulture;
        if (!float.TryParse(parts[0].Trim(), NumberStyles.Float, inv, out float x)) return false;
        if (!float.TryParse(parts[1].Trim(), NumberStyles.Float, inv, out float y)) return false;

        result = new Vector2(x, y);
        return true;
    }

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new Vector3Field { Label = "Position", Get = () => LocalPosition, Set = v => LocalPosition = v };
        yield return new Vector3Field { Label = "Rotation", Get = () => LocalEulerAngles, Set = v => LocalEulerAngles = v, Speed = 0.5f };
        yield return new Vector3Field { Label = "Scale", Get = () => LocalScale, Set = v => LocalScale = v };
    }
}
