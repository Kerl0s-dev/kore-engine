using ImGuiNET;

namespace KoreEngine;

public class HierarchyPanel
{
    GameObject? pendingDelete;

    // Source du drag — désormais dans EditorSelection pour être accessible
    // depuis InspectorPanel (champs assignables par drop).

    public void Draw()
    {
        if (!EditorPanels.IsOpen("Hierarchy")) return;
        EditorPanels.Begin("Hierarchy");

        Scene? scene = SceneManager.Current;

        if (scene == null)
        {
            ImGui.TextDisabled("No scene loaded.");
            ImGui.End();
            return;
        }

        // --- En-tête : nom de la scène actuelle ---
        string sceneName = SceneManager.CurrentSceneName ?? scene.Name;
        // Cliquable : sélectionne la scène, dont l'Inspector affiche les réglages globaux (skybox...)
        ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
        if (ImGui.Selectable($"{sceneName}##sceneSettings", EditorSelection.SceneSelected))
            EditorSelection.SceneSelected = true;
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Scene settings (skybox)");
        ImGui.Separator();

        // --- Arbre des objets ---
        foreach (var obj in scene.RootObjects.ToList())
            DrawNode(obj, scene);

        // --- Zone de drop "racine" en bas de la liste ---
        // Permet de reparenter un objet draggé vers la racine de la scène
        // en le déposant dans l'espace vide sous tous les objets.
        ImGui.Dummy(new System.Numerics.Vector2(
            ImGui.GetContentRegionAvail().X, 20f));

        if (ImGui.BeginDragDropTarget())
        {
            var payload = ImGui.AcceptDragDropPayload("GAMEOBJECT");
            unsafe
            {
                if (payload.NativePtr != null && EditorSelection.DraggedObject != null)
                {
                    EditorSelection.DraggedObject.transform.SetParent(null, scene);
                    EditorSelection.DraggedObject = null;
                }
            }
            ImGui.EndDragDropTarget();
        }

        // --- Menu contextuel sur l'espace vide (clic droit hors d'un objet) ---
        if (ImGui.BeginPopupContextWindow("##ctx_empty",
            ImGuiPopupFlags.MouseButtonRight | ImGuiPopupFlags.NoOpenOverItems))
        {
            DrawCreateMenu(scene, null);

            ImGui.Separator();

            if (ImGui.MenuItem("Save Scene"))
            {
                string? name = SceneManager.CurrentSceneName;
                if (name != null)
                {
                    SceneManager.SaveCurrentScene();
                }
            }

            ImGui.EndPopup();
        }

        // --- Suppression différée ---
        if (pendingDelete != null)
        {
            EditorSelection.ClearIfDeleted(pendingDelete);

            // 1. Déconnecter de son parent s'il en a un
            if (pendingDelete.transform.Parent != null)
            {
                pendingDelete.transform.SetParent(null, scene);
            }

            // 2. Le supprimer de la scène (maintenant qu'il est à la racine)
            scene.Remove(pendingDelete);

            pendingDelete = null;
        }

        ImGui.End();
    }

    void DrawNode(GameObject obj, Scene scene)
    {
        bool isSelected = EditorSelection.Selected == obj;
        bool hasChildren = obj.children.Count > 0;

        ImGuiTreeNodeFlags flags =
            ImGuiTreeNodeFlags.OpenOnArrow |
            ImGuiTreeNodeFlags.SpanAvailWidth;

        if (isSelected) flags |= ImGuiTreeNodeFlags.Selected;
        if (!hasChildren) flags |= ImGuiTreeNodeFlags.Leaf;

        bool inactive = !obj.ActiveInHierarchy;
        if (inactive) ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));

        bool open = ImGui.TreeNodeEx($"{obj.Name}##{obj.GetHashCode()}", flags);

        if (inactive) ImGui.PopStyleColor();

        // Sélection au clic (pas sur la flèche — OpenOnArrow s'en charge)
        if (ImGui.IsItemClicked() && !ImGui.IsItemToggledOpen())
            EditorSelection.Selected = obj;

        // --- Drag source ---
        if (ImGui.BeginDragDropSource())
        {
            EditorSelection.DraggedObject = obj;
            ImGui.SetDragDropPayload("GAMEOBJECT", IntPtr.Zero, 0);
            ImGui.Text($"↕ {obj.Name}"); // aperçu pendant le drag
            ImGui.EndDragDropSource();
        }

        // --- Drop target : devient enfant de cet objet ---
        if (ImGui.BeginDragDropTarget())
        {
            var payload = ImGui.AcceptDragDropPayload("GAMEOBJECT");
            unsafe
            {
                if (payload.NativePtr != null && EditorSelection.DraggedObject != null
                    && EditorSelection.DraggedObject != obj
                    && !obj.transform.IsDescendantOf(EditorSelection.DraggedObject))
                {
                    EditorSelection.DraggedObject.transform.SetParent(obj, scene);
                    EditorSelection.DraggedObject = null;
                }
            }
            ImGui.EndDragDropTarget();
        }

        // --- Menu contextuel sur l'objet ---
        if (ImGui.BeginPopupContextItem($"ctx_{obj.GetHashCode()}"))
        {
            ImGui.TextDisabled("Rename");
            string name = obj.Name;
            ImGui.SetNextItemWidth(200f);
            if (ImGui.InputText("##rename", ref name, 128))
                obj.Name = name;

            ImGui.Separator();

            DrawCreateMenu(scene, obj); // enfants du cet objet

            ImGui.Separator();

            if (ImGui.MenuItem("Duplicate"))
                DuplicateObject(obj, scene);

            if (ImGui.MenuItem("Create Prefab"))
                CreatePrefab(obj);

            ImGui.Separator();

            if (ImGui.MenuItem("Delete"))
                pendingDelete = obj;

            ImGui.EndPopup();
        }

        // --- Enfants (récursif) ---
        if (open)
        {
            foreach (var child in obj.children.ToList())
                DrawNode(child, scene);

            ImGui.TreePop();
        }
    }

    /// <summary>
    /// Duplique un objet (et sa hiérarchie d'enfants) via GameObject.Instantiate,
    /// puis le rattache au même parent que l'original — Instantiate() root
    /// par défaut sur la scène, ce qui conviendrait pour un spawn en jeu mais
    /// surprendrait ici : "Dupliquer" doit garder l'objet à côté de sa source.
    /// </summary>
    void DuplicateObject(GameObject obj, Scene scene)
    {
        var clone = obj.Instantiate(scene);

        if (obj.transform.Parent != null)
            clone.transform.SetParent(obj.transform.Parent, scene);

        EditorSelection.Selected = clone;
    }

    /// <summary>
    /// Sauvegarde l'objet (et ses enfants) dans Assets/{Name}.kprefab,
    /// réutilisable ensuite via "Create > Instantiate Prefab" sur n'importe
    /// quelle scène.
    /// </summary>
    void CreatePrefab(GameObject obj)
    {
        string dir = Path.Combine(SceneManager.AssetsDirectory);
        string path = Path.Combine(dir, $"{obj.Name}.kprefab");
        PrefabManager.Save(obj, path);
    }

    /// <summary>
    /// Sous-menu "Create" affiché dans les deux menus contextuels.
    /// parent == null → crée à la racine de la scène.
    /// parent != null → crée en tant qu'enfant de l'objet.
    /// </summary>
    void DrawCreateMenu(Scene scene, GameObject? parent)
    {
        if (!ImGui.BeginMenu("Create")) return;

        if (ImGui.MenuItem("Empty GameObject"))
            CreatePredefined("Empty GameObject", scene, parent);

        ImGui.Separator();

        if (ImGui.MenuItem("Camera"))
            CreatePredefined("Camera", scene, parent);

        if (ImGui.MenuItem("Sprite"))
            CreatePredefined("Sprite", scene, parent);

        if (ImGui.MenuItem("Physics Object"))
            CreatePredefined("Physics", scene, parent);

        if (ImGui.MenuItem("Particle System"))
            CreatePredefined("Particle System", scene, parent);

        if (ImGui.BeginMenu("Lighting"))
        {
            if (ImGui.MenuItem("Directional Light"))
                CreatePredefined("Directional Light", scene, parent);
            if (ImGui.MenuItem("Point Light"))
                CreatePredefined("Point Light", scene, parent);
            if (ImGui.MenuItem("Spot Light"))
                CreatePredefined("Spot Light", scene, parent);
            ImGui.EndMenu();
        }

        ImGui.Separator();

        if (ImGui.BeginMenu("Mesh"))
        {
            if (ImGui.MenuItem("Cube"))
                CreatePredefined("Mesh Cube", scene, parent);
            if (ImGui.MenuItem("Sphere"))
                CreatePredefined("Mesh Sphere", scene, parent);
            if (ImGui.MenuItem("Plane"))
                CreatePredefined("Mesh Plane", scene, parent);
            if (ImGui.MenuItem("Cylinder"))
                CreatePredefined("Mesh Cylinder", scene, parent);

            ImGui.EndMenu();
        }

        ImGui.Separator();

        if (ImGui.BeginMenu("UI"))
        {
            if (ImGui.MenuItem("Canvas"))
                CreatePredefined("UICanvas", scene, parent);

            if (ImGui.MenuItem("Button"))
                CreatePredefined("UIButton", scene, parent);

            if (ImGui.MenuItem("Image"))
                CreatePredefined("UIImage", scene, parent);

            if (ImGui.MenuItem("Text"))
                CreatePredefined("UIText", scene, parent);

            ImGui.EndMenu();
        }

        ImGui.Separator();

        if (ImGui.BeginMenu("Instantiate Prefab"))
        {
            var prefabs = PrefabManager.PrefabFiles().ToList();

            if (prefabs.Count == 0)
                ImGui.TextDisabled("No prefabs");

            foreach (var path in prefabs)
            {
                if (ImGui.MenuItem(Path.GetFileNameWithoutExtension(path)))
                {
                    var obj = PrefabManager.Instantiate(path, scene, parent);
                    EditorSelection.Selected = obj;
                }
            }

            ImGui.EndMenu();
        }

        ImGui.EndMenu();
    }

    void CreatePredefined(string type, Scene scene, GameObject? parent)
    {
        bool isUIChild = type is "UIButton" or "UIImage" or "UIText";

        // Un élément UI vit toujours dans un canvas (comme Unity) :
        // on prend celui du parent, sinon le premier de la scène, sinon on en crée un.
        if (isUIChild && UI.UIContext.FindCanvas(parent) == null)
        {
            var canvas = scene.AllObjects
                .Select(o => o.GetComponent<UI.UICanvas>())
                .FirstOrDefault(c => c != null);

            if (canvas == null)
            {
                var canvasObj = CreateWithComponents("Canvas", new UI.UICanvas());
                scene.Add(canvasObj);
                canvas = canvasObj.GetComponent<UI.UICanvas>();
            }

            parent = canvas!.gameObject;
        }

        var obj = type switch
        {
            "Camera" => CreateWithComponents("Camera",
                new Camera()
            ),

            "Sprite" => CreateWithComponents("Sprite",
                new SpriteRenderer()
                {
                    TexturePath = "Packages/Sprites/default-square.png"
                }
            ),

            "Mesh Cube" => CreateWithComponents("Cube",
                new MeshRenderer()
                {
                    Mesh = PrimitiveMesh.Cube
                }
            ),

            "Mesh Sphere" => CreateWithComponents("Sphere",
                new MeshRenderer()
                {
                    Mesh = PrimitiveMesh.Sphere
                }
            ),

            "Mesh Plane" => CreateWithComponents("Plane",
                new MeshRenderer()
                {
                    Mesh = PrimitiveMesh.Plane
                }
            ),

            "Mesh Cylinder" => CreateWithComponents("Cylinder",
                new MeshRenderer()
                {
                    Mesh = PrimitiveMesh.Cylinder
                }
            ),

            "Directional Light" => CreateWithComponents("Directional Light",
                new DirectionalLight()
                {
                    Intensity = 1.0f,
                    CastShadows = true,
                    ShadowStrength = 0.5f,
                    ShadowDistance = 20f,
                }
            ),

            "Point Light" => CreateWithComponents("Point Light",
                new PointLight()
                {
                    Intensity = 1.0f,
                    CastShadows = true,
                    ShadowStrength = 0.5f,
                    Range = 10f,
                }
            ),

            "Spot Light" => CreateWithComponents("Spot Light",
                new SpotLight()
                {
                    Intensity = 1.0f,
                }
            ),

            "Physics" => CreateWithComponents("Physics Object",
                new SpriteRenderer()
                {
                    TexturePath = "Packages/Sprites/default-square.png"
                },
                new PhysicsBody(),
                new Collider()
            ),

            "Particle System" => CreateWithComponents("Particle System",
                new ParticleSystem()
                {
                    TexturePath = "Packages/Sprites/default-square.png",
                }
            ),

            "UICanvas" => CreateWithComponents("Canvas",
                new UI.UICanvas()
            ),

            "UIButton" => CreateWithComponents("Button",
                new UI.UIButton()
                {
                    TextureNormalPath = "Packages/Sprites/default-button.png",
                    TextureHoverPath = "",
                    TexturePressedPath = ""
                }
            ),

            "UIImage" => CreateWithComponents("Image",
                new UI.UIImage()
            ),

            "UIText" => CreateWithComponents("Text",
                new UI.UIText()
            ),

            "Empty GameObject" => CreateWithComponents("Empty GameObject"),

            _ => throw new Exception($"Unknown predefined type '{type}'")
        };

        scene.Add(obj);

        if (parent != null)
            obj.transform.SetParent(parent, scene);

        // Après le SetParent : centré sur son ancre, avec une taille par défaut.
        if (isUIChild && obj.transform is UI.RectTransform rt)
        {
            rt.Position = new Vector2(0, 0);
            rt.SizeDelta = type switch
            {
                "UIButton" => new Vector2(160, 40),
                "UIText" => new Vector2(160, 40),
                _ => new Vector2(100, 100)
            };
        }

        EditorSelection.Selected = obj;
    }

    static GameObject CreateWithComponents(string name, params Component[] components)
    {
        var obj = new GameObject(name);
        foreach (var c in components)
            obj.AddComponent(c);
        return obj;
    }
}