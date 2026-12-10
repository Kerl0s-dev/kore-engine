using ImGuiNET;

namespace KoreEngine;

partial class EditorWindow
{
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
