using SDL3;

namespace KoreEngine;

/// <summary>
/// Skybox : une passe plein écran qui dessine un cubemap derrière le monde.
/// Un seul triangle couvre l'écran ; pour chaque pixel, le vertex shader reconstruit la direction du regard
/// (inverse de vue-projection) et le fragment shader échantillonne le cubemap avec cette direction.
/// Aucun test de profondeur : le ciel n'écrit pas dans le tampon de profondeur, les maillages dessinés ensuite le recouvrent.
/// </summary>
public sealed unsafe class SkyboxPass
{
    const string VertexShaderHLSL = @"
        cbuffer Uniforms : register(b0, space1)
        {
            float4x4 InvViewProj;
        };

        struct VSOutput
        {
            float4 Pos : SV_Position;
            float3 Dir : TEXCOORD0;
        };

        VSOutput main(uint id : SV_VertexID)
        {
            // Un seul triangle plein écran : (-1,-1) (3,-1) (-1,3)
            float2 ndc = float2((id << 1) & 2, id & 2) * 2.0f - 1.0f;

            // Direction du regard : du plan proche au plan lointain, en espace monde
            float4 nearP = mul(InvViewProj, float4(ndc, 0.0f, 1.0f));
            float4 farP  = mul(InvViewProj, float4(ndc, 1.0f, 1.0f));

            VSOutput output;
            output.Pos = float4(ndc, 0.0f, 1.0f);
            output.Dir = farP.xyz / farP.w - nearP.xyz / nearP.w;
            return output;
        }";

    const string FragmentShaderHLSL = @"
        TextureCube Sky : register(t0, space2);
        SamplerState Samp : register(s0, space2);

        cbuffer Uniforms : register(b0, space3)
        {
            float4 Tint;
            float4 Params;   // x = rotation autour de Y, en radians
        };

        struct PSInput
        {
            float4 Pos : SV_Position;
            float3 Dir : TEXCOORD0;
        };

        float4 main(PSInput input) : SV_Target
        {
            float c = cos(Params.x);
            float s = sin(Params.x);
            float3 d = float3(c * input.Dir.x - s * input.Dir.z, input.Dir.y, s * input.Dir.x + c * input.Dir.z);
            return float4(Sky.Sample(Samp, normalize(d)).rgb * Tint.rgb, 1.0f);
        }";

    readonly GpuContext ctx;
    IntPtr pipeline;

    // Cubemap courant : rechargé uniquement quand les 6 chemins changent
    GpuTexture? cubemap;
    string cubemapKey = "";

    public SkyboxPass(GpuContext ctx)
    {
        this.ctx = ctx;
        CreatePipeline();
    }

    void CreatePipeline()
    {
        IntPtr vs = GpuShaderCompiler.FromHLSLNative(ctx.Device, VertexShaderHLSL, "main", ShaderCross.ShaderStage.Vertex).Shader;
        IntPtr fs = GpuShaderCompiler.FromHLSLNative(ctx.Device, FragmentShaderHLSL, "main", ShaderCross.ShaderStage.Fragment).Shader;

        var colorTarget = new SDL.GPUColorTargetDescription { Format = ctx.SwapchainFormat }; // opaque : pas de mélange

        var info = new SDL.GPUGraphicsPipelineCreateInfo
        {
            VertexShader = vs,
            FragmentShader = fs,
            PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
            // Pas de tampon de sommets : le triangle est généré par SV_VertexID
            RasterizerState = new SDL.GPURasterizerState
            {
                FillMode = SDL.GPUFillMode.Fill,
                CullMode = SDL.GPUCullMode.None,
                FrontFace = SDL.GPUFrontFace.Clockwise
            },
            TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo
            {
                ColorTargetDescriptions = (IntPtr)(&colorTarget),
                NumColorTargets = 1,
                HasDepthStencilTarget = false
            }
        };

        pipeline = SDL.CreateGPUGraphicsPipeline(ctx.Device, in info);

        SDL.ReleaseGPUShader(ctx.Device, vs);
        SDL.ReleaseGPUShader(ctx.Device, fs);

        if (pipeline == IntPtr.Zero)
            throw new Exception($"Pipeline skybox impossible à créer : {SDL.GetError()}");
    }

    /// <summary>Cubemap des 6 faces de l'environnement, ou null si le chargement a échoué (l'erreur est loguée une seule fois).</summary>
    GpuTexture? GetCubemap(string[] faces)
    {
        string key = string.Join("|", faces);
        if (key == cubemapKey) return cubemap;

        cubemap?.Dispose();
        cubemap = null;
        cubemapKey = key;   // mémorisé même en cas d'échec : pas de nouvelle tentative (ni de log) à chaque image

        try
        {
            var resolved = new string[faces.Length];
            for (int i = 0; i < faces.Length; i++)
                resolved[i] = TextureCache.Resolve(faces[i]);

            cubemap = GpuTexture.CreateCubemap(ctx, resolved);
        }
        catch (Exception ex)
        {
            Logger.Error($"[Skybox] Chargement impossible : {ex.Message}");
        }

        return cubemap;
    }

    /// <summary>Dessine le ciel sur la cible couleur donnée, par-dessus ce qui s'y trouve.</summary>
    public void Draw(IntPtr colorTarget, Matrix4x4 viewProjection, SceneEnvironment environment)
    {
        var texture = GetCubemap(environment.SkyboxFaces);
        if (texture == null) return;

        if (!Matrix4x4.Invert(viewProjection, out var inverse)) return;

        var cmd = ctx.CommandBuffer;
        var color = new SDL.GPUColorTargetInfo
        {
            Texture = colorTarget,
            LoadOp = SDL.GPULoadOp.Load,
            StoreOp = SDL.GPUStoreOp.Store
        };

        var pass = SDL.BeginGPURenderPass(cmd, [color], 1, IntPtr.Zero);
        SDL.BindGPUGraphicsPipeline(pass, pipeline);

        // Convention vecteur-ligne de System.Numerics, lue par mul(M, v) côté HLSL : même envoi que pour les maillages
        SDL.PushGPUVertexUniformData(cmd, 0, (IntPtr)(&inverse), (uint)sizeof(Matrix4x4));

        float* fragmentUniforms = stackalloc float[8];
        fragmentUniforms[0] = environment.SkyboxTint.R / 255f;
        fragmentUniforms[1] = environment.SkyboxTint.G / 255f;
        fragmentUniforms[2] = environment.SkyboxTint.B / 255f;
        fragmentUniforms[3] = 1f;
        fragmentUniforms[4] = environment.SkyboxRotation * Math3D.Deg2Rad;
        fragmentUniforms[5] = 0f;
        fragmentUniforms[6] = 0f;
        fragmentUniforms[7] = 0f;
        SDL.PushGPUFragmentUniformData(cmd, 0, (IntPtr)fragmentUniforms, 8 * sizeof(float));

        SDL.BindGPUFragmentSamplers(pass, 0,
            [new SDL.GPUTextureSamplerBinding { Texture = texture.Handle, Sampler = texture.Sampler }], 1);
        SDL.DrawGPUPrimitives(pass, 3, 1, 0, 0);

        SDL.EndGPURenderPass(pass);
    }
}
