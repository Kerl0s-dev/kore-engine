using System.Numerics;
using ImGuiNET;
using SDL3;

namespace KoreEngine;

public enum GizmoMode { Move, Rotate, Scale }
public enum GizmoSpace { Local, World }

/// <summary>
/// Source de vérité unique pour la sélection courante dans l'éditeur.
/// HierarchyPanel écrit dedans, InspectorPanel lit dedans.
/// Statique pour éviter de faire passer une référence partout.
///
/// Deux sélections mutuellement exclusives : un objet de la scène (Selected) ou un asset du
/// Project Panel (SelectedAssetPath). Sélectionner l'un vide l'autre.
/// </summary>
public static class EditorSelection
{
    static EditorSelection()
    {
        // SceneManager ne connaît pas EditorSelection (Runtime ne doit
        // rien savoir de l'Editor) — c'est l'Editor qui s'abonne pour
        // vider la sélection à chaque changement de scène.
        SceneManager.OnSceneChanging += () => { Selected = null; SceneSelected = false; };
    }

    static GameObject? selected;
    static string? selectedAssetPath;
    static bool sceneSelected;

    public static GameObject? Selected
    {
        get => selected;
        set { selected = value; if (value != null) { selectedAssetPath = null; sceneSelected = false; } }
    }

    /// <summary>
    /// Vrai quand la scène elle-même (ligne en tête de la Hierarchy) est sélectionnée :
    /// l'Inspector affiche alors ses réglages globaux (skybox...).
    /// </summary>
    public static bool SceneSelected
    {
        get => sceneSelected;
        set { sceneSelected = value; if (value) { selected = null; selectedAssetPath = null; } }
    }

    /// <summary>Chemin complet de l'asset sélectionné dans le Project Panel (null = aucun).</summary>
    public static string? SelectedAssetPath
    {
        get => selectedAssetPath;
        set { selectedAssetPath = value; if (value != null) { selected = null; sceneSelected = false; } }
    }

    // Objet en cours de drag depuis la hiérarchie — lu par InspectorPanel
    // pour les champs de type GameObject/Component assignables par drop.
    public static GameObject? DraggedObject { get; set; }

    public static void ClearIfDeleted(GameObject obj)
    {
        if (Selected == obj) Selected = null;
        if (DraggedObject == obj) DraggedObject = null;
    }

    public static GizmoMode ActiveGizmoMode { get; set; } = GizmoMode.Move;
    public static GizmoSpace ActiveGizmoSpace { get; set; } = GizmoSpace.World;
}

/// <summary>
/// Lien entre la caméra de la Scene view et les scènes : la vue est écrite dans la scène à chaque sauvegarde
/// (SceneManager.OnSceneSaving) et remise en place quand on ouvre une autre scène.
/// Recharger la MÊME scène (Stop du Play, hot-reload des scripts) ne touche pas à la caméra.
/// </summary>
public static class EditorSceneView
{
    static string? restoredPath;

    /// <summary>À appeler à chaque image, juste après SceneManager.ApplyPendingScene().</summary>
    public static void Update(EditorCamera camera)
    {
        var scene = SceneManager.Current;
        string? path = SceneManager.CurrentScenePath;
        if (scene == null || path == null) return;   // entre deux scènes

        if (string.Equals(path, restoredPath, StringComparison.OrdinalIgnoreCase)) return;
        restoredPath = path;

        // Scène sans vue enregistrée : la caméra reste où elle est
        if (scene.EditorView is { } view)
            camera.ApplyView(view);
    }

    public static void Capture(Scene scene, EditorCamera camera) => scene.EditorView = camera.CaptureView();
}

/// <summary>
/// Panels de l'éditeur que l'on peut fermer (bouton × de l'onglet) puis rouvrir (menu Window).
/// Les panels fermés sont notés dans Library/panels.txt : ils le restent à la prochaine ouverture du projet.
/// </summary>
public static class EditorPanels
{
    /// <summary>Titres des panels, dans l'ordre du menu Window.</summary>
    public static readonly string[] All =
        { "Hierarchy", "Inspector", "Project", "Console", "Scene", "Game", "UI Editor", "Timeline", "Animation Preview" };

    static readonly HashSet<string> closed = new();
    static bool loaded;

    static string FilePath => Path.Combine(ProjectContext.LibraryDirectory, "panels.txt");

    public static bool IsOpen(string title)
    {
        EnsureLoaded();
        return !closed.Contains(title);
    }

    public static void SetOpen(string title, bool open)
    {
        EnsureLoaded();
        if (open ? closed.Remove(title) : closed.Add(title))
            Save();
    }

    public static void ShowAll()
    {
        EnsureLoaded();
        if (closed.Count == 0) return;

        closed.Clear();
        Save();
    }

    /// <summary>
    /// Ouvre la fenêtre d'un panel avec son bouton de fermeture (×). À appeler seulement si IsOpen(title) est vrai.
    /// Retourne ce que retourne ImGui.Begin (false = onglet caché) ; ImGui.End() reste à appeler dans tous les cas.
    /// </summary>
    public static bool Begin(string title)
    {
        bool open = true;
        bool visible = ImGui.Begin(title, ref open);
        if (!open) SetOpen(title, false);
        return visible;
    }

    static void EnsureLoaded()
    {
        if (loaded || !ProjectContext.IsOpen) return;
        loaded = true;

        try
        {
            if (!File.Exists(FilePath)) return;

            foreach (var line in File.ReadAllLines(FilePath))
                if (line.Trim() is { Length: > 0 } title)
                    closed.Add(title);
        }
        catch (Exception ex)
        {
            Logger.Warning($"[Éditeur] Lecture des panels fermés impossible : {ex.Message}");
        }
    }

    static void Save()
    {
        if (!ProjectContext.IsOpen) return;

        try
        {
            Directory.CreateDirectory(ProjectContext.LibraryDirectory);
            File.WriteAllLines(FilePath, closed);
        }
        catch (Exception ex)
        {
            Logger.Warning($"[Éditeur] Sauvegarde des panels fermés impossible : {ex.Message}");
        }
    }
}

/// <summary>
/// Projet ouvert dans l'éditeur. L'éditeur est un exécutable unique pour tous les projets :
/// le Hub le lance avec "--project &lt;dossier&gt;", et tout ce qui dépendait jusqu'ici du dossier
/// courant (racine du projet, imgui.ini, scripts compilés) part de cette racine.
/// </summary>
public static class ProjectContext
{
    /// <summary>Dossier racine du projet (celui qui contient Assets/).</summary>
    public static string Root { get; private set; } = "";

    /// <summary>Nom du projet : celui de son dossier (le Hub crée le dossier à ce nom).</summary>
    public static string Name { get; private set; } = "";

    public static bool IsOpen => Root.Length > 0;

    public static string AssetsDirectory => Path.Combine(Root, "Assets");

    /// <summary>Fichiers générés par l'éditeur (scripts compilés...), à ne pas versionner.</summary>
    public static string LibraryDirectory => Path.Combine(Root, "Library");

    public static void Open(string projectPath)
    {
        Root = Path.GetFullPath(projectPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        Name = Path.GetFileName(Root);

        // ImGui écrit imgui.ini dans le dossier courant : chaque projet garde ainsi sa propre disposition de fenêtres
        Directory.SetCurrentDirectory(Root);

        MigrateLegacyLayout();
    }

    // Avant l'éditeur unique, imgui.ini vivait dans bin/Release/net10.0 du projet : on le récupère une fois
    static void MigrateLegacyLayout()
    {
        string layout = Path.Combine(Root, "imgui.ini");
        string legacy = Path.Combine(Root, "bin", "Release", "net10.0", "imgui.ini");

        if (!File.Exists(layout) && File.Exists(legacy))
        {
            try { File.Copy(legacy, layout); }
            catch { /* disposition par défaut : pas bloquant */ }
        }
    }
}

/// <summary>
/// Cache des icônes de l'éditeur chargées depuis Assets/Editor/Icons/.
/// Convention : folder.png, cs.png, kscene.png, wav.png, png.png, default.png
/// Si une icône est manquante, retourne IntPtr.Zero (fallback vers le placeholder).
/// </summary>
public static class EditorIcons
{
    static Renderer? renderer;
    static readonly Dictionary<string, IntPtr> icons = new();

    // Noms de fichiers à charger (sans extension .png)
    static readonly string[] IconNames =
    {
        "default", "folder",                               // Base
        "cs", "kscene", "kprefab",                         // Scripts, scènes, prefabs
        "audio", "font", "animation", "shader",            // Catégories d'assets
        "play", "stop", "pause", "step", "local", "world", // Boutons de l'éditeur
        "camera"                                           // Gizmos
    };

    // Extension (sans point, minuscules) -> nom d'icône. Absente = même nom que l'extension.
    static readonly Dictionary<string, string> ExtensionToIcon = new()
    {
        ["wav"] = "audio",
        ["mp3"] = "audio",
        ["ogg"] = "audio",
        ["flac"] = "audio",
        ["ttf"] = "font",
        ["otf"] = "font",
        ["kanim"] = "animation"
    };

    /// <summary>Retourne l'icône exacte, ou IntPtr.Zero — sans repli vers "default".</summary>
    public static IntPtr GetExact(string name) =>
        icons.TryGetValue(name.ToLowerInvariant(), out var t) ? t : IntPtr.Zero;

    public static void Init(Renderer r)
    {
        renderer = r;
        LoadAll();
    }

    static void LoadAll()
    {
        if (renderer == null) return;

        // Les icônes vivent à côté de l'exécutable de l'éditeur, pas dans le projet
        string root = Path.Combine(AppContext.BaseDirectory, "Icons");
        if (!Directory.Exists(root))
        {
            Logger.Warning($"[EditorIcons] Dossier d'icônes introuvable : {root}");
            return;
        }

        foreach (var name in IconNames)
        {
            string path = Path.Combine(root, $"{name}.png");
            if (!File.Exists(path)) continue;

            try
            {
                var tex = renderer.LoadTexture(path);
                if (tex != IntPtr.Zero)
                {
                    SDL.SetTextureScaleMode(tex, SDL.ScaleMode.Linear);
                    icons[name] = tex;
                }
            }
            catch { /* icône manquante ou invalide, on ignore */ }
        }
    }

    /// <summary>
    /// Retourne l'icône pour une extension donnée (sans le point).
    /// Retourne l'icône "default" si l'extension n'a pas d'icône dédiée.
    /// Retourne IntPtr.Zero si aucune icône n'est disponible.
    /// </summary>
    public static IntPtr Get(string extOrName)
    {
        string key = extOrName.ToLowerInvariant().TrimStart('.');
        if (ExtensionToIcon.TryGetValue(key, out var mapped)) key = mapped;

        if (icons.TryGetValue(key, out var tex)) return tex;
        if (icons.TryGetValue("default", out var def)) return def;
        return IntPtr.Zero;
    }

    public static IntPtr Folder =>
        icons.TryGetValue("folder", out var t) ? t : IntPtr.Zero;
}

/// <summary>Couleurs et mesures partagées par les widgets maison (gris neutre, cohérentes avec InitializeImGUIStyle).</summary>
public static class EditorTheme
{
    public static readonly System.Numerics.Vector4 Transparent = new(0f, 0f, 0f, 0f);
    public static readonly System.Numerics.Vector4 Hover = new(0.29f, 0.29f, 0.29f, 1f);
    public static readonly System.Numerics.Vector4 Pressed = new(0.17f, 0.17f, 0.17f, 1f);
    public static readonly System.Numerics.Vector4 Selected = new(0.36f, 0.36f, 0.36f, 1f);
    public static readonly System.Numerics.Vector4 SelectedHover = new(0.42f, 0.42f, 0.42f, 1f);
    public const float Rounding = 5f;
}

public class Widgets
{
    /// <summary>
    /// Bouton icône "fantôme" : fond transparent au repos, gris au survol, plus clair quand l'état est actif
    /// (ex : Play en cours). La taille (FramePadding) reste celle du thème pour ne pas décaler la barre d'outils.
    /// </summary>
    public static bool IconButton(string iconName, float size, bool highlighted = false)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, EditorTheme.Rounding);
        ImGui.PushStyleColor(ImGuiCol.Button, highlighted ? EditorTheme.Selected : EditorTheme.Transparent);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, highlighted ? EditorTheme.SelectedHover : EditorTheme.Hover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, EditorTheme.Pressed);

        bool clicked;
        IntPtr icon = EditorIcons.Get(iconName);

        if (icon != IntPtr.Zero)
        {
            clicked = ImGui.ImageButton($"##{iconName}", icon, new System.Numerics.Vector2(size, size));
        }
        else
        {
            // Fallback si l'icône n'existe pas encore sur disque
            clicked = ImGui.Button(iconName.Substring(0, 1).ToUpper(), new System.Numerics.Vector2(size, 0));
        }

        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar();

        return clicked;
    }

    /// <summary>
    /// Icône + texte cliquables d'un seul bloc, avec fond arrondi au survol / à l'appui / quand il est sélectionné.
    /// </summary>
    public static bool IconTextButton(string iconName, float size, bool highlighted = false)
    {
        const float padX = 8f, padY = 4f;   // marge intérieure autour de l'icône et du texte

        float gap = ImGui.GetStyle().ItemInnerSpacing.X;
        float lineHeight = ImGui.GetTextLineHeight();
        var itemSize = new System.Numerics.Vector2(
            padX * 2 + size + gap + ImGui.CalcTextSize(iconName).X,
            padY * 2 + Math.Max(size, lineHeight));

        // La zone cliquable est posée en premier : c'est elle qui donne l'état survol / appui avant de dessiner le fond.
        var min = ImGui.GetCursorScreenPos();
        var max = min + itemSize;
        bool clicked = ImGui.InvisibleButton($"##btn_{iconName}", itemSize);
        bool hovered = ImGui.IsItemHovered();
        bool held = ImGui.IsItemActive();

        var drawList = ImGui.GetWindowDrawList();

        if (held)
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(EditorTheme.Pressed), EditorTheme.Rounding);
        else if (hovered)
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(highlighted ? EditorTheme.SelectedHover : EditorTheme.Hover), EditorTheme.Rounding);
        else if (highlighted)
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(EditorTheme.Selected), EditorTheme.Rounding);

        uint textColor = ImGui.GetColorU32(ImGuiCol.Text);
        var iconMin = new System.Numerics.Vector2(min.X + padX, min.Y + (itemSize.Y - size) * 0.5f);

        IntPtr icon = EditorIcons.Get(iconName);
        if (icon != IntPtr.Zero)
        {
            drawList.AddImage(icon, iconMin, iconMin + new System.Numerics.Vector2(size, size));
        }
        else
        {
            // Fallback si l'icône n'existe pas : une lettre centrée dans le carré de l'icône
            string fallbackText = !string.IsNullOrEmpty(iconName) ? iconName.Substring(0, 1).ToUpper() : "?";
            var letterSize = ImGui.CalcTextSize(fallbackText);
            drawList.AddText(iconMin + (new System.Numerics.Vector2(size, size) - letterSize) * 0.5f, textColor, fallbackText);
        }

        var textPos = new System.Numerics.Vector2(iconMin.X + size + gap, min.Y + (itemSize.Y - lineHeight) * 0.5f);
        drawList.AddText(textPos, textColor, iconName);

        return clicked;
    }
}

/// <summary>
/// Caméra de l'éditeur, indépendante de la caméra de jeu : jamais attachée à un GameObject.
///
/// Deux modes :
///  - 2D (par défaut) : orthographique, vue de face (regarde +Z). Pan et zoom comme avant, pilotés par ScenePanel.
///  - 3D : perspective, qui tourne autour d'un pivot (orbite) ou se déplace librement (vol).
///    L'état est (Pivot, Yaw, Pitch, Distance) : la caméra est placée à Distance derrière le pivot.
/// </summary>
public class EditorCamera : Camera
{
    public bool Is3D { get; private set; } = true; // true = perspective, false = orthographique

    /// <summary>Point regardé et centre de l'orbite (monde).</summary>
    public Vector3 Pivot;

    /// <summary>Lacet en degrés (rotation autour de Y).</summary>
    public float Yaw;

    /// <summary>Tangage en degrés : positif = regarde vers le bas (convention Unity).</summary>
    public float Pitch;

    /// <summary>Distance caméra - pivot.</summary>
    public float Distance = 8f;

    public const float PitchLimit = 89f;
    const float MinDistance = 0.05f;
    const float MaxDistance = 5000f;

    public EditorCamera(int viewWidth, int viewHeight) : base(viewWidth, viewHeight)
    {
        FieldOfView = 60f;
        NearClip = 0.05f;
        FarClip = 2000f;
    }

    Quaternion Orientation => Math3D.EulerToQuaternion(new Vector3(Pitch, Yaw, 0f));

    public Vector3 Forward => System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ, Orientation).ToKore();
    public Vector3 Right => System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitX, Orientation).ToKore();
    public Vector3 Up => System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY, Orientation).ToKore();

    float TanHalfFov => MathF.Tan(FieldOfView * 0.5f * Math3D.Deg2Rad);

    public void Reset()
    {
        if (Is3D)
        {
            Pivot = Vector3.Zero;
            Yaw = 0f;
            Pitch = 20f;
            Distance = 8f;
            ApplyOrbit();
        }
        else
        {
            Position = Vector2.Zero;
            Zoom = 1f;
        }
    }

    /// <summary>
    /// Bascule 2D / 3D en gardant le même cadrage : la vue 3D de départ regarde de face, à la distance où la
    /// perspective montre la même hauteur que la vue orthographique ; le retour 2D fait l'inverse.
    /// </summary>
    public void SetMode3D(bool enable)
    {
        if (enable == Is3D) return;

        if (enable)
        {
            float halfHeight = ViewHeight > 0 && Zoom > 0f ? ViewHeight / (2f * Zoom * Renderer.PixelsPerUnit) : OrthographicSize;

            Pivot = new Vector3(Position.X, Position.Y, 0f);
            Distance = Math.Clamp(halfHeight / TanHalfFov, 0.5f, MaxDistance);
            Yaw = 0f;
            Pitch = 0f;
            Projection = CameraProjection.Perspective;
            Is3D = true;
            ApplyOrbit();
        }
        else
        {
            float halfHeight = Distance * TanHalfFov;

            Projection = CameraProjection.Orthographic;
            Is3D = false;
            EulerAngles = Vector3.Zero;
            Position3 = new Vector3(Pivot.X, Pivot.Y, 0f);
            if (ViewHeight > 0 && halfHeight > 0f)
                Zoom = Math.Clamp(ViewHeight / (2f * halfHeight * Renderer.PixelsPerUnit), 0.05f, 20f);
        }
    }

    /// <summary>État de la vue (mode 2D/3D, cadrage), à sauvegarder avec la scène.</summary>
    public SceneEditorView CaptureView() => new()
    {
        Is3D = Is3D,
        Pivot = Pivot,
        Yaw = Yaw,
        Pitch = Pitch,
        Distance = Distance,
        Position = Position,
        Zoom = Zoom
    };

    /// <summary>Remet la caméra dans l'état d'une vue sauvegardée (valeurs hors limites ramenées dans la plage utile).</summary>
    public void ApplyView(SceneEditorView view)
    {
        SetMode3D(view.Is3D);

        if (Is3D)
        {
            Pivot = view.Pivot;
            Yaw = view.Yaw;
            Pitch = view.Pitch;
            Distance = view.Distance;
            ApplyOrbit();
        }
        else
        {
            Position = view.Position;
            Zoom = Math.Clamp(view.Zoom, 0.05f, 20f);
        }
    }

    /// <summary>Place la caméra à partir de (Pivot, Yaw, Pitch, Distance).</summary>
    public void ApplyOrbit()
    {
        Pitch = Math.Clamp(Pitch, -PitchLimit, PitchLimit);
        Distance = Math.Clamp(Distance, MinDistance, MaxDistance);

        EulerAngles = new Vector3(Pitch, Yaw, 0f);
        Position3 = Pivot - Forward * Distance;
    }

    /// <summary>Regard libre (clic droit) : la caméra tourne sur place, le pivot suit.</summary>
    public void Look(float deltaX, float deltaY)
    {
        var position = Position3;
        Yaw += deltaX * 0.15f;
        Pitch = Math.Clamp(Pitch + deltaY * 0.15f, -PitchLimit, PitchLimit);
        Pivot = position + Forward * Distance;
        ApplyOrbit();
    }

    /// <summary>Translation dans le plan de l'écran (clic molette) : le point sous la souris suit le curseur.</summary>
    public void Pan(float deltaX, float deltaY)
    {
        if (ViewHeight <= 0) return;

        float unitsPerPixel = 2f * Distance * TanHalfFov / ViewHeight;
        Pivot += Right * (-deltaX * unitsPerPixel) + Up * (deltaY * unitsPerPixel);
        ApplyOrbit();
    }

    /// <summary>Rapproche ou éloigne la caméra du pivot (molette) : une exponentielle, pour un zoom régulier à toute échelle.</summary>
    public void Dolly(float wheel)
    {
        Distance *= MathF.Pow(0.9f, wheel);
        ApplyOrbit();
    }

    /// <summary>Déplacement en vol : droite / haut (axe Y du monde) / avant, en unités monde.</summary>
    public void Fly(float right, float up, float forward)
    {
        var position = Position3 + Right * right + Vector3.Up * up + Forward * forward;
        Pivot = position + Forward * Distance;
        ApplyOrbit();
    }

    /// <summary>Cadre un objet : le pivot se place dessus, à la distance où sa sphère englobante remplit environ la vue.</summary>
    public void Focus(Vector3 target, float radius)
    {
        Pivot = target;
        Distance = Math.Max(1f, radius / MathF.Sin(FieldOfView * 0.5f * Math3D.Deg2Rad) * 1.2f);
        ApplyOrbit();
    }
}
