using ImGuiNET;
using NVec2 = System.Numerics.Vector2;

namespace KoreEngine;

/// <summary>
/// Timeline (dopesheet) du clip en cours d'édition (voir <see cref="ClipEditSession"/>) :
/// scrub, lecture, déplacement de keyframes, mode Record. L'aperçu se fait dans <see cref="AnimationPreview"/>.
/// </summary>
public sealed partial class TimelinePanel
{
    const float LabelW = 230f;

    const float RowH = 22f;

    const float RulerH = 24f;

    const float KeyRadius = 5f;

    static readonly (string Name, float Step)[] Snaps = { ("Off", 0f), ("1/60 s", 1f / 60f), ("0.05 s", 0.05f), ("0.1 s", 0.1f), ("0.25 s", 0.25f) };

    static readonly string[] SnapNames = Snaps.Select(s => s.Name).ToArray();

    static readonly string[] InterpNames = Enum.GetNames<Interpolation>();

    readonly AnimationPreview preview;

    readonly KeySelection selection = new();

    readonly RecordTracker tracker = new();

    // Lecture
    float time;

    bool playing;

    bool recording;

    bool lockTarget;

    // Liaison clip -> clone
    AnimationClip? boundClip;

    GameObject? boundRoot;

    string boundSignature = "";

    PropertyBinding?[] bindings = Array.Empty<PropertyBinding?>();

    readonly List<string> bindWarnings = new();

    // Vue
    float viewStart;

    float pxPerSec = 220f;

    int snapIndex = 1;

    // Interaction
    enum DragMode { None, Scrub, Keys, Box, Pan }

    DragMode drag = DragMode.None;

    float dragMouseStartX;

    NVec2 boxStart;

    bool boxAdditive;

    int ctxRow = -1;

    bool ctxOnKey;

    float ctxTime;

    public TimelinePanel(AnimationPreview preview) => this.preview = preview;

    // ------------------------------------------------------------------
    // Enregistrement
    // ------------------------------------------------------------------

    void StartRecording()
    {
        if (preview.Root == null || ClipEditSession.Clip == null) return;
        playing = false;
        recording = true;
        EditorSelection.Selected = preview.Root;   // l'Inspector édite maintenant le CLONE, jamais la scène
        tracker.Capture(preview.Root);
    }

    void StopRecording()
    {
        if (!recording) return;
        recording = false;
        if (preview.Root != null && EditorSelection.Selected != null && preview.Owns(EditorSelection.Selected))
            EditorSelection.Selected = preview.Source;
    }

    // ------------------------------------------------------------------
    // Mise à jour (avant le dessin)
    // ------------------------------------------------------------------

    void Rebind(AnimationClip clip)
    {
        bindWarnings.Clear();
        bindings = preview.Root != null
            ? AnimationBinder.Bind(preview.Root, clip, w => bindWarnings.Add(w))
            : Array.Empty<PropertyBinding?>();
        boundClip = clip;
        boundRoot = preview.Root;
        boundSignature = AnimationBinder.Signature(clip);
    }

    void UpdateState(AnimationClip? clip)
    {
        // Suivi de la sélection : la cible est le dernier objet de la scène sélectionné (sauf verrouillage / enregistrement)
        var sel = EditorSelection.Selected;
        preview.AllowFollow = !recording && !lockTarget;
        preview.FollowSelection();

        // La cible ou le clone a disparu
        if (preview.Source != null && preview.Root != null && !preview.IsAlive)
        {
            StopRecording();
            preview.SetSource(null);
        }

        // Quitter l'enregistrement si l'utilisateur sélectionne autre chose
        if (recording && (preview.Root == null || sel == null || !preview.Owns(sel)))
            recording = false;

        if (clip == null) return;
        selection.Prune(clip);

        if (!ReferenceEquals(clip, boundClip) || !ReferenceEquals(preview.Root, boundRoot)
            || AnimationBinder.Signature(clip) != boundSignature)
            Rebind(clip);

        float duration = clip.EffectiveDuration;

        // Mode Record : les modifications faites dans l'Inspector depuis la frame précédente deviennent des keyframes
        if (recording && preview.Root != null)
        {
            if (tracker.Commit(preview.Root, clip, time) > 0)
                Rebind(clip);   // une piste a pu être créée
        }

        // Lecture
        if (playing)
        {
            time += Time.deltaTime;
            if (time >= duration)
            {
                if (clip.Loop) time %= duration;
                else { time = duration; playing = false; }
            }
        }
        time = Math.Clamp(time, 0f, duration);

        // Le clip est appliqué au clone, puis on mémorise son état comme nouvelle référence d'enregistrement
        if (preview.Root != null)
        {
            AnimationBinder.Apply(bindings, clip, time);
            if (recording) tracker.Capture(preview.Root);
        }

        preview.Overlay = $"{time:0.000} s / {duration:0.###} s" + (recording ? "   REC" : "");
    }

    // ------------------------------------------------------------------
    // Fenêtre
    // ------------------------------------------------------------------

    public void Draw()
    {
        if (!ImGui.Begin("Timeline")) { ImGui.End(); return; }

        var clip = ClipEditSession.Clip;
        UpdateState(clip);

        // Tant que la Timeline a le focus, les raccourcis globaux de l'éditeur (Suppr, W/E/R, F, Ctrl+S) sont suspendus :
        // Suppr supprime des keyframes, pas l'objet sélectionné.
        bool focused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        if (focused) ImGui.SetNextFrameWantCaptureKeyboard(true);

        if (clip == null)
        {
            ImGui.TextDisabled("Select a \'.kanim\' file in the project panel (or create one : Create > Animation Clip).");
            ImGui.End();
            return;
        }

        DrawToolbar(clip);
        DrawWarnings();
        DrawDopesheet(clip, focused);

        ImGui.End();
    }
}
