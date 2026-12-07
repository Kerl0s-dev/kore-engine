using ImGuiNET;

namespace KoreEngine;

partial class EditorWindow
{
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