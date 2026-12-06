using ImGuiNET;

namespace KoreEngine;

partial class InspectorPanel
{
    // ---------------------------------------------------------------
    // Auto-draw par réflexion
    // ---------------------------------------------------------------

    static readonly Dictionary<string, bool> listItemOpen = new();

    internal static void DrawFieldDescriptor(object c, InspectorField f)
    {
        string baseId = $"{c.GetHashCode()}_{f.Label}";

        switch (f)
        {
            case TextField tf: DrawTextDescriptor(tf); break;
            case FloatField ff: DrawFloatDescriptor(ff, baseId); break;
            case IntField iF: DrawIntDescriptor(iF, baseId); break;
            case BoolField bf: DrawBoolDescriptor(bf, baseId); break;
            case Bool2Field bf2: DrawBool2Descriptor(bf2, baseId); break;
            case StringField sf: DrawStringDescriptor(sf, baseId); break;
            case EnumField ef: DrawEnumDescriptor(ef, baseId); break;
            case Vector2Field v2f: DrawVector2Descriptor(v2f, baseId); break;
            case Vector3Field v3f: DrawVector3Descriptor(v3f, baseId); break;
            case TextureField texF: DrawTextureDescriptor(texF, baseId); break;
            case ColorField colF: DrawColorDescriptor(colF, baseId); break;
            case AudioClipField aucf: DrawAudioClipDescriptor(aucf, baseId); break;
            case AnimationClipField ancf: DrawAnimationClipDescriptor(ancf, baseId); break;
            case AssetPathField apf: DrawAssetPathDescriptor(apf, baseId); break;
            case ComponentRefField crf: DrawComponentRefDescriptor(crf, baseId); break;
            case ButtonField af: DrawButtonDescriptor(af, baseId); break;
            case KoreEventField kef: DrawKoreEventDescriptor(kef, baseId); break;
            case ListField lf: DrawListDescriptor(c, lf, baseId); break;
        }
    }

    static void DrawTextDescriptor(TextField tf)
    {
        DrawField(tf.Label, () => ImGui.TextDisabled(tf.Get()));
    }

    static void DrawFloatDescriptor(FloatField ff, string baseId)
    {
        float v = ff.Get();
        DrawField(ff.Label, () =>
        {
            bool changed;
            if (ff.Slider && ff.Min != ff.Max)
                changed = ImGui.SliderFloat($"##{baseId}", ref v, ff.Min, ff.Max, "%.3f", ImGuiSliderFlags.AlwaysClamp);
            else if (ff.Min != ff.Max)
                changed = ImGui.DragFloat($"##{baseId}", ref v, ff.Value, ff.Min, ff.Max);
            else
                changed = ImGui.DragFloat($"##{baseId}", ref v, ff.Value);
            if (changed) ff.Set?.Invoke(v);
        });
    }

    static void DrawIntDescriptor(IntField iF, string baseId)
    {
        int v = iF.Get();
        DrawField(iF.Label, () =>
        {
            bool changed;
            if (iF.Slider && iF.Min != iF.Max)
                changed = ImGui.SliderInt($"##{baseId}", ref v, iF.Min, iF.Max, "%d", ImGuiSliderFlags.AlwaysClamp);
            else if (iF.Min != iF.Max)
                changed = ImGui.DragInt($"##{baseId}", ref v, iF.Value, iF.Min, iF.Max);
            else
                changed = ImGui.DragInt($"##{baseId}", ref v, iF.Value);
            if (changed) iF.Set?.Invoke(v);
        });
    }

    static void DrawBoolDescriptor(BoolField bf, string baseId)
    {
        bool v = bf.Get();
        DrawField(bf.Label, () =>
        {
            if (ImGui.Checkbox($"##{baseId}", ref v)) bf.Set?.Invoke(v);
        });
    }

    static void DrawBool2Descriptor(Bool2Field bf2, string baseId)
    {
        bool v = bf2.GetFirst();
        bool v2 = bf2.GetSecond();
        DrawField(bf2.Label, () =>
        {
            if (ImGui.Checkbox($"##{baseId}_fst", ref v)) bf2.Set?.Invoke(v, v2);
            ImGui.SameLine();
            if (ImGui.Checkbox($"##{baseId}_sec", ref v2)) bf2.Set?.Invoke(v, v2);
        });
    }

    static void DrawStringDescriptor(StringField sf, string baseId)
    {
        string v = sf.Get();
        DrawField(sf.Label, () =>
        {
            if (ImGui.InputText($"##{baseId}", ref v, (uint)sf.MaxLength))
                sf.Set?.Invoke(v);
        });
    }

    static void DrawEnumDescriptor(EnumField ef, string baseId)
    {
        int idx = ef.Get();
        DrawField(ef.Label, () =>
        {
            if (ImGui.Combo($"##{baseId}", ref idx, ef.Names, ef.Names.Length))
                ef.Set?.Invoke(idx);
        });
    }

    static void DrawVector2Descriptor(Vector2Field v2f, string baseId)
    {
        Vector2 v = v2f.Get();

        System.Numerics.Vector2 vector = new System.Numerics.Vector2(v.X, v.Y);
        DrawField($"{v2f.Label}", () =>
        {
            bool changed;
            if (v2f.Min != v2f.Max)
            {
                changed = ImGui.DragFloat2($"##{baseId}", ref vector, 0.1f, v2f.Min, v2f.Max);
            }
            else
            {
                changed = ImGui.DragFloat2($"##{baseId}", ref vector, 0.1f);
            }

            if (changed) v2f.Set?.Invoke(new Vector2(vector.X, vector.Y));   // avant : Set était appelé à chaque frame, même sans modification
        });
    }

    static void DrawVector3Descriptor(Vector3Field v3f, string baseId)
    {
        Vector3 v = v3f.Get();

        var vector = new System.Numerics.Vector3(v.X, v.Y, v.Z);
        DrawField(v3f.Label, () =>
        {
            if (ImGui.DragFloat3($"##{baseId}", ref vector, v3f.Speed))
                v3f.Set?.Invoke(new Vector3(vector.X, vector.Y, vector.Z));
        });
    }

    static void DrawTextureDescriptor(TextureField texF, string baseId)
    {
        var (tex, path) = texF.Get();
        var (newTex, newPath) = DrawTextureField(texF.Label, tex, path, baseId);
        if (newPath != path || newTex != tex)
            texF.Set?.Invoke(newTex, newPath);
    }

    static void DrawColorDescriptor(ColorField colF, string baseId)
    {
        Color col = colF.Get();

        System.Numerics.Vector4 col4 = new System.Numerics.Vector4(
            col.R / 255f, col.G / 255f, col.B / 255f, col.A / 255f);

        DrawField(colF.Label, () =>
        {
            if (ImGui.ColorPicker4($"{baseId}_col", ref col4))
            {
                colF.Set?.Invoke(new Color(
                    (int)(col4.X * 255),
                    (int)(col4.Y * 255),
                    (int)(col4.Z * 255),
                    (int)(col4.W * 255)
                ));
            }
        });
    }

    static void DrawAudioClipDescriptor(AudioClipField aucf, string baseId)
    {
        string path = aucf.Get();
        string newPath = DrawAssetPathField(aucf.Label, path, AudioExtensions, baseId);
        if (newPath != path)
            aucf.Set?.Invoke(newPath);
    }

    static void DrawAnimationClipDescriptor(AnimationClipField ancf, string baseId)
    {
        var (clip, path) = ancf.Get();
        string newPath = DrawAssetPathField(ancf.Label, path, [AnimationClip.Extension], baseId);
        if (newPath != path)
            ancf.Set?.Invoke(clip, newPath);
    }

    static void DrawAssetPathDescriptor(AssetPathField apf, string baseId)
    {
        string path = apf.Get();
        string newPath = DrawAssetPathField(apf.Label, path, apf.Extensions, baseId);
        if (newPath != path)
            apf.Set?.Invoke(newPath);
    }

    static void DrawComponentRefDescriptor(ComponentRefField crf, string baseId)
    {
        var current = crf.Get();
        var picked = DrawComponentPicker(crf.Label, $"cref_{baseId}", crf.ComponentType, current);
        if (!ReferenceEquals(picked, current)) crf.Set?.Invoke(picked);
    }

    static void DrawButtonDescriptor(ButtonField af, string baseId)
    {
        float width = ImGui.GetContentRegionAvail().X;
        if (ImGui.Button($"{af.Label}##{baseId}", new System.Numerics.Vector2(width, 0)))
            af.Action();
        if (af.Tooltip != null && ImGui.IsItemHovered())
            ImGui.SetTooltip(af.Tooltip);
    }

    static void DrawKoreEventDescriptor(KoreEventField kef, string baseId)
    {
        DrawKoreEvent(kef.Label, kef.Get(), baseId);
    }

    static void DrawListDescriptor(object c, ListField lf, string baseId)
    {
        int count = lf.Count();
        if (ImGui.CollapsingHeader($"{lf.Label} ({count})##{baseId}"))
        {
            ImGui.Indent();
            int removeAt = -1;

            for (int i = 0; i < count; i++)
            {
                string itemKey = $"{baseId}_{i}";
                if (!listItemOpen.TryGetValue(itemKey, out bool isOpen)) isOpen = true;

                ImGui.SetNextItemOpen(isOpen, ImGuiCond.Always);
                bool open = ImGui.CollapsingHeader($"{lf.ItemHeader(i)}##{itemKey}");
                listItemOpen[itemKey] = open;

                if (ImGui.BeginPopupContextItem($"ctx_{itemKey}"))
                {
                    if (lf.ItemContextActions != null)
                    {
                        foreach (var (label, action) in lf.ItemContextActions(i))
                            if (ImGui.MenuItem(label)) action();
                        ImGui.Separator();
                    }
                    if (ImGui.MenuItem("Remove")) removeAt = i;
                    ImGui.EndPopup();
                }

                if (open)
                {
                    ImGui.Indent();
                    foreach (var itemField in lf.ItemFields(i))
                        DrawFieldDescriptor(c, itemField);
                    ImGui.Unindent();
                }
            }

            if (removeAt >= 0)
                lf.RemoveItem?.Invoke(removeAt);

            if (lf.AddItem != null && ImGui.Button($"+ Add##{baseId}"))
                lf.AddItem();

            ImGui.Unindent();
        }
    }
}