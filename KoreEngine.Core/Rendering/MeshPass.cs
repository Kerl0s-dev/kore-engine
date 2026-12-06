using SDL3;
using static SDL3.SDL;

namespace KoreEngine;

/// <summary>Buffer de profondeur d'une cible (écran ou RenderTexture), créé à la demande à la taille de la cible.</summary>
public sealed class TargetDepth
{
    public GpuTexture? Texture;

    /// <summary>Faux dès que la cible a été effacée : la prochaine passe 3D effacera aussi la profondeur.</summary>
    public bool Cleared;

    public GpuTexture Ensure(GpuContext ctx, int width, int height)
    {
        if (Texture == null)
        {
            Texture = GpuTexture.CreateDepth(ctx, width, height);
            Cleared = false;
        }
        else if (Texture.Width != width || Texture.Height != height)
        {
            Texture.Resize(width, height);
            Cleared = false;
        }
        return Texture;
    }
}

/// <summary>Lumière directionnelle envoyée au shader : direction VERS la lumière, couleur * intensité, ambiante.</summary>
public struct LightData
{
    public Vector3 ToLight;
    public Vector3 Color;
    public Vector3 Ambient;

    public static LightData Default => new()
    {
        ToLight = new Vector3(-0.35f, 0.8f, -0.5f).Normalize(),
        Color = new Vector3(1f, 1f, 1f),
        Ambient = new Vector3(0.25f, 0.25f, 0.28f)
    };
}

/// <summary>
/// Rendu de maillages 3D : pipeline avec test de profondeur, et file de dessin envoyée en une seule passe de rendu.
/// Éclairage : lumière directionnelle (Lambert) + ambiante, texture * couleur.
/// </summary>
public sealed unsafe class MeshPass : IDisposable
{
    struct Draw
    {
        public Mesh Mesh;
        public Matrix4x4 Model;
        public Matrix4x4 ViewProjection;
        public float R, G, B, A;
        public IntPtr Texture;
        public LightData Light;
    }

    const string VertexShaderHLSL = @"
        cbuffer Uniforms : register(b0, space1)
        {
            float4x4 MVP;
            float4x4 Model;
            float4x4 NormalMatrix;
        };

        struct VSInput
        {
            float3 Pos    : TEXCOORD0;
            float3 Normal : TEXCOORD1;
            float2 UV     : TEXCOORD2;
        };

        struct VSOutput
        {
            float4 Pos    : SV_Position;
            float3 Normal : TEXCOORD0;
            float2 UV     : TEXCOORD1;
        };

        VSOutput main(VSInput input)
        {
            VSOutput output;
            output.Pos = mul(MVP, float4(input.Pos, 1.0f));
            output.Normal = mul((float3x3)NormalMatrix, input.Normal);
            output.UV = input.UV;
            return output;
        }";

    const string FragmentShaderHLSL = @"
        Texture2D Tex : register(t0, space2);
        SamplerState Samp : register(s0, space2);

        cbuffer Uniforms : register(b0, space3)
        {
            float4 BaseColor;
            float4 ToLight;     // xyz = direction vers la lumière
            float4 LightColor;  // rgb = couleur * intensité
            float4 Ambient;
        };

        struct PSInput
        {
            float4 Pos    : SV_Position;
            float3 Normal : TEXCOORD0;
            float2 UV     : TEXCOORD1;
        };

        float4 main(PSInput input) : SV_Target0
        {
            float3 n = normalize(input.Normal);
            float ndl = saturate(dot(n, ToLight.xyz));
            float4 albedo = Tex.Sample(Samp, input.UV) * BaseColor;
            float3 lit = albedo.rgb * (Ambient.rgb + LightColor.rgb * ndl);
            return float4(lit, albedo.a);
        }";

    readonly GpuContext ctx;
    readonly List<Draw> draws = new();
    IntPtr pipeline;

    public bool HasDraws => draws.Count > 0;

    public MeshPass(GpuContext ctx)
    {
        this.ctx = ctx;
        CreatePipeline();
    }

    void CreatePipeline()
    {
        IntPtr vs = GpuShaderCompiler.FromHLSLNative(ctx.Device, VertexShaderHLSL, "main", ShaderCross.ShaderStage.Vertex).Shader;
        IntPtr fs = GpuShaderCompiler.FromHLSLNative(ctx.Device, FragmentShaderHLSL, "main", ShaderCross.ShaderStage.Fragment).Shader;

        var colorTarget = new SDL.GPUColorTargetDescription { Format = ctx.SwapchainFormat }; // opaque : pas de mélange

        var vertexBufferDesc = new SDL.GPUVertexBufferDescription
        {
            Slot = 0,
            Pitch = (uint)sizeof(Vertex3D),
            InputRate = SDL.GPUVertexInputRate.Vertex
        };

        SDL.GPUVertexAttribute[] attributes =
        [
            new() { Location = 0, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float3, Offset = 0  }, // position
            new() { Location = 1, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float3, Offset = 12 }, // normale
            new() { Location = 2, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float2, Offset = 24 }, // uv
        ];

        fixed (SDL.GPUVertexAttribute* pAttrs = attributes)
        {
            var info = new SDL.GPUGraphicsPipelineCreateInfo
            {
                VertexShader = vs,
                FragmentShader = fs,
                PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
                VertexInputState = new SDL.GPUVertexInputState
                {
                    VertexBufferDescriptions = (IntPtr)(&vertexBufferDesc),
                    NumVertexBuffers = 1,
                    VertexAttributes = (IntPtr)pAttrs,
                    NumVertexAttributes = (uint)attributes.Length
                },
                RasterizerState = new SDL.GPURasterizerState
                {
                    FillMode = SDL.GPUFillMode.Fill,
                    // Pas de culling pour l'instant : l'ordre des triangles est orienté (voir Meshes.Orient),
                    // on activera CullMode.Back une fois le sens de rotation vérifié à l'écran.
                    CullMode = SDL.GPUCullMode.None,
                    FrontFace = SDL.GPUFrontFace.Clockwise
                },
                DepthStencilState = new SDL.GPUDepthStencilState
                {
                    EnableDepthTest = true,
                    EnableDepthWrite = true,
                    CompareOp = SDL.GPUCompareOp.LessOrEqual
                },
                TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo
                {
                    ColorTargetDescriptions = (IntPtr)(&colorTarget),
                    NumColorTargets = 1,
                    DepthStencilFormat = SDL.GPUTextureFormat.D32Float,
                    HasDepthStencilTarget = true
                }
            };

            pipeline = SDL.CreateGPUGraphicsPipeline(ctx.Device, in info);
        }

        SDL.ReleaseGPUShader(ctx.Device, vs);
        SDL.ReleaseGPUShader(ctx.Device, fs);

        if (pipeline == IntPtr.Zero)
            throw new Exception($"Pipeline 3D impossible à créer : {SDL.GetError()}");
    }

    public void Add(Mesh mesh, Matrix4x4 model, Matrix4x4 viewProjection, float r, float g, float b, float a,
        IntPtr texture, LightData light)
    {
        draws.Add(new Draw
        {
            Mesh = mesh,
            Model = model,
            ViewProjection = viewProjection,
            R = r,
            G = g,
            B = b,
            A = a,
            Texture = texture,
            Light = light
        });
    }

    public void Discard() => draws.Clear();

    /// <summary>Dessine toute la file dans une passe : couleur conservée (Load), profondeur effacée si "clearDepth".</summary>
    public void Flush(IntPtr colorTarget, GpuTexture depth, bool clearDepth)
    {
        if (draws.Count == 0) return;

        var cmd = ctx.CommandBuffer;

        var color = new SDL.GPUColorTargetInfo
        {
            Texture = colorTarget,
            LoadOp = SDL.GPULoadOp.Load,
            StoreOp = SDL.GPUStoreOp.Store
        };
        var depthInfo = new SDL.GPUDepthStencilTargetInfo
        {
            Texture = depth.Handle,
            ClearDepth = 1f,
            LoadOp = clearDepth ? SDL.GPULoadOp.Clear : SDL.GPULoadOp.Load,
            StoreOp = SDL.GPUStoreOp.Store,
            StencilLoadOp = SDL.GPULoadOp.DontCare,
            StencilStoreOp = SDL.GPUStoreOp.DontCare
        };

        var pass = SDL.BeginGPURenderPass(cmd, [color], 1, in depthInfo);
        SDL.BindGPUGraphicsPipeline(pass, pipeline);

        Matrix4x4* vertexUniforms = stackalloc Matrix4x4[3];
        float* fragmentUniforms = stackalloc float[16];

        foreach (var d in draws)
        {
            var tex = GpuTexture.FromHandle(d.Texture);
            if (tex == null) continue;

            // Normales : inverse transposée du modèle (convention vecteur-ligne de System.Numerics)
            var normalMatrix = Matrix4x4.Invert(d.Model, out var inverse) ? Matrix4x4.Transpose(inverse) : Matrix4x4.Identity;

            vertexUniforms[0] = d.Model * d.ViewProjection;
            vertexUniforms[1] = d.Model;
            vertexUniforms[2] = normalMatrix;
            SDL.PushGPUVertexUniformData(cmd, 0, (IntPtr)vertexUniforms, (uint)(3 * sizeof(Matrix4x4)));

            fragmentUniforms[0] = d.R; fragmentUniforms[1] = d.G; fragmentUniforms[2] = d.B; fragmentUniforms[3] = d.A;
            fragmentUniforms[4] = d.Light.ToLight.X; fragmentUniforms[5] = d.Light.ToLight.Y; fragmentUniforms[6] = d.Light.ToLight.Z; fragmentUniforms[7] = 0f;
            fragmentUniforms[8] = d.Light.Color.X; fragmentUniforms[9] = d.Light.Color.Y; fragmentUniforms[10] = d.Light.Color.Z; fragmentUniforms[11] = 0f;
            fragmentUniforms[12] = d.Light.Ambient.X; fragmentUniforms[13] = d.Light.Ambient.Y; fragmentUniforms[14] = d.Light.Ambient.Z; fragmentUniforms[15] = 0f;
            SDL.PushGPUFragmentUniformData(cmd, 0, (IntPtr)fragmentUniforms, 64);

            SDL.BindGPUFragmentSamplers(pass, 0,
                [new SDL.GPUTextureSamplerBinding { Texture = tex.Handle, Sampler = tex.Sampler }], 1);
            SDL.BindGPUVertexBuffers(pass, 0, [new SDL.GPUBufferBinding { Buffer = d.Mesh.VertexBuffer, Offset = 0 }], 1);
            SDL.BindGPUIndexBuffer(pass, new SDL.GPUBufferBinding { Buffer = d.Mesh.IndexBuffer, Offset = 0 },
                SDL.GPUIndexElementSize.IndexElementSize16Bit);
            SDL.DrawGPUIndexedPrimitives(pass, (uint)d.Mesh.IndexCount, 1, 0, 0, 0);
        }

        SDL.EndGPURenderPass(pass);
        draws.Clear();
    }

    public void Dispose()
    {
        if (pipeline != IntPtr.Zero) SDL.ReleaseGPUGraphicsPipeline(ctx.Device, pipeline);
        pipeline = IntPtr.Zero;
    }
}