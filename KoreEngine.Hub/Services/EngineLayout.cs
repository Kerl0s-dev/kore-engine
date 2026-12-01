using System.Diagnostics;

namespace KoreEngine.Hub.Services;

/// <summary>
/// Localise l'éditeur, la DLL moteur et le dossier des modèles de projet :
///   - distribution : Editor/ et Templates/ à côté du Hub ;
///   - développement : dépôt KoreEngine contenant KoreEngine.Editor et KoreEngine.Hub.
/// </summary>
public sealed record EngineLayout(string EditorExe, string RuntimeDll, string TemplatesDir)
{
    const string RuntimeDllName = "KoreEngine.Core.dll";

    public static string EditorExeName =>
        OperatingSystem.IsWindows() ? "KoreEngine.Editor.exe" : "KoreEngine.Editor";

    /// <summary>Version du moteur lue depuis la DLL principale, ou "—" si illisible.</summary>
    public string Version
    {
        get
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(RuntimeDll);
                return info.FileVersion ?? info.ProductVersion ?? "—";
            }
            catch
            {
                return "—";
            }
        }
    }

    public static EngineLayout? Locate(string? configuredEngineDir)
    {
        string? repoDir = !string.IsNullOrWhiteSpace(configuredEngineDir)
            ? configuredEngineDir
            : EngineLocator.AutoDetect() ?? TryInferRepoFromHubBaseDir(AppContext.BaseDirectory);

        return FromDistribution(AppContext.BaseDirectory)
            ?? FromRepository(repoDir);
    }

    static EngineLayout? FromDistribution(string hubDir)
    {
        string editorDir = Path.Combine(hubDir, "Editor");
        string editorExe = Path.Combine(editorDir, EditorExeName);
        string runtimeDll = Path.Combine(editorDir, RuntimeDllName);
        string templatesDir = Path.Combine(hubDir, "Templates");

        return File.Exists(editorExe) && File.Exists(runtimeDll) && Directory.Exists(templatesDir)
            ? new EngineLayout(editorExe, runtimeDll, templatesDir)
            : null;
    }

    static EngineLayout? FromRepository(string? repository)
    {
        if (string.IsNullOrWhiteSpace(repository) || !EngineLocator.IsValidEngineDir(repository))
            return null;

        string editorBinRoot = Path.Combine(repository, "KoreEngine.Editor", "bin");
        if (!Directory.Exists(editorBinRoot))
            return null;

        string? editorExe;
        try
        {
            editorExe = Directory.EnumerateFiles(editorBinRoot, EditorExeName, SearchOption.AllDirectories)
                .Where(path =>
                {
                    string? dir = Path.GetDirectoryName(path);
                    return dir != null && dir.Contains("net10.0", StringComparison.OrdinalIgnoreCase);
                })
                .OrderByDescending(path => path.Contains("Release", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }

        if (editorExe == null)
            return null;

        string editorDir = Path.GetDirectoryName(editorExe)!;
        string? runtimeDll = FindCoreDll(repository, editorExe);
        if (runtimeDll == null)
            return null;

        return new EngineLayout(editorExe, runtimeDll, repository);
    }

    static string? FindCoreDll(string repository, string editorExePath)
    {
        bool preferRelease = editorExePath.Contains("Release", StringComparison.OrdinalIgnoreCase);
        string coreBinRoot = Path.Combine(repository, "KoreEngine.Core", "bin");

        if (Directory.Exists(coreBinRoot))
        {
            try
            {
                string? dll = Directory.EnumerateFiles(coreBinRoot, RuntimeDllName, SearchOption.AllDirectories)
                    .Where(path =>
                    {
                        string? dir = Path.GetDirectoryName(path);
                        return dir != null && dir.Contains("net10.0", StringComparison.OrdinalIgnoreCase);
                    })
                    .OrderByDescending(path => preferRelease
                        ? path.Contains("Release", StringComparison.OrdinalIgnoreCase)
                        : path.Contains("Debug", StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();

                if (dll != null)
                    return dll;
            }
            catch
            {
                // On tente le repli à côté de l'éditeur ci-dessous
            }
        }

        string nextToEditor = Path.Combine(Path.GetDirectoryName(editorExePath)!, RuntimeDllName);
        return File.Exists(nextToEditor) ? nextToEditor : null;
    }

    /// <summary>
    /// Si le Hub tourne depuis KoreEngine/KoreEngine.Hub/bin/&lt;Cfg&gt;/net10.0/, remonte à KoreEngine/.
    /// </summary>
    static string? TryInferRepoFromHubBaseDir(string baseDir)
    {
        var dir = new DirectoryInfo(baseDir);
        for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
        {
            if (EngineLocator.IsValidEngineDir(dir.FullName))
                return dir.FullName;
        }
        return null;
    }
}