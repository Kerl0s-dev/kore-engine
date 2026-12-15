using ImGuiNET;
using SDL3;
using System.Runtime.InteropServices;

namespace KoreEngine;

partial class ProjectPanel
{
    // ---------------------------------------------------------------
    // Arbre de dossiers
    // ---------------------------------------------------------------

    void DrawDirTree(string dir, ProjectFolderRoot rootInfo)
    {
        bool isRootNode = string.Equals(dir, rootInfo.FullPath, StringComparison.OrdinalIgnoreCase);
        string name = isRootNode ? rootInfo.DisplayName : Path.GetFileName(dir);
        bool isSelected = string.Equals(dir, selectedDir, StringComparison.OrdinalIgnoreCase);

        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.SpanAvailWidth;

        if (isSelected) flags |= ImGuiTreeNodeFlags.Selected;
        if (isRootNode && rootInfo.DefaultOpen) flags |= ImGuiTreeNodeFlags.DefaultOpen;

        bool hasSubDirs = Directory.Exists(dir) && Directory.GetDirectories(dir).Length > 0;
        if (!hasSubDirs) flags |= ImGuiTreeNodeFlags.Leaf;

        bool open = ImGui.TreeNodeEx($"{name}##tree_{dir}", flags);

        if (ImGui.IsItemClicked() && !ImGui.IsItemToggledOpen())
        {
            selectedDir = dir;
            RefreshCurrentDir();
        }

        bool isProtected = isRootNode && rootInfo.ReadOnly;
        if (!isProtected && ImGui.BeginPopupContextItem($"##tree_ctx_{dir}"))
        {
            if (ImGui.MenuItem("Rename"))
            {
                renameTargetPath = dir;
                renameTargetIsDir = true;
                renameNewName = Path.GetFileName(dir);
                openRename = true;
            }
            if (ImGui.MenuItem("Show in Explorer")) OpenInExplorer(dir);
            ImGui.Separator();
            if (ImGui.MenuItem("Delete")) pendingDelete = dir;
            ImGui.EndPopup();
        }

        if (open)
        {
            if (Directory.Exists(dir))
            {
                foreach (var sub in Directory.GetDirectories(dir).OrderBy(d => d))
                {
                    DrawDirTree(sub, rootInfo);
                }
            }

            ImGui.TreePop();
        }
    }

    // ---------------------------------------------------------------
    // Grille de fichiers
    // ---------------------------------------------------------------

    void DrawFileGrid()
    {
        float cellW = iconSize + padding;
        float panelW = ImGui.GetContentRegionAvail().X;
        int cols = Math.Max(1, (int)(panelW / cellW));
        int col = 0;

        if (ImGui.BeginPopupContextWindow("##grid_ctx", ImGuiPopupFlags.MouseButtonRight | ImGuiPopupFlags.NoOpenOverItems))
        {
            DrawContextMenuEmpty();
            ImGui.EndPopup();
        }

        foreach (var dir in currentDirs)
        {
            DrawGridItem(Path.GetFileName(dir), dir, isDir: true, ref col, cols);
        }

        foreach (var file in currentFiles)
        {
            DrawGridItem(Path.GetFileNameWithoutExtension(file), file, isDir: false, ref col, cols);
        }
    }

    void DrawGridItem(string label, string fullPath, bool isDir, ref int col, int cols)
    {
        // Utilisation d'un scope ID unique pour cette cellule de la grille
        ImGui.PushID($"##grid_item_{fullPath.GetHashCode()}");

        ImGui.BeginGroup();

        // 1. Icône / Miniature
        if (isDir)
        {
            IntPtr folderIcon = EditorIcons.Folder;
            if (folderIcon != IntPtr.Zero)
            {
                SDL.SetTextureScaleMode(folderIcon, SDL.ScaleMode.Linear);
                ImGui.Image(folderIcon, new System.Numerics.Vector2(iconSize, iconSize));
            }
            else
                DrawIconPlaceholder(iconSize, 0xFF3A7BD5, "Folder");
        }
        else
        {
            string ext = Path.GetExtension(fullPath).ToLowerInvariant();
            if (ext is ".png" or ".bmp")
            {
                IntPtr tex = TextureCache.Get(fullPath);
                if (tex != IntPtr.Zero)
                    ImGui.Image(tex, new System.Numerics.Vector2(iconSize, iconSize));
                else
                    DrawIconPlaceholder(iconSize, 0xFF555555, "?");
            }
            else if (ext == ".kmat")
            {
                // Matériau : une sphère dessinée avec son shader (prête dans une ou deux images)
                IntPtr preview = MaterialPreview.Get(fullPath);
                if (preview != IntPtr.Zero)
                    ImGui.Image(preview, new System.Numerics.Vector2(iconSize, iconSize));
                else
                    DrawIconPlaceholder(iconSize, 0xFF444444, "KMAT");
            }
            else
            {
                IntPtr icon = EditorIcons.Get(ext);
                if (icon != IntPtr.Zero)
                {
                    SDL.SetTextureScaleMode(icon, SDL.ScaleMode.Linear);
                    ImGui.Image(icon, new System.Numerics.Vector2(iconSize, iconSize));
                }
                else
                    DrawIconPlaceholder(iconSize, 0xFF666666, ext.TrimStart('.').ToUpper());
            }
        }

        // 2. Texte sous l'icône
        string shortLabel = label.Length > 12 ? label[..12] + "..." : label;
        float textW = ImGui.CalcTextSize(shortLabel).X;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (iconSize - textW) * 0.5f);
        ImGui.TextUnformatted(shortLabel);

        ImGui.EndGroup();

        // 3. Sélection d'un asset + surbrillance
        bool isSelectedAsset = !isDir &&
            string.Equals(EditorSelection.SelectedAssetPath, fullPath, StringComparison.OrdinalIgnoreCase);

        if (isSelectedAsset)
            ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), 0xFFC5C5C5, 4f);

        bool isHovered = ImGui.IsItemHovered();
        bool dblClicked = isHovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);

        if (!isDir && isHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            EditorSelection.SelectedAssetPath = fullPath;

        // 4. Drag & Drop - SOURCE (Unsafe)
        // On utilise ImGuiButtonFlags.PressedOnClick (via comportement par défaut d'ImGui sur l'ID du groupe)
        if (!isDir && isHovered && ImGui.BeginDragDropSource(ImGuiDragDropFlags.SourceAllowNullID))
        {
            byte[] pathBytes = System.Text.Encoding.UTF8.GetBytes(fullPath + "\0");
            unsafe
            {
                fixed (byte* p = pathBytes)
                {
                    ImGui.SetDragDropPayload("ASSET_PATH", (IntPtr)p, (uint)pathBytes.Length);
                }
            }
            ImGui.TextUnformatted(label);
            ImGui.EndDragDropSource();
        }

        // 5. Drag & Drop - TARGET (Unsafe)
        // Pour une cible sans widget bouton, on teste si le payload survole le rectangle du groupe
        if (isDir && isHovered && ImGui.BeginDragDropTarget())
        {
            unsafe
            {
                ImGuiPayload* payload = ImGui.AcceptDragDropPayload("ASSET_PATH");
                if (payload != null)
                {
                    string sourcePath = Marshal.PtrToStringAnsi((IntPtr)payload->Data)!;
                    if (!string.IsNullOrEmpty(sourcePath) && File.Exists(sourcePath))
                    {
                        if (!string.Equals(sourcePath, fullPath, StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                string destPath = Path.Combine(fullPath, Path.GetFileName(sourcePath));
                                File.Move(sourcePath, destPath);
                                RefreshCurrentDir();
                            }
                            catch (Exception e)
                            {
                                Logger.Error($"DragDrop Unsafe: {e.Message}");
                            }
                        }
                    }
                }
            }
            ImGui.EndDragDropTarget();
        }

        // 6. Interactions (Tooltip, Double Clic, Menu contextuel)
        if (isHovered) ImGui.SetTooltip(label);

        if (dblClicked)
        {
            if (isDir) { selectedDir = fullPath; RefreshCurrentDir(); }
            else HandleFileOpen(fullPath);
        }

        if (ImGui.BeginPopupContextItem($"##item_ctx_{fullPath.GetHashCode()}"))
        {
            DrawContextMenuItem(fullPath, isDir);
            ImGui.EndPopup();
        }

        ImGui.PopID();

        // 7. Gestion de la grille
        col++;
        if (col < cols)
        {
            ImGui.SameLine(0f, padding);
        }
        else
        {
            col = 0;
        }
    }

    void DrawIconPlaceholder(float size, uint color, string text)
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new System.Numerics.Vector2(size, size));
        dl.AddRectFilled(pos, new System.Numerics.Vector2(pos.X + size, pos.Y + size), color, 6f);
        var ts = ImGui.CalcTextSize(text);
        dl.AddText(
            new System.Numerics.Vector2(pos.X + (size - ts.X) * 0.5f, pos.Y + (size - ts.Y) * 0.5f),
            0xFFFFFFFF, text);
    }

    // ---------------------------------------------------------------
    // Menus contextuels & Popups
    // ---------------------------------------------------------------

    void DrawContextMenuEmpty()
    {
        bool isReadOnly = IsPathReadOnly(selectedDir);

        if (isReadOnly)
        {
            ImGui.TextDisabled("Directory in read-only mode");
            ImGui.Separator();
        }
        else
        {
            if (ImGui.BeginMenu("Create"))
            {
                if (ImGui.MenuItem("Folder")) { newItemName = "New Folder"; openNewFolder = true; }
                if (ImGui.MenuItem("C# Script")) { newItemName = "NewScript"; openNewScript = true; }
                if (ImGui.MenuItem("Scene")) { newItemName = "New Scene"; openNewScene = true; }
                if (ImGui.MenuItem("Animation Clip")) { newItemName = "New Animation Clip"; openNewAnimationClip = true; }
                ImGui.EndMenu();
            }

            ImGui.Separator();

            if (ImGui.MenuItem("Import"))
            {
                SDL.ShowOpenFileDialog(dialogCallback, IntPtr.Zero,
                    EditorWindow.Current!.WindowHandle, null, 0,
                    selectedDir, true);
            }

            ImGui.Separator();
        }

        if (ImGui.MenuItem("Refresh")) RefreshCurrentDir();
    }

    void DrawContextMenuItem(string path, bool isDir)
    {
        bool isReadOnly = IsPathReadOnly(path);

        if (!isDir)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".kscene" && ImGui.MenuItem("Open Scene"))
                SceneManager.LoadSceneFromFile(path);
            if (ext == ".kscene" && ImGui.MenuItem("Set as Startup Scene"))
            {
                ProjectSettings.StartupScene = Path.GetFileNameWithoutExtension(path);
                ProjectSettings.Save();
            }
            if (ext == ".kprefab" && ImGui.MenuItem("Instantiate"))
                InstantiatePrefab(path);
            if (ext == ".cs" && ImGui.MenuItem("Edit"))
                OpenInEditor(path);

            ImGui.Separator();
        }

        if (!isReadOnly)
        {
            if (ImGui.MenuItem("Rename"))
            {
                renameTargetPath = path;
                renameTargetIsDir = isDir;
                renameNewName = isDir ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
                openRename = true;
            }
        }

        if (ImGui.MenuItem("Show in Explorer"))
            OpenInExplorer(isDir ? path : Path.GetDirectoryName(path)!);

        if (!isReadOnly)
        {
            ImGui.Separator();
            if (ImGui.MenuItem("Delete"))
                pendingDelete = path;
        }
    }
}
