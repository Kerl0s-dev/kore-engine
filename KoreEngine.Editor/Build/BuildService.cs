using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System;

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

    public static void Build(string projectPath, string projectName, PlayerSource? playerSource, Action<string> onLogLine, Action<bool> onFinished)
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

public sealed record PlayerSource(string PlayerDirectory, string ExecutablePath)
{
    public bool IsValid() =>
        !string.IsNullOrWhiteSpace(PlayerDirectory) &&
        !string.IsNullOrWhiteSpace(ExecutablePath) &&
        Directory.Exists(PlayerDirectory) &&
        File.Exists(ExecutablePath);
}

public static class EnginePaths
{
    public const string PlayerAssemblyName = "KoreEngine.Player";
    public const string EngineDirEnvVar = "KORE_ENGINE_DIR";
    public const string TargetFramework = "net10.0";

    public static string PlayerExecutableName =>
        OperatingSystem.IsWindows() ? $"{PlayerAssemblyName}.exe" : PlayerAssemblyName;

    public static PlayerSource? ResolvePlayerSource(string? explicitEngineDir = null, string? targetFramework = null)
    {
        string? playerDir = FindPlayerDirectory(explicitEngineDir, targetFramework);
        if (playerDir is null)
            return null;

        string exePath = Path.Combine(playerDir, PlayerExecutableName);
        return File.Exists(exePath) ? new PlayerSource(playerDir, exePath) : null;
    }

    public static string? FindPlayerDirectory(string? explicitEngineDir = null, string? targetFramework = null)
    {
        string tfm = string.IsNullOrWhiteSpace(targetFramework) ? TargetFramework : targetFramework.Trim();

        foreach (string candidateRoot in GetCandidateRoots(explicitEngineDir))
        {
            string? root = NormalizeExistingDirectory(candidateRoot);
            if (root is null)
                continue;

            // 1. Distribution : <root>/Player ou <parent(root)>/Player
            string? distributed = FindDistributedPlayer(root);
            if (distributed is not null)
                return distributed;

            // 2. Développement : dossier KoreEngine.Player accessible en remontant depuis root
            string? playerProjectDir = FindPlayerProjectDirectory(root);
            if (playerProjectDir is not null)
            {
                string? fromPlayerBin = FindPlayerInBin(Path.Combine(playerProjectDir, "bin"), tfm);
                if (fromPlayerBin is not null)
                    return fromPlayerBin;
            }
        }

        return null;
    }

    public static void LogDiagnostic(Action<string> log, string? explicitEngineDir = null, string? targetFramework = null)
    {
        string tfm = string.IsNullOrWhiteSpace(targetFramework) ? TargetFramework : targetFramework.Trim();

        log($"[EnginePaths] BaseDir: {AppContext.BaseDirectory}");
        log($"[EnginePaths] CurrentDir: {Environment.CurrentDirectory}");
        log($"[EnginePaths] {EngineDirEnvVar}: {Environment.GetEnvironmentVariable(EngineDirEnvVar) ?? "(non définie)"}");

        foreach (string candidate in GetCandidateRoots(explicitEngineDir))
        {
            string? root = NormalizeExistingDirectory(candidate);
            if (root is null)
                continue;

            string? distributed = FindDistributedPlayer(root);
            string? playerProjectDir = FindPlayerProjectDirectory(root);
            string? binDir = playerProjectDir is not null ? Path.Combine(playerProjectDir, "bin") : null;
            bool binExists = binDir is not null && Directory.Exists(binDir);

            log($"[EnginePaths] Root: {root} | DistPlayer: {distributed ?? "non"} | PlayerProj: {playerProjectDir ?? "non"} | bin ({tfm}): {(binExists ? "oui" : "non")}");
        }
    }

    private static IEnumerable<string> GetCandidateRoots(string? explicitEngineDir)
    {
        if (!string.IsNullOrWhiteSpace(explicitEngineDir))
            yield return explicitEngineDir;

        string? envDir = Environment.GetEnvironmentVariable(EngineDirEnvVar);
        if (!string.IsNullOrWhiteSpace(envDir))
            yield return envDir;

        if (!string.IsNullOrWhiteSpace(AppContext.BaseDirectory))
            yield return AppContext.BaseDirectory;

        string assemblyLocation = typeof(EnginePaths).Assembly.Location;
        if (!string.IsNullOrWhiteSpace(assemblyLocation))
        {
            string? assemblyDir = Path.GetDirectoryName(assemblyLocation);
            if (!string.IsNullOrWhiteSpace(assemblyDir))
                yield return assemblyDir;
        }

        if (!string.IsNullOrWhiteSpace(Environment.CurrentDirectory))
            yield return Environment.CurrentDirectory;
    }

    private static string? FindDistributedPlayer(string root)
    {
        string direct = Path.Combine(root, "Player");
        if (HasPlayer(direct))
            return Path.GetFullPath(direct);

        string? parent = Directory.GetParent(root)?.FullName;
        if (parent is not null)
        {
            string sibling = Path.Combine(parent, "Player");
            if (HasPlayer(sibling))
                return Path.GetFullPath(sibling);
        }

        return null;
    }

    private static string? FindPlayerProjectDirectory(string startDirectory)
    {
        var current = new DirectoryInfo(startDirectory);
        while (current is not null)
        {
            // Cas où l'on est déjà dans KoreEngine.Player ou un sous-dossier (ex. bin/Debug/net10.0)
            if (string.Equals(current.Name, PlayerAssemblyName, StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(Path.Combine(current.FullName, "bin")))
            {
                return current.FullName;
            }

            // Cas où KoreEngine.Player est un dossier frère ou enfant
            string siblingOrChild = Path.Combine(current.FullName, PlayerAssemblyName);
            if (Directory.Exists(siblingOrChild))
                return siblingOrChild;

            current = current.Parent;
        }

        return null;
    }

    private static string? FindPlayerInBin(string playerBinDir, string targetFramework)
    {
        if (!Directory.Exists(playerBinDir))
            return null;

        try
        {
            return Directory
                .EnumerateFiles(playerBinDir, PlayerExecutableName, SearchOption.AllDirectories)
                .Select(Path.GetDirectoryName)
                .Where(dir => dir is not null && MatchesTargetFramework(dir, targetFramework) && HasPlayer(dir))
                .OrderByDescending(dir => File.GetLastWriteTimeUtc(Path.Combine(dir!, PlayerExecutableName)))
                .FirstOrDefault();
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool MatchesTargetFramework(string directory, string targetFramework)
    {
        string normalized = directory.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        string segment = $"{Path.DirectorySeparatorChar}{targetFramework}{Path.DirectorySeparatorChar}";
        return normalized.Contains(segment, StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith($"{Path.DirectorySeparatorChar}{targetFramework}", StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeExistingDirectory(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path.Trim());
            return Directory.Exists(fullPath) ? fullPath : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool HasPlayer(string directory) =>
        Directory.Exists(directory) &&
        File.Exists(Path.Combine(directory, PlayerExecutableName));
}
