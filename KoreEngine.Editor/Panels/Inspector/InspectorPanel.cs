using ImGuiNET;
using System.Reflection;

namespace KoreEngine;

public partial class InspectorPanel
{

    Type[]? componentTypes;

    string componentSearch = "";

    public InspectorPanel()
    {
        ScriptCompiler.OnCompileSuccess += () => componentTypes = null;
    }

    public void Draw()
    {
        ImGui.Begin("Inspector");

        if (EditorSelection.SelectedAssetPath is { } assetPath)
        {
            AssetInspector.Draw(assetPath);
            ImGui.End();
            return;
        }

        GameObject? obj = EditorSelection.Selected;

        if (obj == null)
        {
            ImGui.TextDisabled("Nothing selected.");
            ImGui.End();
            return;
        }

        bool enabled = obj.Enabled;
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.Checkbox("##enabled", ref enabled))
            obj.Enabled = enabled;

        ImGui.SameLine();

        // --- Nom ---
        string name = obj.Name;
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.InputText("##name", ref name, 128))
            obj.Name = name;

        ImGui.SameLine();

        // --- Layer ---
        int layer = obj.Layer;
        ImGui.SetNextItemWidth(-1f);
        if (ImGui.Combo("##layer", ref layer, LayerNames.All, LayerNames.All.Length))
            obj.Layer = layer;

        ImGui.Separator();

        // --- Composants ---
        if (obj.Components.Count > 0)
        {
            Component? pendingRemove = null;

            foreach (var c in obj.Components)
            {
                bool open = ImGui.CollapsingHeader($"{c.GetType().Name}##{c.GetHashCode()}");

                // Vérification si le composant possède l'attribut UnremovableComponent
                bool isUnremovable = c.GetType().GetCustomAttribute<UnremovableComponentAttribute>() != null;

                if (ImGui.BeginPopupContextItem($"cctx_{c.GetHashCode()}"))
                {
                    if (isUnremovable)
                    {
                        // Option : désactivation du menu de suppression
                        ImGui.BeginDisabled();
                        ImGui.MenuItem("Remove Component (Required)");
                        ImGui.EndDisabled();
                    }
                    else
                    {
                        if (ImGui.MenuItem("Remove Component"))
                        {
                            pendingRemove = c;
                        }
                    }
                    ImGui.EndPopup();
                }

                if (open)
                {
                    ImGui.Indent();
                    var fields = c.GetInspectorFields().ToList();
                    if (fields.Count > 0)
                        foreach (var f in fields)
                            DrawFieldDescriptor(c, f);
                    else
                        DrawComponentAuto(c);
                    ImGui.Unindent();
                }
            }

            if (pendingRemove != null)
                obj.RemoveComponent(pendingRemove);
        }

        ImGui.Separator();

        float btnWidth = ImGui.GetContentRegionAvail().X;
        if (ImGui.Button("Add Component", new System.Numerics.Vector2(btnWidth, 0)))
        {
            EnsureComponentTypes();
            componentSearch = "";
            ImGui.OpenPopup("##add_component_popup");
        }

        DrawAddComponentPopup(obj);

        ImGui.End();
    }

    void DrawAddComponentPopup(GameObject obj)
    {
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(280, 320), ImGuiCond.Always);
        if (!ImGui.BeginPopup("##add_component_popup")) return;

        EnsureComponentTypes();
        if (componentTypes == null)
        {
            ImGui.EndPopup();
            return;
        }

        ImGui.SetNextItemWidth(-1f);
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.InputText("##search", ref componentSearch, 128);
        ImGui.Separator();
        ImGui.BeginChild("##component_list", new System.Numerics.Vector2(0, 0));

        string filter = componentSearch.Trim().ToLowerInvariant();

        for (int i = 0; i < componentTypes.Length; i++)
        {
            var type = componentTypes[i];
            if (type == typeof(Transform))
                continue;

            string typeName = type.Name;

            // Application propre du filtre
            if (filter.Length > 0 && !typeName.ToLowerInvariant().Contains(filter))
                continue;

            // Affichage direct basé sur le type réel
            string selectableLabel = $"{typeName}##comp_{type.FullName}";

            if (ImGui.Selectable(selectableLabel))
            {
                var instance = (Component?)Activator.CreateInstance(type);
                if (instance != null)
                    obj.AddComponent(instance);

                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.EndChild();
        ImGui.EndPopup();
    }

    static Assembly? lastKnownAssembly = null;

    void EnsureComponentTypes()
    {
        if (ScriptCompiler.LoadedAssembly != lastKnownAssembly)
        {
            componentTypes = null;
            lastKnownAssembly = ScriptCompiler.LoadedAssembly;
        }

        if (componentTypes != null) return;

        var assemblies = new List<Assembly>();

        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                if (a.IsDynamic) continue;

                // Après un hot reload, les anciennes versions de l'assembly "Scripts" restent chargées :
                // on ne garde que la courante.
                if (a.GetName().Name == "Scripts" && a != ScriptCompiler.LoadedAssembly)
                    continue;

                assemblies.Add(a);
            }
            catch { }
        }

        if (ScriptCompiler.LoadedAssembly != null && !assemblies.Contains(ScriptCompiler.LoadedAssembly))
            assemblies.Add(ScriptCompiler.LoadedAssembly);

        componentTypes = assemblies
            .SelectMany(GetLoadableTypes)
            .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(Component)) && t.GetConstructor(Type.EmptyTypes) != null)
            .GroupBy(t => t.Name)
            .Select(g => g.First())
            .OrderBy(t => t.Name)
            .ToArray();

    }

    // Types d'un assembly, en tolérant ceux qui n'ont pas pu être chargés
    static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null).Cast<Type>(); }
    }
}
