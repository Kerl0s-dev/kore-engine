using System.ComponentModel;

namespace KoreEngine;

public enum LogLevel { Info, Warning, Error, Sucess }

// FilePath/Line optionnels : seuls les logs qui en ont un affichage cliquable
// dans ConsolePanel (typiquement les erreurs de compilation) les renseignent.
public record LogEntry(LogLevel Level, string Message, DateTime Time,
    string? FilePath = null, int? Line = null);

public static class Logger
{
    const int MaxEntries = 500;

    static readonly List<LogEntry> entries = new();
    public static IReadOnlyList<LogEntry> Entries => entries;

    public static event Action<LogEntry>? OnLog;

    public static void Log(string message) => Add(LogLevel.Info, message);
    public static void Warning(string message) => Add(LogLevel.Warning, message);
    public static void Sucess(string message) => Add(LogLevel.Sucess, message);

    // Surcharge avec fichier/ligne, utilisée par ScriptCompiler pour les
    // erreurs de compilation cliquables. Les autres appels à Error(msg)
    // continuent de fonctionner sans rien casser.
    public static void Error(string message, string? filePath = null, int? line = null)
        => Add(LogLevel.Error, message, filePath, line);

    static void Add(LogLevel level, string message, string? filePath = null, int? line = null)
    {
        var entry = new LogEntry(level, message, DateTime.Now, filePath, line);
        lock (entries)
        {
            entries.Add(entry);
            if (entries.Count > MaxEntries)
                entries.RemoveAt(0);
        }
        OnLog?.Invoke(entry);
    }

    public static void Clear()
    {
        lock (entries) entries.Clear();
    }
}

/// <summary>
/// Écrit le Logger dans un fichier. Le Player est une application sans console : sans ça, les erreurs
/// (shader non compilé, ressource introuvable, exception...) ne sont visibles nulle part dans un build.
/// </summary>
public static class FileLogger
{
    static readonly object gate = new();
    static string? path;

    public static void Enable(string filePath)
    {
        if (path != null) return;

        try
        {
            File.WriteAllText(filePath, $"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} ==={Environment.NewLine}");
        }
        catch
        {
            return;   // dossier en lecture seule : on se passe de fichier de log
        }

        path = filePath;
        Logger.OnLog += Write;

        foreach (var entry in Logger.Entries.ToList())
            Write(entry);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Append($"{DateTime.Now:HH:mm:ss} [CRASH] {e.ExceptionObject}");
    }

    static void Write(LogEntry entry)
    {
        string location = entry.FilePath != null ? $" ({entry.FilePath})" : "";
        Append($"{entry.Time:HH:mm:ss} [{entry.Level}] {entry.Message}{location}");
    }

    static void Append(string line)
    {
        if (path == null) return;

        lock (gate)
        {
            try { File.AppendAllText(path, line + Environment.NewLine); }
            catch { /* log impossible : on ne fait jamais planter le jeu pour ça */ }
        }
    }
}

public static class Gizmo
{
    // Contexte actif pour la frame en cours (géré par le ScenePanel)
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Renderer? CurrentRenderer { get; set; }
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Camera? CurrentCamera { get; set; }

    /// <summary>Couleur actuelle utilisée pour dessiner les gizmos.</summary>
    public static Color Color { get; set; } = new Color(255, 255, 255, 255);

    /// <summary>Dessine une ligne entre deux points du monde.</summary>
    public static void DrawLine(Vector2 p1, Vector2 p2)
    {
        if (CurrentRenderer == null || CurrentCamera == null) return;
        CurrentRenderer.WorldLine(CurrentCamera, p1, p2, (byte)Color.R, (byte)Color.G, (byte)Color.B, (byte)Color.A);
    }

    /// <summary>Dessine un rectangle filaire (boîte 2D).</summary>
    public static void DrawWireRect(Vector2 center, Vector2 size)
    {
        if (CurrentRenderer == null || CurrentCamera == null) return;

        float hw = size.X * 0.5f;
        float hh = size.Y * 0.5f;

        var p0 = new Vector2(center.X - hw, center.Y + hh); // Top-Left
        var p1 = new Vector2(center.X + hw, center.Y + hh); // Top-Right
        var p2 = new Vector2(center.X + hw, center.Y - hh); // Bottom-Right
        var p3 = new Vector2(center.X - hw, center.Y - hh); // Bottom-Left

        DrawLine(p0, p1);
        DrawLine(p1, p2);
        DrawLine(p2, p3);
        DrawLine(p3, p0);
    }

    /// <summary>Dessine un cercle filaire dans le monde.</summary>
    public static void DrawWireCircle(Vector2 center, float radius, int segments = 24)
    {
        if (CurrentRenderer == null || CurrentCamera == null) return;

        float step = 2f * MathF.PI / segments;
        for (int i = 0; i < segments; i++)
        {
            float a1 = i * step;
            float a2 = (i + 1) * step;

            var p1 = new Vector2(center.X + MathF.Cos(a1) * radius, center.Y + MathF.Sin(a1) * radius);
            var p2 = new Vector2(center.X + MathF.Cos(a2) * radius, center.Y + MathF.Sin(a2) * radius);

            DrawLine(p1, p2);
        }
    }

    /// <summary>Dessine un rayon (flèche/ligne orientée).</summary>
    public static void DrawRay(Vector2 start, Vector2 direction)
    {
        DrawLine(start, start + direction);
    }
}
