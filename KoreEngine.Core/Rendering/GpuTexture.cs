using SDL3;

namespace KoreEngine;

/// <summary>
/// Texture GPU + sampler. Sert aux sprites, polices, render targets (viewports, post-process).
/// Le Handle est utilisable comme TextureId ImGui : ImGuiBackend retrouve le sampler via FromHandle.
/// </summary>
public sealed class GpuTexture : IDisposable
{
    static readonly Dictionary<IntPtr, GpuTexture> registry = new();

    /// <summary>Retrouve la GpuTexture d'un handle (utilisé par le backend ImGui).</summary>
    public static GpuTexture? FromHandle(IntPtr handle) =>
        registry.TryGetValue(handle, out var t) ? t : null;

    readonly GpuContext ctx;
    bool pixelArt;
    readonly bool repeat;

    public IntPtr Handle { get; private set; }
    public IntPtr Sampler { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public bool IsRenderTarget { get; }
    public bool IsDepth { get; private set; }

    // Cible couleur au format particulier (cartes d'ombre) et nombre de couches (tableau de textures)
    SDL.GPUTextureFormat? customFormat;
    int layers = 1;

    GpuTexture(GpuContext ctx, bool renderTarget, bool pixelArt, bool repeat)
    {
        this.ctx = ctx;
        IsRenderTarget = renderTarget;
        this.pixelArt = pixelArt;
        this.repeat = repeat;
    }

    // ---------------------------------------------------------------
    // Création
    // ---------------------------------------------------------------

    /// <summary>Texture RGBA 8 bits par canal (octets dans l'ordre R, G, B, A).</summary>
    public static unsafe GpuTexture FromRgba(GpuContext ctx, ReadOnlySpan<byte> rgba, int width, int height,
        bool pixelArt = false, bool repeat = false)
    {
        var tex = new GpuTexture(ctx, false, pixelArt, repeat);
        tex.Allocate(width, height);

        fixed (byte* p = rgba)
            tex.Upload((IntPtr)p, (uint)rgba.Length);

        return tex;
    }

    /// <summary>Texture cible de rendu, également échantillonnable (viewport Scene/Game, post-process).</summary>
    public static GpuTexture CreateRenderTarget(GpuContext ctx, int width, int height, bool pixelArt = true)
    {
        var tex = new GpuTexture(ctx, true, pixelArt, false);
        tex.Allocate(width, height);
        return tex;
    }

    public static GpuTexture FromFile(GpuContext ctx, string path, bool pixelArt = false, bool repeat = false)
    {
        IntPtr surface = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => SDL.LoadPNG(path),
            ".bmp" => SDL.LoadBMP(path),
            _ => IntPtr.Zero
        };

        if (surface == IntPtr.Zero)
            throw new Exception($"Impossible de charger la texture '{path}' : {SDL.GetError()}");

        try { return FromSurface(ctx, surface, pixelArt, repeat); }
        finally { SDL.DestroySurface(surface); }
    }

    /// <summary>Crée une texture depuis une SDL_Surface (non détruite ici : l'appelant en reste propriétaire).</summary>
    public static GpuTexture FromSurface(GpuContext ctx, IntPtr surface, bool pixelArt = false, bool repeat = false)
    {
        // ABGR8888 = octets R,G,B,A en mémoire (little-endian), comme déjà utilisé par Renderer.LoadTexture.
        IntPtr rgba = SDL.ConvertSurface(surface, SDL.PixelFormat.ABGR8888);
        if (rgba == IntPtr.Zero)
            throw new Exception($"Conversion RGBA impossible : {SDL.GetError()}");

        try
        {
            var s = System.Runtime.InteropServices.Marshal.PtrToStructure<SDL.Surface>(rgba);
            var pixels = new byte[s.Width * s.Height * 4];

            // Copie ligne à ligne : le pitch de la surface peut être plus grand que Width * 4.
            for (int y = 0; y < s.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(s.Pixels + y * s.Pitch, pixels, y * s.Width * 4, s.Width * 4);

            return FromRgba(ctx, pixels, s.Width, s.Height, pixelArt, repeat);
        }
        finally
        {
            SDL.DestroySurface(rgba);
        }
    }

    // ---------------------------------------------------------------
    // Utilitaires sur un handle brut (les assets exposent des IntPtr)
    // ---------------------------------------------------------------

    public static bool GetSize(IntPtr handle, out int width, out int height)
    {
        var t = FromHandle(handle);
        width = t?.Width ?? 0;
        height = t?.Height ?? 0;
        return t != null;
    }

    /// <summary>Filtrage nearest (pixels nets) ou linéaire (lissé) : recrée le sampler.</summary>
    public static void SetFilter(IntPtr handle, bool nearest)
    {
        var t = FromHandle(handle);
        if (t == null || t.pixelArt == nearest) return;

        SDL.ReleaseGPUSampler(t.ctx.Device, t.Sampler);
        t.pixelArt = nearest;
        t.Sampler = t.CreateSampler();
    }

    public static void Destroy(IntPtr handle) => FromHandle(handle)?.Dispose();

    /// <summary>
    /// Carte d'ombre : une (ou "layers") image(s) carrée(s) de flottants 32 bits, à la fois cible de rendu et texture échantillonnable.
    /// Filtrage "nearest" : on compare les valeurs nous-mêmes dans le shader.
    /// </summary>
    public static GpuTexture CreateShadowTarget(GpuContext ctx, int size, int layers)
    {
        var tex = new GpuTexture(ctx, true, true, false) { customFormat = SDL.GPUTextureFormat.R32Float, layers = Math.Max(1, layers) };
        tex.Allocate(size, size);
        return tex;
    }

    /// <summary>Buffer de profondeur D32 (même taille que la cible couleur associée).</summary>
    public static GpuTexture CreateDepth(GpuContext ctx, int width, int height)
    {
        var tex = new GpuTexture(ctx, true, true, false) { IsDepth = true };
        tex.Allocate(width, height);
        return tex;
    }

    // ---------------------------------------------------------------
    // Redimensionnement (render targets uniquement)
    // ---------------------------------------------------------------

    public void Resize(int width, int height)
    {
        if (!IsRenderTarget) throw new InvalidOperationException("Resize n'est valable que pour un render target.");
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == Width && height == Height) return;

        Release();
        Allocate(width, height);
    }

    // ---------------------------------------------------------------
    // Interne
    // ---------------------------------------------------------------

    void Allocate(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);

        var usage = SDL.GPUTextureUsageFlags.Sampler;
        if (IsDepth) usage |= SDL.GPUTextureUsageFlags.DepthStencilTarget;
        else if (IsRenderTarget) usage |= SDL.GPUTextureUsageFlags.ColorTarget;

        Handle = SDL.CreateGPUTexture(ctx.Device, new SDL.GPUTextureCreateInfo
        {
            Type = layers > 1 ? SDL.GPUTextureType.TextureType2DArray : SDL.GPUTextureType.TextureType2D,
            // Les render targets utilisent le format de la swapchain : un seul format de pipeline pour tout le rendu 2D.
            Format = IsDepth ? SDL.GPUTextureFormat.D32Float
                   : customFormat ?? (IsRenderTarget ? ctx.SwapchainFormat : SDL.GPUTextureFormat.R8G8B8A8Unorm),
            Usage = usage,
            Width = (uint)Width,
            Height = (uint)Height,
            LayerCountOrDepth = (uint)layers,
            NumLevels = 1
        });

        if (Handle == IntPtr.Zero)
            throw new Exception($"Création de texture GPU impossible ({Width}x{Height}) : {SDL.GetError()}");

        Sampler = CreateSampler();

        registry[Handle] = this;
    }

    IntPtr CreateSampler()
    {
        var filter = pixelArt ? SDL.GPUFilter.Nearest : SDL.GPUFilter.Linear;
        var address = repeat ? SDL.GPUSamplerAddressMode.Repeat : SDL.GPUSamplerAddressMode.ClampToEdge;

        return SDL.CreateGPUSampler(ctx.Device, new SDL.GPUSamplerCreateInfo
        {
            MinFilter = filter,
            MagFilter = filter,
            MipmapMode = SDL.GPUSamplerMipmapMode.Nearest,
            AddressModeU = address,
            AddressModeV = address,
            AddressModeW = address
        });
    }

    void Upload(IntPtr pixels, uint byteCount)
    {
        var device = ctx.Device;

        var transfer = SDL.CreateGPUTransferBuffer(device, new SDL.GPUTransferBufferCreateInfo
        {
            Usage = SDL.GPUTransferBufferUsage.Upload,
            Size = byteCount
        });

        IntPtr mapped = SDL.MapGPUTransferBuffer(device, transfer, cycle: false);
        unsafe { Buffer.MemoryCopy((void*)pixels, (void*)mapped, byteCount, byteCount); }
        SDL.UnmapGPUTransferBuffer(device, transfer);

        // Command buffer dédié, soumis tout de suite : le chargement peut avoir lieu hors frame.
        var cmd = SDL.AcquireGPUCommandBuffer(device);
        var copyPass = SDL.BeginGPUCopyPass(cmd);
        SDL.UploadToGPUTexture(copyPass,
            new SDL.GPUTextureTransferInfo
            {
                TransferBuffer = transfer,
                Offset = 0,
                PixelsPerRow = (uint)Width,
                RowsPerLayer = (uint)Height
            },
            new SDL.GPUTextureRegion
            {
                Texture = Handle,
                W = (uint)Width,
                H = (uint)Height,
                D = 1
            },
            cycle: false);
        SDL.EndGPUCopyPass(copyPass);
        SDL.SubmitGPUCommandBuffer(cmd);

        SDL.ReleaseGPUTransferBuffer(device, transfer);
    }

    void Release()
    {
        if (Handle == IntPtr.Zero) return;

        registry.Remove(Handle);
        SDL.ReleaseGPUSampler(ctx.Device, Sampler);
        SDL.ReleaseGPUTexture(ctx.Device, Handle);
        Handle = IntPtr.Zero;
        Sampler = IntPtr.Zero;
    }

    public void Dispose() => Release();
}