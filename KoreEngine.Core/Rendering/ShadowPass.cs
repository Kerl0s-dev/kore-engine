using SDL3;

namespace KoreEngine;

/// <summary>Résultat du rendu des ombres d'un lot de maillages : textures et paramètres à envoyer au shader principal.</summary>
public sealed class ShadowFrame
{
    public required GpuTexture DirectionalTexture;
    public required GpuTexture PointTexture;

    public bool DirectionalEnabled;
    public Matrix4x4 DirectionalViewProjection;
    public float DirectionalDepthBias;
    public float DirectionalNormalBias;
    public float DirectionalTexelInverse;
    public float DirectionalStrength;

    public readonly Matrix4x4[] PointViewProjection = new Matrix4x4[ShadowPass.MaxPointShadows * 6];

    /// <summary>Aucune ombre : les textures "factices" (valeur 1 partout) sont liées au shader, qui ne les lit pas.</summary>
    public static ShadowFrame Disabled(GpuTexture dummyMap, GpuTexture dummyArray, int localLightCount)
    {
        var frame = new ShadowFrame { DirectionalTexture = dummyMap, PointTexture = dummyArray };
        frame.SlotOfLight = new int[localLightCount];
        Array.Fill(frame.SlotOfLight, -1);
        return frame;
    }

    /// <summary>Pour chaque lumière locale (indice dans SceneLighting.Locals) : son emplacement d'ombre, ou -1.</summary>
    public int[] SlotOfLight = Array.Empty<int>();
}

/// <summary>
/// Rendu des cartes d'ombre avant la passe principale :
///  - le soleil : une carte 2048 x 2048, orthographique, calée sur la zone visible de la caméra ;
///  - jusqu'à 2 point lights : 6 faces de 512 x 512 chacune (un tableau de textures de 12 couches).
/// Chaque carte stocke, pour chaque pixel, la profondeur (soleil) ou la distance normalisée (point light) du plus proche ombreur.
/// Le shader principal compare ensuite sa propre distance à cette valeur (filtrage 3 x 3).
/// </summary>
public sealed unsafe class ShadowPass : IDisposable
{
    public const int DirectionalSize = 2048;
    public const int PointSize = 512;
    public const int MaxPointShadows = 2;

    public struct Caster
    {
        public Mesh Mesh;
        public Matrix4x4 Model;
        public Vector3 Center;
        public float Radius;
    }

    // 1. Vertex Shader Soleil : n'exporte QUE SV_Position (registre o0)
    const string DirectionalVertexShaderHLSL = @"
        cbuffer Uniforms : register(b0, space1)
        {
            float4x4 LightMVP;
            float4x4 Model;
        };

        struct VSInput
        {
            float3 Pos    : TEXCOORD0;
            float3 Normal : TEXCOORD1;
            float2 UV     : TEXCOORD2;
        };

        struct VSOutput
        {
            float4 Pos : SV_Position;
        };

        VSOutput main(VSInput input)
        {
            VSOutput output;
            output.Pos = mul(LightMVP, float4(input.Pos, 1.0f));
            return output;
        }";

    // 2. Fragment Shader Soleil : ne lit QUE SV_Position (registre v0 -> match parfait avec o0 !)
    const string DirectionalFragmentHLSL = @"
        struct PSInput
        {
            float4 Pos : SV_Position;
        };

        float main(PSInput input) : SV_Target0
        {
            return input.Pos.z;
        }";

    // 3. Vertex Shader Point Light : exporte TEXCOORD0 (o0) puis SV_Position (o1)
    const string PointVertexShaderHLSL = @"
        cbuffer Uniforms : register(b0, space1)
        {
            float4x4 LightMVP;
            float4x4 Model;
        };

        struct VSInput
        {
            float3 Pos    : TEXCOORD0;
            float3 Normal : TEXCOORD1;
            float2 UV     : TEXCOORD2;
        };

        struct VSOutput
        {
            float3 WorldPos : TEXCOORD0;
            float4 Pos      : SV_Position;
        };

        VSOutput main(VSInput input)
        {
            VSOutput output;
            output.WorldPos = mul(Model, float4(input.Pos, 1.0f)).xyz;
            output.Pos = mul(LightMVP, float4(input.Pos, 1.0f));
            return output;
        }";

    // 4. Fragment Shader Point Light : lit TEXCOORD0 (v0) puis SV_Position (v1 -> match parfait !)
    const string PointFragmentHLSL = @"
        cbuffer Uniforms : register(b0, space3)
        {
            float4 LightPosRange;   // xyz = position, w = portée
        };

        struct PSInput
        {
            float3 WorldPos : TEXCOORD0;
            float4 Pos      : SV_Position;
        };

        float main(PSInput input) : SV_Target0
        {
            // Utiliser input.Pos.z * 0.0f empêche DXC d'optimiser/supprimer SV_Position de la signature v1
            return (length(input.WorldPos - LightPosRange.xyz) / LightPosRange.w) + (input.Pos.z * 0.0f);
        }";



    readonly GpuContext ctx;
    readonly GpuTexture dummyMap;       // 1 x 1, valeur 1 : "rien ne fait d'ombre", liée quand une carte réelle n'existe pas
    readonly GpuTexture dummyArray;     // idem, tableau de 6 couches (créées et possédées par MeshPass)

    GpuTexture? directionalMap, directionalDepth, pointMap, pointDepth;
    IntPtr directionalPipeline, pointPipeline;

    public ShadowPass(GpuContext ctx, GpuTexture dummyMap, GpuTexture dummyArray)
    {
        this.ctx = ctx;
        this.dummyMap = dummyMap;
        this.dummyArray = dummyArray;

        directionalPipeline = CreatePipeline(DirectionalVertexShaderHLSL, DirectionalFragmentHLSL);
        pointPipeline = CreatePipeline(PointVertexShaderHLSL, PointFragmentHLSL);
    }

    IntPtr CreatePipeline(string vertexHlsl, string fragmentHlsl)
    {
        IntPtr vs = GpuShaderCompiler.FromHLSLNative(ctx.Device, vertexHlsl, "main", ShaderCross.ShaderStage.Vertex).Shader;
        IntPtr fs = GpuShaderCompiler.FromHLSLNative(ctx.Device, fragmentHlsl, "main", ShaderCross.ShaderStage.Fragment).Shader;

        var colorTarget = new SDL.GPUColorTargetDescription { Format = SDL.GPUTextureFormat.R32Float };

        var vertexBufferDesc = new SDL.GPUVertexBufferDescription
        {
            Slot = 0,
            Pitch = (uint)sizeof(Vertex3D),
            InputRate = SDL.GPUVertexInputRate.Vertex
        };

        SDL.GPUVertexAttribute[] attributes =
        [
            new() { Location = 0, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float3, Offset = 0  },
            new() { Location = 1, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float3, Offset = 12 },
            new() { Location = 2, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float2, Offset = 24 },
        ];

        IntPtr pipeline;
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
            throw new Exception($"Pipeline d'ombre impossible à créer : {SDL.GetError()}");
        return pipeline;
    }

    /// <summary>Remplit chaque couche de "target" de la valeur 1 (distance maximale : pas d'ombre).</summary>
    public static void ClearToOne(GpuContext ctx, GpuTexture target, int layers)
    {
        var cmd = SDL.AcquireGPUCommandBuffer(ctx.Device);
        for (int layer = 0; layer < layers; layer++)
        {
            var color = new SDL.GPUColorTargetInfo
            {
                Texture = target.Handle,
                LayerOrDepthPlane = (uint)layer,
                ClearColor = new SDL.FColor { R = 1f, G = 1f, B = 1f, A = 1f },
                LoadOp = SDL.GPULoadOp.Clear,
                StoreOp = SDL.GPUStoreOp.Store
            };
            var pass = SDL.BeginGPURenderPass(cmd, [color], 1, IntPtr.Zero);
            SDL.EndGPURenderPass(pass);
        }
        SDL.SubmitGPUCommandBuffer(cmd);
    }

    // ---------------------------------------------------------------
    // Rendu
    // ---------------------------------------------------------------

    /// <summary>
    /// Rend les cartes d'ombre nécessaires pour ce lot et retourne ce que le shader principal doit savoir.
    /// À appeler avant d'ouvrir la passe principale (les passes de rendu ne s'imbriquent pas).
    /// </summary>
    public ShadowFrame Render(IReadOnlyList<Caster> casters, SceneLighting lighting, Matrix4x4 cameraViewProjection, Vector3 cameraPosition)
    {
        var frame = ShadowFrame.Disabled(dummyMap, dummyArray, lighting.Locals.Count);

        if (casters.Count == 0) return frame;

        // ---- Soleil
        var sun = lighting.Directional;
        if (sun.CastShadows && (sun.Color.X > 0f || sun.Color.Y > 0f || sun.Color.Z > 0f))
        {
            var (sphereCenter, sphereRadius) = ShadowMath.FrustumSphere(cameraViewProjection, cameraPosition, MathF.Max(sun.ShadowDistance, 1f));
            var bounds = new List<(Vector3, float)>(casters.Count);
            foreach (var c in casters) bounds.Add((c.Center, c.Radius));

            if (ShadowMath.FitDirectional(sun.ToLight, bounds, sphereCenter, sphereRadius, DirectionalSize, out var fit))
            {
                directionalMap ??= GpuTexture.CreateShadowTarget(ctx, DirectionalSize, 1);
                directionalDepth ??= GpuTexture.CreateDepth(ctx, DirectionalSize, DirectionalSize);

                RenderMap(directionalMap, 0, directionalDepth, directionalPipeline, fit.ViewProjection, casters, null);

                frame.DirectionalEnabled = true;
                frame.DirectionalTexture = directionalMap;
                frame.DirectionalViewProjection = fit.ViewProjection;
                frame.DirectionalDepthBias = (fit.TexelWorld * 1.5f + 0.003f) / fit.DepthRange;
                frame.DirectionalNormalBias = fit.TexelWorld * 1.5f;
                frame.DirectionalTexelInverse = 1f / DirectionalSize;
                frame.DirectionalStrength = Math.Clamp(sun.ShadowStrength, 0f, 1f);
            }
        }

        // ---- Lumières ponctuelles
        var chosen = ShadowMath.ChoosePointLights(lighting.Locals, cameraPosition, MaxPointShadows);
        if (chosen.Count > 0)
        {
            pointMap ??= GpuTexture.CreateShadowTarget(ctx, PointSize, MaxPointShadows * 6);
            pointDepth ??= GpuTexture.CreateDepth(ctx, PointSize, PointSize);

            for (int slot = 0; slot < chosen.Count; slot++)
            {
                var light = lighting.Locals[chosen[slot]];

                for (int face = 0; face < 6; face++)
                {
                    var viewProjection = ShadowMath.PointFaceViewProjection(light.Position, face, light.Range);
                    frame.PointViewProjection[slot * 6 + face] = viewProjection;

                    RenderMap(pointMap, slot * 6 + face, pointDepth, pointPipeline, viewProjection, casters, light);
                }

                frame.SlotOfLight[chosen[slot]] = slot;
            }

            frame.PointTexture = pointMap;
        }

        return frame;
    }

    /// <summary>Une passe de rendu d'ombre : tous les ombreurs (ceux à portée de la lumière, pour une lumière ponctuelle) dans une couche.</summary>
    void RenderMap(GpuTexture map, int layer, GpuTexture depth, IntPtr pipeline, Matrix4x4 viewProjection,
        IReadOnlyList<Caster> casters, LocalLight? pointLight)
    {
        var cmd = ctx.CommandBuffer;

        var color = new SDL.GPUColorTargetInfo
        {
            Texture = map.Handle,
            LayerOrDepthPlane = (uint)layer,
            ClearColor = new SDL.FColor { R = 1f, G = 1f, B = 1f, A = 1f },
            LoadOp = SDL.GPULoadOp.Clear,
            StoreOp = SDL.GPUStoreOp.Store
        };
        var depthInfo = new SDL.GPUDepthStencilTargetInfo
        {
            Texture = depth.Handle,
            ClearDepth = 1f,
            LoadOp = SDL.GPULoadOp.Clear,
            StoreOp = SDL.GPUStoreOp.DontCare,
            StencilLoadOp = SDL.GPULoadOp.DontCare,
            StencilStoreOp = SDL.GPUStoreOp.DontCare
        };

        var pass = SDL.BeginGPURenderPass(cmd, [color], 1, in depthInfo);
        SDL.BindGPUGraphicsPipeline(pass, pipeline);

        if (pointLight != null)
        {
            float* lightUniform = stackalloc float[4] { pointLight.Value.Position.X, pointLight.Value.Position.Y, pointLight.Value.Position.Z, pointLight.Value.Range };
            SDL.PushGPUFragmentUniformData(cmd, 0, (IntPtr)lightUniform, 16);
        }

        Matrix4x4* vertexUniforms = stackalloc Matrix4x4[2];

        foreach (var caster in casters)
        {
            // Une lumière ponctuelle n'a que faire des objets hors de sa portée
            if (pointLight != null && Vector3.Distance(caster.Center, pointLight.Value.Position) - caster.Radius > pointLight.Value.Range)
                continue;

            vertexUniforms[0] = caster.Model * viewProjection;
            vertexUniforms[1] = caster.Model;
            SDL.PushGPUVertexUniformData(cmd, 0, (IntPtr)vertexUniforms, (uint)(2 * sizeof(Matrix4x4)));

            SDL.BindGPUVertexBuffers(pass, 0, [new SDL.GPUBufferBinding { Buffer = caster.Mesh.VertexBuffer, Offset = 0 }], 1);
            SDL.BindGPUIndexBuffer(pass, new SDL.GPUBufferBinding { Buffer = caster.Mesh.IndexBuffer, Offset = 0 },
                SDL.GPUIndexElementSize.IndexElementSize16Bit);
            SDL.DrawGPUIndexedPrimitives(pass, (uint)caster.Mesh.IndexCount, 1, 0, 0, 0);
        }

        SDL.EndGPURenderPass(pass);
    }

    public void Dispose()
    {
        var device = ctx.Device;
        if (directionalPipeline != IntPtr.Zero) SDL.ReleaseGPUGraphicsPipeline(device, directionalPipeline);
        if (pointPipeline != IntPtr.Zero) SDL.ReleaseGPUGraphicsPipeline(device, pointPipeline);
        directionalPipeline = pointPipeline = IntPtr.Zero;

        directionalMap?.Dispose(); directionalDepth?.Dispose();
        pointMap?.Dispose(); pointDepth?.Dispose();
    }
}