using System.Globalization;
using System.Reflection;
using ImGuiNET;

namespace KoreEngine;

partial class InspectorPanel
{
    static readonly HashSet<Type> SkippedTypes = new()
    {
        typeof(IntPtr), typeof(nint)
    };

    static void DrawComponentAuto(Component c)
    {
        var fields = c.GetType()
            .GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(f => f.GetCustomAttribute<NonSerializedAttribute>() == null
                     && f.GetCustomAttribute<HideInInspectorAttribute>() == null
                     && !SkippedTypes.Contains(f.FieldType)
                     && !typeof(Delegate).IsAssignableFrom(f.FieldType));

        foreach (var field in fields)
        {
            string id = $"##{c.GetHashCode()}_{field.Name}";
            object? val = field.GetValue(c);
            Type type = field.FieldType;

            if (type == typeof(float))
            {
                float v = val is float f ? f : 0f;
                var range = field.GetCustomAttribute<RangeAttribute>();
                DrawField(field.Name, () =>
                {
                    bool changed = range != null
                        ? ImGui.SliderFloat(id, ref v, range.Min, range.Max, "%.3f", ImGuiSliderFlags.AlwaysClamp)
                        : ImGui.DragFloat(id, ref v, 0.1f);
                    if (changed) field.SetValue(c, v);
                });
            }
            else if (type == typeof(int))
            {
                int v = val is int i ? i : 0;
                var range = field.GetCustomAttribute<RangeAttribute>();
                DrawField(field.Name, () =>
                {
                    bool changed = range != null
                        ? ImGui.SliderInt(id, ref v, (int)range.Min, (int)range.Max, "%d", ImGuiSliderFlags.AlwaysClamp)
                        : ImGui.DragInt(id, ref v);
                    if (changed) field.SetValue(c, v);
                });
            }
            else if (type == typeof(byte))
            {
                int v = val is byte b ? b : 0;
                DrawField(field.Name, () =>
                {
                    if (ImGui.DragInt(id, ref v, 1f, 0, 255))
                        field.SetValue(c, (byte)v);
                });
            }
            else if (type == typeof(bool))
            {
                bool v = val is bool b && b;
                DrawField(field.Name, () =>
                {
                    if (ImGui.Checkbox(id, ref v))
                        field.SetValue(c, v);
                });
            }
            else if (type == typeof(string))
            {
                var assetAttr = field.GetCustomAttribute<AssetPathAttribute>();
                if (assetAttr != null)
                {
                    string current = val as string ?? "";

                    string chosen = DrawAssetPathField(field.Name, current, assetAttr.Extensions,
                        $"{c.GetHashCode()}_{field.Name}");
                    if (chosen != current) field.SetValue(c, chosen);
                    continue;
                }
                if (field.Name.EndsWith("Path"))
                {
                    string texFieldName = field.Name[..^4];
                    var texField = c.GetType().GetField(texFieldName,
                        BindingFlags.Public | BindingFlags.Instance);

                    if (texField?.FieldType == typeof(IntPtr))
                    {
                        string path = val as string ?? "";
                        IntPtr tex = texField.GetValue(c) is IntPtr t ? t : IntPtr.Zero;

                        var (newTex, newPath) = DrawTextureField(field.Name[..^4], tex, path,
                            $"{c.GetHashCode()}_{field.Name}");

                        if (newPath != path) field.SetValue(c, newPath);
                        if (newTex != tex) texField.SetValue(c, newTex);
                        continue;
                    }
                }

                string s = val as string ?? "";
                DrawField(field.Name, () =>
                {
                    if (ImGui.InputText(id, ref s, 256))
                        field.SetValue(c, s);
                });
            }
            else if (type == typeof(Vector2))
            {
                var v = val is Vector2 vec ? vec : new Vector2(0, 0);

                System.Numerics.Vector2 vector = new System.Numerics.Vector2(v.X, v.Y);
                DrawField($"{field.Name}", () =>
                {
                    if (ImGui.DragFloat2($"{id}_vec", ref vector))
                        field.SetValue(c, new Vector2(vector.X, vector.Y));
                });

                ImGui.Separator();
            }
            else if (type == typeof(Color))
            {
                var col = val is Color color ? color : new Color(0, 0, 0);

                System.Numerics.Vector4 col4 = new System.Numerics.Vector4(
                    col.R / 255f, col.G / 255f, col.B / 255f, col.A / 255f);

                DrawField(field.Name, () =>
                {
                    if (ImGui.ColorPicker4($"{id}_col", ref col4))
                    {
                        field.SetValue(c, new Color(
                            (int)(col4.X * 255),
                            (int)(col4.Y * 255),
                            (int)(col4.Z * 255),
                            (int)(col4.W * 255)
                        ));
                    }
                });
            }
            else if (type == typeof(Rectangle))
            {
                var r = val is Rectangle rect ? rect : new Rectangle(0, 0, 0, 0);
                float rx = r.X, ry = r.Y, rw = r.Width, rh = r.Height;
                DrawField($"{field.Name} X", () => { if (ImGui.DragFloat($"{id}_rx", ref rx)) field.SetValue(c, new Rectangle(rx, r.Y, r.Width, r.Height)); });
                DrawField($"{field.Name} Y", () => { if (ImGui.DragFloat($"{id}_ry", ref ry)) field.SetValue(c, new Rectangle(r.X, ry, r.Width, r.Height)); });
                DrawField($"{field.Name} Width", () => { if (ImGui.DragFloat($"{id}_rw", ref rw)) field.SetValue(c, new Rectangle(r.X, r.Y, rw, r.Height)); });
                DrawField($"{field.Name} Height", () => { if (ImGui.DragFloat($"{id}_rh", ref rh)) field.SetValue(c, new Rectangle(r.X, r.Y, r.Width, rh)); });
            }
            else if (type.IsEnum)
            {
                string[] names = Enum.GetNames(type);
                int index = val != null ? (int)val : 0;
                DrawField(field.Name, () =>
                {
                    if (ImGui.Combo(id, ref index, names, names.Length))
                        field.SetValue(c, Enum.ToObject(type, index));
                });
            }
            else if (typeof(Component).IsAssignableFrom(type))
            {
                var picked = DrawComponentPicker(field.Name, $"{c.GetHashCode()}_{field.Name}", type, val as Component);
                if (!ReferenceEquals(picked, val)) field.SetValue(c, picked);
            }
            else if (type == typeof(KoreEvent))
            {
                var ev = val as KoreEvent ?? new KoreEvent();
                if (val == null) field.SetValue(c, ev);
                DrawKoreEvent(field.Name, ev, $"{c.GetHashCode()}_{field.Name}");
            }
            else if (type == typeof(GameObject))
            {
                var picked = DrawObjectField(field.Name, val as GameObject, $"{c.GetHashCode()}_{field.Name}");
                if (!ReferenceEquals(picked, val)) field.SetValue(c, picked);
            }
        }
    }

    const float LabelRatio = 0.6f;

    const float PickerBtnW = 20f;

    /// <summary>Largeur restante jusqu'au bord droit, en réservant le bouton "•".</summary>
    static float WidthBeforeButton() =>
        ImGui.GetContentRegionAvail().X - PickerBtnW - ImGui.GetStyle().ItemSpacing.X;

    public static void DrawField(string label, Action widget)
    {
        float labelW = ImGui.GetContentRegionAvail().X * LabelRatio;
        ImGui.AlignTextToFramePadding();          // label centré verticalement sur le widget
        ImGui.Text(label);
        ImGui.SameLine(labelW);                   // début de colonne identique pour tous
        ImGui.SetNextItemWidth(-1f);              // remplit jusqu'au bord droit
        widget();
    }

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
