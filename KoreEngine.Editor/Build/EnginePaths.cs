using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KoreEngine;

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