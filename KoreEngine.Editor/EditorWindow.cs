using ImGuiNET;
using SDL3;
using System.Diagnostics;
using System.Runtime.InteropServices;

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
            // Scene view : toujours EditorCamera
            scenePanel?.ApplyPendingResize(scenePanel.EditorCamera);
            scenePanel?.RenderScene(SceneManager.Current, scenePanel.EditorCamera, editorMode: true);

            // UI Editor view : toujours la caméra de l'UI Editor
            uiEditorPanel?.ApplyPendingResize(uiEditorPanel.View);
            uiEditorPanel?.RenderScene(SceneManager.Current);

            // Game view : toujours la caméra de la scène
            gamePanel?.ApplyPendingResize();
            gamePanel?.RenderScene(SceneManager.Current);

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
}