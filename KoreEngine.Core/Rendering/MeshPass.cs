using SDL3;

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

/// <summary>Lumière directionnelle envoyée au shader : direction VERS la lumière, couleur * intensité, ambiante, ombres.</summary>
public struct LightData
{
    public Vector3 ToLight;
    public Vector3 Color;
    public Vector3 Ambient;
    public bool CastShadows;
    public float ShadowStrength;
    public float ShadowDistance;

    /// <summary>Scène éclairée seulement par des lumières locales : pas de soleil, ambiante faible.</summary>
    public static LightData NoSun => new()
    {
        ToLight = new Vector3(0f, 1f, 0f),
        Color = new Vector3(0f, 0f, 0f),
        Ambient = new Vector3(0.1f, 0.1f, 0.12f)
    };

    /// <summary>Soleil par défaut d'une scène sans aucune lumière : sans ombre.</summary>
    public static LightData Default => new()
    {
        ToLight = new Vector3(-0.35f, 0.8f, -0.5f).Normalize(),
        Color = new Vector3(1f, 1f, 1f),
        Ambient = new Vector3(0.25f, 0.25f, 0.28f)
    };
}

/// <summary>
/// Rendu de maillages 3D : ombres (ShadowPass), puis une passe principale avec test de profondeur.
/// Éclairage : soleil + jusqu'à 8 lumières locales par objet (Blinn-Phong), ambiante, ombres du soleil et de 2 point lights.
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
        public SceneLighting Lighting;
        public Vector3 CameraPosition;
        public float Smoothness;
        public Vector3 Center;
        public float Radius;
        public bool CastShadows, ReceiveShadows;
        public int LightStart, LightCount;   // lumières locales choisies pour cet objet, dans lightPool / lightIndexPool
        public IntPtr Pipeline;              // pipeline d'un matériau (Zero = pipeline par défaut)
        public float[]? Params;              // paramètres du matériau (buffer 1 du fragment shader)
        public int ParamBuffers;             // nombre d'uniform buffers du fragment shader du matériau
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
            float4 Pos      : SV_Position;
            float3 Normal   : TEXCOORD0;
            float2 UV       : TEXCOORD1;
            float3 WorldPos : TEXCOORD2;
        };

        VSOutput main(VSInput input)
        {
            VSOutput output;
            output.Pos = mul(MVP, float4(input.Pos, 1.0f));
            output.Normal = mul((float3x3)NormalMatrix, input.Normal);
            output.UV = input.UV;
            output.WorldPos = mul(Model, float4(input.Pos, 1.0f)).xyz;
            return output;
        }";

    const string FragmentShaderHLSL = @"
        Texture2D Tex : register(t0, space2);
        SamplerState Samp : register(s0, space2);
        Texture2D<float> DirShadow : register(t1, space2);
        SamplerState DirShadowSamp : register(s1, space2);
        Texture2DArray<float> PointShadow : register(t2, space2);
        SamplerState PointShadowSamp : register(s2, space2);

        cbuffer Uniforms : register(b0, space3)
        {
            float4 BaseColor;
            float4 ToLight;       // xyz = direction vers le soleil
            float4 LightColor;    // rgb = couleur * intensité du soleil
            float4 Ambient;
            float4 CameraPos;     // xyz = position de la caméra, w = lissage du matériau
            float4 Counts;        // x = nombre de lumières locales, y = reçoit les ombres (0 / 1)
            float4 DirParams;     // x = ombre du soleil active, y = biais de profondeur, z = décalage le long de la normale (monde), w = 1 / taille de la carte
            float4 DirInfo;       // x = force de l'ombre du soleil
            float4 PointParams;   // x = 1 / taille des cartes, y = décalage le long de la normale (monde), z = biais de distance (monde)
            float4x4 DirViewProj;
            float4x4 PointViewProj[12];   // 6 faces par lumière à ombre, 2 lumières
            float4 Lights[32];    // 4 float4 par lumière : [position, portée] [couleur, échelle du cône] [direction, cos extérieur] [emplacement d'ombre, force]
        };

        struct PSInput
        {
            float4 Pos      : SV_Position;
            float3 Normal   : TEXCOORD0;
            float2 UV       : TEXCOORD1;
            float3 WorldPos : TEXCOORD2;
        };

        // Part de lumière du soleil qui arrive au point (1 = éclairé, 0 = dans l'ombre), filtrée sur 3 x 3 texels
        float SunShadow(float3 worldPos, float3 n, float ndl)
        {
            if (DirParams.x < 0.5 || Counts.y < 0.5) return 1.0;

            float3 p = worldPos + n * DirParams.z;
            float4 c = mul(DirViewProj, float4(p, 1.0));
            float2 uv = float2(c.x * 0.5 + 0.5, 0.5 - c.y * 0.5);
            if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0 || c.z > 1.0) return 1.0;

            float depth = c.z - DirParams.y * (2.0 - ndl);
            float lit = 0.0;
            for (int x = -1; x <= 1; x++)
            {
                for (int y = -1; y <= 1; y++)
                {
                    float stored = DirShadow.SampleLevel(DirShadowSamp, uv + float2(x, y) * DirParams.w, 0);
                    lit += (depth <= stored) ? 1.0 : 0.0;
                }
            }
            return lerp(1.0, lit / 9.0, DirInfo.x);
        }

        // Idem pour une lumière ponctuelle : la face est choisie par l'axe dominant, comme à l'écriture (voir ShadowMath.FaceOf)
        float PointLightShadow(int slot, float strength, float3 lightPos, float range, float3 worldPos, float3 n)
        {
            if (slot < 0 || Counts.y < 0.5) return 1.0;

            float3 toFrag = worldPos - lightPos;
            float dist = length(toFrag);
            float3 dir = toFrag / max(dist, 0.0001);
            float3 ad = abs(dir);

            int face;
            if (ad.x >= ad.y && ad.x >= ad.z) face = dir.x > 0.0 ? 0 : 1;
            else if (ad.y >= ad.z) face = dir.y > 0.0 ? 2 : 3;
            else face = dir.z > 0.0 ? 4 : 5;

            int layer = slot * 6 + face;
            float4 c = mul(PointViewProj[layer], float4(worldPos + n * PointParams.y, 1.0));
            float2 uv = float2(c.x / c.w * 0.5 + 0.5, 0.5 - c.y / c.w * 0.5);

            float reference = (dist - (PointParams.z + dist * 0.01)) / range;
            float lit = 0.0;
            for (int x = -1; x <= 1; x++)
            {
                for (int y = -1; y <= 1; y++)
                {
                    float stored = PointShadow.SampleLevel(PointShadowSamp, float3(uv + float2(x, y) * PointParams.x, layer), 0);
                    lit += (reference <= stored) ? 1.0 : 0.0;
                }
            }
            return lerp(1.0, lit / 9.0, strength);
        }

        float4 main(PSInput input) : SV_Target0
        {
            float3 n = normalize(input.Normal);
            float3 v = normalize(CameraPos.xyz - input.WorldPos);
            float smoothness = CameraPos.w;
            float shininess = exp2(1.0 + smoothness * 9.0);

            float3 diffuse = float3(0.0, 0.0, 0.0);
            float3 specular = float3(0.0, 0.0, 0.0);

            // Soleil
            {
                float3 l = ToLight.xyz;
                float ndl = saturate(dot(n, l));
                float shadow = SunShadow(input.WorldPos, n, ndl);
                float spec = pow(saturate(dot(n, normalize(l + v))), shininess) * smoothness * (ndl > 0.0 ? 1.0 : 0.0);
                diffuse += LightColor.rgb * (ndl * shadow);
                specular += LightColor.rgb * (spec * shadow);
            }

            // Lumières locales (points et spots)
            int count = (int)Counts.x;
            for (int k = 0; k < count; k++)
            {
                float4 a = Lights[k * 4];
                float4 b = Lights[k * 4 + 1];
                float4 c = Lights[k * 4 + 2];
                float4 d = Lights[k * 4 + 3];

                float3 toLight = a.xyz - input.WorldPos;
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

                float ndl = saturate(dot(n, l));
                if (ndl > 0.0 && atten > 0.0)
                    atten *= PointLightShadow((int)d.x, d.y, a.xyz, a.w, input.WorldPos, n);

                float spec = pow(saturate(dot(n, normalize(l + v))), shininess) * smoothness * (ndl > 0.0 ? 1.0 : 0.0);
                diffuse += b.rgb * (ndl * atten);
                specular += b.rgb * (spec * atten);
            }

            float4 albedo = Tex.Sample(Samp, input.UV) * BaseColor;
            float3 lit = albedo.rgb * (Ambient.rgb + diffuse) + specular;
            return float4(lit, albedo.a);
        }";

    // Dispositions du cbuffer du fragment shader, en nombres flottants (voir la déclaration ci-dessus)
    const int OffsetDirViewProj = 36;
    const int OffsetPointViewProj = OffsetDirViewProj + 16;
    const int OffsetLights = OffsetPointViewProj + 12 * 16;
    const int FloatsPerLight = 16;
    const int FragmentFloats = OffsetLights + SceneLighting.MaxLocalLights * FloatsPerLight;   // 372 floats = 1488 octets

    readonly GpuContext ctx;
    readonly List<Draw> draws = new();
    readonly List<LocalLight> lightPool = new();       // lumières locales choisies, par objet
    readonly List<int> lightIndexPool = new();         // leur indice dans SceneLighting.Locals (pour retrouver leur ombre)
    readonly List<ShadowPass.Caster> casters = new();
    ShadowPass? shadowPass;
    bool shadowsFailed;
    readonly GpuTexture dummyMap;     // 1 x 1, valeur 1 : liées au shader quand il n'y a pas de vraie carte d'ombre
    readonly GpuTexture dummyArray;   // idem, tableau de 6 couches
    IntPtr pipeline;
    IntPtr vertexShader;   // gardé vivant : les pipelines des matériaux le réutilisent

    // Pipelines des matériaux, par shader (un shader rechargé est un nouvel objet, donc un nouveau pipeline)
    readonly Dictionary<Shader, (IntPtr Pipeline, int UniformBuffers)> materialPipelines = new();

    public bool HasDraws => draws.Count > 0;

    public MeshPass(GpuContext ctx)
    {
        this.ctx = ctx;

        dummyMap = GpuTexture.CreateShadowTarget(ctx, 1, 1);
        dummyArray = GpuTexture.CreateShadowTarget(ctx, 1, 6);
        ShadowPass.ClearToOne(ctx, dummyMap, 1);
        ShadowPass.ClearToOne(ctx, dummyArray, 6);

        CreatePipeline();
    }

    void CreatePipeline()
    {
        vertexShader = GpuShaderCompiler.FromHLSLNative(ctx.Device, VertexShaderHLSL, "main", ShaderCross.ShaderStage.Vertex).Shader;
        IntPtr fs = GpuShaderCompiler.FromHLSLNative(ctx.Device, FragmentShaderHLSL, "main", ShaderCross.ShaderStage.Fragment).Shader;

        pipeline = CreatePipelineFor(fs);
        SDL.ReleaseGPUShader(ctx.Device, fs);

        if (pipeline == IntPtr.Zero)
            throw new Exception($"Pipeline 3D impossible à créer : {SDL.GetError()}");
    }

    /// <summary>
    /// Fragment shader d'un matériau : celui des maillages (éclairage, ombres, reflet), dont la couleur de surface
    /// (texture * teinte) est remplacée par le Fragment() du shader du matériau (voir ShaderTemplate.BuildMeshHlsl).
    /// </summary>
    public static string BuildMaterialFragmentHlsl(string materialHlsl)
    {
        const string surface = "float4 albedo = Tex.Sample(Samp, input.UV) * BaseColor;";
        const string entry = "float4 main(PSInput input) : SV_Target0";

        if (!FragmentShaderHLSL.Contains(surface) || !FragmentShaderHLSL.Contains(entry))
            throw new InvalidOperationException("Fragment shader des maillages modifié : BuildMaterialFragmentHlsl à mettre à jour.");

        string hlsl = FragmentShaderHLSL.Replace(surface, "float4 albedo = Fragment(input.UV, BaseColor);");
        return hlsl.Insert(hlsl.IndexOf(entry, StringComparison.Ordinal), materialHlsl + "\n");
    }

    /// <summary>
    /// Pipeline du matériau (compilé au premier usage), ou Zero si son shader ne peut pas servir sur un maillage ou ne se compile
    /// pas : le maillage est alors dessiné normalement. L'erreur n'est loguée qu'une fois.
    /// </summary>
    IntPtr GetMaterialPipeline(Shader shader, out int uniformBuffers)
    {
        if (materialPipelines.TryGetValue(shader, out var known))
        {
            uniformBuffers = known.UniformBuffers;
            return known.Pipeline;
        }

        IntPtr result = IntPtr.Zero;
        uint buffers = 0;

        try
        {
            if (shader.MeshHlslSource == null)
                throw new Exception("le shader définit son propre point d'entrée \"main\" : il ne peut pas servir sur un maillage");

            string hlsl = BuildMaterialFragmentHlsl(shader.MeshHlslSource);
            var (fs, _, uniforms) = GpuShaderCompiler.FromHLSLNative(ctx.Device, hlsl, "main", ShaderCross.ShaderStage.Fragment, shader.IncludeDirectory);
            result = CreatePipelineFor(fs);
            SDL.ReleaseGPUShader(ctx.Device, fs);
            buffers = uniforms;

            if (result == IntPtr.Zero) throw new Exception(SDL.GetError());
        }
        catch (Exception ex)
        {
            result = IntPtr.Zero;
            Logger.Error($"[Matériau] '{shader.SourcePath}' inutilisable sur un maillage, rendu normal : {ex.Message}");
        }

        materialPipelines[shader] = (result, (int)buffers);
        uniformBuffers = (int)buffers;
        return result;
    }

    IntPtr CreatePipelineFor(IntPtr fs)
    {
        IntPtr vs = vertexShader;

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

            return SDL.CreateGPUGraphicsPipeline(ctx.Device, in info);
        }
    }

    public void Add(Mesh mesh, Matrix4x4 model, Matrix4x4 viewProjection, float r, float g, float b, float a,
        IntPtr texture, SceneLighting lighting, Vector3 cameraPosition, float smoothness, Vector3 center, float radius,
        bool castShadows, bool receiveShadows, Shader? material = null)
    {
        IntPtr materialPipeline = IntPtr.Zero;
        int materialBuffers = 0;
        if (material != null)
            materialPipeline = GetMaterialPipeline(material, out materialBuffers);

        // Au plus 8 lumières locales atteignent cet objet : on garde les plus fortes
        Span<int> chosen = stackalloc int[SceneLighting.MaxLocalLights];
        int count = lighting.SelectFor(center, radius, chosen);

        int start = lightPool.Count;
        for (int i = 0; i < count; i++)
        {
            lightPool.Add(lighting.Locals[chosen[i]]);
            lightIndexPool.Add(chosen[i]);
        }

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
            Lighting = lighting,
            CameraPosition = cameraPosition,
            Smoothness = smoothness,
            Center = center,
            Radius = radius,
            CastShadows = castShadows,
            ReceiveShadows = receiveShadows,
            LightStart = start,
            LightCount = count,
            Pipeline = materialPipeline,
            Params = materialPipeline != IntPtr.Zero ? material!.CurrentUniforms : null,
            ParamBuffers = materialBuffers
        });
    }

    public void Discard()
    {
        draws.Clear();
        lightPool.Clear();
        lightIndexPool.Clear();
    }

    /// <summary>Dessine toute la file : cartes d'ombre d'abord, puis une passe principale (couleur conservée, profondeur effacée si "clearDepth").</summary>
    public void Flush(IntPtr colorTarget, GpuTexture depth, bool clearDepth)
    {
        if (draws.Count == 0) return;

        var cmd = ctx.CommandBuffer;

        // ---- 1. Ombres : les passes de rendu ne s'imbriquent pas, elles passent donc avant la passe principale.
        // Si leur création échoue (pilote, format non supporté...), on les désactive pour la session au lieu de faire planter l'éditeur.
        var first = draws[0];
        var shadows = ShadowFrame.Disabled(dummyMap, dummyArray, first.Lighting.Locals.Count);

        if (!shadowsFailed)
        {
            try
            {
                shadowPass ??= new ShadowPass(ctx, dummyMap, dummyArray);

                casters.Clear();
                foreach (var d in draws)
                    if (d.CastShadows)
                        casters.Add(new ShadowPass.Caster { Mesh = d.Mesh, Model = d.Model, Center = d.Center, Radius = d.Radius });

                shadows = shadowPass.Render(casters, first.Lighting, first.ViewProjection, first.CameraPosition);
            }
            catch (Exception ex)
            {
                shadowsFailed = true;
                Logger.Error($"[Ombres] Désactivées pour cette session : {ex.GetType().Name} : {ex.Message}");
            }
        }

        // ---- 2. Passe principale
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
        IntPtr bound = pipeline;

        Matrix4x4* vertexUniforms = stackalloc Matrix4x4[3];
        float* fragmentUniforms = stackalloc float[FragmentFloats];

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

            // Les ombres ne valent que si ce maillage fait partie du lot pour lequel elles ont été calculées (même éclairage)
            bool shadowed = d.ReceiveShadows && ReferenceEquals(d.Lighting, first.Lighting);

            // Matériau : son pipeline remplace celui par défaut (même vertex shader, mêmes ressources 0..2)
            IntPtr wanted = d.Pipeline != IntPtr.Zero ? d.Pipeline : pipeline;
            if (wanted != bound)
            {
                SDL.BindGPUGraphicsPipeline(pass, wanted);
                bound = wanted;
            }

            PackFragmentUniforms(fragmentUniforms, d, shadows, shadowed);
            SDL.PushGPUFragmentUniformData(cmd, 0, (IntPtr)fragmentUniforms, (uint)(FragmentFloats * sizeof(float)));

            // Paramètres du matériau : buffer 1 (absent si le compilateur l'a supprimé parce qu'aucun paramètre n'est lu)
            if (d.Params != null && d.Params.Length > 0 && d.ParamBuffers >= 2)
            {
                fixed (float* p = d.Params)
                    SDL.PushGPUFragmentUniformData(cmd, 1, (IntPtr)p, (uint)(d.Params.Length * sizeof(float)));
            }

            SDL.BindGPUFragmentSamplers(pass, 0,
            [
                new SDL.GPUTextureSamplerBinding { Texture = tex.Handle, Sampler = tex.Sampler },
                new SDL.GPUTextureSamplerBinding { Texture = shadows.DirectionalTexture.Handle, Sampler = shadows.DirectionalTexture.Sampler },
                new SDL.GPUTextureSamplerBinding { Texture = shadows.PointTexture.Handle, Sampler = shadows.PointTexture.Sampler }
            ], 3);
            SDL.BindGPUVertexBuffers(pass, 0, [new SDL.GPUBufferBinding { Buffer = d.Mesh.VertexBuffer, Offset = 0 }], 1);
            SDL.BindGPUIndexBuffer(pass, new SDL.GPUBufferBinding { Buffer = d.Mesh.IndexBuffer, Offset = 0 },
                SDL.GPUIndexElementSize.IndexElementSize16Bit);
            SDL.DrawGPUIndexedPrimitives(pass, (uint)d.Mesh.IndexCount, 1, 0, 0, 0);
        }

        SDL.EndGPURenderPass(pass);
        Discard();
    }

    void PackFragmentUniforms(float* u, in Draw d, ShadowFrame shadows, bool shadowed)
    {
        u[0] = d.R; u[1] = d.G; u[2] = d.B; u[3] = d.A;
        u[4] = d.Lighting.Directional.ToLight.X; u[5] = d.Lighting.Directional.ToLight.Y; u[6] = d.Lighting.Directional.ToLight.Z; u[7] = 0f;
        u[8] = d.Lighting.Directional.Color.X; u[9] = d.Lighting.Directional.Color.Y; u[10] = d.Lighting.Directional.Color.Z; u[11] = 0f;
        u[12] = d.Lighting.Directional.Ambient.X; u[13] = d.Lighting.Directional.Ambient.Y; u[14] = d.Lighting.Directional.Ambient.Z; u[15] = 0f;
        u[16] = d.CameraPosition.X; u[17] = d.CameraPosition.Y; u[18] = d.CameraPosition.Z; u[19] = d.Smoothness;
        u[20] = d.LightCount; u[21] = shadowed ? 1f : 0f; u[22] = 0f; u[23] = 0f;

        // Soleil : DirParams, DirInfo
        u[24] = shadows.DirectionalEnabled ? 1f : 0f; u[25] = shadows.DirectionalDepthBias; u[26] = shadows.DirectionalNormalBias; u[27] = shadows.DirectionalTexelInverse;
        u[28] = shadows.DirectionalStrength; u[29] = 0f; u[30] = 0f; u[31] = 0f;

        // Lumières ponctuelles : PointParams (taille de carte, décalage le long de la normale, biais de distance)
        u[32] = 1f / ShadowPass.PointSize; u[33] = 0.03f; u[34] = 0.04f; u[35] = 0f;

        WriteMatrix(u + OffsetDirViewProj, shadows.DirectionalViewProjection);
        for (int i = 0; i < ShadowPass.MaxPointShadows * 6; i++)
            WriteMatrix(u + OffsetPointViewProj + i * 16, shadows.PointViewProjection[i]);

        // 4 float4 par lumière locale
        for (int k = 0; k < SceneLighting.MaxLocalLights; k++)
        {
            float* slot = u + OffsetLights + k * FloatsPerLight;
            if (k < d.LightCount)
            {
                var light = lightPool[d.LightStart + k];
                int lightIndex = lightIndexPool[d.LightStart + k];
                int shadowSlot = shadowed && lightIndex < shadows.SlotOfLight.Length ? shadows.SlotOfLight[lightIndex] : -1;

                slot[0] = light.Position.X; slot[1] = light.Position.Y; slot[2] = light.Position.Z; slot[3] = light.Range;
                slot[4] = light.Color.X; slot[5] = light.Color.Y; slot[6] = light.Color.Z; slot[7] = light.SpotScale;
                slot[8] = light.Direction.X; slot[9] = light.Direction.Y; slot[10] = light.Direction.Z; slot[11] = light.CosOuter;
                slot[12] = shadowSlot; slot[13] = light.ShadowStrength; slot[14] = 0f; slot[15] = 0f;
            }
            else
            {
                for (int f = 0; f < FloatsPerLight; f++) slot[f] = 0f;
                slot[12] = -1f;
            }
        }
    }

    static void WriteMatrix(float* destination, Matrix4x4 m)
    {
        // Mémoire brute de System.Numerics (lignes consécutives) ; HLSL la lit transposée, ce que mul(M, v) attend
        destination[0] = m.M11; destination[1] = m.M12; destination[2] = m.M13; destination[3] = m.M14;
        destination[4] = m.M21; destination[5] = m.M22; destination[6] = m.M23; destination[7] = m.M24;
        destination[8] = m.M31; destination[9] = m.M32; destination[10] = m.M33; destination[11] = m.M34;
        destination[12] = m.M41; destination[13] = m.M42; destination[14] = m.M43; destination[15] = m.M44;
    }

    public void Dispose()
    {
        foreach (var entry in materialPipelines.Values)
            if (entry.Pipeline != IntPtr.Zero) SDL.ReleaseGPUGraphicsPipeline(ctx.Device, entry.Pipeline);
        materialPipelines.Clear();

        if (pipeline != IntPtr.Zero) SDL.ReleaseGPUGraphicsPipeline(ctx.Device, pipeline);
        if (vertexShader != IntPtr.Zero) SDL.ReleaseGPUShader(ctx.Device, vertexShader);
        pipeline = vertexShader = IntPtr.Zero;
        shadowPass?.Dispose();
        dummyMap.Dispose();
        dummyArray.Dispose();
    }
}