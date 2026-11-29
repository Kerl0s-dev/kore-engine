using ImGuiNET;
using System.Numerics;

namespace KoreEngine;

partial class ProjectPanel
{
    void DrawNewScriptPopup()
    {
        if (openNewScript) { ImGui.OpenPopup("##new_script_popup"); openNewScript = false; newItemError = false; }

        ImGui.SetNextWindowSize(new System.Numerics.Vector2(280, 120), ImGuiCond.Always);
        if (!ImGui.BeginPopup("##new_script_popup")) return;

        ImGui.Text("Script name");
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.InputText("##nsname", ref newItemName, 64);
        if (newItemError) ImGui.TextColored(new Vector4(1, .3f, .3f, 1), "Already exists.");

        ImGui.Spacing();
        float w = (ImGui.GetContentRegionAvail().X - 4f) * .5f;
        if (ImGui.Button("Create", new System.Numerics.Vector2(w, 0)))
        {
            string path = Path.Combine(selectedDir, $"{newItemName.Trim()}.cs");
            if (File.Exists(path)) { newItemError = true; }
            else
            {
                File.WriteAllText(path,
$@"using KoreEngine;

public class {newItemName.Trim()} : Component
{{
    public override void Start()
    {{
        
    }}

    public override void Update()
    {{
        
    }}
}}");
                RefreshCurrentDir();
                ImGui.CloseCurrentPopup();
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new System.Numerics.Vector2(w, 0))) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    void DrawNewScenePopup()
    {
        if (openNewScene) { ImGui.OpenPopup("##new_scene_popup"); openNewScene = false; newItemError = false; }

        ImGui.SetNextWindowSize(new System.Numerics.Vector2(280, 120), ImGuiCond.Always);
        if (!ImGui.BeginPopup("##new_scene_popup")) return;

        ImGui.Text("Scene name");
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.InputText("##nscname", ref newItemName, 64);
        if (newItemError) ImGui.TextColored(new Vector4(1, .3f, .3f, 1), "Already exists.");

        ImGui.Spacing();
        float w = (ImGui.GetContentRegionAvail().X - 4f) * .5f;
        if (ImGui.Button("Create", new System.Numerics.Vector2(w, 0)))
        {
            string path = Path.Combine(selectedDir, $"{newItemName.Trim()}.kscene");
            if (File.Exists(path)) { newItemError = true; }
            else
            {
                var empty = new Scene { Name = newItemName.Trim() };
                SceneSerializer.SaveScene(empty, path);
                SceneManager.ScanAndRegisterScenes();
                RefreshCurrentDir();
                ImGui.CloseCurrentPopup();
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new System.Numerics.Vector2(w, 0))) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    void DrawNewAnimationClipPopup()
    {
        if (openNewAnimationClip) { ImGui.OpenPopup("##new_animation_clip_popup"); openNewAnimationClip = false; newItemError = false; }

        ImGui.SetNextWindowSize(new System.Numerics.Vector2(280, 120), ImGuiCond.Always);
        if (!ImGui.BeginPopup("##new_animation_clip_popup")) return;

        ImGui.Text("Animation clip name");
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.InputText("##nacname", ref newItemName, 64);
        if (newItemError) ImGui.TextColored(new Vector4(1, .3f, .3f, 1), "Already exists.");

        ImGui.Spacing();
        float w = (ImGui.GetContentRegionAvail().X - 4f) * .5f;
        if (ImGui.Button("Create", new System.Numerics.Vector2(w, 0)))
        {
            string path = Path.Combine(selectedDir, $"{newItemName.Trim()}.kanim");
            if (File.Exists(path)) { newItemError = true; }
            else
            {
                File.WriteAllText(path, "");
                RefreshCurrentDir();
                ImGui.CloseCurrentPopup();
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new System.Numerics.Vector2(w, 0))) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    void DrawNewFolderPopup()
    {
        if (openNewFolder) { ImGui.OpenPopup("##new_folder_popup"); openNewFolder = false; newItemError = false; }

        ImGui.SetNextWindowSize(new System.Numerics.Vector2(280, 120), ImGuiCond.Always);
        if (!ImGui.BeginPopup("##new_folder_popup")) return;

        ImGui.Text("Folder name");
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.InputText("##nfname", ref newItemName, 64);
        if (newItemError) ImGui.TextColored(new Vector4(1, .3f, .3f, 1), "Already exists.");

        ImGui.Spacing();
        float w = (ImGui.GetContentRegionAvail().X - 4f) * .5f;
        if (ImGui.Button("Create", new System.Numerics.Vector2(w, 0)))
        {
            string path = Path.Combine(selectedDir, newItemName.Trim());
            if (Directory.Exists(path)) { newItemError = true; }
            else { Directory.CreateDirectory(path); RefreshCurrentDir(); ImGui.CloseCurrentPopup(); }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new System.Numerics.Vector2(w, 0))) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    void DrawRenamePopup()
    {
        if (openRename) { ImGui.OpenPopup("##rename_popup"); openRename = false; renameError = false; }

        ImGui.SetNextWindowSize(new System.Numerics.Vector2(280, 120), ImGuiCond.Always);
        if (!ImGui.BeginPopup("##rename_popup")) return;

        ImGui.Text("New name");
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.InputText("##rnname", ref renameNewName, 64);
        if (renameError) ImGui.TextColored(new Vector4(1, .3f, .3f, 1), "Already exists.");

        ImGui.Spacing();
        float w = (ImGui.GetContentRegionAvail().X - 4f) * .5f;
        if (ImGui.Button("Rename", new System.Numerics.Vector2(w, 0)))
        {
            if (CommitRename()) ImGui.CloseCurrentPopup();
            else renameError = true;
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new System.Numerics.Vector2(w, 0)))
        {
            renameTargetPath = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }
}
