using SDL3;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace KoreEngine;

partial class ProjectPanel
{
    bool CommitRename()
    {
        if (renameTargetPath == null) return false;

        string trimmed = renameNewName.Trim();
        if (trimmed.Length == 0) return false;

        string parentDir = Path.GetDirectoryName(renameTargetPath)!;
        string newPath;

        if (renameTargetIsDir)
        {
            newPath = Path.Combine(parentDir, trimmed);
            if (string.Equals(newPath, renameTargetPath, StringComparison.OrdinalIgnoreCase))
            {
                renameTargetPath = null;
                return true;
            }
            if (Directory.Exists(newPath)) return false;

            Directory.Move(renameTargetPath, newPath);

            if (string.Equals(selectedDir, renameTargetPath, StringComparison.OrdinalIgnoreCase))
                selectedDir = newPath;
            else if (selectedDir.StartsWith(renameTargetPath + Path.DirectorySeparatorChar,
                         StringComparison.OrdinalIgnoreCase))
                selectedDir = newPath + selectedDir.Substring(renameTargetPath.Length);

            // L'asset sélectionné (Inspector) était peut-être dans ce dossier : on suit le renommage.
            var sel = EditorSelection.SelectedAssetPath;
            if (sel != null && sel.StartsWith(renameTargetPath + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                EditorSelection.SelectedAssetPath = newPath + sel.Substring(renameTargetPath.Length);
        }
        else
        {
            string ext = Path.GetExtension(renameTargetPath);
            newPath = Path.Combine(parentDir, trimmed + ext);
            if (string.Equals(newPath, renameTargetPath, StringComparison.OrdinalIgnoreCase))
            {
                renameTargetPath = null;
                return true;
            }
            if (File.Exists(newPath)) return false;

            File.Move(renameTargetPath, newPath);
            AssetMeta.Move(renameTargetPath, newPath);   // le .kmeta suit son asset

            if (string.Equals(EditorSelection.SelectedAssetPath, renameTargetPath, StringComparison.OrdinalIgnoreCase))
                EditorSelection.SelectedAssetPath = newPath;   // l'Inspector suit le renommage

            if (ext.Equals(".cs", StringComparison.OrdinalIgnoreCase))
            {
                string oldClassName = Path.GetFileNameWithoutExtension(renameTargetPath);
                TryRenameClassDeclaration(newPath, oldClassName, trimmed);
            }
        }

        SceneManager.NotifyPathRenamed(renameTargetPath, newPath);
        SceneManager.ScanAndRegisterScenes();

        renameTargetPath = null;
        RefreshCurrentDir();
        return true;
    }

    void TryRenameClassDeclaration(string csPath, string oldName, string newName)
    {
        if (oldName == newName) return;
        if (!IsValidIdentifier(newName))
        {
            Logger.Warning($"[ProjectPanel] '{newName}' n'est pas un identifiant C# valide — classe non renommée.");
            return;
        }

        string content;
        try { content = File.ReadAllText(csPath); }
        catch (Exception e) { Logger.Error($"[ProjectPanel] Lecture {csPath}: {e.Message}"); return; }

        var declPattern = new Regex($@"\b(class|struct|record)\s+{Regex.Escape(oldName)}\b");
        var matches = declPattern.Matches(content);

        if (matches.Count == 0)
        {
            Logger.Warning($"[ProjectPanel] Aucune déclaration '{oldName}' trouvée dans {Path.GetFileName(csPath)}.");
            return;
        }

        if (matches.Count > 1)
        {
            Logger.Warning($"[ProjectPanel] Plusieurs déclarations '{oldName}' trouvées dans {Path.GetFileName(csPath)}.");
            return;
        }

        string updated = Regex.Replace(content, $@"\b{Regex.Escape(oldName)}\b", newName);

        try
        {
            File.WriteAllText(csPath, updated);
            Logger.Sucess($"[ProjectPanel] Classe '{oldName}' renommée en '{newName}' dans {Path.GetFileName(csPath)}.");
        }
        catch (Exception e)
        {
            Logger.Error($"[ProjectPanel] Écriture {csPath}: {e.Message}");
        }
    }

    static bool IsValidIdentifier(string name)
    {
        if (name.Length == 0) return false;
        if (!char.IsLetter(name[0]) && name[0] != '_') return false;
        return name.All(c => char.IsLetterOrDigit(c) || c == '_');
    }

    // ---------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------

    void RefreshCurrentDir()
    {
        if (!Directory.Exists(selectedDir))
            selectedDir = folderRoots.FirstOrDefault()?.FullPath ?? Directory.GetCurrentDirectory();

        currentDirs = Directory.Exists(selectedDir)
            ? Directory.GetDirectories(selectedDir).OrderBy(d => d).ToList()
            : new List<string>();

        // Les .kmeta (réglages d'import) ne s'affichent pas : ils suivent leur asset.
        currentFiles = Directory.Exists(selectedDir)
            ? Directory.GetFiles(selectedDir).Where(f => !AssetMeta.IsMeta(f)).OrderBy(f => f).ToList()
            : new List<string>();
    }

    string GetRelativePath(string dir)
    {
        var match = folderRoots.FirstOrDefault(r =>
            dir.Equals(r.FullPath, StringComparison.OrdinalIgnoreCase) ||
            dir.StartsWith(r.FullPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

        if (match == null) return dir;

        if (dir.Equals(match.FullPath, StringComparison.OrdinalIgnoreCase))
            return match.DisplayName;

        string rel = Path.GetRelativePath(match.FullPath, dir);
        return $"{match.DisplayName}/{rel}";
    }

    void HandleFileOpen(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".kscene") SceneManager.LoadSceneFromFile(path);
        else if (ext == ".kprefab") InstantiatePrefab(path);
        else OpenInEditor(path);
    }

    void InstantiatePrefab(string path)
    {
        if (SceneManager.Current == null) return;
        var obj = PrefabManager.Instantiate(path, SceneManager.Current);
        EditorSelection.Selected = obj;
    }

    void OnFileDialogResult(IntPtr userdata, IntPtr filelist, int filter)
    {
        var list = SDL.PointerToStringArray(filelist) ?? Array.Empty<string>();
        if (list.Length > 0 && !string.IsNullOrEmpty(list[0]))
            pendingImportFile = list[0];
    }

    public static string FindProjectRoot()
    {
        string dir = Directory.GetCurrentDirectory();
        for (int i = 0; i < 6 && dir != null; i++)
        {
            if (Directory.GetFiles(dir, "*.csproj").Length > 0 ||
                Directory.GetFiles(dir, "*.sln").Length > 0)
                return dir;
            dir = Directory.GetParent(dir)?.FullName!;
        }
        return Directory.GetCurrentDirectory();
    }

    static void OpenInEditor(string path) => ExternalEditor.OpenFileAtLine(path, 1);

    static void OpenInExplorer(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{path}\"",
                    UseShellExecute = true
                });
            }
            else if (OperatingSystem.IsLinux())
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "xdg-open",
                    ArgumentList = { path },
                    UseShellExecute = false
                });
            }
            else
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "open",
                    ArgumentList = { path },
                    UseShellExecute = false
                });
            }
        }
        catch (Exception ex)
        {
            Logger.Warning($"[ProjectPanel] Impossible d'ouvrir le dossier : {ex.Message}");
        }
    }

    /// <summary>Public et statique : l'Inspector d'assets s'en sert pour griser les réglages des dossiers en lecture seule.</summary>
    public static bool IsPathReadOnly(string path)
    {
        var root = folderRoots.FirstOrDefault(r =>
            path.Equals(r.FullPath, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(r.FullPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

        return root != null && root.ReadOnly;
    }
}
