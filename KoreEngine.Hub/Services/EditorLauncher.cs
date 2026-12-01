using KoreEngine.Hub.Models;
using System.Diagnostics;

namespace KoreEngine.Hub.Services;

/// <summary>
/// Ouvre un projet : l'éditeur est un exécutable unique (KoreEngine.Editor), déjà compilé, qu'on lance avec
///   --project &lt;dossier du projet&gt;
/// Plus de dotnet clean/build/publish à chaque ouverture, et plus de SDK .NET nécessaire pour éditer.
/// </summary>
public static class EditorLauncher
{
    // Délai pendant lequel on surveille un plantage au démarrage (DLL native manquante, projet illisible...)
    const int StartupGraceMs = 4000;

    /// <param name="onStage">Étape en cours (préparation du projet, lancement).</param>
    /// <param name="onFinished">true seulement si l'éditeur a démarré et ne s'est pas arrêté aussitôt.</param>
    public static void OpenProject(RecentProjectEntry entry, EngineLayout? engine, Action<string> onLogLine, Action<bool> onFinished, Action<string>? onStage = null)
    {
        try
        {
            if (engine == null)
            {
                onLogLine("Editor not found : compile KoreEngine.Editor (source repository) or use a complete engine distribution.");
                onFinished(false);
                return;
            }

            if (!Directory.Exists(entry.Path))
            {
                onLogLine($"Project folder not found : {entry.Path}");
                onFinished(false);
                return;
            }

            onStage?.Invoke("Preparing the project...");
            ProjectScaffolder.SyncScriptsProject(entry.Path, entry.Name, engine.RuntimeDll, onLogLine);

            onStage?.Invoke("Starting the editor...");
            Launch(entry, engine, onLogLine);

            onFinished(true);
        }
        catch (Exception ex)
        {
            onLogLine($"error: {ex.Message}");
            onFinished(false);
        }
    }

    static void Launch(RecentProjectEntry entry, EngineLayout engine, Action<string> onLogLine)
    {
        // On redirige la sortie pour VOIR pourquoi l'éditeur plante au démarrage (DLL ou
        // référence manquante, ex. SDL3...). Les flux doivent rester lus pendant toute la vie
        // du processus, sinon il se bloquerait quand le tampon du tube est plein : après le
        // délai de démarrage on continue donc à les vider, mais sans les afficher.
        var startInfo = new ProcessStartInfo
        {
            FileName = engine.EditorExe,
            WorkingDirectory = entry.Path,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--project");
        startInfo.ArgumentList.Add(entry.Path);

        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Not able to start the editor.");

        int reporting = 1; // 1 = on affiche la sortie, 0 = on la jette
        void OnData(string? line)
        {
            if (!string.IsNullOrWhiteSpace(line) && Volatile.Read(ref reporting) == 1)
                onLogLine("[Editor] " + line);
        }

        process.OutputDataReceived += (_, e) => OnData(e.Data);
        process.ErrorDataReceived += (_, e) => OnData(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        bool exited = process.WaitForExit(StartupGraceMs);
        if (exited)
            process.WaitForExit(); // vide la sortie asynchrone restante

        Volatile.Write(ref reporting, 0);

        if (exited && process.ExitCode != 0)
            throw new InvalidOperationException($"The editor closed itself while starting (code {process.ExitCode}).");

        RecentProjectsStore.AddOrUpdate(entry with { LastOpened = DateTime.Now });
    }
}
