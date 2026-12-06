using System.Runtime.InteropServices;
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
    IntPtr opaquePipeline;
    readonly int uniformFloats;

    Shader(string sourcePath, IntPtr device, SpriteBatch batch, IntPtr gpuShader, IntPtr pipeline,
        int numUniformBuffers, IReadOnlyList<ShaderParam> parameters)
    {
        SourcePath = sourcePath;
        this.device = device;
        this.batch = batch;
        this.gpuShader = gpuShader;
        Pipeline = pipeline;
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

        var formats = SDL.GetGPUShaderFormats(device);
        Logger.Log($"[Shader] '{path}' prêt : {numSamplers} sampler(s), {numUniformBuffers} uniform buffer(s), {shaderParams.Count} paramètre(s), format {((formats & SDL.GPUShaderFormat.DXIL) != 0 ? "DXIL" : "SPIR-V/MSL")}");
        return new Shader(path, device, batch, gpuShader, pipeline, (int)numUniformBuffers, shaderParams);
    }

    public void Dispose()
    {
        if (Pipeline != IntPtr.Zero) { SDL.ReleaseGPUGraphicsPipeline(device, Pipeline); Pipeline = IntPtr.Zero; }
        if (opaquePipeline != IntPtr.Zero) { SDL.ReleaseGPUGraphicsPipeline(device, opaquePipeline); opaquePipeline = IntPtr.Zero; }
        if (gpuShader != IntPtr.Zero) { SDL.ReleaseGPUShader(device, gpuShader); gpuShader = IntPtr.Zero; }
        CurrentUniforms = null;
    }
}
