using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using ImGuiNET;
using KoreEngine;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis;
using NVec2 = System.Numerics.Vector2;

namespace KoreEngine;

public class ScriptLoadContext : AssemblyLoadContext
{
    public ScriptLoadContext() : base(isCollectible: true) { }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Permet de résoudre les dépendances si nécessaire (ex: le moteur lui-même)
        return null;
    }
}

public static class ScriptCompiler
{
    private static ScriptLoadContext? currentAlc;
    private static WeakReference? previousAlcWeakRef;

    public static bool IsCompiling { get; private set; } = false;

    public static event Action? OnCompileSuccess;
    public static event Action? OnCompileError;

    // Indique au thread principal qu'une compilation vient de réussir
    public static volatile bool PendingSuccessNotification = false;
    public static volatile bool PendingErrorNotification = false;

    public static Assembly? LoadedAssembly { get; private set; }

    // Les scripts compilés par l'éditeur vivent dans le projet ouvert (voir ProjectContext)
    static string OutputDll => Path.Combine(ProjectContext.LibraryDirectory, "Scripts.dll");

    // Dans l'éditeur le symbole KORE_ENGINE_EDITOR est défini, pas dans le jeu exporté
    static readonly CSharpParseOptions EditorParseOptions = new(preprocessorSymbols: new[] { "KORE_ENGINE_EDITOR" });
    static readonly CSharpParseOptions PlayerParseOptions = new();

    /// <summary>
    /// Compile tous les fichiers .cs trouvés dans les dossiers surveillés.
    /// </summary>
    public static void CompileScripts(string[] watchDirs)
    {
        if (IsCompiling) return;
        IsCompiling = true;

        // Exécution en arrière-plan pour ne pas figer l'interface de l'éditeur
        Task.Run(() =>
        {
            try
            {
                // 1. Récupérer tous les fichiers .cs
                var sourceFiles = new List<string>();
                foreach (var dir in watchDirs)
                {
                    if (Directory.Exists(dir))
                    {
                        sourceFiles.AddRange(Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories));
                    }
                }

                if (sourceFiles.Count == 0)
                {
                    IsCompiling = false;
                    return;
                }

                // 2. Préparer la compilation Roslyn
                var compilation = CreateCompilation(sourceFiles, forPlayer: false);

                using (var ms = new MemoryStream())
                using (var pdbStream = new MemoryStream())
                {
                    var result = compilation.Emit(ms, pdbStream: pdbStream);

                    Logger.Clear();

                    if (!result.Success)
                    {
                        var failures = result.Diagnostics.Where(diagnostic =>
                            diagnostic.IsWarningAsError || diagnostic.Severity == DiagnosticSeverity.Error);

                        string errors = string.Join("\n", failures.Select(f => f.ToString()));

                        Logger.Error(errors);

                        IsCompiling = false;
                        PendingErrorNotification = true;
                        return;
                    }

                    // 3. Déchargement de l'ancien ALC
                    if (currentAlc != null)
                    {
                        currentAlc.Unload();
                        previousAlcWeakRef = new WeakReference(currentAlc);
                        currentAlc = null;
                    }

                    // 4. Charger le nouveau contexte et l'assembly en mémoire via MemoryStream
                    currentAlc = new ScriptLoadContext();
                    ms.Seek(0, SeekOrigin.Begin);
                    pdbStream.Seek(0, SeekOrigin.Begin);

                    Directory.CreateDirectory(ProjectContext.LibraryDirectory);
                    using (var fs = File.Create(OutputDll))
                        ms.CopyTo(fs);

                    ms.Seek(0, SeekOrigin.Begin);
                    pdbStream.Seek(0, SeekOrigin.Begin);

                    LoadedAssembly = currentAlc.LoadFromStream(ms, pdbStream);

                    IsCompiling = false;

                    PendingSuccessNotification = true;
                }
            }
            catch (Exception ex)
            {
                IsCompiling = false;
                Logger.Error($"[ScriptCompiler] Exception de compilation : {ex.Message}");

                PendingErrorNotification = true;
            }
        });
    }

    /// <summary>
    /// Force le GC pour vérifier si l'ancien ALC a bien été libéré de la mémoire.
    /// </summary>
    public static void FinalizeUnload()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        if (previousAlcWeakRef != null)
        {
            if (previousAlcWeakRef.IsAlive)
            {
                Logger.Warning("[ScriptCompiler] Fuite détectée : L'ancien AssemblyLoadContext est toujours en mémoire.");
            }
            else
            {
                Logger.Log("[ScriptCompiler] Nettoyage réussi : L'ancien AssemblyLoadContext a été libéré.");
            }
            previousAlcWeakRef = null;
        }
    }

    /// <summary>
    /// Décharge l'assembly Scripts.dll chargé par l'éditeur pour libérer la mémoire et éviter les conflits avec le moteur.
    /// Cette méthode est appelée à la fermeture de l'éditeur pour pouvoir lancer un projet même si des erreurs de compilation sont présentes dans les scripts.
    /// </summary>
    public static void RemoveLoadedAssembly()
    {
        // Décharge l'assembly Scripts.dll chargé par l'éditeur pour libérer la mémoire et éviter les conflits avec le moteur
        LoadedAssembly = null;
        if (currentAlc != null)
        {
            currentAlc.Unload();
            previousAlcWeakRef = new WeakReference(currentAlc);
            currentAlc = null;
        }

        // Supprime le .dll de scripts compilé pour éviter les conflits à la prochaine compilation
        if (File.Exists(OutputDll))
            File.Delete(OutputDll);
    }

    public static void RaiseCompileSuccess()
    {
        OnCompileSuccess?.Invoke();
    }

    public static void RaiseCompileError()
    {
        OnCompileError?.Invoke();
    }

    // ---------------------------------------------------------------
    // Compilation partagée entre l'éditeur (hot reload) et l'export (Player)
    // ---------------------------------------------------------------

    static CSharpCompilation CreateCompilation(IEnumerable<string> sourceFiles, bool forPlayer)
    {
        var parseOptions = forPlayer ? PlayerParseOptions : EditorParseOptions;

        var syntaxTrees = sourceFiles.Select(f =>
        {
            using var stream = File.OpenRead(f);
            var sourceText = SourceText.From(stream, Encoding.Default);
            return CSharpSyntaxTree.ParseText(sourceText, parseOptions, path: f);
        }).ToList();

        // Références = assemblies chargés. Pour le jeu on écarte ceux de l'éditeur : un script qui s'en
        // servirait compilerait mais planterait dans le Player, qui ne les contient pas.
        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Where(a => !forPlayer || !IsEditorOnlyAssembly(a))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Cast<MetadataReference>()
            .ToList();

        var options = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel: OptimizationLevel.Release,
            allowUnsafe: true,
            nullableContextOptions: NullableContextOptions.Disable);

        return CSharpCompilation.Create("Scripts", syntaxTrees, references, options);
    }

    static bool IsEditorOnlyAssembly(Assembly assembly)
    {
        string name = assembly.GetName().Name ?? "";
        return name.StartsWith("KoreEngine.Editor", StringComparison.Ordinal)
            || name.StartsWith("ImGui", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal);
    }

    /// <summary>
    /// Compile les scripts du jeu en <paramref name="outputDll"/> pour le Player : synchrone, sans le symbole
    /// KORE_ENGINE_EDITOR et sans référence à l'éditeur. Retourne true sans rien écrire s'il n'y a aucun script.
    /// </summary>
    public static bool CompileForPlayer(IEnumerable<string> sourceDirs, string outputDll, out string errors)
    {
        errors = "";

        var sourceFiles = sourceDirs
            .Where(Directory.Exists)
            .SelectMany(dir => Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            .ToList();

        if (sourceFiles.Count == 0) return true;

        var compilation = CreateCompilation(sourceFiles, forPlayer: true);

        using var dll = new MemoryStream();
        using var pdb = new MemoryStream();
        var result = compilation.Emit(dll, pdbStream: pdb);

        if (!result.Success)
        {
            errors = string.Join("\n", result.Diagnostics
                .Where(d => d.IsWarningAsError || d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.ToString()));
            return false;
        }

        // Écriture du .dll compilé pour le Player
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputDll))!);
        File.WriteAllBytes(outputDll, dll.ToArray());
        return true;
    }
}

public static class CompilationProgressWindow
{
    private static bool _wasCompilingLastFrame = false;

    public static void Draw()
    {
        bool isCompiling = ScriptCompiler.IsCompiling;

        // Détecte le moment exact où la compilation démarre pour ouvrir la popup une seule fois
        if (isCompiling && !_wasCompilingLastFrame)
        {
            ImGui.OpenPopup("##compilationWindow");
        }
        _wasCompilingLastFrame = isCompiling;

        // Si on ne compile plus, on s'arrête net (la popup se fermera toute seule si elle était ouverte)
        if (!isCompiling)
            return;

        // Centrer la fenêtre par rapport à la vue principale
        var center = ImGui.GetMainViewport().GetCenter();
        ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new NVec2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new NVec2(350, 110), ImGuiCond.Appearing);

        // Utilisation d'une variable booléenne pour la modale
        bool pOpen = true;

        if (ImGui.BeginPopupModal("##compilationWindow", ref pOpen, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar))
        {
            // Affichage du statut dynamique (ex: "Compilation en cours...")
            ImGui.Text("Compiling scripts...");
            ImGui.Text("Please wait while the scripts are being compiled.");
            ImGui.EndPopup();
        }
    }
}

public class ScriptWatcher : IDisposable
{
    readonly List<FileSystemWatcher> watchers = new();

    volatile bool buildPending = false;
    float timeSinceChange = 0f;
    const float BuildDelay = 1.5f;

    string lastError = "";
    readonly string[] watchDirs;

    int unloadPendingFrames = -1;

    public ScriptWatcher(string projectRoot)
    {
        watchDirs = [Path.Combine(projectRoot, "Assets")];

        foreach (var dir in watchDirs.Where(Directory.Exists))
        {
            var w = new FileSystemWatcher(dir)
            {
                Filter = "*.cs",
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            w.Changed += OnChanged;
            w.Created += OnChanged;
            w.Deleted += OnChanged;
            w.Renamed += (s, e) => OnChanged(s, e);
            watchers.Add(w);
            Logger.Log($"[ScriptWatcher] Surveillance : {dir}");
        }

        ScriptCompiler.OnCompileSuccess += OnCompileSuccess;
        ScriptCompiler.OnCompileError += OnCompileError;

        ReloadAssemblies();
    }

    void OnChanged(object sender, FileSystemEventArgs e)
    {
        buildPending = true;
        timeSinceChange = 0f;
        lastError = "";
        Logger.Log($"[ScriptWatcher] Changement détecté : {Path.GetFileName(e.FullPath)}");
    }

    void OnCompileSuccess()
    {
        lastError = "";

        // 1. Vider la sélection éditeur
        EditorSelection.Selected = null;

        // 2. Sauvegarder la scène actuelle
        SceneManager.SaveCurrentScene();

        // 3. Demander le chargement de la nouvelle scène
        string? scenePath = SceneManager.CurrentScenePath;
        if (scenePath != null && File.Exists(scenePath))
        {
            SceneManager.LoadSceneFromFile(scenePath);
            Logger.Log($"[ScriptWatcher] Scène en attente de rechargement : {Path.GetFileNameWithoutExtension(scenePath)}");
        }

        // 4. Attendre 5 frames avant de forcer le déchargement pour s'assurer que le rechargement UI est terminé
        unloadPendingFrames = 5;
    }

    void OnCompileError()
    {
        Logger.Error($"[ScriptWatcher] Erreur : {lastError}");
    }

    public void FinalizeUnloadIfPending()
    {
        if (unloadPendingFrames < 0) return;

        if (unloadPendingFrames > 0)
        {
            unloadPendingFrames--;
            return;
        }

        unloadPendingFrames = -1;
        ScriptCompiler.FinalizeUnload();
    }

    public void Update()
    {
        // Vérifier si le compilateur a terminé et signalé un succès en arrière-plan
        if (ScriptCompiler.PendingSuccessNotification)
        {
            ScriptCompiler.PendingSuccessNotification = false;

            // 1. Force l'événement de succès (ce qui déclenchera componentTypes = null si l'inspecteur est abonné)
            ScriptCompiler.RaiseCompileSuccess();

            // 2. Optionnel : Appeler FinalizeUnload pour vérifier s'il y a des fuites d'ALC dans la console
            ScriptCompiler.FinalizeUnload();

            Logger.Sucess("[Editor] Hot Reload appliqué avec succès !");
        }

        if (ScriptCompiler.PendingErrorNotification)
        {
            ScriptCompiler.PendingErrorNotification = false;
            Logger.Error($"[Editor] Erreur interceptée : {lastError}");
            ScriptCompiler.RaiseCompileError();
            Logger.Error("[Editor] Erreur lors du Hot Reload.");
        }

        if (!buildPending || ScriptCompiler.IsCompiling) return;

        timeSinceChange += Time.deltaTime;
        if (timeSinceChange < BuildDelay) return;

        buildPending = false;
        ReloadAssemblies();
    }

    public void ReloadAssemblies() => ScriptCompiler.CompileScripts(watchDirs);

    public void Dispose()
    {
        ScriptCompiler.OnCompileSuccess -= OnCompileSuccess;
        ScriptCompiler.OnCompileError -= OnCompileError;

        foreach (var w in watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
    }
}

/// <summary>
/// Rechargement à chaud des shaders : surveille les fichiers .shader et .kmat de Assets/ et Packages/,
/// et les recompile dès qu'ils sont enregistrés (même modèle que ScriptWatcher).
/// </summary>
public class ShaderWatcher : IDisposable
{
    readonly List<FileSystemWatcher> watchers = new();

    // Les événements arrivent sur un autre thread : on ne fait que noter les chemins, le rechargement
    // se fait dans Update(), sur le thread de rendu.
    readonly ConcurrentDictionary<string, byte> pending = new();
    volatile bool changed;
    float timeSinceChange;

    // Les éditeurs enregistrent souvent en plusieurs étapes : on attend que ça se calme
    const float Delay = 0.3f;

    public ShaderWatcher(string projectRoot)
    {
        foreach (var folder in new[] { "Assets", "Packages" })
        {
            string dir = Path.Combine(projectRoot, folder);
            if (!Directory.Exists(dir)) continue;

            var watcher = new FileSystemWatcher(dir)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            watcher.Filters.Add("*.shader");
            watcher.Filters.Add("*.kmat");

            watcher.Changed += OnChanged;
            watcher.Created += OnChanged;
            watcher.Renamed += (s, e) => OnChanged(s, e);
            watchers.Add(watcher);
        }
    }

    void OnChanged(object sender, FileSystemEventArgs e)
    {
        pending[e.FullPath] = 0;
        timeSinceChange = 0f;
        changed = true;
    }

    /// <summary>À appeler une fois par frame, avant le rendu.</summary>
    public void Update()
    {
        if (!changed) return;

        timeSinceChange += Time.deltaTime;
        if (timeSinceChange < Delay) return;

        changed = false;
        var paths = pending.Keys.ToList();
        pending.Clear();

        bool materialChanged = false;

        foreach (var path in paths)
        {
            try
            {
                if (path.EndsWith(".kmat", StringComparison.OrdinalIgnoreCase))
                    materialChanged = true;
                else
                    ShaderCache.Reload(path);
            }
            catch (IOException)
            {
                // Fichier encore verrouillé par l'éditeur de texte : on réessaie au prochain tour
                pending[path] = 0;
                timeSinceChange = 0f;
                changed = true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[Shader] Rechargement de '{path}' : {ex}");
            }
        }

        if (materialChanged)
        {
            try
            {
                MaterialCache.Clear();   // les matériaux sont relus au prochain usage
                Logger.Log("[Material] Matériaux rechargés");
            }
            catch (Exception ex)
            {
                Logger.Error($"[Material] Rechargement : {ex}");
            }
        }
    }

    public void Dispose()
    {
        foreach (var w in watchers) w.Dispose();
        watchers.Clear();
    }
}
