using System.Runtime.InteropServices;
using SDL3;

namespace KoreEngine;

/// <summary>Sommet 3D : position, normale, coordonnées de texture (32 octets).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Vertex3D
{
    public float PX, PY, PZ;
    public float NX, NY, NZ;
    public float U, V;

    public Vertex3D(float px, float py, float pz, float nx, float ny, float nz, float u, float v)
    {
        PX = px; PY = py; PZ = pz; NX = nx; NY = ny; NZ = nz; U = u; V = v;
    }
}

public enum PrimitiveMesh
{
    Cube = 0,
    Sphere = 1,
    Plane = 2,
    Cylinder = 3
}

/// <summary>Maillage sur le GPU : vertex buffer + index buffer 16 bits.</summary>
public sealed class Mesh : IDisposable
{
    public IntPtr VertexBuffer { get; private set; }
    public IntPtr IndexBuffer { get; private set; }
    public int VertexCount { get; }
    public int IndexCount { get; }

    readonly GpuContext ctx;

    Mesh(GpuContext ctx, int vertexCount, int indexCount)
    {
        this.ctx = ctx;
        VertexCount = vertexCount;
        IndexCount = indexCount;
    }

    public static unsafe Mesh Create(GpuContext ctx, Vertex3D[] vertices, ushort[] indices)
    {
        if (vertices.Length > ushort.MaxValue)
            throw new ArgumentException("Un maillage est limité à 65535 sommets (indices 16 bits).");

        var mesh = new Mesh(ctx, vertices.Length, indices.Length);
        var device = ctx.Device;

        uint vertexBytes = (uint)(vertices.Length * sizeof(Vertex3D));
        uint indexBytes = (uint)(indices.Length * sizeof(ushort));

        mesh.VertexBuffer = SDL.CreateGPUBuffer(device, new SDL.GPUBufferCreateInfo { Usage = SDL.GPUBufferUsageFlags.Vertex, Size = vertexBytes });
        mesh.IndexBuffer = SDL.CreateGPUBuffer(device, new SDL.GPUBufferCreateInfo { Usage = SDL.GPUBufferUsageFlags.Index, Size = indexBytes });

        var transfer = SDL.CreateGPUTransferBuffer(device, new SDL.GPUTransferBufferCreateInfo
        {
            Usage = SDL.GPUTransferBufferUsage.Upload,
            Size = vertexBytes + indexBytes
        });

        IntPtr mapped = SDL.MapGPUTransferBuffer(device, transfer, cycle: false);
        fixed (Vertex3D* v = vertices) Buffer.MemoryCopy(v, (void*)mapped, vertexBytes, vertexBytes);
        fixed (ushort* i = indices) Buffer.MemoryCopy(i, (byte*)mapped + vertexBytes, indexBytes, indexBytes);
        SDL.UnmapGPUTransferBuffer(device, transfer);

        var cmd = SDL.AcquireGPUCommandBuffer(device);
        var copy = SDL.BeginGPUCopyPass(cmd);
        SDL.UploadToGPUBuffer(copy,
            new SDL.GPUTransferBufferLocation { TransferBuffer = transfer, Offset = 0 },
            new SDL.GPUBufferRegion { Buffer = mesh.VertexBuffer, Offset = 0, Size = vertexBytes }, cycle: false);
        SDL.UploadToGPUBuffer(copy,
            new SDL.GPUTransferBufferLocation { TransferBuffer = transfer, Offset = vertexBytes },
            new SDL.GPUBufferRegion { Buffer = mesh.IndexBuffer, Offset = 0, Size = indexBytes }, cycle: false);
        SDL.EndGPUCopyPass(copy);
        SDL.SubmitGPUCommandBuffer(cmd);
        SDL.ReleaseGPUTransferBuffer(device, transfer);

        return mesh;
    }

    public void Dispose()
    {
        if (VertexBuffer != IntPtr.Zero) SDL.ReleaseGPUBuffer(ctx.Device, VertexBuffer);
        if (IndexBuffer != IntPtr.Zero) SDL.ReleaseGPUBuffer(ctx.Device, IndexBuffer);
        VertexBuffer = IndexBuffer = IntPtr.Zero;
    }
}

/// <summary>Primitives de base (taille 1 unité, centrées sur l'origine), créées à la demande.</summary>
public static class Meshes
{
    static readonly Dictionary<PrimitiveMesh, Mesh> cache = new();

    public static Mesh Get(PrimitiveMesh type)
    {
        if (cache.TryGetValue(type, out var mesh)) return mesh;

        var (vertices, indices) = type switch
        {
            PrimitiveMesh.Sphere => BuildSphere(24, 16),
            PrimitiveMesh.Plane => BuildPlane(),
            PrimitiveMesh.Cylinder => BuildCylinder(24),
            _ => BuildCube()
        };

        Orient(vertices, indices);
        mesh = Mesh.Create(GpuContext.Current, vertices, indices);
        cache[type] = mesh;
        return mesh;
    }

    /// <summary>
    /// Oriente chaque triangle dans le sens horaire vu de l'extérieur (convention Unity, repère main gauche) :
    /// le produit vectoriel (v1 - v0) x (v2 - v0) doit alors pointer vers la normale.
    /// </summary>
    static void Orient(Vertex3D[] v, ushort[] idx)
    {
        for (int t = 0; t < idx.Length; t += 3)
        {
            var a = v[idx[t]]; var b = v[idx[t + 1]]; var c = v[idx[t + 2]];

            float e1x = b.PX - a.PX, e1y = b.PY - a.PY, e1z = b.PZ - a.PZ;
            float e2x = c.PX - a.PX, e2y = c.PY - a.PY, e2z = c.PZ - a.PZ;
            float cx = e1y * e2z - e1z * e2y;
            float cy = e1z * e2x - e1x * e2z;
            float cz = e1x * e2y - e1y * e2x;

            float nx = a.NX + b.NX + c.NX, ny = a.NY + b.NY + c.NY, nz = a.NZ + b.NZ + c.NZ;

            if (cx * nx + cy * ny + cz * nz < 0f)
                (idx[t + 1], idx[t + 2]) = (idx[t + 2], idx[t + 1]);
        }
    }

    static (Vertex3D[], ushort[]) BuildCube()
    {
        var verts = new List<Vertex3D>();
        var idx = new List<ushort>();

        // (normale, axe U, axe V) pour chacune des 6 faces
        (float nx, float ny, float nz, float ux, float uy, float uz, float vx, float vy, float vz)[] faces =
        [
            (0, 0, 1,   1, 0, 0,   0, 1, 0),   // +Z
            (0, 0, -1, -1, 0, 0,   0, 1, 0),   // -Z
            (1, 0, 0,   0, 0, -1,  0, 1, 0),   // +X
            (-1, 0, 0,  0, 0, 1,   0, 1, 0),   // -X
            (0, 1, 0,   1, 0, 0,   0, 0, -1),  // +Y
            (0, -1, 0,  1, 0, 0,   0, 0, 1),   // -Y
        ];

        foreach (var f in faces)
        {
            ushort start = (ushort)verts.Count;
            foreach (var (su, sv, u, v) in new[] { (-1, -1, 0f, 1f), (1, -1, 1f, 1f), (1, 1, 1f, 0f), (-1, 1, 0f, 0f) })
            {
                verts.Add(new Vertex3D(
                    0.5f * (f.nx + su * f.ux + sv * f.vx),
                    0.5f * (f.ny + su * f.uy + sv * f.vy),
                    0.5f * (f.nz + su * f.uz + sv * f.vz),
                    f.nx, f.ny, f.nz, u, v));
            }
            idx.AddRange([start, (ushort)(start + 1), (ushort)(start + 2), start, (ushort)(start + 2), (ushort)(start + 3)]);
        }

        return (verts.ToArray(), idx.ToArray());
    }

    static (Vertex3D[], ushort[]) BuildPlane()
    {
        // Plan 1 x 1 dans XZ, normale +Y
        var verts = new[]
        {
            new Vertex3D(-0.5f, 0, -0.5f, 0, 1, 0, 0, 1),
            new Vertex3D( 0.5f, 0, -0.5f, 0, 1, 0, 1, 1),
            new Vertex3D( 0.5f, 0,  0.5f, 0, 1, 0, 1, 0),
            new Vertex3D(-0.5f, 0,  0.5f, 0, 1, 0, 0, 0),
        };
        return (verts, [0, 1, 2, 0, 2, 3]);
    }

    static (Vertex3D[], ushort[]) BuildSphere(int segments, int rings)
    {
        var verts = new List<Vertex3D>();
        var idx = new List<ushort>();

        for (int r = 0; r <= rings; r++)
        {
            float phi = MathF.PI * r / rings;           // 0 (pôle haut) -> PI (pôle bas)
            float y = MathF.Cos(phi), ring = MathF.Sin(phi);

            for (int s = 0; s <= segments; s++)
            {
                float theta = 2f * MathF.PI * s / segments;
                float x = ring * MathF.Cos(theta), z = ring * MathF.Sin(theta);
                verts.Add(new Vertex3D(0.5f * x, 0.5f * y, 0.5f * z, x, y, z, (float)s / segments, (float)r / rings));
            }
        }

        int stride = segments + 1;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segments; s++)
            {
                ushort a = (ushort)(r * stride + s), b = (ushort)(a + 1);
                ushort c = (ushort)(a + stride), d = (ushort)(c + 1);
                idx.AddRange([a, b, c, b, d, c]);
            }

        return (verts.ToArray(), idx.ToArray());
    }

    static (Vertex3D[], ushort[]) BuildCylinder(int segments)
    {
        var verts = new List<Vertex3D>();
        var idx = new List<ushort>();

        // Flanc : un anneau haut et un anneau bas, normales radiales
        for (int s = 0; s <= segments; s++)
        {
            float theta = 2f * MathF.PI * s / segments;
            float x = MathF.Cos(theta), z = MathF.Sin(theta);
            float u = (float)s / segments;
            verts.Add(new Vertex3D(0.5f * x, 0.5f, 0.5f * z, x, 0, z, u, 0));
            verts.Add(new Vertex3D(0.5f * x, -0.5f, 0.5f * z, x, 0, z, u, 1));
        }
        for (int s = 0; s < segments; s++)
        {
            ushort t0 = (ushort)(s * 2), b0 = (ushort)(t0 + 1), t1 = (ushort)(t0 + 2), b1 = (ushort)(t0 + 3);
            idx.AddRange([t0, t1, b0, t1, b1, b0]);
        }

        // Disques haut (+Y) et bas (-Y)
        foreach (float ny in new[] { 1f, -1f })
        {
            ushort center = (ushort)verts.Count;
            verts.Add(new Vertex3D(0, 0.5f * ny, 0, 0, ny, 0, 0.5f, 0.5f));
            for (int s = 0; s <= segments; s++)
            {
                float theta = 2f * MathF.PI * s / segments;
                float x = MathF.Cos(theta), z = MathF.Sin(theta);
                verts.Add(new Vertex3D(0.5f * x, 0.5f * ny, 0.5f * z, 0, ny, 0, 0.5f + 0.5f * x, 0.5f + 0.5f * z));
            }
            for (int s = 0; s < segments; s++)
                idx.AddRange([center, (ushort)(center + 1 + s), (ushort)(center + 2 + s)]);
        }

        return (verts.ToArray(), idx.ToArray());
    }
}