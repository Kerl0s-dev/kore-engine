using ImGuiNET;

namespace KoreEngine;

partial class EditorWindow
{

    // Style de ImGUI pour l'éditeur
    private void InitializeImGUIStyle()
    {
        ImGuiStylePtr style = ImGui.GetStyle();
        var colors = style.Colors;

        // --- Spacing / layout ---
        style.WindowPadding = new System.Numerics.Vector2(10, 10);
        style.FramePadding = new System.Numerics.Vector2(8, 5);    // hauteur des boutons, champs, headers
        style.CellPadding = new System.Numerics.Vector2(6, 4);    // tables / colonnes
        style.ItemSpacing = new System.Numerics.Vector2(8, 6);    // espace entre widgets
        style.ItemInnerSpacing = new System.Numerics.Vector2(6, 4);    // label <-> widget (ex: checkbox + texte)
        style.IndentSpacing = 16f;                  // indentation des TreeNodes (Hierarchy)
        style.ScrollbarSize = 12f;
        style.GrabMinSize = 10f;

        // --- Bordures / arrondis ---
        style.WindowBorderSize = 1f;
        style.FrameBorderSize = 0f;
        style.PopupBorderSize = 1f;
        style.WindowRounding = 0f;                   // 0 recommandé avec docking
        style.ChildRounding = 3f;
        style.FrameRounding = 3f;
        style.PopupRounding = 3f;
        style.ScrollbarRounding = 6f;
        style.GrabRounding = 3f;
        style.TabRounding = 3f;

        // --- Docking ---
        style.DockingSeparatorSize = 2f;

        colors[(int)ImGuiCol.Text] = new(1.00f, 1.00f, 1.00f, 1.00f);
        colors[(int)ImGuiCol.TextDisabled] = new(0.50f, 0.50f, 0.50f, 1.00f);
        colors[(int)ImGuiCol.WindowBg] = new(0.12f, 0.12f, 0.12f, 0.94f);
        colors[(int)ImGuiCol.ChildBg] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.PopupBg] = new(0.08f, 0.08f, 0.08f, 0.94f);
        colors[(int)ImGuiCol.Border] = new(0.00f, 0.00f, 0.00f, 0.50f);
        colors[(int)ImGuiCol.BorderShadow] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.FrameBg] = new(0.18f, 0.18f, 0.18f, 0.54f);
        colors[(int)ImGuiCol.FrameBgHovered] = new(0.35f, 0.35f, 0.35f, 0.40f);
        colors[(int)ImGuiCol.FrameBgActive] = new(0.09f, 0.09f, 0.09f, 0.67f);
        colors[(int)ImGuiCol.TitleBg] = new(0.04f, 0.04f, 0.04f, 1.00f);
        colors[(int)ImGuiCol.TitleBgActive] = new(0.11f, 0.11f, 0.11f, 1.00f);
        colors[(int)ImGuiCol.TitleBgCollapsed] = new(0.00f, 0.00f, 0.00f, 0.51f);
        colors[(int)ImGuiCol.MenuBarBg] = new(0.14f, 0.14f, 0.14f, 1.00f);
        colors[(int)ImGuiCol.ScrollbarBg] = new(0.02f, 0.02f, 0.02f, 0.53f);
        colors[(int)ImGuiCol.ScrollbarGrab] = new(0.31f, 0.31f, 0.31f, 1.00f);
        colors[(int)ImGuiCol.ScrollbarGrabHovered] = new(0.41f, 0.41f, 0.41f, 1.00f);
        colors[(int)ImGuiCol.ScrollbarGrabActive] = new(0.51f, 0.51f, 0.51f, 1.00f);
        colors[(int)ImGuiCol.CheckMark] = new(1.00f, 1.00f, 1.00f, 1.00f);
        colors[(int)ImGuiCol.SliderGrab] = new(1.00f, 1.00f, 1.00f, 1.00f);
        colors[(int)ImGuiCol.SliderGrabActive] = new(0.69f, 0.69f, 0.69f, 1.00f);
        colors[(int)ImGuiCol.Button] = new(0.27f, 0.27f, 0.27f, 0.40f);
        colors[(int)ImGuiCol.ButtonHovered] = new(0.39f, 0.39f, 0.39f, 1.00f);
        colors[(int)ImGuiCol.ButtonActive] = new(0.14f, 0.14f, 0.14f, 1.00f);
        colors[(int)ImGuiCol.Header] = new(0.33f, 0.33f, 0.33f, 0.31f);
        colors[(int)ImGuiCol.HeaderHovered] = new(0.45f, 0.45f, 0.45f, 0.80f);
        colors[(int)ImGuiCol.HeaderActive] = new(0.15f, 0.15f, 0.15f, 1.00f);
        colors[(int)ImGuiCol.Separator] = new(0.49f, 0.49f, 0.49f, 0.50f);
        colors[(int)ImGuiCol.SeparatorHovered] = new(0.54f, 0.54f, 0.54f, 0.78f);
        colors[(int)ImGuiCol.SeparatorActive] = new(0.29f, 0.29f, 0.29f, 1.00f);
        colors[(int)ImGuiCol.ResizeGrip] = new(0.27f, 0.27f, 0.27f, 0.20f);
        colors[(int)ImGuiCol.ResizeGripHovered] = new(0.43f, 0.43f, 0.43f, 0.67f);
        colors[(int)ImGuiCol.ResizeGripActive] = new(0.16f, 0.16f, 0.16f, 0.95f);
        colors[(int)ImGuiCol.TabHovered] = new(0.49f, 0.49f, 0.49f, 0.80f);
        colors[(int)ImGuiCol.Tab] = new(0.15f, 0.15f, 0.15f, 0.86f);
        colors[(int)ImGuiCol.TabSelected] = new(0.31f, 0.31f, 0.31f, 1.00f);
        colors[(int)ImGuiCol.TabSelectedOverline] = new(1.00f, 1.00f, 1.00f, 1.00f);
        colors[(int)ImGuiCol.TabDimmed] = new(0.10f, 0.10f, 0.10f, 0.97f);
        colors[(int)ImGuiCol.TabDimmedSelected] = new(0.32f, 0.32f, 0.32f, 1.00f);
        colors[(int)ImGuiCol.TabDimmedSelectedOverline] = new(0.50f, 0.50f, 0.50f, 0.00f);
        colors[(int)ImGuiCol.DockingPreview] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.DockingEmptyBg] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.PlotLines] = new(0.00f, 0.00f, 0.00f, 1.00f);
        colors[(int)ImGuiCol.PlotLinesHovered] = new(0.00f, 0.00f, 0.00f, 1.00f);
        colors[(int)ImGuiCol.PlotHistogram] = new(0.00f, 0.00f, 0.00f, 1.00f);
        colors[(int)ImGuiCol.PlotHistogramHovered] = new(0.00f, 0.00f, 0.00f, 1.00f);
        colors[(int)ImGuiCol.TableHeaderBg] = new(0.19f, 0.19f, 0.20f, 1.00f);
        colors[(int)ImGuiCol.TableBorderStrong] = new(0.31f, 0.31f, 0.35f, 1.00f);
        colors[(int)ImGuiCol.TableBorderLight] = new(0.23f, 0.23f, 0.25f, 1.00f);
        colors[(int)ImGuiCol.TableRowBg] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.TableRowBgAlt] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.TextLink] = new(1.00f, 1.00f, 1.00f, 1.00f);
        colors[(int)ImGuiCol.TextSelectedBg] = new(0.97f, 0.97f, 0.97f, 0.35f);
        colors[(int)ImGuiCol.DragDropTarget] = new(0.00f, 0.00f, 0.00f, 0.25f);
        colors[(int)ImGuiCol.NavCursor] = new(1.00f, 1.00f, 1.00f, 1.00f);
        colors[(int)ImGuiCol.NavWindowingHighlight] = new(1.00f, 1.00f, 1.00f, 0.25f);
        colors[(int)ImGuiCol.NavWindowingDimBg] = new(0.00f, 0.00f, 0.00f, 0.00f);
        colors[(int)ImGuiCol.ModalWindowDimBg] = new(0.00f, 0.00f, 0.00f, 0.00f);
    }
}
