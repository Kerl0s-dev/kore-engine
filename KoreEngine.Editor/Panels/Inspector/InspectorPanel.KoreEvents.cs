using ImGuiNET;
using System.Globalization;

namespace KoreEngine;

partial class InspectorPanel
{
    static void DrawKoreEvent(string label, KoreEvent ev, string id)
    {
        if (!ImGui.TreeNodeEx($"{label} ({ev.Listeners.Count})##{id}", ImGuiTreeNodeFlags.DefaultOpen))
            return;

        int removeAt = -1;

        for (int i = 0; i < ev.Listeners.Count; i++)
        {
            var l = ev.Listeners[i];
            string lid = $"{id}_{i}";
            ImGui.PushID(lid);

            // --- Objet cible ---
            var current = l.ResolveObject();
            string noneLabel = string.IsNullOrEmpty(l.TargetObject)
                ? "None (GameObject)"
                : $"{l.TargetObject} (missing)";   // cible sauvegardée mais absente de la scène

            var target = DrawObjectField("Object", current, lid, noneLabel);
            if (!ReferenceEquals(target, current))
            {
                l.TargetObject = target?.Name ?? "";
                l.ComponentType = ""; l.MethodName = ""; l.Argument = "";
            }

            if (target != null)
            {
                // --- Composant ---
                var comps = target.Components.ToList();
                string[] cNames = comps.Select(x => x.GetType().Name).ToArray();
                int ci = Array.IndexOf(cNames, l.ComponentType);
                DrawField("Component", () =>
                {
                    if (ImGui.Combo("##comp", ref ci, cNames, cNames.Length))
                    {
                        l.ComponentType = cNames[ci];
                        l.MethodName = ""; l.Argument = "";
                    }
                });

                // --- Méthode ---
                if (ci >= 0)
                {
                    var methods = PersistentListener.GetCallableMethods(comps[ci].GetType()).ToList();
                    string[] mNames = methods.Select(m => m.Name).ToArray();
                    int mi = Array.IndexOf(mNames, l.MethodName);
                    DrawField("Method", () =>
                    {
                        if (ImGui.Combo("##method", ref mi, mNames, mNames.Length))
                        {
                            l.MethodName = mNames[mi];
                            l.Argument = "";
                        }
                    });

                    // --- Argument ---
                    if (mi >= 0)
                    {
                        var ps = methods[mi].GetParameters();
                        if (ps.Length == 1)
                            DrawListenerArg(l, ps[0].ParameterType);
                    }
                }
            }

            if (ImGui.SmallButton("Remove")) removeAt = i;
            ImGui.Separator();
            ImGui.PopID();
        }

        if (removeAt >= 0) ev.Listeners.RemoveAt(removeAt);
        if (ImGui.Button($"+ Add Listener##{id}")) ev.Listeners.Add(new PersistentListener());

        ImGui.TreePop();
    }

    static void DrawListenerArg(PersistentListener l, Type t)
    {
        if (t == typeof(string))
        {
            string s = l.Argument;
            DrawField("Arg", () => { if (ImGui.InputText("##arg", ref s, 256)) l.Argument = s; });
        }
        else if (t == typeof(int))
        {
            int v = (int)PersistentListener.Parse(t, l.Argument)!;
            DrawField("Arg", () => { if (ImGui.DragInt("##arg", ref v)) l.Argument = v.ToString(); });
        }
        else if (t == typeof(float))
        {
            float v = (float)PersistentListener.Parse(t, l.Argument)!;
            DrawField("Arg", () => { if (ImGui.DragFloat("##arg", ref v, 0.1f)) l.Argument = v.ToString(CultureInfo.InvariantCulture); });
        }
        else if (t == typeof(bool))
        {
            bool v = (bool)PersistentListener.Parse(t, l.Argument)!;
            DrawField("Arg", () => { if (ImGui.Checkbox("##arg", ref v)) l.Argument = v.ToString(); });
        }
    }
}
