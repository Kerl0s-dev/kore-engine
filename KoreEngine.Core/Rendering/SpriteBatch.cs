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
        public float WX, WY;     // position monde (mètres) : seulement pour les sprites éclairés, 0 sinon
    }

    struct Run
    {
        public IntPtr Texture;
        public IntPtr Pipeline;      // Zero = pipeline par défaut
        public float[]? Uniforms;    // uniforms du fragment shader (null = aucun)
        public float[]? Lights;      // éclairage (SpriteLighting.Pack) des sprites éclairés, null = non éclairé
        public int FirstQuad;
        public int QuadCount;
    }

    const int VertexSize = 40;

    /// <summary>Capacité d'un batch (4 sommets par quad, indices 16 bits : 8192 * 4 = 32768 sommets).</summary>
    public const int MaxQuads = 8192;

    const string VertexShaderHLSL = @"
        cbuffer Uniforms : register(b0, space1)
        {
            float4 ScaleTranslate; // xy = échelle, zw = translation (pixels -> NDC)
        };

        struct VSInput
        {
            float2 Pos   : TEXCOORD0;
            float2 UV    : TEXCOORD1;
            float4 Col   : TEXCOORD2;
            float2 World : TEXCOORD3;
        };

        // L'ordre des sorties compte : les fragment shaders les reçoivent par emplacement (Col, UV, puis World pour les sprites éclairés)
        struct VSOutput
        {
            float4 Pos   : SV_Position;
            float4 Col   : COLOR0;
            float2 UV    : TEXCOORD0;
            float2 World : TEXCOORD1;
        };

        VSOutput main(VSInput input)
        {
            VSOutput output;
            output.Pos = float4(input.Pos * ScaleTranslate.xy + ScaleTranslate.zw, 0.0f, 1.0f);
            output.UV = input.UV;
            output.Col = input.Col;
            output.World = input.World;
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

    // Même chose, multipliée par l'éclairage de la scène à la position monde du pixel (voir SpriteLighting)
    const string FragmentShaderLitHLSL = @"
        Texture2D Tex : register(t0, space2);
        SamplerState Samp : register(s0, space2);
        " + SpriteLighting.Hlsl + @"

        struct PSInput
        {
            float4 Pos   : SV_Position;
            float4 Col   : COLOR0;
            float2 UV    : TEXCOORD0;
            float2 World : TEXCOORD1;
        };

        float4 main(PSInput input) : SV_Target0
        {
            float4 color = input.Col * Tex.Sample(Samp, input.UV);
            color.rgb *= SpriteLight(input.World);
            return color;
        }";

    readonly GpuContext ctx;
    readonly Vertex[] vertices = new Vertex[MaxQuads * 4];
    Run[] runs = new Run[256];
    int runCount;
    int quadCount;

    IntPtr pipeline, vertexBuffer, indexBuffer, transferBuffer;
    IntPtr litPipeline;   // pipeline par défaut des sprites éclairés (Zero si sa compilation a échoué : ils restent non éclairés)
    IntPtr vertexShader; // gardé vivant : les pipelines des shaders utilisateur le réutilisent

    // État courant (shader utilisateur) appliqué aux prochains quads
    IntPtr currentPipeline;
    float[]? currentUniforms;
    float[]? currentLights;
    readonly GpuTexture white;

    // Pipelines éclairés connus (par défaut + shaders utilisateur) -> nombre d'uniform buffers de leur fragment shader.
    // L'éclairage est toujours le buffer 0 ; les paramètres du shader, quand il en a, sont le buffer 1.
    readonly Dictionary<IntPtr, int> litPipelines = new();

    public bool HasQuads => quadCount > 0;
    public bool IsFull => quadCount >= MaxQuads;

    /// <summary>Pipeline des sprites éclairés sans shader utilisateur (Zero = indisponible).</summary>
    public IntPtr LitPipeline => litPipeline;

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

        CreateLitPipeline();
    }

    /// <summary>L'éclairage des sprites est un plus : s'il ne se compile pas, les sprites restent simplement non éclairés.</summary>
    void CreateLitPipeline()
    {
        try
        {
            var (fs, _, uniformBuffers) = GpuShaderCompiler.FromHLSLNative(ctx.Device, FragmentShaderLitHLSL, "main", ShaderCross.ShaderStage.Fragment);
            litPipeline = CreatePipeline(fs, blend: true);
            SDL.ReleaseGPUShader(ctx.Device, fs);

            if (litPipeline == IntPtr.Zero)
                throw new Exception(SDL.GetError());

            litPipelines[litPipeline] = (int)uniformBuffers;
        }
        catch (Exception ex)
        {
            litPipeline = IntPtr.Zero;
            Logger.Error($"[Sprites] Éclairage indisponible, les sprites restent non éclairés : {ex.Message}");
        }
    }

    /// <summary>Déclare un pipeline de shader utilisateur comme éclairé (lumières = buffer 0, paramètres = buffer 1).</summary>
    public void RegisterLit(IntPtr pipeline, int uniformBuffers) => litPipelines[pipeline] = uniformBuffers;

    public void UnregisterLit(IntPtr pipeline) => litPipelines.Remove(pipeline);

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
            new() { Location = 3, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float2, Offset = 32 },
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
    public void SetState(IntPtr customPipeline, float[]? uniforms, float[]? lights = null)
    {
        currentPipeline = customPipeline;
        currentUniforms = uniforms;
        currentLights = lights;
    }

    /// <summary>
    /// Ajoute un quad. Sommets dans l'ordre : haut-gauche, haut-droit, bas-gauche, bas-droit
    /// (coordonnées en pixels de la cible). Le draw sera fait avec la texture donnée.
    /// </summary>
    public void AddQuad(IntPtr texture,
        float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3,
        float u0, float v0, float u1, float v1,
        float r, float g, float b, float a) =>
        AddQuad(texture, x0, y0, x1, y1, x2, y2, x3, y3, u0, v0, u1, v1, r, g, b, a, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);

    /// <summary>Comme AddQuad, avec la position monde (mètres) de chaque coin, pour l'éclairage des sprites.</summary>
    public void AddQuad(IntPtr texture,
        float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3,
        float u0, float v0, float u1, float v1,
        float r, float g, float b, float a,
        float wx0, float wy0, float wx1, float wy1, float wx2, float wy2, float wx3, float wy3)
    {
        if (IsFull) return; // l'appelant (Renderer) flush avant d'arriver ici

        // Même texture que le quad précédent : on prolonge le run, sinon nouveau draw call.
        if (runCount > 0 && runs[runCount - 1].Texture == texture
            && runs[runCount - 1].Pipeline == currentPipeline
            && ReferenceEquals(runs[runCount - 1].Uniforms, currentUniforms)
            && ReferenceEquals(runs[runCount - 1].Lights, currentLights))
        {
            runs[runCount - 1].QuadCount++;
        }
        else
        {
            if (runCount == runs.Length) Array.Resize(ref runs, runs.Length * 2);
            runs[runCount++] = new Run { Texture = texture, Pipeline = currentPipeline, Uniforms = currentUniforms, Lights = currentLights, FirstQuad = quadCount, QuadCount = 1 };
        }

        int i = quadCount * 4;
        vertices[i + 0] = new Vertex { X = x0, Y = y0, U = u0, V = v0, R = r, G = g, B = b, A = a, WX = wx0, WY = wy0 };
        vertices[i + 1] = new Vertex { X = x1, Y = y1, U = u1, V = v0, R = r, G = g, B = b, A = a, WX = wx1, WY = wy1 };
        vertices[i + 2] = new Vertex { X = x2, Y = y2, U = u0, V = v1, R = r, G = g, B = b, A = a, WX = wx2, WY = wy2 };
        vertices[i + 3] = new Vertex { X = x3, Y = y3, U = u1, V = v1, R = r, G = g, B = b, A = a, WX = wx3, WY = wy3 };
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

            // Sprite éclairé : l'éclairage est le buffer 0, les paramètres du shader (s'il en a) passent au buffer 1.
            // Sans éclairage, les paramètres restent au buffer 0 comme avant.
            int paramSlot = 0;
            var lights = runs[i].Lights;
            if (lights != null && litPipelines.TryGetValue(wanted, out int litBuffers))
            {
                fixed (float* l = lights)
                    SDL.PushGPUFragmentUniformData(cmdBuf, 0, (IntPtr)l, (uint)(lights.Length * sizeof(float)));
                paramSlot = litBuffers >= 2 ? 1 : -1;   // -1 : le compilateur a supprimé le buffer de paramètres (inutilisé)
            }

            var uniforms = runs[i].Uniforms;
            if (paramSlot >= 0 && uniforms != null && uniforms.Length > 0)
            {
                fixed (float* u = uniforms)
                    SDL.PushGPUFragmentUniformData(cmdBuf, (uint)paramSlot, (IntPtr)u, (uint)(uniforms.Length * sizeof(float)));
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
        if (litPipeline != IntPtr.Zero) SDL.ReleaseGPUGraphicsPipeline(device, litPipeline);
        if (vertexShader != IntPtr.Zero) SDL.ReleaseGPUShader(device, vertexShader);
        if (vertexBuffer != IntPtr.Zero) SDL.ReleaseGPUBuffer(device, vertexBuffer);
        if (indexBuffer != IntPtr.Zero) SDL.ReleaseGPUBuffer(device, indexBuffer);
        if (transferBuffer != IntPtr.Zero) SDL.ReleaseGPUTransferBuffer(device, transferBuffer);
        pipeline = litPipeline = vertexShader = vertexBuffer = indexBuffer = transferBuffer = IntPtr.Zero;
        litPipelines.Clear();
        white.Dispose();
    }
}

/// <summary>
/// Éclairage des sprites : une lumière de base (soleil, ou ambiante à défaut) plus les lumières locales les plus fortes,
/// évaluées en espace monde dans le fragment shader. Un sprite n'a pas de normale : seules comptent la distance à la lumière
/// et, pour un spot, son cône. L'atténuation est celle des maillages (MeshPass), pour que les deux se ressemblent.
/// </summary>
public static class SpriteLighting
{
    public const int MaxLights = SceneLighting.MaxLocalLights;

    /// <summary>2 float4 (base, nombre de lumières) + 3 float4 par lumière.</summary>
    public const int Floats = (2 + MaxLights * 3) * 4;

    /// <summary>Déclarations HLSL de l'éclairage : buffer 0 du fragment shader + fonction SpriteLight(positionMonde) -> couleur.</summary>
    public const string Hlsl = @"
        cbuffer KoreLights : register(b0, space3)
        {
            float4 SpriteBase;         // rgb = lumière de base
            float4 SpriteCounts;       // x = nombre de lumières locales
            float4 SpriteLights[24];   // 3 float4 par lumière : [position, portée] [couleur, échelle du cône] [direction, cos extérieur]
        };

        float3 SpriteLight(float2 world)
        {
            float3 total = SpriteBase.rgb;
            int count = (int)SpriteCounts.x;

            for (int k = 0; k < count; k++)
            {
                float4 a = SpriteLights[k * 3];
                float4 b = SpriteLights[k * 3 + 1];
                float4 c = SpriteLights[k * 3 + 2];

                // Le sprite est dans le plan Z = 0 du monde
                float3 toLight = a.xyz - float3(world, 0.0);
                float dist = length(toLight);
                float3 l = toLight / max(dist, 0.0001);

                // Fenêtre de portée (nulle à Range) fois chute en 1/d²
                float window = saturate(1.0 - pow(dist / a.w, 4.0));
                float atten = window * window / (dist * dist + 1.0);

                // Spot : cône lissé entre l'angle extérieur et l'angle intérieur
                if (b.w > 0.0)
                {
                    float cone = saturate((dot(-l, c.xyz) - c.w) * b.w);
                    atten *= cone * cone;
                }

                total += b.rgb * atten;
            }

            return total;
        }";

    /// <summary>Données du buffer d'éclairage (voir Hlsl). Au plus MaxLights lumières locales : les plus fortes de la scène.</summary>
    public static float[] Pack(SceneLighting lighting)
    {
        var data = new float[Floats];

        // Base : le soleil (couleur * intensité), avec l'ambiante comme plancher. Un soleil d'intensité 1 laisse donc les sprites
        // inchangés ; sans soleil, seule l'ambiante (faible) éclaire ce que les lumières locales n'atteignent pas.
        var sun = lighting.Directional;
        data[0] = MathF.Max(sun.Color.X, sun.Ambient.X);
        data[1] = MathF.Max(sun.Color.Y, sun.Ambient.Y);
        data[2] = MathF.Max(sun.Color.Z, sun.Ambient.Z);

        var chosen = lighting.Locals.OrderByDescending(light => light.Strength).Take(MaxLights).ToList();
        data[4] = chosen.Count;

        for (int k = 0; k < chosen.Count; k++)
        {
            var light = chosen[k];
            int o = 8 + k * 12;
            data[o + 0] = light.Position.X; data[o + 1] = light.Position.Y; data[o + 2] = light.Position.Z; data[o + 3] = light.Range;
            data[o + 4] = light.Color.X; data[o + 5] = light.Color.Y; data[o + 6] = light.Color.Z; data[o + 7] = light.SpotScale;
            data[o + 8] = light.Direction.X; data[o + 9] = light.Direction.Y; data[o + 10] = light.Direction.Z; data[o + 11] = light.CosOuter;
        }

        return data;
    }
}
