using System.Diagnostics;
using System.Globalization;

namespace KoreEngine;

/// <summary>
/// Asset ".kmat" : un shader + (à venir) les valeurs de ses paramètres.
/// Même format "Clé: Valeur" que les scènes et les .kmeta, par exemple :
///   Shader: Grayscale.hlsl      (cherché n'importe où sous Assets/)
/// </summary>
public sealed class Material
{
    public string AssetPath { get; }
    public string ShaderPath { get; private set; } = "";

    /// <summary>Valeurs par défaut écrites dans le .kmat ("NomDuParamètre: valeurs"), avant lecture du shader.</summary>
    readonly Dictionary<string, string> rawDefaults = new();

    /// <summary>Shader compilé, ou null si le chemin est vide, le shader en erreur ou le driver non "gpu".</summary>
    public Shader? Shader => ShaderCache.Get(ShaderPath);

    Material(string assetPath) => AssetPath = assetPath;

    /// <summary>Paramètres du shader (vide si le shader est absent ou en erreur).</summary>
    public IReadOnlyList<ShaderParam> Params => Shader?.Params ?? Array.Empty<ShaderParam>();

    /// <summary>Valeur par défaut d'un paramètre : celle du .kmat si elle y est écrite, sinon celle du shader (copie).</summary>
    public float[] GetDefault(ShaderParam param)
    {
        var value = (float[])param.Default.Clone();
        if (rawDefaults.TryGetValue(param.Name, out var text))
            ShaderParams.FillValue(value, text, param.Components);
        return value;
    }

    /// <summary>
    /// Change le shader d'un .kmat : réécrit sa ligne "Shader:" (ajoutée en tête si elle n'existe pas). Les autres lignes
    /// (valeurs de paramètres) sont conservées telles quelles, ainsi que l'encodage et les fins de ligne du fichier.
    /// Le shader est écrit en chemin de projet ("Assets/Shaders/x.shader"), que Load sait retrouver même si le fichier est déplacé.
    /// Le cache des matériaux est vidé : le prochain Get relit le fichier. Retourne false si l'écriture a échoué.
    /// </summary>
    public static bool SetShader(string assetPath, string shaderPath)
    {
        string file = TextureCache.Resolve(assetPath);

        try
        {
            byte[] bytes = File.ReadAllBytes(file);
            bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            string text = System.Text.Encoding.UTF8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
            string newline = text.Contains("\r\n") ? "\r\n" : "\n";

            var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();
            string line = $"Shader: {AssetPaths.ToProjectPath(shaderPath)}";

            int index = lines.FindIndex(l =>
            {
                int colon = l.IndexOf(':');
                return colon > 0 && l[..colon].Trim() == "Shader";
            });

            if (index >= 0) lines[index] = line;
            else lines.Insert(0, line);

            File.WriteAllBytes(file, new System.Text.UTF8Encoding(bom).GetPreamble()
                .Concat(System.Text.Encoding.UTF8.GetBytes(string.Join(newline, lines))).ToArray());
        }
        catch (Exception ex)
        {
            Logger.Error($"[Material] Impossible de changer le shader de '{assetPath}' : {ex.Message}");
            return false;
        }

        MaterialCache.Clear();
        return true;
    }

    public static Material? Load(string assetPath)
    {
        string file = TextureCache.Resolve(assetPath);
        if (!File.Exists(file))
        {
            Logger.Error($"[Material] Fichier introuvable : {assetPath}");
            return null;
        }

        var mat = new Material(assetPath);
        foreach (var raw in File.ReadAllLines(file))
        {
            int colon = raw.IndexOf(':');
            if (colon <= 0) continue;

            string key = raw[..colon].Trim();
            string value = raw[(colon + 1)..].Trim();

            if (key == "Shader") mat.ShaderPath = FindShader(value) ?? value;
            else mat.rawDefaults[key] = value;
        }
        return mat;
    }

    /// <summary>
    /// Retrouve le .hlsl : d'abord au chemin donné ("Assets/Shaders/x.hlsl" ou "x.hlsl"), sinon par
    /// son nom de fichier n'importe où sous Assets/ puis Packages/. Le .hlsl peut donc être rangé
    /// dans le dossier de son choix sans modifier le .kmat.
    /// </summary>
    static string? FindShader(string shaderPath)
    {
        if (string.IsNullOrEmpty(shaderPath)) return null;
        if (File.Exists(TextureCache.Resolve(shaderPath))) return shaderPath;

        string name = Path.GetFileName(shaderPath.Replace('\\', '/'));
        string root = Path.GetDirectoryName(
            Path.TrimEndingDirectorySeparator(SceneManager.AssetsDirectory)) ?? "";

        foreach (var folder in new[] { "Assets", "Packages" })
        {
            string dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir)) continue;

            var matches = Directory.GetFiles(dir, name, SearchOption.AllDirectories);
            if (matches.Length == 0) continue;

            if (matches.Length > 1)
                Logger.Warning($"[Material] Plusieurs fichiers '{name}' sous {folder}/ : '{AssetPaths.ToProjectPath(matches[0])}' utilisé.");
            return AssetPaths.ToProjectPath(matches[0]);
        }
        return null;
    }
}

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

/// <summary>
/// Valeurs de paramètres de shader propres à un usage d'un matériau (surcharges des défauts du .kmat),
/// encodées en texte "Nom=v1/v2|Nom2=v" pour être sérialisées dans un simple champ string.
/// Sert aux effets de post-processing ; fournit les champs d'Inspector et les valeurs prêtes pour le GPU.
///
/// Paramètres réservés, remplis par le moteur et masqués dans l'Inspector :
///   Time        (float)  secondes écoulées
///   Resolution  (float2) taille en pixels de la cible de rendu
/// </summary>
public sealed class MaterialParamSet
{
    static readonly Stopwatch clock = Stopwatch.StartNew();

    string text = "";
    Dictionary<string, float[]> overrides = new();
    Material? packedFor;
    int packedGeneration = -1;
    float[]? packed;
    float[]? frame;
    bool hasBuiltIns;

    /// <summary>Appelé quand l'utilisateur modifie une valeur : le propriétaire y recopie le texte à sérialiser.</summary>
    public Action<string>? Changed;

    public string Text
    {
        get => text;
        set
        {
            value ??= "";
            if (value == text) return;
            text = value;
            overrides = ShaderParams.ParseOverrides(text);
            packed = null;
        }
    }

    public static bool IsBuiltIn(ShaderParam p) => p.Name is "Time" or "Resolution";

    float[] GetValue(Material material, ShaderParam param)
        => overrides.TryGetValue(param.Name, out var v) ? (float[])v.Clone() : material.GetDefault(param);

    void SetValue(ShaderParam param, float[] value)
    {
        overrides[param.Name] = value;
        text = ShaderParams.FormatOverrides(overrides);
        packed = null;
        Changed?.Invoke(text);
    }

    void Reset()
    {
        text = "";
        overrides = new();
        packed = null;
        Changed?.Invoke(text);
    }

    /// <summary>Valeurs GPU du matériau + surcharges (null si le shader n'a pas de paramètres). Le tableau retourné est réutilisé : à consommer tout de suite.</summary>
    public float[]? BuildUniforms(Material material, float width, float height)
    {
        var ps = material.Params;
        if (ps.Count == 0) return null;

        if (packed == null || packedFor != material || packedGeneration != ShaderCache.Generation)
        {
            packed = ShaderParams.Pack(ps, p => overrides.TryGetValue(p.Name, out var v) ? v : material.GetDefault(p));
            packedFor = material;
            packedGeneration = ShaderCache.Generation;
            hasBuiltIns = ps.Any(IsBuiltIn);
        }

        if (!hasBuiltIns) return packed;

        if (frame == null || frame.Length != packed.Length) frame = new float[packed.Length];
        Array.Copy(packed, frame, packed.Length);

        foreach (var p in ps)
        {
            if (p.Name == "Time")
                frame[p.Slot * 4] = (float)clock.Elapsed.TotalSeconds;
            else if (p.Name == "Resolution")
            {
                frame[p.Slot * 4] = width;
                frame[p.Slot * 4 + 1] = height;
            }
        }
        return frame;
    }

    public IEnumerable<InspectorField> CreateFields(Material material)
    {
        foreach (var param in material.Params)
        {
            if (IsBuiltIn(param)) continue;
            foreach (var field in FieldsFor(material, param))
                yield return field;
        }

        if (!string.IsNullOrEmpty(text))
            yield return new ButtonField { Label = "Reset params", Action = Reset, Tooltip = "Revient aux valeurs du matériau" };
    }

    IEnumerable<InspectorField> FieldsFor(Material material, ShaderParam param)
    {
        string label = string.IsNullOrEmpty(param.DisplayName) ? param.Name : param.DisplayName;

        switch (param.Type)
        {
            case ShaderParamType.Float:
                yield return new FloatField
                {
                    Label = label,
                    Get = () => GetValue(material, param)[0],
                    Set = v => { var a = GetValue(material, param); a[0] = v; SetValue(param, a); },
                    Min = param.HasRange ? param.Min : 0f,
                    Max = param.HasRange ? param.Max : 0f,
                    Slider = param.HasRange
                };
                break;

            case ShaderParamType.Float2:
                yield return new Vector2Field
                {
                    Label = label,
                    Get = () => { var a = GetValue(material, param); return new Vector2(a[0], a[1]); },
                    Set = v => SetValue(param, new[] { v.X, v.Y, 0f, 0f })
                };
                break;

            case ShaderParamType.Float3:
            case ShaderParamType.Float4:
                string[] axes = { "x", "y", "z", "w" };
                for (int i = 0; i < param.Components; i++)
                {
                    int index = i;
                    yield return new FloatField
                    {
                        Label = label + "." + axes[index],
                        Get = () => GetValue(material, param)[index],
                        Set = v => { var a = GetValue(material, param); a[index] = v; SetValue(param, a); }
                    };
                }
                break;

            case ShaderParamType.Color:
                yield return new ColorField
                {
                    Label = label,
                    Get = () => { var a = GetValue(material, param); return new Color((int)a[0], (int)a[1], (int)a[2], (int)a[3]); },
                    Set = c => SetValue(param, new float[] { c.R, c.G, c.B, c.A })
                };
                break;
        }
    }
}

public enum ShaderParamType
{ Float, Float2, Float3, Float4, Color }

public sealed class ShaderParam
{
    public string Name = "";
    public string DisplayName = "";
    public ShaderParamType Type;
    public int Slot;
    public float[] Default = new float[4];
    public bool HasRange;
    public float Min, Max;

    public int Components => Type switch
    {
        ShaderParamType.Float => 1,
        ShaderParamType.Float2 => 2,
        ShaderParamType.Float3 => 3,
        _ => 4
    };
}

public sealed class ShaderTextureParam
{
    public string Name = "";
    public string DisplayName = "";
    public int Slot;
    public string DefaultTexture = "white";
}

public static class ShaderParams
{
    public const int MaxParams = ShaderTemplate.MaxParams;
    static readonly char[] Separators = { ' ', '\t', ',', '/', '(', ')' };

    public static List<ShaderParam> Parse(string source, string shaderName)
        => ShaderTemplate.Compile(source, shaderName).Params;

    public static void FillValue(float[] target, string text, int count)
    {
        var parts = text.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < Math.Min(count, parts.Length); i++)
            if (float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                target[i] = v;
    }

    public static float[] Pack(IReadOnlyList<ShaderParam> parameters, Func<ShaderParam, float[]> valueOf)
    {
        var data = new float[parameters.Count * 4];
        for (int i = 0; i < parameters.Count; i++)
        {
            var p = parameters[i];
            var v = valueOf(p);
            for (int k = 0; k < Math.Min(4, v.Length); k++)
                data[p.Slot * 4 + k] = p.Type == ShaderParamType.Color ? v[k] / 255f : v[k];
        }
        return data;
    }

    public static Dictionary<string, float[]> ParseOverrides(string text)
    {
        var result = new Dictionary<string, float[]>();
        if (string.IsNullOrEmpty(text)) return result;

        foreach (var entry in text.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = entry.IndexOf('=');
            if (eq <= 0) continue;

            var values = new float[4];
            FillValue(values, entry[(eq + 1)..], 4);
            result[entry[..eq]] = values;
        }
        return result;
    }

    public static string FormatOverrides(Dictionary<string, float[]> overrides)
    {
        var inv = CultureInfo.InvariantCulture;
        return string.Join("|", overrides.Select(kv =>
            kv.Key + "=" + string.Join("/", kv.Value.Select(v => v.ToString("0.#####", inv)))));
    }
}
