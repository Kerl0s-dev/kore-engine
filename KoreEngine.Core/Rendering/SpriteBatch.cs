using System.Runtime.InteropServices;
using SDL3;

namespace KoreEngine;

/// <summary>
/// Batcher de quads 2D sur SDL_GPU : sprites, rectangles, lignes, texte, UI.
/// Les quads sont accumulés côté CPU (en coordonnées pixels de la cible), puis envoyés en un seul
/// upload et une seule passe de rendu par Flush. Les changements de texture ne coupent pas le batch :
/// ils créent simplement un nouveau "run" (un draw call) dans la même passe, l'ordre de dessin est conservé.
/// </summary>
public sealed unsafe class SpriteBatch : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Vertex
    {
        public float X, Y;       // pixels de la cible
        public float U, V;
        public float R, G, B, A; // 0..1, multiplié à la texture
    }

    struct Run
    {
        public IntPtr Texture;
        public IntPtr Pipeline;      // Zero = pipeline par défaut
        public float[]? Uniforms;    // uniforms du fragment shader (null = aucun)
        public int FirstQuad;
        public int QuadCount;
    }

    const int VertexSize = 32;

    /// <summary>Capacité d'un batch (4 sommets par quad, indices 16 bits : 8192 * 4 = 32768 sommets).</summary>
    public const int MaxQuads = 8192;

    const string VertexShaderHLSL = @"
        cbuffer Uniforms : register(b0, space1)
        {
            float4 ScaleTranslate; // xy = échelle, zw = translation (pixels -> NDC)
        };

        struct VSInput
        {
            float2 Pos : TEXCOORD0;
            float2 UV  : TEXCOORD1;
            float4 Col : TEXCOORD2;
        };

        struct VSOutput
        {
            float4 Pos : SV_Position;
            float4 Col : COLOR0;
            float2 UV  : TEXCOORD0;
        };

        VSOutput main(VSInput input)
        {
            VSOutput output;
            output.Pos = float4(input.Pos * ScaleTranslate.xy + ScaleTranslate.zw, 0.0f, 1.0f);
            output.UV = input.UV;
            output.Col = input.Col;
            return output;
        }";

    const string FragmentShaderHLSL = @"
        Texture2D Tex : register(t0, space2);
        SamplerState Samp : register(s0, space2);

        struct PSInput
        {
            float4 Pos : SV_Position;
            float4 Col : COLOR0;
            float2 UV  : TEXCOORD0;
        };

        float4 main(PSInput input) : SV_Target0
        {
            return input.Col * Tex.Sample(Samp, input.UV);
        }";

    readonly GpuContext ctx;
    readonly Vertex[] vertices = new Vertex[MaxQuads * 4];
    Run[] runs = new Run[256];
    int runCount;
    int quadCount;

    IntPtr pipeline, vertexBuffer, indexBuffer, transferBuffer;
    IntPtr vertexShader; // gardé vivant : les pipelines des shaders utilisateur le réutilisent

    // État courant (shader utilisateur) appliqué aux prochains quads
    IntPtr currentPipeline;
    float[]? currentUniforms;
    readonly GpuTexture white;

    public bool HasQuads => quadCount > 0;
    public bool IsFull => quadCount >= MaxQuads;

    /// <summary>Texture blanche 1x1 : rectangles et lignes sont des quads texturés avec celle-ci.</summary>
    public IntPtr WhiteTexture => white.Handle;

    public SpriteBatch(GpuContext ctx)
    {
        this.ctx = ctx;
        white = GpuTexture.FromRgba(ctx, [255, 255, 255, 255], 1, 1, pixelArt: true);

        CreateDefaultPipeline();
        CreateBuffers();
    }

    void CreateDefaultPipeline()
    {
        vertexShader = GpuShaderCompiler.FromHLSLNative(ctx.Device, VertexShaderHLSL, "main", ShaderCross.ShaderStage.Vertex).Shader;
        IntPtr fs = GpuShaderCompiler.FromHLSLNative(ctx.Device, FragmentShaderHLSL, "main", ShaderCross.ShaderStage.Fragment).Shader;

        pipeline = CreatePipeline(fs, blend: true);
        SDL.ReleaseGPUShader(ctx.Device, fs);

        if (pipeline == IntPtr.Zero)
            throw new Exception($"Pipeline SpriteBatch impossible à créer : {SDL.GetError()}");
    }

    /// <summary>
    /// Pipeline = vertex shader du batch + un fragment shader (par défaut ou utilisateur).
    /// blend = false pour le post-processing : le shader écrit directement chaque pixel de la cible.
    /// </summary>
    public IntPtr CreatePipeline(IntPtr fragmentShader, bool blend)
    {
        var colorTarget = new SDL.GPUColorTargetDescription
        {
            Format = ctx.SwapchainFormat, // les render targets utilisent le même format que la swapchain
            BlendState = new SDL.GPUColorTargetBlendState
            {
                EnableBlend = blend,
                SrcColorBlendFactor = SDL.GPUBlendFactor.SrcAlpha,
                DstColorBlendFactor = SDL.GPUBlendFactor.OneMinusSrcAlpha,
                ColorBlendOp = SDL.GPUBlendOp.Add,
                SrcAlphaBlendFactor = SDL.GPUBlendFactor.One,
                DstAlphaBlendFactor = SDL.GPUBlendFactor.OneMinusSrcAlpha,
                AlphaBlendOp = SDL.GPUBlendOp.Add
            }
        };

        var vertexBufferDesc = new SDL.GPUVertexBufferDescription
        {
            Slot = 0,
            Pitch = VertexSize,
            InputRate = SDL.GPUVertexInputRate.Vertex
        };

        SDL.GPUVertexAttribute[] attributes =
        [
            new() { Location = 0, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float2, Offset = 0  },
            new() { Location = 1, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float2, Offset = 8  },
            new() { Location = 2, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float4, Offset = 16 },
        ];

        fixed (SDL.GPUVertexAttribute* pAttrs = attributes)
        {
            var info = new SDL.GPUGraphicsPipelineCreateInfo
            {
                VertexShader = vertexShader,
                FragmentShader = fragmentShader,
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
                    CullMode = SDL.GPUCullMode.None,
                    FrontFace = SDL.GPUFrontFace.CounterClockwise
                },
                TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo
                {
                    ColorTargetDescriptions = (IntPtr)(&colorTarget),
                    NumColorTargets = 1
                }
            };

            return SDL.CreateGPUGraphicsPipeline(ctx.Device, in info);
        }
    }

    void CreateBuffers()
    {
        var device = ctx.Device;
        uint vertexBytes = (uint)(MaxQuads * 4 * VertexSize);
        uint indexBytes = (uint)(MaxQuads * 6 * sizeof(ushort));

        vertexBuffer = SDL.CreateGPUBuffer(device, new SDL.GPUBufferCreateInfo
        {
            Usage = SDL.GPUBufferUsageFlags.Vertex,
            Size = vertexBytes
        });

        indexBuffer = SDL.CreateGPUBuffer(device, new SDL.GPUBufferCreateInfo
        {
            Usage = SDL.GPUBufferUsageFlags.Index,
            Size = indexBytes
        });

        transferBuffer = SDL.CreateGPUTransferBuffer(device, new SDL.GPUTransferBufferCreateInfo
        {
            Usage = SDL.GPUTransferBufferUsage.Upload,
            Size = vertexBytes
        });

        // Les indices sont toujours les mêmes (0,1,2 / 2,1,3 par quad) : un seul upload à la création.
        var indexTransfer = SDL.CreateGPUTransferBuffer(device, new SDL.GPUTransferBufferCreateInfo
        {
            Usage = SDL.GPUTransferBufferUsage.Upload,
            Size = indexBytes
        });

        IntPtr mapped = SDL.MapGPUTransferBuffer(device, indexTransfer, cycle: false);
        ushort* idx = (ushort*)mapped;
        for (int q = 0; q < MaxQuads; q++)
        {
            ushort v = (ushort)(q * 4);
            idx[q * 6 + 0] = v;
            idx[q * 6 + 1] = (ushort)(v + 1);
            idx[q * 6 + 2] = (ushort)(v + 2);
            idx[q * 6 + 3] = (ushort)(v + 2);
            idx[q * 6 + 4] = (ushort)(v + 1);
            idx[q * 6 + 5] = (ushort)(v + 3);
        }
        SDL.UnmapGPUTransferBuffer(device, indexTransfer);

        var cmd = SDL.AcquireGPUCommandBuffer(device);
        var copy = SDL.BeginGPUCopyPass(cmd);
        SDL.UploadToGPUBuffer(copy,
            new SDL.GPUTransferBufferLocation { TransferBuffer = indexTransfer, Offset = 0 },
            new SDL.GPUBufferRegion { Buffer = indexBuffer, Offset = 0, Size = indexBytes },
            cycle: false);
        SDL.EndGPUCopyPass(copy);
        SDL.SubmitGPUCommandBuffer(cmd);
        SDL.ReleaseGPUTransferBuffer(device, indexTransfer);
    }

    /// <summary>
    /// Shader utilisateur appliqué aux quads suivants (pipeline Zero = shader par défaut).
    /// Les uniforms sont capturés par référence : Shader.SetUniforms fournit un nouveau tableau quand les valeurs changent,
    /// ce qui coupe le run et évite tout flush forcé entre deux sprites aux paramètres différents.
    /// </summary>
    public void SetState(IntPtr customPipeline, float[]? uniforms)
    {
        currentPipeline = customPipeline;
        currentUniforms = uniforms;
    }

    /// <summary>
    /// Ajoute un quad. Sommets dans l'ordre : haut-gauche, haut-droit, bas-gauche, bas-droit
    /// (coordonnées en pixels de la cible). Le draw sera fait avec la texture donnée.
    /// </summary>
    public void AddQuad(IntPtr texture,
        float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3,
        float u0, float v0, float u1, float v1,
        float r, float g, float b, float a)
    {
        if (IsFull) return; // l'appelant (Renderer) flush avant d'arriver ici

        // Même texture que le quad précédent : on prolonge le run, sinon nouveau draw call.
        if (runCount > 0 && runs[runCount - 1].Texture == texture
            && runs[runCount - 1].Pipeline == currentPipeline
            && ReferenceEquals(runs[runCount - 1].Uniforms, currentUniforms))
        {
            runs[runCount - 1].QuadCount++;
        }
        else
        {
            if (runCount == runs.Length) Array.Resize(ref runs, runs.Length * 2);
            runs[runCount++] = new Run { Texture = texture, Pipeline = currentPipeline, Uniforms = currentUniforms, FirstQuad = quadCount, QuadCount = 1 };
        }

        int i = quadCount * 4;
        vertices[i + 0] = new Vertex { X = x0, Y = y0, U = u0, V = v0, R = r, G = g, B = b, A = a };
        vertices[i + 1] = new Vertex { X = x1, Y = y1, U = u1, V = v0, R = r, G = g, B = b, A = a };
        vertices[i + 2] = new Vertex { X = x2, Y = y2, U = u0, V = v1, R = r, G = g, B = b, A = a };
        vertices[i + 3] = new Vertex { X = x3, Y = y3, U = u1, V = v1, R = r, G = g, B = b, A = a };
        quadCount++;
    }

    /// <summary>Jette les quads en attente (frame sans swapchain, par exemple fenêtre minimisée).</summary>
    public void Discard()
    {
        quadCount = 0;
        runCount = 0;
    }

    /// <summary>
    /// Envoie les quads vers la cible : un upload, une passe de rendu (LoadOp.Load : on conserve
    /// ce qui a déjà été dessiné), un draw call par run. "scale" est l'échelle logique -> pixels.
    /// </summary>
    public void Flush(IntPtr targetTexture, int targetWidth, int targetHeight, float scale)
    {
        if (quadCount == 0) return;

        var device = ctx.Device;
        var cmdBuf = ctx.CommandBuffer;
        uint vertexBytes = (uint)(quadCount * 4 * VertexSize);

        IntPtr mapped = SDL.MapGPUTransferBuffer(device, transferBuffer, cycle: true);
        fixed (Vertex* src = vertices)
            Buffer.MemoryCopy(src, (void*)mapped, vertexBytes, vertexBytes);
        SDL.UnmapGPUTransferBuffer(device, transferBuffer);

        var copy = SDL.BeginGPUCopyPass(cmdBuf);
        SDL.UploadToGPUBuffer(copy,
            new SDL.GPUTransferBufferLocation { TransferBuffer = transferBuffer, Offset = 0 },
            new SDL.GPUBufferRegion { Buffer = vertexBuffer, Offset = 0, Size = vertexBytes },
            cycle: true);
        SDL.EndGPUCopyPass(copy);

        var target = new SDL.GPUColorTargetInfo
        {
            Texture = targetTexture,
            LoadOp = SDL.GPULoadOp.Load,
            StoreOp = SDL.GPUStoreOp.Store
        };
        var pass = SDL.BeginGPURenderPass(cmdBuf, [target], 1, IntPtr.Zero);

        IntPtr bound = IntPtr.Zero;
        SDL.BindGPUVertexBuffers(pass, 0, [new SDL.GPUBufferBinding { Buffer = vertexBuffer, Offset = 0 }], 1);
        SDL.BindGPUIndexBuffer(pass, new SDL.GPUBufferBinding { Buffer = indexBuffer, Offset = 0 },
            SDL.GPUIndexElementSize.IndexElementSize16Bit);

        // pixels -> NDC : x' = x * 2s/W - 1 ; y' = 1 - y * 2s/H
        float* scaleTranslate = stackalloc float[4]
        {
            2f * scale / targetWidth, -2f * scale / targetHeight,
            -1f, 1f
        };
        IntPtr pushedFor = IntPtr.Zero;

        for (int i = 0; i < runCount; i++)
        {
            var tex = GpuTexture.FromHandle(runs[i].Texture);
            if (tex == null) continue; // texture détruite entre-temps : on saute ce run

            IntPtr wanted = runs[i].Pipeline != IntPtr.Zero ? runs[i].Pipeline : pipeline;
            if (wanted != bound)
            {
                SDL.BindGPUGraphicsPipeline(pass, wanted);
                bound = wanted;
            }

            // Les uniforms vertex (slot 0) sont propres au pipeline lié : on les repousse à chaque changement
            if (pushedFor != wanted)
            {
                SDL.PushGPUVertexUniformData(cmdBuf, 0, (IntPtr)scaleTranslate, 16);
                pushedFor = wanted;
            }

            var uniforms = runs[i].Uniforms;
            if (uniforms != null && uniforms.Length > 0)
            {
                fixed (float* u = uniforms)
                    SDL.PushGPUFragmentUniformData(cmdBuf, 0, (IntPtr)u, (uint)(uniforms.Length * sizeof(float)));
            }

            SDL.BindGPUFragmentSamplers(pass, 0,
                [new SDL.GPUTextureSamplerBinding { Texture = tex.Handle, Sampler = tex.Sampler }], 1);
            SDL.DrawGPUIndexedPrimitives(pass, (uint)(runs[i].QuadCount * 6), 1,
                (uint)(runs[i].FirstQuad * 6), 0, 0);
        }

        SDL.EndGPURenderPass(pass);

        Discard();
    }

    public void Dispose()
    {
        var device = ctx.Device;
        if (pipeline != IntPtr.Zero) SDL.ReleaseGPUGraphicsPipeline(device, pipeline);
        if (vertexShader != IntPtr.Zero) SDL.ReleaseGPUShader(device, vertexShader);
        if (vertexBuffer != IntPtr.Zero) SDL.ReleaseGPUBuffer(device, vertexBuffer);
        if (indexBuffer != IntPtr.Zero) SDL.ReleaseGPUBuffer(device, indexBuffer);
        if (transferBuffer != IntPtr.Zero) SDL.ReleaseGPUTransferBuffer(device, transferBuffer);
        pipeline = vertexShader = vertexBuffer = indexBuffer = transferBuffer = IntPtr.Zero;
        white.Dispose();
    }
}
