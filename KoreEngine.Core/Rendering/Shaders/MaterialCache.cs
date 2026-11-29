namespace KoreEngine;

/// <summary>Cache de matériaux indexé par chemin d'asset (".kmat").</summary>
public static class MaterialCache
{
    static readonly Dictionary<string, Material?> cache = new();

    public static Material? Get(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (cache.TryGetValue(path, out var mat)) return mat;

        mat = Material.Load(path);
        cache[path] = mat;
        return mat;
    }

    public static void Clear() => cache.Clear();
}
