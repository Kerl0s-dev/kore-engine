using System.Reflection;

namespace KoreEngine;

/// <summary>
/// Player générique : lit ce que l'export a placé à côté de lui (Assets/, Scripts.dll, Game.cfg)
/// et lance le jeu. Le même exécutable précompilé sert à tous les projets.
/// </summary>
static class Program
{
    static void Main()
    {
        string baseDir = AppContext.BaseDirectory;
        Directory.SetCurrentDirectory(baseDir);

        // Pas de console dans un jeu exporté : tout ce qui est loggé va dans player.log
        FileLogger.Enable(Path.Combine(baseDir, "player.log"));

        var config = GameConfig.Load(Path.Combine(baseDir, "Game.cfg"));

        LoadScripts(baseDir);

        SceneManager.ScanAndRegisterScenes();
        ProjectSettings.Load();

        string? startupScene = ProjectSettings.StartupScene;
        string? firstScene = SceneManager.SceneFiles().FirstOrDefault();

        var loop = new GameLoop(config.Name, config.Width, config.Height);

        if (startupScene != null)
            SceneManager.LoadScene(startupScene);
        else if (firstScene != null)
            SceneManager.LoadSceneFromFile(firstScene);
        else
            throw new InvalidOperationException("Aucune scène trouvée dans Assets : impossible de démarrer.");

        AudioManager.Init();
        loop.Run();
        AudioManager.Quit();
    }

    // Les scripts sont chargés avant les scènes : leurs composants doivent être connus à la désérialisation
    static void LoadScripts(string baseDir)
    {
        string scripts = Path.Combine(baseDir, "Scripts.dll");
        if (!File.Exists(scripts)) return;

        try
        {
            Assembly.LoadFrom(scripts);
        }
        catch (Exception ex)
        {
            Logger.Error($"[Player] Impossible de charger Scripts.dll : {ex.Message}");
        }
    }
}

/// <summary>Réglages écrits par l'export dans Game.cfg (lignes "Clé: valeur").</summary>
sealed class GameConfig
{
    public string Name { get; private set; } = "Game";
    public int Width { get; private set; } = 1280;
    public int Height { get; private set; } = 720;

    public static GameConfig Load(string path)
    {
        var config = new GameConfig();
        if (!File.Exists(path)) return config;

        foreach (var line in File.ReadAllLines(path))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;

            string key = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();

            switch (key)
            {
                case "Name" when value.Length > 0: config.Name = value; break;
                case "Width" when int.TryParse(value, out int w) && w > 0: config.Width = w; break;
                case "Height" when int.TryParse(value, out int h) && h > 0: config.Height = h; break;
            }
        }

        return config;
    }
}
