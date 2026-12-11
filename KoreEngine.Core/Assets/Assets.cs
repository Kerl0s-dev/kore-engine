using System.Globalization;
using System.Text;
using SDL3;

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

public enum TextureFilterMode { Nearest, Linear }   // l'ordre = l'index du combo

public class TextureImportSettings
{
    // Linear = le comportement historique (défaut SDL) : les textures existantes ne changent pas d'aspect.
    public const TextureFilterMode Default = TextureFilterMode.Linear;
    public TextureFilterMode FilterMode = Default;

    public static TextureImportSettings Load(string assetPath)
    {
        var s = new TextureImportSettings();
        var values = AssetMeta.Read(TextureCache.Resolve(assetPath));
        if (values.TryGetValue("FilterMode", out var v) && Enum.TryParse<TextureFilterMode>(v, true, out var mode))
            s.FilterMode = mode;
        return s;
    }

    public void Save(string assetPath)
    {
        string resolved = TextureCache.Resolve(assetPath);
        // Pas de .kmeta créé tant que tout est au défaut : évite d'en semer un par texture.
        if (FilterMode == Default && !File.Exists(AssetMeta.PathFor(resolved))) return;
        AssetMeta.Write(resolved, new[] { new KeyValuePair<string, string>("FilterMode", FilterMode.ToString()) });
    }

    public IEnumerable<InspectorField> GetInspectorFields(string assetPath)
    {
        yield return new EnumField
        {
            Label = "Filter Mode",
            Names = Enum.GetNames<TextureFilterMode>(),
            Get = () => (int)FilterMode,
            Set = v =>
            {
                FilterMode = (TextureFilterMode)v;
                Save(assetPath);
                TextureCache.SetFilter(assetPath, FilterMode);   // effet immédiat, sans recharger
            }
        };
    }
}

public enum AudioLoadMode { InMemory, Streaming }   // l'ordre = l'index du combo

public class AudioImportSettings
{
    public static readonly string[] SupportedExtensions = { ".wav", ".mp3", ".ogg", ".flac" };

    public const float DefaultVolume = 1f;

    // Streaming = le comportement historique (AudioManager.LoadAudio avait predecode = false) :
    // les clips sans .kmeta ne changent pas de comportement.
    public const AudioLoadMode DefaultLoadMode = AudioLoadMode.Streaming;

    /// <summary>Volume appliqué par défaut à ce clip (0 à 1) ; le volume d'une source s'y multiplie.</summary>
    public float Volume = DefaultVolume;
    public AudioLoadMode LoadMode = DefaultLoadMode;

    public static AudioImportSettings Load(string assetPath)
    {
        var s = new AudioImportSettings();
        var values = AssetMeta.Read(TextureCache.Resolve(assetPath));

        if (values.TryGetValue("Volume", out var v) &&
            float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var vol))
            s.Volume = Math.Clamp(vol, 0f, 1f);

        if (values.TryGetValue("LoadMode", out var m) && Enum.TryParse<AudioLoadMode>(m, true, out var mode))
            s.LoadMode = mode;

        return s;
    }

    public void Save(string assetPath)
    {
        string resolved = TextureCache.Resolve(assetPath);

        // Pas de .kmeta créé tant que tout est au défaut.
        bool isDefault = Volume == DefaultVolume && LoadMode == DefaultLoadMode;
        if (isDefault && !File.Exists(AssetMeta.PathFor(resolved))) return;

        AssetMeta.Write(resolved,
        [
            new KeyValuePair<string, string>("Volume", Volume.ToString(CultureInfo.InvariantCulture)),
            new KeyValuePair<string, string>("LoadMode", LoadMode.ToString()),
        ]);
    }

    public IEnumerable<InspectorField> GetInspectorFields(string assetPath)
    {
        yield return new FloatField
        {
            Label = "Default Volume",
            Get = () => Volume,
            Set = v => { Volume = Math.Clamp(v, 0f, 1f); Save(assetPath); },
            Slider = true,
            Min = 0f,
            Max = 1f
        };

        yield return new EnumField
        {
            Label = "Load Mode",
            Names = Enum.GetNames<AudioLoadMode>(),
            Get = () => (int)LoadMode,
            Set = v => { LoadMode = (AudioLoadMode)v; Save(assetPath); }
        };
    }
}

public static class FontManager
{
    static IntPtr rendererHandle;
    static Dictionary<string, IntPtr> fonts = new();
    static bool initialized = false;

    static Renderer Renderer = null!;

    public static void Init(Renderer renderer)
    {
        if (initialized) return;
        TTF.Init();
        Renderer = renderer;
        rendererHandle = renderer.Handle;
        initialized = true;
    }

    public static IntPtr GetFont(string path, float size)
    {
        if (!initialized)
        {
            Logger.Error("[FontManager] Init() n'a pas été appelé avant d'ouvrir une police.");
            return IntPtr.Zero;
        }

        string key = $"{path}:{size}";
        if (!fonts.TryGetValue(key, out var font))
        {
            font = TTF.OpenFont(path, size);
            if (font == IntPtr.Zero)
                Logger.Error($"[FontManager] Impossible d'ouvrir la police '{path}' : {SDL.GetError()}");
            fonts[key] = font;   // l'échec est mis en cache : un seul message
        }
        return font;
    }

    public static IntPtr CreateText(string fontPath, float size, string content = "")
    {
        return GetFont(fontPath, size);
    }

    // Cache des textes déjà rendus : (police, texte, couleur) → texture
    const int MaxCachedTexts = 256;
    static readonly Dictionary<(IntPtr Font, string Text, uint Color), (IntPtr Texture, int W, int H)> textCache = new();

    public static void DrawText(IntPtr fontHandle, string content, float x, float y,
        byte r, byte g, byte b, byte a = 255, float scale = 1f)
    {
        if (!TryGetTextTexture(fontHandle, content, r, g, b, a, out var cached)) return;

        SDL.FRect dest = new SDL.FRect { X = x, Y = y, W = cached.W * scale, H = cached.H * scale };
        Renderer.DrawTexture(cached.Texture, (int)dest.X, (int)dest.Y, (int)dest.W, (int)dest.H, Color.White);
    }

    static bool TryGetTextTexture(IntPtr fontHandle, string content, byte r, byte g, byte b, byte a, out (IntPtr Texture, int W, int H) cached)
    {
        cached = default;
        if (fontHandle == IntPtr.Zero || string.IsNullOrEmpty(content)) return false;

        uint color = ((uint)r << 24) | ((uint)g << 16) | ((uint)b << 8) | a;
        var key = (fontHandle, content, color);

        if (!textCache.TryGetValue(key, out cached))
        {
            // Borne simple : au-delà, on vide tout (évite l'accumulation de textes qui changent à chaque frame)
            if (textCache.Count >= MaxCachedTexts) ClearTextCache();

            cached = default;
            IntPtr surface = TTF.RenderTextBlended(fontHandle, content, 0,
                new SDL.Color { R = r, G = g, B = b, A = a });
            if (surface != IntPtr.Zero)
            {
                IntPtr texture = SDL.CreateTextureFromSurface(rendererHandle, surface);
                SDL.DestroySurface(surface);

                if (texture != IntPtr.Zero)
                {
                    SDL.SetTextureBlendMode(texture, SDL.BlendMode.Blend);
                    SDL.SetTextureScaleMode(texture, SDL.ScaleMode.Linear);
                    SDL.GetTextureSize(texture, out float fw, out float fh);
                    cached = (texture, (int)fw, (int)fh);
                }
            }

            textCache[key] = cached;   // un échec est mémorisé aussi (Texture = Zero) : pas de nouvelle tentative à chaque frame
        }

        return cached.Texture != IntPtr.Zero;
    }

    public static void ClearTextCache()
    {
        foreach (var entry in textCache.Values)
            if (entry.Texture != IntPtr.Zero) SDL.DestroyTexture(entry.Texture);
        textCache.Clear();
    }

    public static void GetTextSize(IntPtr fontHandle, string content, out int w, out int h)
    {
        if (fontHandle == IntPtr.Zero || string.IsNullOrEmpty(content)) { w = 0; h = 0; return; }
        TTF.GetStringSize(fontHandle, content, 0, out w, out h);
    }
}

/// <summary>
/// Prefabs : un GameObject (et toute sa hiérarchie d'enfants) sérialisé dans
/// un fichier .kprefab, réutilisable dans n'importe quelle scène. Même format
/// texte que les scènes — voir SceneSerializer.SerializeObjectTree /
/// DeserializeObjectTree, réutilisés tels quels ici, juste sans l'en-tête
/// "Scene:" (un prefab n'a pas de nom de scène).
/// </summary>
public static class PrefabManager
{
    /// <summary>Tous les fichiers .kprefab sous Assets/, comme SceneManager.SceneFiles().</summary>
    public static IEnumerable<string> PrefabFiles()
    {
        if (!Directory.Exists(SceneManager.AssetsDirectory))
            return Enumerable.Empty<string>();

        return Directory
            .GetFiles(SceneManager.AssetsDirectory, "*.kprefab", SearchOption.AllDirectories)
            .OrderBy(f => f);
    }

    /// <summary>Sauvegarde un objet (et ses enfants) en tant que prefab réutilisable.</summary>
    public static void Save(GameObject obj, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");

        string text = "# KoreEngine Prefab File\r\n" + SceneSerializer.SerializeObjectTree(obj);
        File.WriteAllText(path, text, Encoding.UTF8);
    }

    /// <summary>
    /// Instancie un prefab dans une scène, en tant qu'objet racine (ou enfant
    /// de <paramref name="parent"/> si fourni), à sa position d'origine (ou
    /// <paramref name="position"/> si fournie).
    /// </summary>
    public static GameObject Instantiate(string path, Scene scene, GameObject? parent = null, Vector2? position = null)
    {
        string text = File.ReadAllText(path, Encoding.UTF8);

        var obj = SceneSerializer.DeserializeObjectTree(text, scene)
            ?? throw new Exception($"Échec de l'instanciation du prefab : {path}");

        if (parent != null) obj.transform.SetParent(parent, scene);
        if (position.HasValue) obj.transform.Position = position.Value;

        return obj;
    }
}

/// <summary>
/// Cache global de textures SDL indexées par chemin de fichier.
/// Utilisé par le texture picker de l'inspector pour charger les
/// miniatures une seule fois et les réutiliser sans recharge.
/// Le filtrage de chaque texture vient de son .kmeta (voir TextureImportSettings).
/// </summary>
public static class TextureCache
{
    static Renderer? renderer;
    static readonly Dictionary<string, IntPtr> cache = new();

    // Filtre par fichier physique (clé = chemin résolu et normalisé). Nécessaire car le cache est
    // indexé par le chemin *tel que demandé* : "Assets/a.png" (scène) et "C:/.../Assets/a.png"
    // (picker, Project Panel) donnent deux textures SDL différentes pour le même fichier.
    static readonly Dictionary<string, TextureFilterMode> filterByFile = new(StringComparer.OrdinalIgnoreCase);

    // Retiré : .jpg/.jpeg/.tga (Renderer.LoadTexture ne décode que .png et .bmp pour l'instant).
    public static readonly string[] SupportedExtensions = { ".png", ".bmp" };

    public static void Init(Renderer r) => renderer = r;

    // ---------------------------------------------------------------
    // Filtrage (réglage d'import)
    // ---------------------------------------------------------------

    static string Normalize(string path) => Path.GetFullPath(Resolve(path)).Replace('\\', '/');

    static SDL.ScaleMode ToSdl(TextureFilterMode m) =>
        m == TextureFilterMode.Nearest ? SDL.ScaleMode.Nearest : SDL.ScaleMode.Linear;

    public static TextureFilterMode GetFilter(string path)
    {
        string key = Normalize(path);
        if (!filterByFile.TryGetValue(key, out var mode))
        {
            mode = TextureImportSettings.Load(path).FilterMode;
            filterByFile[key] = mode;
        }
        return mode;
    }

    /// <summary>Applique le filtre à TOUTES les textures en cache qui pointent vers ce fichier.</summary>
    public static void SetFilter(string path, TextureFilterMode mode)
    {
        string key = Normalize(path);
        filterByFile[key] = mode;

        foreach (var (k, tex) in cache)
            if (tex != IntPtr.Zero && Normalize(k) == key)
                SDL.SetTextureScaleMode(tex, ToSdl(mode));
    }

    // ---------------------------------------------------------------
    // Chargement
    // ---------------------------------------------------------------

    /// <summary>
    /// Retourne la texture SDL pour ce chemin, en la chargeant si besoin.
    /// Retourne IntPtr.Zero si le chargement échoue.
    /// </summary>
    public static IntPtr Get(string path)
    {
        if (cache.TryGetValue(path, out var tex)) return tex;

        if (renderer == null)
        {
            Logger.Error($"[TextureCache] Init() n'a pas été appelé avant de charger '{path}'.");
            return IntPtr.Zero;
        }

        try
        {
            tex = renderer.LoadTexture(Resolve(path));
            SDL.SetTextureScaleMode(tex, ToSdl(GetFilter(path)));
            cache[path] = tex;

            return tex;
        }
        catch
        {
            Logger.Warning($"[TextureCache] Texture introuvable ou illisible : '{path}'");
            cache[path] = IntPtr.Zero;
            return IntPtr.Zero;
        }
    }

    /// <summary>
    /// Liste tous les fichiers image sous le dossier Assets/ (récursif).
    /// </summary>
    public static IEnumerable<string> ScanAssets(string root)
    {
        if (!Directory.Exists(root)) return Enumerable.Empty<string>();

        return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => SupportedExtensions.Contains(
                Path.GetExtension(f).ToLowerInvariant()))
            .OrderBy(f => f);
    }

    static readonly string[] ContentFolders = { "Assets", "Packages" };

    /// <summary>
    /// Résout un chemin d'asset (absolu, ou relatif au projet comme "Assets/x.png") vers un fichier réel.
    /// Assets/ et Packages/ sont voisins : dans l'éditeur, à la racine du projet ;
    /// dans le jeu buildé, à côté de l'exécutable.
    /// </summary>
    internal static string Resolve(string path)
    {
        if (string.IsNullOrEmpty(path)) return path;

        string norm = path.Replace('\\', '/');

        string root = Path.GetDirectoryName(
            Path.TrimEndingDirectorySeparator(SceneManager.AssetsDirectory)) ?? "";

        // "/" devant : un chemin relatif "Assets/x.png" doit être reconnu par le marqueur "/Assets/"
        // au même titre qu'un chemin absolu ".../Assets/x.png".
        string probe = norm.StartsWith('/') ? norm : "/" + norm;

        foreach (var folder in ContentFolders)
        {
            string marker = $"/{folder}/";
            int i = probe.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (i < 0) continue;

            string candidate = Path.Combine(root, folder, probe[(i + marker.Length)..]);
            if (File.Exists(candidate)) return candidate;
        }

        // Chemin relatif sans marqueur : on le cherche sous Assets
        if (!Path.IsPathRooted(path))
        {
            string candidate = Path.Combine(SceneManager.AssetsDirectory, norm);
            if (File.Exists(candidate)) return candidate;
        }

        return path;   // repli : chemin d'origine
    }

    public static void Dispose()
    {
        // Les textures SDL sont détruites avec le renderer —
        // on vide juste les dictionnaires ici.
        cache.Clear();
        filterByFile.Clear();
    }
}
