using ImGuiNET;
using SDL3;

namespace KoreEngine;

public partial class ProjectPanel
{
    // 1. Rend la liste des dossiers racines statique/accessible pour les Pickers et l'Inspecteur
    private static readonly List<ProjectFolderRoot> folderRoots = new();

    public static IReadOnlyList<ProjectFolderRoot> FolderRoots => folderRoots;

    // Dossier actuellement sélectionné dans l'arbre
    public static string selectedDir = "";

    // Fichiers du dossier sélectionné
    List<string> currentFiles = new();

    List<string> currentDirs = new();

    // Taille des icônes en grille
    float iconSize = 72f;

    float padding = 8f;

    // Pending actions
    string? pendingDelete = null;

    string pendingImportFile = "";

    SDL.DialogFileCallback dialogCallback;

    // Popups
    string newItemName = "";

    bool newItemError = false;

    bool openNewScript = false;

    bool openNewScene = false;

    bool openNewAnimationClip = false;

    bool openNewFolder = false;

    bool openRename = false;

    string? renameTargetPath = null;

    bool renameTargetIsDir = false;

    string renameNewName = "";

    bool renameError = false;

    float lastRescan = -10f;

    const float RescanInterval = 2f;

    public ProjectPanel()
    {
        folderRoots.Clear();
        string projectRoot = FindProjectRoot();

        // Déclarer vos dossiers racines de manière centralisée
        RegisterRoot("Assets", Path.Combine(projectRoot, "Assets"), readOnly: false, defaultOpen: true);
        RegisterRoot("Packages", Path.Combine(projectRoot, "Packages"), readOnly: true);

        // Sélection par défaut sur le premier dossier valide (Assets)
        var defaultRoot = folderRoots.FirstOrDefault()?.FullPath ?? Directory.GetCurrentDirectory();
        selectedDir = defaultRoot;

        RefreshCurrentDir();
        dialogCallback = new SDL.DialogFileCallback(OnFileDialogResult);
    }

    public void RegisterRoot(string displayName, string fullPath, bool readOnly = true, bool defaultOpen = false)
    {
        if (!Directory.Exists(fullPath))
        {
            try { Directory.CreateDirectory(fullPath); }
            catch (Exception e) { Logger.Error($"Impossible de créer le dossier racine '{displayName}': {e.Message}"); }
        }

        if (Directory.Exists(fullPath))
        {
            folderRoots.Add(new ProjectFolderRoot(displayName, fullPath, readOnly, defaultOpen));
        }
    }

    /// <summary>
    /// Scanne TOUTES les racines configurées dans le projet (Assets, Packages, etc.)
    /// et retourne l'ensemble des fichiers trouvés.
    /// </summary>
    public static List<string> GetAllProjectFiles()
    {
        var allFiles = new List<string>();

        string[] supportedExtensions = {
            ".png", ".bmp",
            ".ttf", ".otf",
            ".wav", ".mp3", ".ogg", ".flac",
            ".kanim",
            ".kmat"
        };

        foreach (var root in folderRoots)
        {
            if (Directory.Exists(root.FullPath))
            {
                var files = Directory.GetFiles(root.FullPath, "*.*", SearchOption.AllDirectories)
                    .Where(p => supportedExtensions.Contains(Path.GetExtension(p).ToLowerInvariant()));

                allFiles.AddRange(files);
            }
        }
        return allFiles.Distinct().ToList();
    }

    public void Draw()
    {
        // Rescan périodique léger
        lastRescan += ImGui.GetIO().DeltaTime;
        if (lastRescan > RescanInterval) { RefreshCurrentDir(); lastRescan = 0f; }

        // Import en attente (callback depuis un autre thread)
        if (!string.IsNullOrEmpty(pendingImportFile))
        {
            if (!IsPathReadOnly(selectedDir))
            {
                string dest = Path.Combine(selectedDir, Path.GetFileName(pendingImportFile));
                try { File.Copy(pendingImportFile, dest, overwrite: true); }
                catch (Exception e) { Logger.Error($"Import: {e.Message}"); }
            }
            else
            {
                Logger.Warning("Impossible d'importer dans un dossier en lecture seule.");
            }
            pendingImportFile = "";
            RefreshCurrentDir();
        }

        // Delete en attente
        if (pendingDelete != null)
        {
            if (!IsPathReadOnly(pendingDelete))
            {
                try
                {
                    if (File.Exists(pendingDelete))
                    {
                        File.Delete(pendingDelete);
                        AssetMeta.Delete(pendingDelete);   // le .kmeta disparaît avec son asset

                        if (string.Equals(EditorSelection.SelectedAssetPath, pendingDelete, StringComparison.OrdinalIgnoreCase))
                            EditorSelection.SelectedAssetPath = null;
                    }
                    else if (Directory.Exists(pendingDelete)) Directory.Delete(pendingDelete, true);
                }
                catch (Exception e) { Logger.Error($"Delete: {e.Message}"); }
            }
            else
            {
                Logger.Warning("Impossible de supprimer un élément dans un dossier en lecture seule.");
            }
            pendingDelete = null;
            RefreshCurrentDir();
        }

        ImGui.Begin("Project");

        // Barre du haut : chemin courant + bouton refresh
        string rel = GetRelativePath(selectedDir);
        ImGui.TextDisabled(rel);
        ImGui.SameLine();
        if (ImGui.SmallButton("Refresh")) RefreshCurrentDir();

        ImGui.Separator();

        // Layout deux colonnes
        float totalW = ImGui.GetContentRegionAvail().X;
        float leftW = totalW * 0.25f;
        float rightW = totalW * 0.75f - 4f;

        // --- Colonne gauche : arbre de dossiers ---
        ImGui.BeginChild("##dir_tree", new System.Numerics.Vector2(leftW, 0));
        foreach (var root in folderRoots)
        {
            DrawDirTree(root.FullPath, root);
        }
        ImGui.EndChild();

        ImGui.SameLine();

        // --- Colonne droite : grille de fichiers ---
        ImGui.BeginChild("##file_grid", new System.Numerics.Vector2(rightW, 0));
        DrawFileGrid();
        ImGui.EndChild();

        // Popups
        DrawNewScriptPopup();
        DrawNewScenePopup();
        DrawNewAnimationClipPopup();
        DrawNewFolderPopup();
        DrawRenamePopup();

        ImGui.End();
    }
}
