using ImGuiNET;
using SDL3;

namespace KoreEngine;

public partial class EditorWindow
{
    /// <summary>Instance courante — utilisée par les panels (ex: ProjectPanel pour
    /// le dialogue de fichier natif) qui ont besoin du WindowHandle SDL.</summary>
    public static EditorWindow? Current { get; private set; }

    IntPtr window;

    public IntPtr WindowHandle => window;

    public Renderer Renderer;

    public bool Running { get; set; } = true;

    bool showQuitPopup = false;

    bool showShortcutsWindow = false;

    bool _playing = false;

    public bool Playing
    {
        get => _playing;
        set
        {
            if (value && !_playing)
                SceneManager.NotifyStart();
            SceneManager.SaveLocked = value;
            _playing = value;
        }
    }

    public bool Paused { get; private set; } = false;

    bool stepRequested = false;

    public static string Title { get; set; } = "";

    public int Width { get; private set; }

    public int Height { get; private set; }

    ImGuiBackend? imguiBackend;

    #region Panels
    public ScenePanel? scenePanel;

    public GamePanel? gamePanel;

    public UIEditorPanel? uiEditorPanel;

    public HierarchyPanel? hierarchyPanel;

    public InspectorPanel? inspectorPanel;

    public ProjectPanel? projectPanel;

    public ConsolePanel? consolePanel;

    public AnimationPreview? animationPreview;

    public TimelinePanel? timelinePanel;

    #endregion

    ScriptWatcher? scriptWatcher;

    ShaderWatcher? shaderWatcher;

    public EditorWindow(string title, int width, int height)
    {
        Title = title;
        Width = width;
        Height = height;

        SDL.Init(SDL.InitFlags.Video);
        window = SDL.CreateWindow(title, width, height, SDL.WindowFlags.Resizable | SDL.WindowFlags.Maximized);
        SDL.StartTextInput(window); // active les événements TextInput SDL3 (Cela permet de modifier des champs textuels)

        Renderer = new Renderer(window);
        TextureCache.Init(Renderer); // Initialise le cache de texture
        ShaderCache.Init(Renderer); // Initialise le cache de shaders
        FontManager.Init(Renderer); // Initialise le cache de polices
        EditorIcons.Init(Renderer); //Initialise les icônes de l'éditeur
        AudioManager.Init(); // Initialise le moteur audio (SDL_mixer)

        imguiBackend = new ImGuiBackend(Renderer.Gpu);
        imguiBackend.Init(width, height);

        InitializeImGUIStyle();

        #region Panels Initialization
        var viewportTexture = new RenderTexture(Renderer, width, height);
        var uiTexture = new RenderTexture(Renderer, width, height);

        scenePanel = new ScenePanel(Renderer, viewportTexture);
        gamePanel = new GamePanel(Renderer, width, height);
        uiEditorPanel = new UIEditorPanel(Renderer, uiTexture);
        hierarchyPanel = new HierarchyPanel();
        inspectorPanel = new InspectorPanel();
        projectPanel = new ProjectPanel();
        consolePanel = new ConsolePanel();
        animationPreview = new AnimationPreview(Renderer, width, height);
        timelinePanel = new TimelinePanel(animationPreview);
        #endregion

        SceneManager.OnSceneChanging += () => EditorSelection.Selected = null;
        SceneManager.OnSceneSaving += scene => { if (scenePanel != null) EditorSceneView.Capture(scene, scenePanel.EditorCamera); };

        SceneManager.AssetsDirectory = Path.Combine(ProjectPanel.FindProjectRoot(), "Assets");

        RefreshPlayerSource();
        if (_playerSource is not null)
        {
            Logger.Log($"[Player] Source résolue : {_playerSource.ExecutablePath}");
        }
        else
        {
            Logger.Warning("[Player] Aucun Player précompilé trouvé au démarrage.");
            EnginePaths.LogDiagnostic(Logger.Warning);
        }
    }

    public void Run()
    {
        Current = this;

        scriptWatcher = new ScriptWatcher(ProjectPanel.FindProjectRoot());
        shaderWatcher = new ShaderWatcher(ProjectPanel.FindProjectRoot());

        while (Running)
        {
            // 1. Input
            Input.NewFrame();
            while (SDL.PollEvent(out var e))
            {
                // Affiche un popup de confirmation de l'action avant de quitter
                switch (e.Type)
                {
                    case (uint)SDL.EventType.Quit:
                    case (uint)SDL.EventType.WindowCloseRequested:
                        showQuitPopup = true; // On demande confirmation
                        break;
                }

                imguiBackend?.HandleEvent(e);

                // Ne transmet les événements clavier au jeu que si ImGui
                // n'est pas en train de capturer le clavier (champ texte actif, etc.)
                if (!ImGui.GetIO().WantCaptureKeyboard || e.Type == (uint)SDL.EventType.KeyUp || e.Type == (uint)SDL.EventType.WindowFocusLost)
                    Input.HandleEvent(e);
            }

            // 2. Resize de la fenêtre réelle
            UpdateWindowSizeIfNeeded();

            // 3. dt
            Time.ComputeDeltaTime();
            scriptWatcher?.Update();
            shaderWatcher?.Update();

            // 4. ImGui NewFrame
            imguiBackend?.NewFrame(Width, Height);

            var io = ImGui.GetIO();

            if (!io.WantCaptureKeyboard)
            {
                if (ImGui.IsKeyPressed(ImGuiKey.Delete))
                {
                    if (EditorSelection.Selected != null)
                    {
                        EditorSelection.Selected.Destroy();
                        EditorSelection.Selected = null;
                    }
                }

                HandleShortcuts(io);
            }

            HandleQuitPopup();

            // 5. Applique la scène en attente — toujours, même en mode édition.
            SceneManager.ApplyPendingScene();
            if (scenePanel != null) EditorSceneView.Update(scenePanel.EditorCamera);
            scriptWatcher?.FinalizeUnloadIfPending();

            // Logique de jeu — uniquement si Playing, et pas en pause (sauf step demandé).
            if (Playing)
            {
                gamePanel?.BindUiSize(); // l'UI doit voir la taille du Game view, pas celle du Scene view

                if (!Paused)
                    SceneManager.Update();
                else if (stepRequested)
                {
                    SceneManager.Update();
                    stepRequested = false;
                }
            }

            // 6. Rendu.
            Renderer.BeginFrame(); // acquiert le command buffer et la swapchain de la frame
            // Les vues ne sont dessinées que si leur panel est ouvert : un panel fermé ne coûte rien au GPU.
            // Scene view : toujours EditorCamera
            if (EditorPanels.IsOpen("Scene"))
            {
                scenePanel?.ApplyPendingResize(scenePanel.EditorCamera);
                scenePanel?.RenderScene(SceneManager.Current, scenePanel.EditorCamera, editorMode: true);
            }

            // UI Editor view : toujours la caméra de l'UI Editor
            if (EditorPanels.IsOpen("UI Editor"))
            {
                uiEditorPanel?.ApplyPendingResize(uiEditorPanel.View);
                uiEditorPanel?.RenderScene(SceneManager.Current);
            }

            // Game view : toujours la caméra de la scène
            if (EditorPanels.IsOpen("Game"))
            {
                gamePanel?.ApplyPendingResize();
                gamePanel?.RenderScene(SceneManager.Current);
            }

            // Aperçus de matériaux demandés par l'interface à l'image précédente (au plus 2 par image)
            MaterialPreview.Update(Renderer);

            // Écran réel : clear + panneaux ImGui.
            Renderer.Clear(new Color(115, 115, 115));

            #region Panel Drawing
            DrawDockspace();
            hierarchyPanel?.Draw();
            inspectorPanel?.Draw();
            projectPanel?.Draw();
            consolePanel?.Draw();
            timelinePanel?.Draw();
            animationPreview?.Draw();
            uiEditorPanel?.Draw();
            gamePanel?.Draw();
            scenePanel?.Draw(editorMode: true);
            CompilationProgressWindow.Draw();
            #endregion

            // 8. ImGui render
            imguiBackend?.Render();

            // 9. Present
            Renderer.Present();
        }
    }

    /// <summary>Resynchronise Width/Height sur la taille réelle de la fenêtre SDL.</summary>
    void UpdateWindowSizeIfNeeded()
    {
        SDL.GetWindowSize(window, out int w, out int h);
        if (w != Width || h != Height)
        {
            Width = w;
            Height = h;
        }
    }

    // Style de ImGUI pour l'éditeur
    private void InitializeImGUIStyle()
    {
        ImGuiStylePtr style = ImGui.GetStyle();
        var colors = style.Colors;

        // --- Spacing / layout ---
        style.WindowPadding = new System.Numerics.Vector2(10, 10);
        style.FramePadding = new System.Numerics.Vector2(8, 5);    // hauteur des boutons, champs, headers
        style.CellPadding = new System.Numerics.Vector2(6, 4);    // tables / colonnes
        style.ItemSpacing = new System.Numerics.Vector2(8, 6);    // espace entre widgets
        style.ItemInnerSpacing = new System.Numerics.Vector2(6, 4);    // label <-> widget (ex: checkbox + texte)
        style.IndentSpacing = 18f;                  // indentation des TreeNodes (Hierarchy)
        style.ScrollbarSize = 10f;
        style.GrabMinSize = 12f;

        // --- Bordures / arrondis ---
        style.WindowBorderSize = 1f;
        style.FrameBorderSize = 0f;
        style.PopupBorderSize = 1f;
        style.WindowRounding = 0f;                   // 0 recommandé avec docking
        style.ChildRounding = 4f;
        style.FrameRounding = 4f;
        style.PopupRounding = 6f;
        style.ScrollbarRounding = 10f;
        style.GrabRounding = 4f;
        style.TabRounding = 5f;

        // --- Docking ---
        style.DockingSeparatorSize = 2f;

        colors[(int)ImGuiCol.Text] = new(0.92f, 0.92f, 0.92f, 1.00f);
        colors[(int)ImGuiCol.TextDisabled] = new(0.48f, 0.48f, 0.48f, 1.00f);
        colors[(int)ImGuiCol.WindowBg] = new(0.12f, 0.12f, 0.12f, 1.00f);
        colors[(int)ImGuiCol.ChildBg] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.PopupBg] = new(0.10f, 0.10f, 0.10f, 1.00f);
        colors[(int)ImGuiCol.Border] = new(0.07f, 0.07f, 0.07f, 1.00f);
        colors[(int)ImGuiCol.BorderShadow] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.FrameBg] = new(0.17f, 0.17f, 0.17f, 1.00f);
        colors[(int)ImGuiCol.FrameBgHovered] = new(0.22f, 0.22f, 0.22f, 1.00f);
        colors[(int)ImGuiCol.FrameBgActive] = new(0.10f, 0.10f, 0.10f, 1.00f);
        colors[(int)ImGuiCol.TitleBg] = new(0.07f, 0.07f, 0.07f, 1.00f);
        colors[(int)ImGuiCol.TitleBgActive] = new(0.10f, 0.10f, 0.10f, 1.00f);
        colors[(int)ImGuiCol.TitleBgCollapsed] = new(0.07f, 0.07f, 0.07f, 1.00f);
        colors[(int)ImGuiCol.MenuBarBg] = new(0.10f, 0.10f, 0.10f, 1.00f);
        colors[(int)ImGuiCol.ScrollbarBg] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.ScrollbarGrab] = new(0.27f, 0.27f, 0.27f, 1.00f);
        colors[(int)ImGuiCol.ScrollbarGrabHovered] = new(0.36f, 0.36f, 0.36f, 1.00f);
        colors[(int)ImGuiCol.ScrollbarGrabActive] = new(0.46f, 0.46f, 0.46f, 1.00f);
        colors[(int)ImGuiCol.CheckMark] = new(0.88f, 0.88f, 0.88f, 1.00f);
        colors[(int)ImGuiCol.SliderGrab] = new(0.60f, 0.60f, 0.60f, 1.00f);
        colors[(int)ImGuiCol.SliderGrabActive] = new(0.80f, 0.80f, 0.80f, 1.00f);
        colors[(int)ImGuiCol.Button] = new(0.21f, 0.21f, 0.21f, 1.00f);
        colors[(int)ImGuiCol.ButtonHovered] = new(0.28f, 0.28f, 0.28f, 1.00f);
        colors[(int)ImGuiCol.ButtonActive] = new(0.15f, 0.15f, 0.15f, 1.00f);
        colors[(int)ImGuiCol.Header] = new(0.22f, 0.22f, 0.22f, 1.00f);
        colors[(int)ImGuiCol.HeaderHovered] = new(0.29f, 0.29f, 0.29f, 1.00f);
        colors[(int)ImGuiCol.HeaderActive] = new(0.17f, 0.17f, 0.17f, 1.00f);
        colors[(int)ImGuiCol.Separator] = new(0.20f, 0.20f, 0.20f, 1.00f);
        colors[(int)ImGuiCol.SeparatorHovered] = new(0.50f, 0.50f, 0.50f, 0.80f);
        colors[(int)ImGuiCol.SeparatorActive] = new(0.62f, 0.62f, 0.62f, 1.00f);
        colors[(int)ImGuiCol.ResizeGrip] = new(0.30f, 0.30f, 0.30f, 0.25f);
        colors[(int)ImGuiCol.ResizeGripHovered] = new(0.45f, 0.45f, 0.45f, 0.60f);
        colors[(int)ImGuiCol.ResizeGripActive] = new(0.60f, 0.60f, 0.60f, 0.85f);
        colors[(int)ImGuiCol.TabHovered] = new(0.26f, 0.26f, 0.26f, 1.00f);
        colors[(int)ImGuiCol.Tab] = new(0.10f, 0.10f, 0.10f, 1.00f);
        colors[(int)ImGuiCol.TabSelected] = new(0.19f, 0.19f, 0.19f, 1.00f);
        colors[(int)ImGuiCol.TabSelectedOverline] = new(0.70f, 0.70f, 0.70f, 1.00f);
        colors[(int)ImGuiCol.TabDimmed] = new(0.09f, 0.09f, 0.09f, 1.00f);
        colors[(int)ImGuiCol.TabDimmedSelected] = new(0.16f, 0.16f, 0.16f, 1.00f);
        colors[(int)ImGuiCol.TabDimmedSelectedOverline] = new(0.50f, 0.50f, 0.50f, 0.00f);
        colors[(int)ImGuiCol.DockingPreview] = new(0.70f, 0.70f, 0.70f, 0.25f);
        colors[(int)ImGuiCol.DockingEmptyBg] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.PlotLines] = new(0.00f, 0.00f, 0.00f, 1.00f);
        colors[(int)ImGuiCol.PlotLinesHovered] = new(0.00f, 0.00f, 0.00f, 1.00f);
        colors[(int)ImGuiCol.PlotHistogram] = new(0.00f, 0.00f, 0.00f, 1.00f);
        colors[(int)ImGuiCol.PlotHistogramHovered] = new(0.00f, 0.00f, 0.00f, 1.00f);
        colors[(int)ImGuiCol.TableHeaderBg] = new(0.16f, 0.16f, 0.16f, 1.00f);
        colors[(int)ImGuiCol.TableBorderStrong] = new(0.22f, 0.22f, 0.22f, 1.00f);
        colors[(int)ImGuiCol.TableBorderLight] = new(0.17f, 0.17f, 0.17f, 1.00f);
        colors[(int)ImGuiCol.TableRowBg] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.TableRowBgAlt] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.TextLink] = new(1.00f, 1.00f, 1.00f, 1.00f);
        colors[(int)ImGuiCol.TextSelectedBg] = new(0.97f, 0.97f, 0.97f, 0.35f);
        colors[(int)ImGuiCol.DragDropTarget] = new(0.80f, 0.80f, 0.80f, 0.60f);
        colors[(int)ImGuiCol.NavCursor] = new(1.00f, 1.00f, 1.00f, 1.00f);
        colors[(int)ImGuiCol.NavWindowingHighlight] = new(1.00f, 1.00f, 1.00f, 0.25f);
        colors[(int)ImGuiCol.NavWindowingDimBg] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.ModalWindowDimBg] = new(0.00f, 0.00f, 0.00f, 0.35f);
    }

    private PlayerSource? _playerSource;

    /// <summary>
    /// Résout ou rafraîchit la source du Player précompilé (par ex. au démarrage de l'éditeur
    /// ou après une recompilation de KoreEngine.Player).
    /// </summary>
    public void RefreshPlayerSource(string? explicitEngineDir = null, string? targetFramework = null)
    {
        _playerSource = EnginePaths.ResolvePlayerSource(explicitEngineDir, targetFramework);
    }

    private PlayerSource? GetOrResolvePlayerSource() =>
        _playerSource ??= EnginePaths.ResolvePlayerSource();

    /// <summary>Dockspace ImGui plein écran qui accueille tous les panneaux éditeur.</summary>
    void DrawDockspace()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos);
        ImGui.SetNextWindowSize(viewport.Size);
        ImGui.SetNextWindowViewport(viewport.ID);

        ImGui.Begin("DockSpace",
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNavFocus |
            ImGuiWindowFlags.MenuBar);

        ImGui.BeginMenuBar();
        if (ImGui.BeginMenu("Window"))
        {
            foreach (var title in EditorPanels.All)
            {
                bool open = EditorPanels.IsOpen(title);
                if (ImGui.MenuItem(title, null, ref open))
                    EditorPanels.SetOpen(title, open);
            }

            ImGui.Separator();
            if (ImGui.MenuItem("Show All Panels"))
                EditorPanels.ShowAll();

            ImGui.EndMenu();
        }

        if (ImGui.BeginMenu("Help"))
        {
            if (ImGui.MenuItem("Keyboard Shortcuts"))
                showShortcutsWindow = true;
            ImGui.EndMenu();
        }
        ImGui.EndMenuBar();

        DrawToolbar();

        uint dockspaceId = ImGui.GetID("MainDockSpace");
        ImGui.DockSpace(dockspaceId, System.Numerics.Vector2.Zero, ImGuiDockNodeFlags.None);

        ImGui.End();

        DrawShortcutsWindow();
    }

    /// <summary>
    /// Barre d'outils horizontale sous la zone de dockspace - façon Unity :
    /// Play/Pause/Stop/Step centrés, Reset Camera à gauche, statut à droite.
    /// </summary>
    void DrawToolbar()
    {
        ImGui.BeginChild("##toolbar", new System.Numerics.Vector2(0, 38));

        const float btnSize = 16f;
        const float spacing = 4f;

        bool isInWorldSpace = EditorSelection.ActiveGizmoSpace == GizmoSpace.World;
        
        if (Widgets.IconTextButton(isInWorldSpace ? "world" : "local", 20))
            EditorSelection.ActiveGizmoSpace = isInWorldSpace ? GizmoSpace.Local : GizmoSpace.World;

        float centerWidth = btnSize * 3 + spacing * 2; // Stop, Pause, Step

        float centerX = (ImGui.GetWindowWidth() - centerWidth) * 0.5f;
        ImGui.SameLine(centerX);
        ImGui.PushID("play");
        if (Widgets.IconButton(Playing ? "stop" : "play", btnSize, highlighted: Playing))
        {
            if (!Playing)
            {
                SceneManager.SaveCurrentScene();
                scriptWatcher?.ReloadAssemblies();
            }
            else
            {
                AudioManager.StopAllTracks(0);
                string? path = SceneManager.CurrentScenePath;

                if (path != null && File.Exists(path))
                {
                    SceneManager.LoadSceneFromFile(path);
                }
            }

            Playing = !Playing;
            Paused = false;
        }
        ImGui.PopID();

        ImGui.SameLine(0, spacing);
        ImGui.PushID("pause");
        if (Widgets.IconButton("pause", btnSize, highlighted: Paused))
            Paused = !Paused;

        ImGui.SameLine(0, spacing);
        ImGui.PopID();
        ImGui.BeginDisabled(!Paused);
        if (Widgets.IconButton("step", btnSize))
            stepRequested = true;
        ImGui.EndDisabled();

        // --- Droite : Build ---
        string buildLabel = BuildService.IsBuilding ? "Building..." : "Build";
        float buildWidth = ImGui.CalcTextSize(buildLabel).X + 24f;
        ImGui.SameLine(ImGui.GetWindowWidth() - buildWidth - 12f);

        ImGui.BeginDisabled(BuildService.IsBuilding);
        if (ImGui.Button(buildLabel))
        {
            string projectRoot = ProjectPanel.FindProjectRoot();
            PlayerSource? playerSource = GetOrResolvePlayerSource();

            string buildPlatform = OperatingSystem.IsWindows() ? "Windows" :
                OperatingSystem.IsLinux() ? "Linux" : "plateforme non supportée";
            Logger.Log($"[Build] Démarrage du build (Release, {buildPlatform}, self-contained)...");

            BuildService.Build(
                projectRoot,
                Title,
                playerSource,
                onLogLine: Logger.Log,
                onFinished: success =>
                {
                    if (success) Logger.Sucess("[Build] Build terminé avec succès — voir le dossier Build/ du projet.");
                    else Logger.Error("[Build] Échec du build — voir les lignes ci-dessus dans la Console.");
                });
        }
        ImGui.EndDisabled();

        ImGui.EndChild();
    }

    private void HandleQuitPopup()
    {
        // Popup de confirmation de fermeture de l'éditeur
        if (showQuitPopup)
        {
            var viewport = ImGui.GetMainViewport().GetCenter();
            ImGui.SetNextWindowPos(viewport, ImGuiCond.Appearing, new System.Numerics.Vector2(0.5f, 0.5f));
            ImGui.OpenPopup("##quit_popup");
            showQuitPopup = false;
        }

        if (ImGui.BeginPopupModal("##quit_popup",
            ImGuiWindowFlags.NoNavInputs | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoNavInputs |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoTitleBar))
        {
            ImGui.Text("Are you sure you want to quit Kore Engine?");
            ImGui.Spacing();
            ImGui.Spacing();
            if (ImGui.Button("No", new System.Numerics.Vector2(150, 20)))
            {
                ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine();

            if (ImGui.Button("Yes", new System.Numerics.Vector2(150, 20)))
            {
                ScriptCompiler.RemoveLoadedAssembly();

                Running = false; // Quitter la boucle
            }

            ImGui.EndPopup();
        }
    }

    /// <summary>
    /// Bouton icône carré, avec fallback texte (première lettre en majuscule)
    /// si l'icône n'a pas été trouvée par EditorIcons — évite un bouton vide
    /// et invisible si un .png manque dans Editor/Icons/.
    /// </summary>


    static readonly (string Key, string Action)[] Shortcuts =
    {
        ("Ctrl+R", "Reset Camera"),
        ("Ctrl+S", "Save Scene"),
        ("W", "Move Gizmo"),
        ("E", "Rotate Gizmo"),
        ("R", "Scale Gizmo"),
        ("F", "Frame Selected"),
        ("Alt + LMB (3D)", "Orbit"),
        ("RMB or Ctrl + LMB (3D)", "Fly (WASD/QE)"),
        ("MMB or Alt+Ctrl + LMB (3D)", "Pan"),
    };

    private void HandleShortcuts(ImGuiIOPtr io)
    {
        if (io.KeyCtrl)
        {
            if (ImGui.IsKeyPressed(ImGuiKey.S))
            {
                string? name = SceneManager.CurrentSceneName;
                if (name != null)
                    SceneManager.SaveCurrentScene();
            }
        }
        else
        {
            // Vue 3D en vol libre (clic droit maintenu) : W A S D E Q servent à déplacer la caméra
            if (scenePanel?.IsFlying == true) return;

            if (ImGui.IsKeyPressed(ImGuiKey.W)) EditorSelection.ActiveGizmoMode = GizmoMode.Move; // Change the selection gizmo to 'Move'
            if (ImGui.IsKeyPressed(ImGuiKey.E)) EditorSelection.ActiveGizmoMode = GizmoMode.Rotate; // Change the selection gizmo to 'Rotate'
            if (ImGui.IsKeyPressed(ImGuiKey.R)) EditorSelection.ActiveGizmoMode = GizmoMode.Scale; // Change the selection gizmo to 'Scale'

            if (ImGui.IsKeyPressed(ImGuiKey.F)) scenePanel?.FocusSelected();
        }
    }

    void DrawShortcutsWindow()
    {
        if (!showShortcutsWindow) return;

        ImGui.SetNextWindowSize(new System.Numerics.Vector2(320, 200), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Keyboard Shortcuts", ref showShortcutsWindow))
        {
            ImGui.Columns(2, "##shortcuts_cols", true);
            ImGui.Text("Key");
            ImGui.NextColumn();
            ImGui.Text("Action");
            ImGui.NextColumn();
            ImGui.Separator();

            foreach (var (key, action) in Shortcuts)
            {
                ImGui.Text(key);
                ImGui.NextColumn();
                ImGui.Text(action);
                ImGui.NextColumn();
            }

            ImGui.Columns(1);
        }
        ImGui.End();
    }
}
