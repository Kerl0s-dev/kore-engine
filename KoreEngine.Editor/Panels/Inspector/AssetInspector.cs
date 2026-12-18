using ImGuiNET;
using SDL3;

namespace KoreEngine;

/// <summary>
/// Inspector d'un asset du Project Panel : un petit sous-inspecteur par type de fichier.
/// Les réglages sont stockés dans un .kmeta à côté de l'asset (voir AssetMeta).
/// </summary>
public static class AssetInspector
{
    // Textures
    static string? loadedPath;
    static TextureImportSettings? textureSettings;

    // Audio
    static string? loadedAudioPath;
    static AudioImportSettings? audioSettings;
    static IntPtr previewTrack, previewAudio;
    static bool previewActive;

    public static void Draw(string path)
    {
        // Fichier supprimé ou dossier renommé entre-temps : on désélectionne.
        if (!File.Exists(path))
        {
            StopPreview();
            EditorSelection.SelectedAssetPath = null;
            return;
        }

        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (!AudioImportSettings.SupportedExtensions.Contains(ext)) StopPreview();

        ImGui.TextUnformatted($"{Path.GetFileName(path)} - {FormatSize(new FileInfo(path).Length)}");
        ImGui.Separator();

        bool readOnly = ProjectPanel.IsPathReadOnly(path);

        if (TextureCache.SupportedExtensions.Contains(ext))
            DrawTexture(path, readOnly);
        else if (AudioImportSettings.SupportedExtensions.Contains(ext))
            DrawAudio(path, readOnly);
        else if (ext == AnimationClip.Extension)
            ClipInspector.Draw(path, readOnly);
        else if (ext == ".kmat")
            DrawMaterial(path);
        else if (ext == ".shader" || ext == ".cs")
            DrawFiles(path);
        else
            ImGui.TextDisabled("No import settings for this type of file.");
    }

    // ---------------------------------------------------------------
    // Files
    // ---------------------------------------------------------------
    static void DrawFiles(string path) {
        ImGui.BeginChild("##file", new System.Numerics.Vector2(0, 0), ImGuiChildFlags.None, ImGuiWindowFlags.HorizontalScrollbar);
        
        string[] lines = File.ReadAllLines(path);

        foreach (string line in lines) {
            ImGui.TextDisabled(line);
        }

        ImGui.EndChild();
    }

    // ---------------------------------------------------------------
    // Matériaux
    // ---------------------------------------------------------------

    static void DrawMaterial(string path)
    {
        var material = MaterialCache.Get(path);

        ImGui.TextDisabled("Material");

        // Aperçu : une sphère dessinée avec le shader du matériau
        float size = MathF.Min(ImGui.GetContentRegionAvail().X, 192f);
        IntPtr preview = MaterialPreview.Get(path);
        if (preview != IntPtr.Zero)
            ImGui.Image(preview, new System.Numerics.Vector2(size, size));
        else
            ImGui.Dummy(new System.Numerics.Vector2(size, size));   // en cours de rendu

        if (material == null)
        {
            ImGui.TextDisabled("Impossible to load the material.");
            return;
        }

        // Changer le shader réécrit la ligne "Shader:" du .kmat ; le matériau est relu à l'image suivante
        string shaderPath = material.ShaderPath;
        string pickedShader = InspectorPanel.DrawAssetPathField("Shader", shaderPath, new[] { ".shader" }, $"matshader_{path.GetHashCode()}");
        if (pickedShader != shaderPath)
        {
            Material.SetShader(path, pickedShader);
            return;
        }

        if (material.Shader == null)
        {
            ImGui.TextColored(new System.Numerics.Vector4(0.9f, 0.45f, 0.4f, 1f), "Shader missing or in error (see the Console).");
        }
        else
        {
            foreach (var param in material.Params)
            {
                if (MaterialParamSet.IsBuiltIn(param)) continue;   // Time / Resolution : remplis par le moteur
                var value = material.GetDefault(param);
                ImGui.TextDisabled($"{param.Name}: {string.Join(", ", value.Select(v => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)))}");
            }
        }

        ImGui.Separator();
        DrawFiles(path);
    }

    // ---------------------------------------------------------------
    // Textures
    // ---------------------------------------------------------------

    static void DrawTexture(string path, bool readOnly)
    {
        if (loadedPath != path)
        {
            textureSettings = TextureImportSettings.Load(path);
            loadedPath = path;
        }
        var settings = textureSettings!;

        ImGui.TextDisabled("Texture Import Settings");

        ImGui.BeginDisabled(readOnly);
        foreach (var f in settings.GetInspectorFields(path))
            InspectorPanel.DrawFieldDescriptor(settings, f);
        ImGui.EndDisabled();

        if (readOnly)
            ImGui.TextDisabled("Diretory in read-only : settings not modifiable.");

        ImGui.Separator();

        // Aperçu : agrandi pour que l'effet du filtrage (pixels nets ou lissés) soit visible.
        IntPtr tex = TextureCache.Get(path);
        if (tex == IntPtr.Zero) { ImGui.TextDisabled("Impossible to load the texture."); return; }

        SDL.GetTextureSize(tex, out float tw, out float th);
        ImGui.TextDisabled($"{(int)tw} x {(int)th}");

        float scale = MathF.Min(ImGui.GetContentRegionAvail().X / tw, 256f / th);
        ImGui.Image(tex, new System.Numerics.Vector2(tw * scale, th * scale));
    }

    // ---------------------------------------------------------------
    // Audio
    // ---------------------------------------------------------------

    static void DrawAudio(string path, bool readOnly)
    {
        if (loadedAudioPath != path)
        {
            audioSettings = AudioImportSettings.Load(path);
            loadedAudioPath = path;
        }
        var settings = audioSettings!;

        ImGui.TextDisabled("Audio Import Settings");

        ImGui.BeginDisabled(readOnly);
        foreach (var f in settings.GetInspectorFields(path))
            InspectorPanel.DrawFieldDescriptor(settings, f);
        ImGui.EndDisabled();

        if (readOnly)
            ImGui.TextDisabled("Diretory in read-only : settings not modifiable.");

        ImGui.Separator();

        if (ImGui.Button("Preview")) Preview(path);
        ImGui.SameLine();
        if (ImGui.Button("Stop")) StopPreview();

        ImGui.Spacing();
        ImGui.TextDisabled(settings.LoadMode == AudioLoadMode.Streaming
            ? "Streaming : read from disk during playback (low memory usage, suitable for music)."
            : "In memory : fully decoded upon loading (minimal latency, suitable for sound effects).");
        ImGui.TextDisabled("The settings take effect when the clip is loaded (next Play or next scene).");
    }

    static void Preview(string path)
    {
        if (previewTrack == IntPtr.Zero) previewTrack = AudioManager.CreateTrack();
        else AudioManager.StopTrack(previewTrack);

        if (previewAudio != IntPtr.Zero) AudioManager.DestroyAudio(previewAudio);

        // Rechargé à chaque clic : l'aperçu reflète donc les réglages courants (mode et volume).
        previewAudio = AudioManager.LoadAudioAsset(path);
        if (previewAudio == IntPtr.Zero) return;

        AudioManager.PlayTrack(previewTrack, previewAudio);
        previewActive = true;
    }

    /// <summary>Public : InspectorPanel l'appelle aussi quand aucun asset n'est sélectionné.</summary>
    public static void StopPreview()
    {
        if (!previewActive) return;
        if (previewTrack != IntPtr.Zero) AudioManager.StopTrack(previewTrack);
        previewActive = false;
    }

    static string FormatSize(long b) =>
        b < 1024 ? $"{b} B" :
        b < 1024 * 1024 ? $"{b / 1024f:0.#} KB" :
        $"{b / (1024f * 1024f):0.##} MB";
}

/// <summary>
/// Inspector d'un clip .kanim (sélectionné dans le Project Panel) : propriétés du clip, pistes et keyframes,
/// avec Save / Revert. Appelé par AssetInspector.Draw pour l'extension .kanim.
/// </summary>
public static class ClipInspector
{
    // Réglages du générateur de piste de frames
    static int genFirstFrame;
    static int genFrameCount = 4;
    static float genFrameDuration = 0.1f;

    public static readonly string[] TrackPresets =
    {
        "(custom)",
        "Transform.Position.X", "Transform.Position.Y",
        "Transform.Rotation",
        "Transform.Scale.X", "Transform.Scale.Y",
        "SpriteRenderer.Frame",
        "SpriteRenderer.Color.R", "SpriteRenderer.Color.G", "SpriteRenderer.Color.B", "SpriteRenderer.Color.A",
        "SpriteRenderer.FlipX", "SpriteRenderer.FlipY",
    };

    static readonly string[] InterpolationNames = Enum.GetNames<Interpolation>();

    public static void Draw(string path, bool readOnly)
    {
        ClipEditSession.EnsureLoaded(path);
        var c = ClipEditSession.Clip!;

        ImGui.TextDisabled("Animation Clip");
        foreach (var w in ClipEditSession.Warnings)
            ImGui.TextColored(new System.Numerics.Vector4(1f, 0.8f, 0.3f, 1f), w);

        ImGui.BeginDisabled(readOnly);
        foreach (var f in ClipFields(c))
            InspectorPanel.DrawFieldDescriptor(c, f);
        ImGui.EndDisabled();

        ImGui.Separator();

        bool dirty = ClipEditSession.IsDirty;
        ImGui.BeginDisabled(readOnly || !dirty);
        if (ImGui.Button("Save")) ClipEditSession.Save();
        ImGui.SameLine();
        if (ImGui.Button("Revert")) ClipEditSession.Reload();
        ImGui.EndDisabled();

        if (dirty)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("modifié, non enregistré");
        }

        ImGui.Spacing();
        ImGui.TextDisabled("Chemins : Composant.Membre[.Sous-membre] sur l'objet portant l'Animator (ex. Transform.Rotation).");
        ImGui.TextDisabled("Frames : « Step » pour passer d'une frame à l'autre sans interpolation.");
        ImGui.TextDisabled("Fenêtre Timeline : scrub, déplacement de keyframes et enregistrement (Record).");
    }

    static IEnumerable<InspectorField> ClipFields(AnimationClip c)
    {
        yield return new StringField { Label = "Name", Get = () => c.Name, Set = v => c.Name = v };
        yield return new FloatField
        {
            Label = "Duration (s)",
            Get = () => c.Duration,
            Set = v => c.Duration = v,
            Value = 0.05f,
            Min = 0.01f,
            Max = 600f
        };
        yield return new BoolField { Label = "Loop", Get = () => c.Loop, Set = v => c.Loop = v };

        yield return new ListField
        {
            Label = "Tracks",
            Count = () => c.Tracks.Count,
            ItemHeader = i => string.IsNullOrEmpty(c.Tracks[i].Path)
                ? $"Track {i}" : $"{c.Tracks[i].Path} ({c.Tracks[i].Keys.Count})",
            ItemFields = i => TrackFields(c, i),
            AddItem = () => c.Tracks.Add(new AnimationTrack
            {
                Path = "Transform.Rotation",
                Keys = { new Keyframe { Time = 0f, Value = 0f } }
            }),
            RemoveItem = i => c.Tracks.RemoveAt(i)
        };

        // Piste de frames de spritesheet : numérotation ligne par ligne dans la grille FrameSize du SpriteRenderer
        yield return new IntField { Label = "First Frame", Get = () => genFirstFrame, Set = v => genFirstFrame = v, Min = 0, Max = 4096 };
        yield return new IntField { Label = "Frame Count", Get = () => genFrameCount, Set = v => genFrameCount = v, Min = 1, Max = 256 };
        yield return new FloatField
        {
            Label = "Frame Duration (s)",
            Get = () => genFrameDuration,
            Set = v => genFrameDuration = v,
            Value = 0.01f,
            Min = 0.01f,
            Max = 5f
        };
        yield return new ButtonField
        {
            Label = "Add Sprite Frames Track",
            Action = () =>
            {
                var g = AnimationClip.FromFrames("", genFirstFrame, genFrameCount, genFrameDuration);
                c.Tracks.Add(g.Tracks[0]);
                c.Duration = MathF.Max(c.Duration, g.Duration);
            },
            Tooltip = "Ajoute une piste SpriteRenderer.Frame en escalier (frames consécutives)."
        };
    }

    static IEnumerable<InspectorField> TrackFields(AnimationClip c, int i)
    {
        var t = c.Tracks[i];
        yield return new EnumField
        {
            Label = "Preset",
            Names = TrackPresets,
            Get = () => Math.Max(0, Array.IndexOf(TrackPresets, t.Path)),
            Set = idx => { if (idx > 0) t.Path = TrackPresets[idx]; }
        };
        yield return new StringField { Label = "Path", Get = () => t.Path, Set = v => t.Path = v, MaxLength = 128 };

        yield return new ListField
        {
            Label = $"Keys##trk{i}",
            Count = () => t.Keys.Count,
            ItemHeader = k => $"{t.Keys[k].Time:0.###} s  →  {t.Keys[k].Value:0.###}",
            ItemFields = k => KeyFields(t, k),
            AddItem = () =>
            {
                float time = t.Keys.Count > 0 ? t.Keys[^1].Time + 0.1f : 0f;
                float value = t.Keys.Count > 0 ? t.Keys[^1].Value : 0f;
                t.Keys.Add(new Keyframe { Time = time, Value = value });
            },
            RemoveItem = k => t.Keys.RemoveAt(k)
        };

        yield return new ButtonField { Label = $"Sort Keys##srt{i}", Action = t.SortKeys, Tooltip = "Trie les keyframes par temps." };
    }

    static IEnumerable<InspectorField> KeyFields(AnimationTrack t, int k)
    {
        ImGui.PushID(k);

        yield return new FloatField
        {
            Label = "Time",
            Get = () => t.Keys[k].Time,
            Set = v => { var key = t.Keys[k]; key.Time = v; t.Keys[k] = key; },
            Value = 0.01f,
            Min = 0f,
            Max = 600f
        };
        yield return new FloatField
        {
            Label = "Value",
            Get = () => t.Keys[k].Value,
            Set = v => { var key = t.Keys[k]; key.Value = v; t.Keys[k] = key; },
            Value = 0.1f
        };
        yield return new EnumField
        {
            Label = "Interpolation",
            Names = InterpolationNames,
            Get = () => (int)t.Keys[k].Interpolation,
            Set = idx => { var key = t.Keys[k]; key.Interpolation = (Interpolation)idx; t.Keys[k] = key; }
        };

        ImGui.PopID();
    }
}
