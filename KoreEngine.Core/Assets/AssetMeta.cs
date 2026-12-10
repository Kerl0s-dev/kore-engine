namespace KoreEngine;

/// <summary>
/// Fichiers ".kmeta" à côté des assets (player.png -> player.png.kmeta) :
/// réglages d'import au même format "Clé: Valeur" que les scènes.
/// </summary>
public static class AssetMeta
{
    public const string Extension = ".kmeta";

    public static string PathFor(string assetPath) => assetPath + Extension;
    public static bool IsMeta(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    public static Dictionary<string, string> Read(string assetPath)
    {
        var values = new Dictionary<string, string>();
        string meta = PathFor(assetPath);
        if (!File.Exists(meta)) return values;

        foreach (var raw in File.ReadAllLines(meta))
        {
            int colon = raw.IndexOf(':');
            if (colon <= 0) continue;
            values[raw[..colon].Trim()] = raw[(colon + 1)..].Trim();
        }
        return values;
    }

    public static void Write(string assetPath, IEnumerable<KeyValuePair<string, string>> values)
    {
        try { File.WriteAllLines(PathFor(assetPath), values.Select(kv => $"{kv.Key}: {kv.Value}")); }
        catch (Exception e) { Logger.Error($"[AssetMeta] Écriture de {PathFor(assetPath)} : {e.Message}"); }
    }

    /// <summary>À appeler quand l'asset est renommé : le .kmeta le suit.</summary>
    public static void Move(string oldAsset, string newAsset)
    {
        string oldMeta = PathFor(oldAsset);
        if (File.Exists(oldMeta))
            File.Move(oldMeta, PathFor(newAsset), overwrite: true);
    }

    public static void Delete(string assetPath)
    {
        string meta = PathFor(assetPath);
        if (File.Exists(meta)) File.Delete(meta);
    }
}

/// <summary>
/// Chemins d'assets portables : "Assets/Sons/clip.wav" plutôt que "C:\Users\...\clip.wav".
/// Résolus à l'exécution par TextureCache.Resolve (éditeur : racine du projet, jeu buildé : à côté de l'exe).
/// </summary>
public static class AssetPaths
{
    static readonly string[] ContentFolders = { "Assets", "Packages" };

    /// <summary>
    /// Chemin absolu sous Assets/ ou Packages/ -> "Assets/Sub/x.png" (séparateurs '/').
    /// Un chemin déjà relatif ou situé hors du projet est renvoyé tel quel (séparateurs normalisés).
    /// </summary>
    public static string ToProjectPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return path;

        string norm = path.Replace('\\', '/');
        if (!Path.IsPathRooted(path)) return norm;

        string root = (Path.GetDirectoryName(
            Path.TrimEndingDirectorySeparator(SceneManager.AssetsDirectory)) ?? "").Replace('\\', '/');

        foreach (var folder in ContentFolders)
        {
            string prefix = $"{root}/{folder}/";
            if (norm.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return $"{folder}/{norm[prefix.Length..]}";
        }

        return norm;
    }
}
