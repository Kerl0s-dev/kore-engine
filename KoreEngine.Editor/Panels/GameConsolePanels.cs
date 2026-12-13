using System.Numerics;
using ImGuiNET;
using SDL3;

namespace KoreEngine;

public class GamePanel
{
    readonly Renderer renderer;
    readonly RenderTexture renderTexture;

    // (0,0) = "Free" : la texture suit la taille du panneau (comportement d'un jeu buildé redimensionnable).
    static readonly (string Name, int W, int H)[] Presets =
    {
        ("Free", 0, 0),
        ("2560x1440 (16:9)", 2560, 1440),
        ("1920x1080 (16:9)", 1920, 1080),
        ("1280x720 (16:9)", 1280, 720),
        ("1024x768 (4:3)", 1024, 768)
    };
    static readonly string[] PresetNames = Presets.Select(p => p.Name).ToArray();
    int presetIndex = 2;

    int pendingW, pendingH;

    public GamePanel(Renderer renderer, int width, int height)
    {
        this.renderer = renderer;
        renderTexture = new RenderTexture(renderer, width, height);
        pendingW = renderTexture.Width;
        pendingH = renderTexture.Height;
    }

    /// <summary>Début de frame, avant RenderScene (Resize est sans effet si la taille est identique).</summary>
    public void ApplyPendingResize() => renderTexture.Resize(pendingW, pendingH);

    /// <summary>
    /// L'UI du jeu (UICanvas.ScaleX/Y) lit SceneManager.ViewportWidth/Height : à appeler avant SceneManager.Update ET avant le rendu de ce panneau.
    /// </summary>
    const float LogicalH = 1080f;

    float LogicalScale => renderTexture.Height / LogicalH;           // pixels texture par unité logique
    int LogicalW => (int)MathF.Round(renderTexture.Width / LogicalScale);

    public void BindUiSize()
    {
        SceneManager.ViewportWidth = LogicalW;
        SceneManager.ViewportHeight = (int)LogicalH;
    }

    public void RenderScene(Scene? scene)
    {
        BindUiSize();
        renderTexture.BeginRender();

        if (scene != null)
        {
            var cam = scene.Camera;
            cam.ViewWidth = LogicalW;          // 1920 en 16:9, plus large/étroit sinon : pas de distorsion
            cam.ViewHeight = (int)LogicalH;

            float s = LogicalScale;
            renderer.RenderScale = s;   // échelle logique (1920x1080) -> pixels de la texture

            renderer.PostProcess.Render(cam, () =>
            {
                renderer.Clear(cam.Color);
                scene.RenderWorld(renderer);
            });

            // L'UI est dessinée après les effets : elle n'est pas affectée par le post-processing
            scene.RenderOverlay(renderer);

            renderer.Flush();                  // soumettre avec l'échelle active
            renderer.RenderScale = 1f;         // sinon l'écran réel serait dessiné à la mauvaise échelle
        }

        renderTexture.EndRender();
    }

    public void Draw()
    {
        // Par défaut, aucun survol : couvre le cas où le panneau est replié/caché.
        SceneManager.ViewportMouseInBounds = false;

        if (!EditorPanels.IsOpen("Game")) return;
        if (!EditorPanels.Begin("Game")) { ImGui.End(); return; }

        ImGui.SetNextItemWidth(180f);
        ImGui.Combo("##resolution", ref presetIndex, PresetNames, PresetNames.Length);

        var avail = ImGui.GetContentRegionAvail();
        int availW = Math.Max(1, (int)avail.X);
        int availH = Math.Max(1, (int)avail.Y);

        var (_, pw, ph) = Presets[presetIndex];
        bool free = pw == 0;
        pendingW = free ? availW : pw;
        pendingH = free ? availH : ph;

        // Free : on remplit le panneau. Preset : on garde le ratio (bandes noires).
        float texW = renderTexture.Width, texH = renderTexture.Height;
        float scale = free ? 1f : MathF.Min(avail.X / texW, avail.Y / texH);

        var size = free
            ? new System.Numerics.Vector2(availW, availH)
            : new System.Numerics.Vector2(texW * scale, texH * scale);

        var cursor = ImGui.GetCursorPos();
        ImGui.SetCursorPos(new System.Numerics.Vector2(
            cursor.X + (avail.X - size.X) * 0.5f,
            cursor.Y + (avail.Y - size.Y) * 0.5f));

        var imagePos = ImGui.GetCursorScreenPos();
        ImGui.Image(renderTexture.Texture, size);

        // Souris en coordonnées "écran du jeu" (pixels de la texture), pas du panneau.
        var mouse = ImGui.GetIO().MousePos;
        SceneManager.ViewportMouseX = (mouse.X - imagePos.X) / size.X * SceneManager.ViewportWidth;
        SceneManager.ViewportMouseY = (mouse.Y - imagePos.Y) / size.Y * SceneManager.ViewportHeight;
        SceneManager.ViewportMouseInBounds = ImGui.IsItemHovered();

        ImGui.End();
    }

    public void Destroy() => renderTexture.Destroy();
}

public class ConsolePanel
{
    bool showInfo = true;
    bool showWarning = true;
    bool showError = true;
    bool showSucess = true;
    bool autoScroll = true;
    bool scrollToBottom = false;

    string filter = "";

    static readonly Vector4 ColorInfo = new(0.85f, 0.85f, 0.85f, 1f);
    static readonly Vector4 ColorWarning = new(1f, 0.85f, 0f, 1f);
    static readonly Vector4 ColorError = new(1f, 0.3f, 0.3f, 1f);
    static readonly Vector4 ColorSucess = new(0f, 1f, 0f, 1f);

    public ConsolePanel()
    {
        Logger.OnLog += _ => { if (autoScroll) scrollToBottom = true; };
    }

    public void Draw()
    {
        if (!EditorPanels.IsOpen("Console")) return;
        EditorPanels.Begin("Console");

        // --- Barre d'outils ---
        if (ImGui.Button("Clear")) Logger.Clear();
        ImGui.SameLine();

        ImGui.PushStyleColor(ImGuiCol.Text, ColorInfo);
        ImGui.Checkbox("Info##f", ref showInfo);
        ImGui.PopStyleColor();
        ImGui.SameLine();

        ImGui.PushStyleColor(ImGuiCol.Text, ColorWarning);
        ImGui.Checkbox("Warning##f", ref showWarning);
        ImGui.PopStyleColor();
        ImGui.SameLine();

        ImGui.PushStyleColor(ImGuiCol.Text, ColorError);
        ImGui.Checkbox("Error##f", ref showError);
        ImGui.PopStyleColor();
        ImGui.SameLine();

        ImGui.PushStyleColor(ImGuiCol.Text, ColorSucess);
        ImGui.Checkbox("Sucess##f", ref showSucess);
        ImGui.PopStyleColor();
        ImGui.SameLine();

        ImGui.Checkbox("Auto-scroll", ref autoScroll);
        ImGui.SameLine();

        ImGui.SetNextItemWidth(150f);
        ImGui.InputText("##filter", ref filter, 128);

        ImGui.Separator();

        // --- Messages ---
        ImGui.BeginChild("##log", new System.Numerics.Vector2(0, 0), ImGuiChildFlags.None, ImGuiWindowFlags.HorizontalScrollbar);

        string filterLower = filter.Trim().ToLowerInvariant();

        lock (Logger.Entries)
        {
            for (int i = 0; i < Logger.Entries.Count; i++)
            {
                var entry = Logger.Entries[i];

                if (entry.Level == LogLevel.Info && !showInfo) continue;
                if (entry.Level == LogLevel.Warning && !showWarning) continue;
                if (entry.Level == LogLevel.Error && !showError) continue;
                if (entry.Level == LogLevel.Sucess && !showSucess) continue;

                if (filterLower.Length > 0 &&
                    !entry.Message.ToLowerInvariant().Contains(filterLower)) continue;

                Vector4 color = entry.Level switch
                {
                    LogLevel.Warning => ColorWarning,
                    LogLevel.Error => ColorError,
                    LogLevel.Sucess => ColorSucess,
                    _ => ColorInfo
                };

                string line = $"{entry.Time:HH:mm:ss} | {entry.Message}";

                ImGui.PushStyleColor(ImGuiCol.Text, color);

                if (entry.FilePath != null && entry.Line.HasValue)
                {
                    ImGui.Selectable($"{line}##log_{i}");

                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip($"Double-click to open in Visual Studio\n{entry.FilePath}:{entry.Line}");
                        if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                            ExternalEditor.OpenFileAtLine(entry.FilePath, entry.Line.Value);
                    }
                }
                else
                {
                    ImGui.TextUnformatted(line);
                }

                ImGui.PopStyleColor();
            }
        }

        if (scrollToBottom && autoScroll)
        {
            ImGui.SetScrollHereY(1f);
            scrollToBottom = false;
        }

        ImGui.EndChild();
        ImGui.End();
    }
}
