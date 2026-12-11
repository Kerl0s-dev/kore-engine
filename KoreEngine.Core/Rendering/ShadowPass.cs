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

/// <summary>
/// Géométrie des ombres : cadrage de la carte du soleil, six faces d'une lumière ponctuelle, choix des lumières à ombre.
/// Pur calcul, sans GPU : le shader refait exactement les mêmes projections (même ordre de faces, mêmes matrices).
/// </summary>
public static class ShadowMath
{
    /// <summary>Champ de vision d'une face de lumière ponctuelle : un peu plus de 90° pour que les voisins du bord restent dans l'image.</summary>
    public const float PointFieldOfView = 92f * Math3D.Deg2Rad;
    public const float PointNear = 0.05f;

    static readonly System.Numerics.Vector3[] FaceDirections =
    {
        System.Numerics.Vector3.UnitX, -System.Numerics.Vector3.UnitX,
        System.Numerics.Vector3.UnitY, -System.Numerics.Vector3.UnitY,
        System.Numerics.Vector3.UnitZ, -System.Numerics.Vector3.UnitZ
    };

    static readonly System.Numerics.Vector3[] FaceUps =
    {
        System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitY,
        -System.Numerics.Vector3.UnitZ, System.Numerics.Vector3.UnitZ,
        System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitY
    };

    /// <summary>Face (0 = +X, 1 = -X, 2 = +Y, 3 = -Y, 4 = +Z, 5 = -Z) vers laquelle pointe la direction : celle de son axe dominant.</summary>
    public static int FaceOf(Vector3 direction)
    {
        float ax = MathF.Abs(direction.X), ay = MathF.Abs(direction.Y), az = MathF.Abs(direction.Z);
        if (ax >= ay && ax >= az) return direction.X > 0f ? 0 : 1;
        if (ay >= az) return direction.Y > 0f ? 2 : 3;
        return direction.Z > 0f ? 4 : 5;
    }

    /// <summary>Matrice vue * projection d'une face de la lumière ponctuelle (repère main gauche, profondeur 0..1).</summary>
    public static Matrix4x4 PointFaceViewProjection(Vector3 lightPosition, int face, float range)
    {
        var position = lightPosition.ToNumerics();
        var view = Matrix4x4.CreateLookAtLeftHanded(position, position + FaceDirections[face], FaceUps[face]);
        var projection = Matrix4x4.CreatePerspectiveFieldOfViewLeftHanded(PointFieldOfView, 1f, PointNear, MathF.Max(range, PointNear * 2f));
        return view * projection;
    }

    /// <summary>
    /// Sphère englobant la partie visible de la caméra, entre son plan (distance 0) et "maxDistance" devant elle :
    /// la zone que l'ombre du soleil doit couvrir. Mesurée depuis la position de la caméra, ce qui convient aussi à une
    /// projection orthographique (dont le plan proche est très en arrière, voir Camera.ProjectionMatrix).
    /// </summary>
    public static (Vector3 Center, float Radius) FrustumSphere(Matrix4x4 viewProjection, Vector3 cameraPosition, float maxDistance)
    {
        if (!Matrix4x4.Invert(viewProjection, out var inverse)) return (cameraPosition, MathF.Max(maxDistance, 1f));

        var camera = cameraPosition.ToNumerics();
        var forward = System.Numerics.Vector3.Normalize(Unproject(inverse, 0f, 0f, 1f) - Unproject(inverse, 0f, 0f, 0f));

        var points = new List<System.Numerics.Vector3>(8);
        foreach (var (sx, sy) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
        {
            var origin = Unproject(inverse, sx, sy, 0f);
            var direction = System.Numerics.Vector3.Normalize(Unproject(inverse, sx, sy, 1f) - origin);
            float along = System.Numerics.Vector3.Dot(direction, forward);
            if (along < 1e-4f) continue;

            // Point du rayon situé à la distance d devant la caméra, mesurée le long de l'axe de visée
            foreach (float d in new[] { 0f, maxDistance })
            {
                float s = (d - System.Numerics.Vector3.Dot(origin - camera, forward)) / along;
                points.Add(origin + direction * s);
            }
        }

        if (points.Count == 0) return (cameraPosition, MathF.Max(maxDistance, 1f));

        var center = System.Numerics.Vector3.Zero;
        foreach (var p in points) center += p;
        center /= points.Count;

        float radius = 0f;
        foreach (var p in points) radius = MathF.Max(radius, System.Numerics.Vector3.Distance(center, p));

        return (center.ToKore(), MathF.Max(radius, 0.5f));
    }

    static System.Numerics.Vector3 Unproject(Matrix4x4 inverse, float x, float y, float z)
    {
        var v = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(x, y, z, 1f), inverse);
        return new System.Numerics.Vector3(v.X, v.Y, v.Z) / v.W;
    }

    public struct DirectionalFit
    {
        public Matrix4x4 ViewProjection;   // monde -> clip de la lumière (orthographique, profondeur linéaire 0..1)
        public float DepthRange;           // longueur monde couverte par la profondeur 0..1
        public float TexelWorld;           // taille d'un texel de la carte, en unités monde
    }

    /// <summary>
    /// Boîte orthographique de la lumière autour de la sphère (sphereCenter, sphereRadius) :
    /// assez profonde pour contenir les ombreurs situés entre la lumière et la sphère, et calée sur la grille des texels
    /// (le centre ne bouge que par multiples d'un texel : les bords des ombres ne scintillent pas quand la caméra bouge).
    /// Retourne false si aucun ombreur ne tombe dans la zone.
    /// </summary>
    public static bool FitDirectional(Vector3 toLight, IReadOnlyList<(Vector3 Center, float Radius)> casters,
        Vector3 sphereCenter, float sphereRadius, int mapSize, out DirectionalFit fit)
    {
        fit = default;

        var l = System.Numerics.Vector3.Normalize(toLight.ToNumerics());
        var center = sphereCenter.ToNumerics();
        float radius = MathF.Max(sphereRadius, 0.1f);

        // Ombreurs retenus : ceux dont la boule croise le cylindre d'axe "vers la lumière" passant par la sphère
        float top = radius, bottom = -radius;
        int kept = 0;
        foreach (var (c, r) in casters)
        {
            var offset = c.ToNumerics() - center;
            float along = System.Numerics.Vector3.Dot(offset, l);
            float lateral = (offset - l * along).Length();
            if (lateral > radius + r) continue;

            top = MathF.Max(top, along + r);
            bottom = MathF.Min(bottom, along - r);
            kept++;
        }
        if (kept == 0) return false;

        var up = MathF.Abs(l.Y) > 0.99f ? System.Numerics.Vector3.UnitX : System.Numerics.Vector3.UnitY;
        float eyeDistance = top + 1f;
        float depthRange = eyeDistance - bottom + 1f;
        float texel = 2f * radius / mapSize;

        // Calage sur la grille : les axes X et Y de la lumière ne dépendent que de sa direction (pas de la zone), donc la grille
        // des texels est fixe dans le monde. On exprime le centre dans ces axes, on l'arrondit au texel, on revient au monde.
        var axes = Matrix4x4.CreateLookAtLeftHanded(l, System.Numerics.Vector3.Zero, up);
        var right = new System.Numerics.Vector3(axes.M11, axes.M21, axes.M31);
        var upAxis = new System.Numerics.Vector3(axes.M12, axes.M22, axes.M32);

        float centerX = System.Numerics.Vector3.Dot(center, right);
        float centerY = System.Numerics.Vector3.Dot(center, upAxis);
        float snappedX = MathF.Round(centerX / texel) * texel;
        float snappedY = MathF.Round(centerY / texel) * texel;
        var snappedCenter = center + right * (snappedX - centerX) + upAxis * (snappedY - centerY);

        var view = Matrix4x4.CreateLookAtLeftHanded(snappedCenter + l * eyeDistance, snappedCenter, up);
        var projection = Matrix4x4.CreateOrthographicLeftHanded(2f * radius, 2f * radius, 0f, depthRange);

        fit = new DirectionalFit { ViewProjection = view * projection, DepthRange = depthRange, TexelWorld = texel };
        return true;
    }

    /// <summary>
    /// Indices (dans "locals") des lumières ponctuelles qui projettent des ombres, au plus "max" :
    /// les plus fortes et les plus proches de la caméra d'abord (les spots n'ont pas d'ombre pour l'instant).
    /// </summary>
    public static List<int> ChoosePointLights(IReadOnlyList<LocalLight> locals, Vector3 cameraPosition, int max)
    {
        var scored = new List<(int Index, float Score)>();

        for (int i = 0; i < locals.Count; i++)
        {
            var light = locals[i];
            if (!light.CastsShadow || light.IsSpot) continue;

            float ratio = Vector3.Distance(cameraPosition, light.Position) / MathF.Max(light.Range, 1e-3f);
            scored.Add((i, light.Strength / (1f + ratio * ratio)));
        }

        scored.Sort((a, b) => b.Score.CompareTo(a.Score));
        return scored.Take(max).Select(s => s.Index).ToList();
    }
}
