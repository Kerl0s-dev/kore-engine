namespace KoreEngine;

public class Scene
{
    public string Name { get; set; } = "New Scene";

    // Objets RACINE uniquement (sans parent).
    // Les enfants sont stockés sur leur parent, traversés récursivement.
    public List<GameObject> RootObjects = new();

    // Tous les objets de la scène, aplatis — utile pour la physique,
    // les lookups, etc.
    public IEnumerable<GameObject> AllObjects => Flatten(RootObjects);

    public CollisionSystem Collisions = new();

    /// <summary>Réglages globaux de la scène (skybox...), sauvegardés avec elle.</summary>
    public SceneEnvironment Environment = new();

    /// <summary>
    /// Vue de l'éditeur sauvegardée avec la scène (caméra de la Scene view). Null tant qu'aucune n'a été enregistrée.
    /// Remplie par l'éditeur à chaque sauvegarde ; le jeu l'ignore.
    /// </summary>
    public SceneEditorView? EditorView;

    Camera? camera;
    public Camera Camera
    {
        get => camera ?? throw new InvalidOperationException($"La scène '{Name}' n'a pas de Camera.");
        set
        {
            camera = value;
            Camera.Main = value;
        }
    }

    public void FindCamera()
    {
        foreach (var obj in AllObjects)
        {
            var cam = obj.GetComponent<Camera>();
            if (cam != null) { Camera = cam; return; }
        }

        var camObj = new GameObject { Name = "Main Camera" };
        camObj.AddComponent<Transform>();
        camObj.AddComponent<Camera>();
        Add(camObj);
        Camera = camObj.GetComponent<Camera>()!;
    }

    // ---------------------------------------------------------------
    // Ajout / Suppression (niveau racine)
    // ---------------------------------------------------------------

    /// <summary>Ajoute un objet en tant qu'objet racine de la scène.</summary>
    public void Add(GameObject obj)
    {
        obj.Scene = this;
        RootObjects.Add(obj);
        RegisterColliders(obj);
    }

    /// <summary>
    /// Supprime un objet et TOUS ses descendants de la scène.
    /// Si l'objet est enfant d'un autre, il est aussi détaché de son parent.
    /// </summary>
    public void Remove(GameObject obj)
    {
        // Appelle OnDestroy() sur l'objet et tous ses descendants avant de les
        // détacher pour que Owner et la hiérarchie restent valides pendant
        // que les composants nettoient leurs ressources.
        DestroyRecursive(obj);

        // Si l'objet a un parent, on le détache pour qu'il ne figure plus 
        // dans les enfants de ce parent.
        if (obj.transform.Parent != null)
        {
            obj.transform.SetParent(null, this);
        }

        // On le retire définitivement de la liste des objets racines de la scène
        // (SetParent(null) vient de l'y ajouter, ou il y était déjà).
        RootObjects.Remove(obj);

        // Désenregistrer la physique
        UnregisterColliders(obj);
    }

    // ---------------------------------------------------------------
    // Update / Render
    // ---------------------------------------------------------------

    public void Start()
    {
        foreach (var obj in AllObjects)
            foreach (var c in obj.Components)
                c.Start();
    }

    public void Update()
    {
        var all = ActiveObjects.ToList();

        // Passe 1 : tous les composants sauf PhysicsBody
        // (input, controllers, animations, state machines...)
        // Doit tourner AVANT PhysicsBody pour que MovementController
        // calcule la vélocité que PhysicsBody va ensuite appliquer,
        // et que les transitions d'animation lisent un état cohérent.
        foreach (var obj in all)
            foreach (var c in obj.Components)
                if (c is not PhysicsBody)
                    c.Update();

        // Passe 2 : PhysicsBody — applique la vélocité calculée en passe 1
        // et intègre la gravité. IsGrounded est reset ici à false,
        // rétabli par Collisions.Update en passe 3.
        foreach (var obj in all)
            obj.GetComponent<PhysicsBody>()?.Update();

        // Passe 3 : résolution des collisions — met à jour IsGrounded,
        // corrige les positions après pénétration.
        Collisions.Update();
    }

    readonly RenderQueue renderQueue = new();

    /// <summary>Monde (renderers triés et culling) puis overlay (UI). Pour un rendu complet sans post-processing.</summary>
    public void Render(Renderer renderer)
    {
        RenderWorld(renderer);
        RenderOverlay(renderer);
    }

    /// <summary>Renderers du monde : culling, tri par Sorting Layer / Order in Layer, dessin.</summary>
    public void RenderWorld(Renderer renderer)
    {
        renderer.SetLighting(SceneLighting.Collect(this));

        // Le ciel passe en premier, derrière tout le reste (caméra en perspective uniquement)
        if (Camera is { } camera)
            renderer.DrawSkybox(camera, Environment);

        renderQueue.RenderWorld(this, renderer, Camera);
    }

    /// <summary>Composants dessinés par-dessus le monde (UI), dans l'ordre de la hiérarchie.</summary>
    public void RenderOverlay(Renderer renderer)
    {
        var cam = Camera;
        foreach (var obj in RootObjects)
            obj.RenderOverlay(renderer, cam);
    }

    // ---------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------

    static IEnumerable<GameObject> Flatten(IEnumerable<GameObject> objects)
    {
        foreach (var obj in objects)
        {
            yield return obj;
            foreach (var desc in Flatten(obj.children))
                yield return desc;
        }
    }

    public IEnumerable<GameObject> ActiveObjects => FlattenActive(RootObjects);

    static IEnumerable<GameObject> FlattenActive(IEnumerable<GameObject> objects)
    {
        foreach (var obj in objects)
        {
            if (!obj.Enabled) continue;
            yield return obj;
            foreach (var desc in FlattenActive(obj.children))
                yield return desc;
        }
    }

    /// <summary>
    /// Rescanne tous les objets de la scène et enregistre leurs colliders.
    /// Nécessaire après un chargement depuis fichier, où les composants sont
    /// attachés APRÈS que les objets aient été ajoutés via Add() — donc le
    /// Collider n'existait pas encore au moment du premier enregistrement.
    /// </summary>
    public void RefreshColliders()
    {
        foreach (var obj in RootObjects)
            RegisterColliders(obj);
    }

    /// <summary>
    /// Enregistre récursivement les colliders de CET objet et de ses
    /// descendants (pas ceux du reste de la scène). Utilisé par
    /// RefreshColliders() (tout réenregistrer après un chargement complet)
    /// et par SceneSerializer.DeserializeObjectTree (n'enregistrer QUE le
    /// sous-arbre nouvellement cloné, sans toucher aux colliders déjà
    /// enregistrés du reste de la scène).
    /// </summary>
    public void RegisterColliders(GameObject obj)
    {
        var collider = obj.GetComponent<Collider>();
        if (collider != null) Collisions.Register(collider);
        foreach (var child in obj.children) RegisterColliders(child);
    }

    void UnregisterColliders(GameObject obj)
    {
        var collider = obj.GetComponent<Collider>();
        if (collider != null) Collisions.Unregister(collider);
        foreach (var child in obj.children) UnregisterColliders(child);
    }

    /// <summary>
    /// Appelle OnDestroy() sur tous les composants de cet objet et de ses
    /// descendants, récursivement. Utilisé par Remove() (suppression ciblée)
    /// et par SceneManager (remplacement/déchargement complet de la scène).
    /// </summary>
    static void DestroyRecursive(GameObject obj)
    {
        foreach (var c in obj.Components)
            c.OnDestroy();
        foreach (var child in obj.children)
            DestroyRecursive(child);
    }

    /// <summary>
    /// Appelle OnDestroy() sur tous les composants de la scène. À appeler avant
    /// qu'une scène ne soit remplacée ou déchargée (voir SceneManager), pour
    /// que les composants libèrent leurs ressources natives (handles audio,
    /// textures allouées manuellement, etc.) avant de disparaître.
    /// </summary>
    public void DestroyAll()
    {
        foreach (var obj in RootObjects)
            DestroyRecursive(obj);
    }
}

/// <summary>Vue de l'éditeur (caméra de la Scene view), sauvegardée avec la scène. Le jeu l'ignore.</summary>
public class SceneEditorView
{
    public bool Is3D = true;

    // 3D : la caméra est placée à Distance derrière Pivot, orientée par Yaw / Pitch (degrés)
    public Vector3 Pivot;
    public float Yaw;
    public float Pitch;
    public float Distance = 8f;

    // 2D : position de la vue et zoom
    public Vector2 Position;
    public float Zoom = 1f;
}

/// <summary>
/// Réglages globaux d'une scène, sauvegardés avec elle : pour l'instant la skybox, un cubemap de 6 images
/// dessiné derrière le monde par les caméras en perspective.
/// </summary>
public class SceneEnvironment
{
    #region Skybox
    public const int SkyboxFaceCount = 6;

    /// <summary>Noms des faces, dans l'ordre attendu par le GPU : +X, -X, +Y, -Y, +Z, -Z.</summary>
    public static readonly string[] SkyboxFaceNames =
        { "Right (+X)", "Left (-X)", "Top (+Y)", "Bottom (-Y)", "Front (+Z)", "Back (-Z)" };

    /// <summary>Chemins d'assets des 6 faces (.png / .bmp carrés, tous de même taille), dans l'ordre de SkyboxFaceNames.</summary>
    public string[] SkyboxFaces = { "", "", "", "", "", "" };

    /// <summary>Teinte multipliée à la skybox (blanc = couleurs d'origine).</summary>
    public Color SkyboxTint = Color.White;

    /// <summary>Rotation de la skybox autour de l'axe vertical, en degrés.</summary>
    public float SkyboxRotation;

    /// <summary>Vrai quand les 6 faces sont renseignées.</summary>
    public bool HasSkybox
    {
        get
        {
            foreach (var face in SkyboxFaces)
                if (string.IsNullOrEmpty(face)) return false;
            return true;
        }
    }

    /// <summary>Vrai quand au moins une face est renseignée (la skybox est alors écrite dans le fichier de scène).</summary>
    public bool HasAnySkyboxFace
    {
        get
        {
            foreach (var face in SkyboxFaces)
                if (!string.IsNullOrEmpty(face)) return true;
            return false;
        }
    }
    #endregion

    #region Lighting
    public Color Ambient = new(40, 40, 67);
    public float AmbientIntensity = 1f;
    #endregion
}

public static class SceneManager
{
    public static int ViewportWidth { get; set; }
    public static int ViewportHeight { get; set; }
    public static float ViewportMouseX { get; set; }
    public static float ViewportMouseY { get; set; }
    public static bool ViewportMouseInBounds { get; set; }

    // registre : nom de scène -> chemin absolu du fichier .kscene
    static Dictionary<string, string> registry = new();
    static Scene? current;
    static Scene? next;
    static string? currentSceneName;
    static string? currentScenePath; // chemin réel du fichier chargé, pour un save à la bonne place

    /// <summary>
    /// Déclenché juste avant qu'une scène soit chargée ou déchargée. Permet
    /// à l'Editor de réagir (ex: vider la sélection courante) sans que
    /// SceneManager ait besoin de connaître l'existence d'EditorSelection.
    /// </summary>
    public static event Action? OnSceneChanging;

    /// <summary>
    /// Déclenché juste avant l'écriture de la scène courante sur disque. Permet à l'Editor d'y déposer
    /// des données qui ne vivent pas dans la scène (ex : la caméra de la Scene view).
    /// </summary>
    public static event Action<Scene>? OnSceneSaving;

    /// <summary>
    /// Racine du dossier Assets. Par défaut, à côté de l'exécutable — c'est
    /// ce qui convient à un jeu buildé. L'Editor écrase cette valeur au
    /// démarrage avec le vrai chemin du projet (voir EditorWindow).
    /// </summary>
    public static string AssetsDirectory { get; set; } =
        Path.Combine(AppContext.BaseDirectory, "Assets");

    public static Scene? Current => current;
    public static string? CurrentSceneName => currentSceneName;
    public static string? CurrentScenePath => currentScenePath;

    public static bool SaveLocked { get; set; }

    public static void ScanAndRegisterScenes()
    {
        registry.Clear();

        if (!Directory.Exists(AssetsDirectory)) return;

        foreach (var file in Directory
            .GetFiles(AssetsDirectory, "*.kscene", SearchOption.AllDirectories)
            .OrderBy(f => f))
        {
            string name = Path.GetFileNameWithoutExtension(file);

            if (registry.ContainsKey(name))
            {
                Logger.Warning(
                    $"[SceneManager] Deux scènes portent le nom '{name}' " +
                    $"— '{registry[name]}' sera écrasée par '{file}' dans le registre. " +
                    "Renommez l'une des deux pour éviter toute ambiguïté.");
            }

            registry[name] = file;
        }
    }

    public static void LoadScene(string name)
    {
        if (!registry.TryGetValue(name, out var path))
            throw new Exception($"Scene '{name}' not registered.");

        LoadSceneFromFile(path);
    }

    public static void LoadSceneFromFile(string path)
    {
        // Sauvegarde la scène courante avant de charger la nouvelle, si elle existe
        if (current != null)
            SaveCurrentScene();

        next = SceneSerializer.LoadScene(path);
        currentSceneName = Path.GetFileNameWithoutExtension(path);
        currentScenePath = path;
        OnSceneChanging?.Invoke();
    }

    public static void SaveCurrentScene()
    {
        if (SaveLocked || current == null) return;

        // Sauvegarde à l'emplacement d'origine si connu (scène chargée
        // depuis un sous-dossier), sinon fallback à la racine Assets
        // pour une toute nouvelle scène jamais sauvegardée.
        string path = currentScenePath
            ?? Path.Combine(AssetsDirectory, $"{currentSceneName ?? current.Name}.kscene");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        OnSceneSaving?.Invoke(current);
        SceneSerializer.SaveScene(current, path);
        currentScenePath = path;
    }

    /// <summary>
    /// À appeler après tout renommage de fichier/dossier dans Assets/, pour que
    /// la scène chargée (ou son dossier parent) suive si elle est concernée.
    /// </summary>
    public static void NotifyPathRenamed(string oldPath, string newPath)
    {
        if (currentScenePath == null) return;

        if (string.Equals(currentScenePath, oldPath, StringComparison.OrdinalIgnoreCase))
        {
            currentScenePath = newPath;
            currentSceneName = Path.GetFileNameWithoutExtension(newPath);
        }
        else if (currentScenePath.StartsWith(oldPath + Path.DirectorySeparatorChar,
                     StringComparison.OrdinalIgnoreCase))
        {
            // Le dossier renommé est un parent de la scène courante
            currentScenePath = newPath + currentScenePath.Substring(oldPath.Length);
            currentSceneName = Path.GetFileNameWithoutExtension(currentScenePath);
        }
    }

    public static IEnumerable<string> SceneFiles()
    {
        if (!Directory.Exists(AssetsDirectory)) return Enumerable.Empty<string>();
        return Directory
            .GetFiles(AssetsDirectory, "*.kscene", SearchOption.AllDirectories)
            .OrderBy(f => f);
    }

    public static void ApplyPendingScene()
    {
        if (next == null) return;
        current = next;
        current.FindCamera();

        next = null;
    }

    public static void Update()
        => current?.Update();

    public static void NotifyStart()
        => current?.Start();

    public static void UnloadScene()
    {
        current?.DestroyAll();
        current = null;
        currentSceneName = null;
        currentScenePath = null;
        OnSceneChanging?.Invoke();
    }

    public static void Render(Renderer renderer)
        => current?.Render(renderer);

    public static void RenderWorld(Renderer renderer)
        => current?.RenderWorld(renderer);

    public static void RenderOverlay(Renderer renderer)
        => current?.RenderOverlay(renderer);
}
