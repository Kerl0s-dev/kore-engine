namespace KoreEngine;

/// <summary>
/// Projet ouvert dans l'éditeur. L'éditeur est un exécutable unique pour tous les projets :
/// le Hub le lance avec "--project &lt;dossier&gt;", et tout ce qui dépendait jusqu'ici du dossier
/// courant (racine du projet, imgui.ini, scripts compilés) part de cette racine.
/// </summary>
public static class ProjectContext
{
    /// <summary>Dossier racine du projet (celui qui contient Assets/).</summary>
    public static string Root { get; private set; } = "";

    /// <summary>Nom du projet : celui de son dossier (le Hub crée le dossier à ce nom).</summary>
    public static string Name { get; private set; } = "";

    public static bool IsOpen => Root.Length > 0;

    public static string AssetsDirectory => Path.Combine(Root, "Assets");

    /// <summary>Fichiers générés par l'éditeur (scripts compilés...), à ne pas versionner.</summary>
    public static string LibraryDirectory => Path.Combine(Root, "Library");

    public static void Open(string projectPath)
    {
        Root = Path.GetFullPath(projectPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        Name = Path.GetFileName(Root);

        // ImGui écrit imgui.ini dans le dossier courant : chaque projet garde ainsi sa propre disposition de fenêtres
        Directory.SetCurrentDirectory(Root);

        MigrateLegacyLayout();
    }

    // Avant l'éditeur unique, imgui.ini vivait dans bin/Release/net10.0 du projet : on le récupère une fois
    static void MigrateLegacyLayout()
    {
        string layout = Path.Combine(Root, "imgui.ini");
        string legacy = Path.Combine(Root, "bin", "Release", "net10.0", "imgui.ini");

        if (!File.Exists(layout) && File.Exists(legacy))
        {
            try { File.Copy(legacy, layout); }
            catch { /* disposition par défaut : pas bloquant */ }
        }
    }
}
