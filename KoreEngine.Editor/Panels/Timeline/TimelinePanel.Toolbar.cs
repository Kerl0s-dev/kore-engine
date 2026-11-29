using ImGuiNET;
using NVec4 = System.Numerics.Vector4;

namespace KoreEngine;

partial class TimelinePanel
{
    void DrawToolbar(AnimationClip clip)
    {
        float duration = clip.EffectiveDuration;

        if (ImGui.Button(playing ? "Pause" : "Play"))
        {
            playing = !playing;
            if (playing) StopRecording();
            if (playing && time >= duration) time = 0f;
        }
        ImGui.SameLine();
        if (ImGui.Button("Stop")) { playing = false; time = 0f; }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(90f);
        float t = time;
        if (ImGui.DragFloat("##time", ref t, 0.005f, 0f, duration, "%.3f s")) { time = t; playing = false; }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(80f);
        float dur = clip.Duration;
        if (ImGui.DragFloat("Duration", ref dur, 0.01f, 0.01f, 600f, "%.2f")) clip.Duration = MathF.Max(0.01f, dur);

        ImGui.SameLine();
        bool loop = clip.Loop;
        if (ImGui.Checkbox("Loop", ref loop)) clip.Loop = loop;

        ImGui.SameLine();
        bool canRecord = preview.Root != null;
        ImGui.BeginDisabled(!canRecord && !recording);
        // 'recording' change pendant le clic : on fige sa valeur pour que Push et Pop restent appariés
        bool wasRecording = recording;
        if (wasRecording) ImGui.PushStyleColor(ImGuiCol.Button, new NVec4(0.75f, 0.15f, 0.15f, 1f));
        if (ImGui.Button(wasRecording ? "Recording" : "Record"))
        {
            if (wasRecording) StopRecording(); else StartRecording();
        }
        if (wasRecording) ImGui.PopStyleColor();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Record : The values modified in the inspector are save as keyframes in realtime.");

        // Ligne 2
        ImGui.TextDisabled("Target :");
        ImGui.SameLine();
        ImGui.Text(preview.Source?.Name ?? "(none)");
        ImGui.SameLine();
        ImGui.Checkbox("Lock", ref lockTarget);
        ImGui.SameLine();
        if (ImGui.SmallButton("Refresh")) { StopRecording(); preview.Refresh(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Refresh the preview");

        ImGui.SameLine();
        ImGui.SetNextItemWidth(80f);
        ImGui.Combo("Snap", ref snapIndex, SnapNames, SnapNames.Length);

        ImGui.SameLine();
        if (ImGui.SmallButton("+ Track")) ImGui.OpenPopup("##addtrack");
        DrawAddTrackPopup(clip);

        ImGui.SameLine();
        if (ImGui.SmallButton("Fit")) { pxPerSec = MathF.Max(20f, (ImGui.GetContentRegionAvail().X - LabelW - 30f) / clip.EffectiveDuration); viewStart = 0f; }

        ImGui.SameLine();
        bool dirty = ClipEditSession.IsDirty;
        ImGui.BeginDisabled(!dirty);
        if (ImGui.Button(dirty ? "Save*" : "Save")) ClipEditSession.Save();
        ImGui.EndDisabled();
    }

    void DrawAddTrackPopup(AnimationClip clip)
    {
        if (!ImGui.BeginPopup("##addtrack")) return;
        for (int i = 1; i < ClipInspector.TrackPresets.Length; i++)
        {
            string path = ClipInspector.TrackPresets[i];
            bool exists = clip.Tracks.Any(tr => tr.Path == path);
            ImGui.BeginDisabled(exists);
            if (ImGui.MenuItem(path)) AddTrack(clip, path);
            ImGui.EndDisabled();
        }
        ImGui.EndPopup();
    }

    void AddTrack(AnimationClip clip, string path)
    {
        var track = new AnimationTrack { Path = path };
        float value = 0f;
        if (preview.Root != null) RecordTracker.TryRead(preview.Root, path, out value);
        bool isStep = path.EndsWith(".Frame") || path.EndsWith(".FlipX") || path.EndsWith(".FlipY");
        track.SetKey(0f, value, isStep ? Interpolation.Step : Interpolation.Linear);
        clip.Tracks.Add(track);
    }

    void DrawWarnings()
    {
        if (ClipEditSession.Warnings.Count == 0 && bindWarnings.Count == 0) return;
        var yellow = new NVec4(1f, 0.8f, 0.3f, 1f);
        foreach (var w in ClipEditSession.Warnings.Take(2)) ImGui.TextColored(yellow, w);
        foreach (var w in bindWarnings.Take(3)) ImGui.TextColored(yellow, w);
        int more = ClipEditSession.Warnings.Count + bindWarnings.Count - 5;
        if (more > 0) ImGui.TextDisabled($"... and {more} other warning(s)");
    }
}
