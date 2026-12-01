namespace KoreEngine;

/// <summary>
/// Point d'entrée de l'éditeur. Un seul exécutable ouvre n'importe quel projet :
///   KoreEngine.Editor --project &lt;dossier du projet&gt;
/// </summary>
static class Program
{
    static int Main(string[] args)
    {
        string? projectPath = ParseProjectPath(args);

        if (projectPath == null)
        {
            Console.Error.WriteLine("Usage : KoreEngine.Editor --project <dossier du projet>");
            return 2;
        }

        if (!Directory.Exists(projectPath))
        {
            Console.Error.WriteLine($"Dossier de projet introuvable : {projectPath}");
            return 2;
        }

        ProjectContext.Open(projectPath);
        new EditorWindow(ProjectContext.Name, 1280, 720).Run();
        return 0;
    }

    // --project <dossier>, --project=<dossier>, ou simplement le dossier en premier argument
    static string? ParseProjectPath(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];

            if (arg == "--project" && i + 1 < args.Length)
                return args[i + 1];

            if (arg.StartsWith("--project=", StringComparison.Ordinal))
                return arg["--project=".Length..];

            if (!arg.StartsWith("--", StringComparison.Ordinal))
                return arg;
        }

        return null;
    }
}
