using System.Diagnostics;

namespace KoreEngine.Hub.Services;

public sealed record EngineLayout(string EditorExe, string RuntimeDll)
{
    const string RuntimeDllName = "KoreEngine.Core.dll";

    public static string EditorExeName => OperatingSystem.IsWindows() ? "Kore Engine Editor.exe" : "Kore Engine Editor";

    public string EditorDir => Path.GetDirectoryName(EditorExe)!;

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

        return File.Exists(editorExe) && File.Exists(runtimeDll)
            ? new EngineLayout(editorExe, runtimeDll)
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
        string? runtimeDll = FindCoreDll(editorExe);
        if (runtimeDll == null)
            return null;

        return new EngineLayout(editorExe, runtimeDll);
    }

    static string? FindCoreDll(string editorExePath)
    {
        bool preferRelease = editorExePath.Contains("Release", StringComparison.OrdinalIgnoreCase);

        // Sinon on tente de trouver la DLL à côté de l'éditeur (distribution complète).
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