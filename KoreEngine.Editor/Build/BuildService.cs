using System.Text;

namespace KoreEngine;

/// <summary>
/// "Build" déclenché depuis l'éditeur, sans SDK .NET :
///   1. copie le Player précompilé fourni en amont dans Build/ et renomme l'exécutable au nom du jeu ;
///   2. compile les scripts du projet avec Roslyn en Scripts.dll, sans le symbole KORE_ENGINE_EDITOR ;
///   3. copie Assets/ et Packages/ (sans les sources .cs) ;
///   4. écrit Game.cfg (nom et taille de fenêtre) lu par le Player au démarrage.
/// </summary>
public static class BuildService
{
    public static bool IsBuilding { get; private set; }

    public static void Build(
        string projectPath,
        string projectName,
        PlayerSource? playerSource,
        Action<string> onLogLine,
        Action<bool> onFinished)
    {
        if (IsBuilding)
        {
            onLogLine("[BuildService] Un build est déjà en cours.");
            return;
        }

        IsBuilding = true;

        Task.Run(() =>
        {
            bool success = false;

            try
            {
                success = BuildCore(projectPath, projectName, playerSource, onLogLine);
            }
            catch (Exception ex)
            {
                onLogLine($"[BuildService] Erreur : {ex.Message}");
            }
            finally
            {
                IsBuilding = false;
            }

            onFinished(success);
        });
    }

    static bool BuildCore(string projectPath, string projectName, PlayerSource? playerSource, Action<string> log)
    {
        if (playerSource is null || !playerSource.IsValid())
        {
            log("[BuildService] Source du Player invalide ou non résolue.");
            log("[BuildService] Résolvez le Player en amont via EnginePaths.ResolvePlayerSource() ou compilez KoreEngine.Player.");
            return false;
        }

        string outputDir = Path.Combine(projectPath, "Build");
        string gameName = ToFileName(projectName);

        log($"[BuildService] Player : {playerSource.PlayerDirectory}");

        // 1. Player
        CleanDirectory(outputDir, log);
        CopyDirectory(playerSource.PlayerDirectory, outputDir, skipSources: false);
        InstallExecutable(outputDir, playerSource.ExecutablePath, gameName);
        log($"[BuildService] Player copié, exécutable : {gameName}");

        // 2. Scripts
        string[] scriptDirs = [Path.Combine(projectPath, "Assets"), Path.Combine(projectPath, "Packages")];
        string scriptsDll = Path.Combine(outputDir, "Scripts.dll");

        if (!ScriptCompiler.CompileForPlayer(scriptDirs, scriptsDll, out string errors))
        {
            log("[BuildService] Échec de la compilation des scripts :");
            foreach (var line in errors.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                log(line.TrimEnd());
            return false;
        }

        if (File.Exists(scriptsDll)) log("[BuildService] Scripts compilés : Scripts.dll");
        else log("[BuildService] Aucun script dans le projet.");

        // 3. Contenu
        foreach (var folder in new[] { "Assets", "Packages" })
            CopyContentFolder(projectPath, outputDir, folder, log);

        // 4. Réglages du jeu
        File.WriteAllText(Path.Combine(outputDir, "Game.cfg"),
            $"Name: {projectName}\nWidth: 1280\nHeight: 720\n", new UTF8Encoding(false));

        log($"[BuildService] Build terminé avec succès : {outputDir}");
        return true;
    }

    // Renomme l'exécutable du Player copié dans Build/ au nom du jeu.
    static void InstallExecutable(string outputDir, string sourceExecutablePath, string gameName)
    {
        string copiedExecutable = Path.Combine(outputDir, Path.GetFileName(sourceExecutablePath));
        string target = Path.Combine(outputDir, OperatingSystem.IsWindows() ? gameName + ".exe" : gameName);

        if (!File.Exists(copiedExecutable))
            throw new FileNotFoundException("Exécutable du Player introuvable après copie.", copiedExecutable);

        if (File.Exists(target)) File.Delete(target);
        File.Move(copiedExecutable, target);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(target,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    static string ToFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        string clean = new(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(clean) ? "Game" : clean.Trim();
    }

    static void CleanDirectory(string directory, Action<string> log)
    {
        if (!Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
            return;
        }

        foreach (var entry in Directory.GetFileSystemEntries(directory))
        {
            try
            {
                if (Directory.Exists(entry)) Directory.Delete(entry, true);
                else File.Delete(entry);
            }
            catch (Exception ex)
            {
                log($"[BuildService] Avertissement : impossible de supprimer {Path.GetFileName(entry)} ({ex.Message}). Le jeu est peut-être encore lancé ?");
            }
        }
    }

    static void CopyContentFolder(string projectPath, string outputDir, string folder, Action<string> log)
    {
        string source = Path.Combine(projectPath, folder);
        string dest = Path.Combine(outputDir, folder);

        if (!Directory.Exists(source))
        {
            log($"[BuildService] Aucun dossier {folder}/ trouvé : rien à copier.");
            return;
        }

        CopyDirectory(source, dest, skipSources: true);
        log($"[BuildService] {folder} copiés dans : {dest}");
    }

    static void CopyDirectory(string source, string dest, bool skipSources)
    {
        Directory.CreateDirectory(dest);

        foreach (var file in Directory.GetFiles(source))
        {
            if (skipSources && Path.GetExtension(file).Equals(".cs", StringComparison.OrdinalIgnoreCase))
                continue;

            File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(dest, Path.GetFileName(dir)), skipSources);
    }
}