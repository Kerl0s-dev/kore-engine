using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Text;
using SDL3;

namespace KoreEngine;

/// <summary>
/// Fragment shader HLSL compilé à l'exécution (SDL_shadercross) et enveloppé dans des pipelines SDL_GPU
/// (vertex shader du SpriteBatch + ce fragment shader), utilisable avec Renderer.SetShader().
///
/// Convention (inchangée) : point d'entrée "main",
///   Texture2D u_texture : register(t0, space2);   // texture dessinée
///   SamplerState u_sampler : register(s0, space2);
///   cbuffer Params : register(b0, space3) { ... }  // uniforms (optionnel)
///   entrée : float4 color : COLOR0, float2 uv : TEXCOORD0 ; sortie : float4 SV_Target
/// </summary>
public sealed class Shader : IDisposable
{
    public string SourcePath { get; }

    /// <summary>Pipeline avec mélange alpha (sprites).</summary>
    public IntPtr Pipeline { get; private set; }

    /// <summary>
    /// Pipeline des sprites éclairés par les lumières de la scène (voir SpriteLighting). Zero si le shader ne peut pas l'être
    /// (il définit son propre point d'entrée "main") ou si sa variante n'a pas pu être compilée : ses sprites restent alors non éclairés.
    /// </summary>
    public IntPtr LitPipeline { get; private set; }

    /// <summary>Code HLSL du shader pour un maillage (null = inutilisable sur un maillage). Voir MeshPass.GetMaterialPipeline.</summary>
    internal string? MeshHlslSource { get; }

    /// <summary>Dossier du fichier shader, pour résoudre ses #include.</summary>
    internal string IncludeDirectory { get; }

    /// <summary>Pipeline sans mélange (post-processing), créé à la demande.</summary>
    public IntPtr OpaquePipeline
    {
        get
        {
            if (opaquePipeline == IntPtr.Zero && gpuShader != IntPtr.Zero)
                opaquePipeline = batch.CreatePipeline(gpuShader, blend: false);
            return opaquePipeline;
        }
    }

    /// <summary>Dernières valeurs envoyées par SetUniforms (instantané immuable, null si le shader n'a pas de paramètres).</summary>
    public float[]? CurrentUniforms { get; private set; }

    /// <summary>Nombre de uniform buffers déclarés par le shader (réflexion SPIR-V).</summary>
    public int NumUniformBuffers { get; }

    /// <summary>Paramètres déclarés par "// @param" (vide si le shader n'en a pas).</summary>
    public IReadOnlyList<ShaderParam> Params { get; }

    readonly IntPtr device;
    readonly SpriteBatch batch;
    IntPtr gpuShader;
    IntPtr litGpuShader;
    IntPtr opaquePipeline;
    readonly int uniformFloats;

    Shader(string sourcePath, IntPtr device, SpriteBatch batch, IntPtr gpuShader, IntPtr pipeline,
        int numUniformBuffers, IReadOnlyList<ShaderParam> parameters, IntPtr litGpuShader, IntPtr litPipeline, int litUniformBuffers,
        string? meshHlslSource, string includeDirectory)
    {
        MeshHlslSource = meshHlslSource;
        IncludeDirectory = includeDirectory;
        SourcePath = sourcePath;
        this.device = device;
        this.batch = batch;
        this.gpuShader = gpuShader;
        this.litGpuShader = litGpuShader;
        Pipeline = pipeline;
        LitPipeline = litPipeline;
        if (litPipeline != IntPtr.Zero) batch.RegisterLit(litPipeline, litUniformBuffers);
        NumUniformBuffers = numUniformBuffers;
        Params = parameters;

        // Le compilateur supprime le cbuffer si aucun paramètre n'est lu : dans ce cas rien à envoyer.
        if (numUniformBuffers > 0 && parameters.Count > 0)
            uniformFloats = parameters.Count * 4; // 16 octets par paramètre
    }

    /// <summary>
    /// Enregistre les valeurs des paramètres (voir ShaderParams.Pack) pour les prochains Renderer.SetShader.
    /// Chaque appel qui change les valeurs produit un nouveau tableau : les quads déjà en attente gardent les leurs,
    /// il n'y a donc plus besoin de flusher entre deux sprites aux paramètres différents.
    /// </summary>
    public void SetUniforms(float[] packed)
    {
        if (uniformFloats == 0 || Pipeline == IntPtr.Zero) return;

        var values = new float[uniformFloats];
        Array.Copy(packed, values, Math.Min(packed.Length, values.Length));

        // Mêmes valeurs qu'avant : on garde le même tableau, ce qui permet au batch de fusionner les runs.
        if (CurrentUniforms != null && CurrentUniforms.AsSpan().SequenceEqual(values)) return;

        CurrentUniforms = values;
    }

    /// <summary>Compile le fichier .hlsl. Retourne null (erreur loguée) en cas d'échec.</summary>
    public static Shader? Load(Renderer renderer, string path)
    {
        string file = TextureCache.Resolve(path);
        if (!File.Exists(file))
        {
            Logger.Error($"[Shader] Fichier introuvable : {path}");
            return null;
        }

        string userSource = File.ReadAllText(file);
        var parsed = ShaderTemplate.Compile(userSource, path);
        var shaderParams = parsed.Params;
        string hlslSource = parsed.FinalHlslSource;
        string includeDir = Path.GetDirectoryName(file) ?? "";

        IntPtr device = renderer.Gpu.Device;
        var batch = renderer.Batch;

        IntPtr gpuShader;
        uint numSamplers, numUniformBuffers;
        try
        {
            (gpuShader, numSamplers, numUniformBuffers) =
                GpuShaderCompiler.FromHLSLNative(device, hlslSource, "main", ShaderCross.ShaderStage.Fragment, includeDir);
        }
        catch (Exception ex)
        {
            Logger.Error($"[Shader] Compilation de '{path}' : {ex.Message}", file);
            return null;
        }

        IntPtr pipeline = batch.CreatePipeline(gpuShader, blend: true);
        if (pipeline == IntPtr.Zero)
        {
            Logger.Error($"[Shader] Création du pipeline '{path}' : {SDL.GetError()}", file);
            SDL.ReleaseGPUShader(device, gpuShader);
            return null;
        }

        // Variante éclairée : mêmes sprites, multipliés par l'éclairage de la scène. Un échec n'empêche pas le shader de fonctionner.
        IntPtr litGpuShader = IntPtr.Zero, litPipeline = IntPtr.Zero;
        uint litBuffers = 0;
        if (parsed.LitHlslSource != null)
        {
            try
            {
                uint litSamplers;
                (litGpuShader, litSamplers, litBuffers) =
                    GpuShaderCompiler.FromHLSLNative(device, parsed.LitHlslSource, "main", ShaderCross.ShaderStage.Fragment, includeDir);

                litPipeline = batch.CreatePipeline(litGpuShader, blend: true);
                if (litPipeline == IntPtr.Zero) throw new Exception(SDL.GetError());
            }
            catch (Exception ex)
            {
                Logger.Warning($"[Shader] '{path}' : variante éclairée indisponible, ses sprites ne seront pas éclairés ({ex.Message})");
                if (litGpuShader != IntPtr.Zero) SDL.ReleaseGPUShader(device, litGpuShader);
                litGpuShader = litPipeline = IntPtr.Zero;
            }
        }

        var formats = SDL.GetGPUShaderFormats(device);
        Logger.Log($"[Shader] '{path}' prêt : {numSamplers} sampler(s), {numUniformBuffers} uniform buffer(s), {shaderParams.Count} paramètre(s), éclairage {(litPipeline != IntPtr.Zero ? "oui" : "non")}, format {((formats & SDL.GPUShaderFormat.DXIL) != 0 ? "DXIL" : "SPIR-V/MSL")}");
        return new Shader(path, device, batch, gpuShader, pipeline, (int)numUniformBuffers, shaderParams, litGpuShader, litPipeline, (int)litBuffers,
            parsed.MeshHlslSource, includeDir);
    }

    public void Dispose()
    {
        if (Pipeline != IntPtr.Zero) { SDL.ReleaseGPUGraphicsPipeline(device, Pipeline); Pipeline = IntPtr.Zero; }
        if (opaquePipeline != IntPtr.Zero) { SDL.ReleaseGPUGraphicsPipeline(device, opaquePipeline); opaquePipeline = IntPtr.Zero; }
        if (LitPipeline != IntPtr.Zero)
        {
            batch.UnregisterLit(LitPipeline);
            SDL.ReleaseGPUGraphicsPipeline(device, LitPipeline);
            LitPipeline = IntPtr.Zero;
        }
        if (litGpuShader != IntPtr.Zero) { SDL.ReleaseGPUShader(device, litGpuShader); litGpuShader = IntPtr.Zero; }
        if (gpuShader != IntPtr.Zero) { SDL.ReleaseGPUShader(device, gpuShader); gpuShader = IntPtr.Zero; }
        CurrentUniforms = null;
    }
}

/// <summary>Cache de shaders compilés, indexé par chemin d'asset (".hlsl").</summary>
public static class ShaderCache
{
    static Renderer? renderer;
    static readonly Dictionary<string, Shader?> cache = new();

    // Anciennes versions remplacées par un rechargement. Volontairement non détruites avant Clear() :
    // SDL garde ses pipelines GPU indexés par l'adresse du shader, et un nouveau shader alloué à la même
    // adresse réutiliserait à tort l'ancien pipeline.
    static readonly List<Shader> retired = new();

    /// <summary>Incrémenté à chaque rechargement réussi : les caches de valeurs (uniforms) doivent se reconstruire.</summary>
    public static int Generation { get; private set; }

    public static void Init(Renderer r) => renderer = r;

    public static Shader? Get(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (cache.TryGetValue(path, out var shader)) return shader;

        if (renderer == null)
        {
            Logger.Error($"[ShaderCache] Init() has not been called before loading '{path}'.");
            return null;
        }

        shader = Shader.Load(renderer, path);
        cache[path] = shader;   // y compris null : on ne recompile pas à chaque frame un shader en erreur
        return shader;
    }

    /// <summary>
    /// Recompile les shaders déjà chargés qui correspondent à ce fichier. Si la compilation échoue, l'ancienne
    /// version reste active (une faute de frappe ne casse pas le jeu en cours) ; un shader qui était en erreur
    /// est récupéré dès que le fichier est corrigé. À appeler depuis le thread de rendu, entre deux frames.
    /// </summary>
    public static void Reload(string fullPath)
    {
        if (renderer == null) return;

        string target = Path.GetFullPath(fullPath);

        foreach (var key in cache.Keys.ToList())
        {
            try
            {
                string resolved = Path.GetFullPath(TextureCache.Resolve(key));
                if (!string.Equals(resolved, target, StringComparison.OrdinalIgnoreCase)) continue;
            }
            catch (Exception)
            {
                continue;   // chemin invalide : ce n'est pas le fichier modifié
            }

            Shader? fresh;
            try
            {
                fresh = Shader.Load(renderer, key);
            }
            catch (IOException)
            {
                throw;   // fichier verrouillé : l'appelant réessaiera
            }
            catch (Exception ex)
            {
                // Quoi qu'il arrive pendant la compilation, l'éditeur ne doit pas planter : on garde l'ancien shader
                Logger.Error($"[Shader] Exception at reload of '{key}' : {ex}");
                continue;
            }

            if (fresh == null)
            {
                Logger.Warning($"[Shader] Reloading of '{key}' not possible : old version conserved.");
                continue;
            }

            var old = cache[key];
            if (old != null) retired.Add(old);

            cache[key] = fresh;
            Generation++;
        }
    }

    /// <summary>Détruit tous les shaders (à appeler avant de recréer le renderer ou pour forcer une recompilation).</summary>
    public static void Clear()
    {
        foreach (var s in cache.Values) s?.Dispose();
        foreach (var s in retired) s.Dispose();
        cache.Clear();
        retired.Clear();
        Generation++;
    }
}

public sealed class ParsedShader
{
    public string Name = "";
    public List<ShaderParam> Params { get; init; } = new();
    public List<ShaderTextureParam> Textures { get; init; } = new();
    public string FinalHlslSource = "";

    /// <summary>Variante éclairée du fragment shader (sprites). Null si le shader définit son propre "main".</summary>
    public string? LitHlslSource;

    /// <summary>
    /// Code du shader pour un maillage (voir MeshPass.BuildMaterialFragmentHlsl) : déclarations, paramètres et Fragment().
    /// Null si le shader définit son propre "main" : il ne peut pas servir sur un maillage.
    /// </summary>
    public string? MeshHlslSource;
}

public static class ShaderTemplate
{
    public const int MaxParams = 32;

    static readonly Regex HeaderRegex = new(
        @"Shader\s+""(?<name>[^""]+)""",
        RegexOptions.Compiled);

    static readonly Regex PropLineRegex = new(
        @"^[ \t]*(?<name>[A-Za-z_]\w*)[ \t]*(?:\([ \t]*""(?<label>[^""]*)""[ \t]*,[ \t]*(?<type>(?:[^()]+|\([^()]*\))+)\)|:[ \t]*(?<typeAlt>[^\r\n=]+))[ \t]*(?:=[ \t]*(?<def>[^\r\n]*?))?[ \t]*\r?$",
        RegexOptions.Multiline | RegexOptions.Compiled);

    static readonly Regex RangeRegex = new(
        @"^Range\s*\(\s*(?<min>[-+0-9.eE]+)\s*,\s*(?<max>[-+0-9.eE]+)\s*\)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static ParsedShader Compile(string source, string fallbackName)
    {
        var shader = new ParsedShader { Name = fallbackName };

        var headerMatch = HeaderRegex.Match(source);
        if (headerMatch.Success)
            shader.Name = headerMatch.Groups["name"].Value;

        string propsBlock = ExtractBlock(source, "Properties");
        (string hlslCode, int hlslStartLine) = ExtractHlslBlock(source);

        ParseProperties(propsBlock, shader);
        shader.FinalHlslSource = BuildFragmentHlsl(hlslCode, hlslStartLine, shader, lit: false)!;
        shader.LitHlslSource = BuildFragmentHlsl(hlslCode, hlslStartLine, shader, lit: true);
        shader.MeshHlslSource = BuildMeshHlsl(hlslCode, hlslStartLine, shader);
        return shader;
    }

    private static void ParseProperties(string block, ParsedShader shader)
    {
        int texSlot = 1; // t0 / s0 réservés à u_texture / u_sampler de SDL_Renderer

        foreach (Match m in PropLineRegex.Matches(block))
        {
            string name = m.Groups["name"].Value;
            string label = m.Groups["label"].Success ? m.Groups["label"].Value : name;
            string rawType = (m.Groups["type"].Success ? m.Groups["type"].Value : m.Groups["typeAlt"].Value).Trim();
            string defVal = m.Groups["def"].Success ? m.Groups["def"].Value.Trim() : "";

            if (rawType.Equals("2D", StringComparison.OrdinalIgnoreCase) ||
                rawType.Equals("Texture2D", StringComparison.OrdinalIgnoreCase))
            {
                shader.Textures.Add(new ShaderTextureParam
                {
                    Name = name,
                    DisplayName = label,
                    Slot = texSlot++,
                    DefaultTexture = string.IsNullOrEmpty(defVal) ? "white" : defVal.Trim('"')
                });
                continue;
            }

            if (shader.Params.Count >= MaxParams)
            {
                Logger.Warning($"[Shader] '{shader.Name}' : {MaxParams} paramètres maximum, '{name}' ignoré.");
                continue;
            }

            if (shader.Params.Any(p => p.Name == name))
            {
                Logger.Warning($"[Shader] '{shader.Name}' : paramètre '{name}' déclaré deux fois.");
                continue;
            }

            var param = new ShaderParam
            {
                Name = name,
                DisplayName = label,
                Slot = shader.Params.Count
            };

            var rangeMatch = RangeRegex.Match(rawType);
            if (rangeMatch.Success)
            {
                param.Type = ShaderParamType.Float;
                param.HasRange = true;
                param.Min = float.Parse(rangeMatch.Groups["min"].Value, CultureInfo.InvariantCulture);
                param.Max = float.Parse(rangeMatch.Groups["max"].Value, CultureInfo.InvariantCulture);
            }
            else
            {
                switch (rawType.ToLowerInvariant())
                {
                    case "float": param.Type = ShaderParamType.Float; break;
                    case "float2":
                    case "vector2": param.Type = ShaderParamType.Float2; break;
                    case "float3":
                    case "vector3": param.Type = ShaderParamType.Float3; break;
                    case "float4":
                    case "vector": param.Type = ShaderParamType.Float4; break;
                    case "color":
                        param.Type = ShaderParamType.Color;
                        param.Default = new[] { 255f, 255f, 255f, 255f };
                        break;
                    default:
                        Logger.Warning($"[Shader] '{shader.Name}' : type '{rawType}' non supporté pour '{name}'.");
                        continue;
                }
            }

            if (!string.IsNullOrEmpty(defVal))
                ShaderParams.FillValue(param.Default, defVal, param.Components);

            shader.Params.Add(param);
        }
    }

    /// <summary>
    /// Assemble le fragment shader : conventions, paramètres, code utilisateur, point d'entrée.
    /// lit = variante des sprites éclairés : l'éclairage (buffer 0) et la fonction SpriteLight sont ajoutés, les paramètres passent
    /// au buffer 1, et le résultat de Fragment() est multiplié par l'éclairage. Null si le shader définit son propre "main" :
    /// nous ne pouvons pas y insérer l'éclairage.
    /// </summary>
    private static string? BuildFragmentHlsl(string userHlsl, int startLine, ParsedShader shader, bool lit)
    {
        bool customMain = Regex.IsMatch(userHlsl, @"\bfloat4\s+main\s*\(");
        if (lit && customMain) return null;

        var sb = new StringBuilder();

        // Convention SDL_Renderer
        sb.Append("""
            Texture2D u_texture : register(t0, space2);
            SamplerState u_sampler : register(s0, space2);

            float4 SampleMainTex(float2 uv)
            {
                return u_texture.Sample(u_sampler, uv);
            }

            """);

        if (lit)
            sb.Append(SpriteLighting.Hlsl).Append("\n\n");

        foreach (var tex in shader.Textures)
        {
            sb.Append($"Texture2D {tex.Name} : register(t{tex.Slot}, space2);\n");
            sb.Append($"SamplerState {tex.Name}_Sampler : register(s{tex.Slot}, space2);\n");
        }
        if (shader.Textures.Count > 0)
            sb.Append("#define SampleTex(tex, uv) tex.Sample(tex##_Sampler, uv)\n\n");

        if (shader.Params.Count > 0)
        {
            // Éclairé : le buffer 0 est celui de l'éclairage, les paramètres sont au buffer 1
            sb.Append($"cbuffer KoreParams : register(b{(lit ? 1 : 0)}, space3) {{ float4 _kp[{shader.Params.Count}]; }};\n");
            foreach (var p in shader.Params)
            {
                string swizzle = p.Type switch
                {
                    ShaderParamType.Float => ".x",
                    ShaderParamType.Float2 => ".xy",
                    ShaderParamType.Float3 => ".xyz",
                    _ => ""
                };
                sb.Append($"#define {p.Name} _kp[{p.Slot}]{swizzle}\n");
            }
            sb.Append('\n');
        }

        sb.Append($"#line {startLine}\n");
        sb.Append(userHlsl);
        sb.Append("\n\n");

        // Point d'entrée "main" exigé par SDL_GPURenderState
        if (lit)
        {
            sb.Append("""
                float4 main(float4 color : COLOR0, float2 uv : TEXCOORD0, float2 world : TEXCOORD1) : SV_Target
                {
                    float4 result = Fragment(uv, color);
                    result.rgb *= SpriteLight(world);
                    return result;
                }
                """);
        }
        else if (!customMain)
        {
            sb.Append("""
                float4 main(float4 color : COLOR0, float2 uv : TEXCOORD0) : SV_Target
                {
                    return Fragment(uv, color);
                }
                """);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Code du shader tel qu'il s'insère dans le fragment shader des maillages (qui fournit déjà la texture principale,
    /// "Tex" / "Samp", les ombres et l'éclairage). Le contrat est celui des sprites : Fragment(uv, color) renvoie la couleur de
    /// surface, que le moteur éclaire ensuite. Limite : les textures déclarées dans Properties lisent la texture principale
    /// (comme pour les sprites, elles ne sont liées nulle part pour l'instant).
    /// </summary>
    private static string? BuildMeshHlsl(string userHlsl, int startLine, ParsedShader shader)
    {
        if (Regex.IsMatch(userHlsl, @"\bfloat4\s+main\s*\(")) return null;

        var sb = new StringBuilder();
        sb.Append("""
            #define u_texture Tex
            #define u_sampler Samp

            float4 SampleMainTex(float2 uv)
            {
                return Tex.Sample(Samp, uv);
            }

            """);

        foreach (var tex in shader.Textures)
        {
            sb.Append($"#define {tex.Name} Tex\n");
            sb.Append($"#define {tex.Name}_Sampler Samp\n");
        }
        if (shader.Textures.Count > 0)
        {
            // Pas de collage "tex##_Sampler" : le nom de la texture est lui-même une macro (alias de Tex), le collage donnerait "Tex_Sampler"
            sb.Append("#define SampleTex(tex, uv) Tex.Sample(Samp, uv)\n\n");
        }

        if (shader.Params.Count > 0)
        {
            // Le buffer 0 est celui des maillages : les paramètres sont au buffer 1
            sb.Append($"cbuffer KoreParams : register(b1, space3) {{ float4 _kp[{shader.Params.Count}]; }};\n");
            foreach (var p in shader.Params)
            {
                string swizzle = p.Type switch
                {
                    ShaderParamType.Float => ".x",
                    ShaderParamType.Float2 => ".xy",
                    ShaderParamType.Float3 => ".xyz",
                    _ => ""
                };
                sb.Append($"#define {p.Name} _kp[{p.Slot}]{swizzle}\n");
            }
            sb.Append('\n');
        }

        sb.Append($"#line {startLine}\n");
        sb.Append(userHlsl);
        sb.Append("\n\n");
        return sb.ToString();
    }

    private static string ExtractBlock(string source, string keyword)
    {
        var match = Regex.Match(source, $@"\b{keyword}\s*\{{", RegexOptions.IgnoreCase);
        if (!match.Success) return "";

        int depth = 1;
        int i = match.Index + match.Length;
        int start = i;

        while (i < source.Length && depth > 0)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}') depth--;
            i++;
        }

        return depth == 0 ? source[start..(i - 1)] : "";
    }

    private static (string Code, int StartLine) ExtractHlslBlock(string source)
    {
        var startMatch = Regex.Match(source, @"\bHLSLPROGRAM\b");
        var endMatch = Regex.Match(source, @"\bENDHLSL\b");

        if (!startMatch.Success || !endMatch.Success || endMatch.Index <= startMatch.Index)
            return (source, 1);

        int codeStart = startMatch.Index + startMatch.Length;
        int lineNumber = source[..codeStart].Count(c => c == '\n') + 1;

        return (source[codeStart..endMatch.Index], lineNumber);
    }
}
