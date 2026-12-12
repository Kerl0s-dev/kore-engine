using System.Runtime.InteropServices;
using SDL3;

namespace KoreEngine;

/// <summary>
/// Socle SDL_GPU de KoreEngine : device, fenêtre, command buffer de la frame et swapchain.
/// Remplace SDL_Renderer : une fenêtre ne peut être réclamée que par UN des deux.
/// </summary>
public sealed class GpuContext : IDisposable
{
    /// <summary>Instance unique (une fenêtre = un device). Utilisée par le chargement d'assets.</summary>
    public static GpuContext Current { get; private set; } = null!;

    public IntPtr Device { get; private set; }
    public IntPtr Window { get; }
    public SDL.GPUTextureFormat SwapchainFormat { get; private set; }

    /// <summary>Command buffer de la frame en cours (Zero hors frame).</summary>
    public IntPtr CommandBuffer { get; private set; }

    /// <summary>Texture de la swapchain de la frame en cours (Zero si fenêtre minimisée).</summary>
    public IntPtr SwapchainTexture { get; private set; }

    public int SwapchainWidth { get; private set; }
    public int SwapchainHeight { get; private set; }

    /// <summary>Vrai entre un BeginFrame() réussi et EndFrame().</summary>
    public bool InFrame => CommandBuffer != IntPtr.Zero && SwapchainTexture != IntPtr.Zero;

    public GpuContext(IntPtr window, bool debug = false)
    {
        Window = window;

        ShaderCross.Init();

        // KORE_GPU_DEBUG=1 active la couche de validation du pilote (D3D12 / Vulkan) : les erreurs d'usage de l'API GPU sont alors journalisées
        debug |= Environment.GetEnvironmentVariable("KORE_GPU_DEBUG") == "1";

        Device = SDL.CreateGPUDevice(ShaderCross.GetHLSLShaderFormats(), debugMode: debug, name: null);
        if (Device == IntPtr.Zero)
            throw new Exception($"Impossible de créer le device SDL_GPU : {SDL.GetError()}");

        if (!SDL.ClaimWindowForGPUDevice(Device, Window))
            throw new Exception($"Impossible d'associer la fenêtre au device GPU : {SDL.GetError()}");

        SwapchainFormat = SDL.GetGPUSwapchainTextureFormat(Device, Window);
        Current = this;

        Logger.Log($"[GPU] Driver : {SDL.GetGPUDeviceDriver(Device)}");
    }

    /// <summary>
    /// Acquiert le command buffer et la texture de swapchain.
    /// Retourne false si la fenêtre est minimisée : sauter le rendu de la frame.
    /// </summary>
    public bool BeginFrame()
    {
        CommandBuffer = SDL.AcquireGPUCommandBuffer(Device);

        if (!SDL.WaitAndAcquireGPUSwapchainTexture(CommandBuffer, Window, out var tex, out uint w, out uint h)
            || tex == IntPtr.Zero)
        {
            SDL.SubmitGPUCommandBuffer(CommandBuffer);
            CommandBuffer = IntPtr.Zero;
            SwapchainTexture = IntPtr.Zero;
            return false;
        }

        SwapchainTexture = tex;
        SwapchainWidth = (int)w;
        SwapchainHeight = (int)h;
        return true;
    }

    /// <summary>Soumet la frame (équivalent de Present).</summary>
    public void EndFrame()
    {
        if (CommandBuffer != IntPtr.Zero)
            SDL.SubmitGPUCommandBuffer(CommandBuffer);

        CommandBuffer = IntPtr.Zero;
        SwapchainTexture = IntPtr.Zero;
    }

    /// <summary>Efface la swapchain (passe de rendu vide avec LoadOp.Clear).</summary>
    public void ClearSwapchain(SDL.FColor color)
    {
        if (!InFrame) return;

        var target = new SDL.GPUColorTargetInfo
        {
            Texture = SwapchainTexture,
            ClearColor = color,
            LoadOp = SDL.GPULoadOp.Clear,
            StoreOp = SDL.GPUStoreOp.Store
        };

        var pass = SDL.BeginGPURenderPass(CommandBuffer, [target], 1, IntPtr.Zero);
        SDL.EndGPURenderPass(pass);
    }

    public void WaitIdle() => SDL.WaitForGPUIdle(Device);

    public void Dispose()
    {
        if (Device == IntPtr.Zero) return;

        SDL.WaitForGPUIdle(Device);
        SDL.ReleaseWindowFromGPUDevice(Device, Window);
        ShaderCross.Quit();
        SDL.DestroyGPUDevice(Device);
        Device = IntPtr.Zero;

        if (Current == this) Current = null!;
    }
}

/// <summary>HLSL -> SPIR-V -> shader natif (Vulkan / D3D12 / Metal) via SDL_shadercross.</summary>
public static class GpuShaderCompiler
{
    public static IntPtr FromHLSL(IntPtr device, string hlslCode, string entrypoint, ShaderCross.ShaderStage stage)
    {
        IntPtr sourcePtr = Marshal.StringToHGlobalAnsi(hlslCode);
        IntPtr entryPtr = Marshal.StringToHGlobalAnsi(entrypoint);
        IntPtr spirvPtr = IntPtr.Zero;

        try
        {
            var hlslInfo = new ShaderCross.HLSLInfo
            {
                Source = sourcePtr,
                Entrypoint = entryPtr,
                ShaderStage = stage
            };

            spirvPtr = ShaderCross.CompileSPIRVFromHLSL(ref hlslInfo, out nuint spirvSize);
            if (spirvPtr == IntPtr.Zero)
                throw new Exception($"Erreur de compilation HLSL ({stage}) : {SDL.GetError()}");

            IntPtr metadataPtr = ShaderCross.ReflectGraphicsSPIRV(spirvPtr, spirvSize, 0);
            if (metadataPtr == IntPtr.Zero)
                throw new Exception($"Erreur de réflexion SPIR-V ({stage}) : {SDL.GetError()}");

            var metadata = Marshal.PtrToStructure<ShaderCross.GraphicsShaderMetadata>(metadataPtr);
            var resourceInfo = metadata.ResourceInfo;
            SDL.Free(metadataPtr);

            var spirvInfo = new ShaderCross.SPIRVInfo
            {
                ByteCode = spirvPtr,
                ByteCodeSize = spirvSize,
                Entrypoint = entryPtr,
                ShaderStage = stage
            };

            return ShaderCross.CompileGraphicsShaderFromSPIRV(device, ref spirvInfo, ref resourceInfo, 0);
        }
        finally
        {
            if (spirvPtr != IntPtr.Zero) SDL.Free(spirvPtr);
            Marshal.FreeHGlobal(sourcePtr);
            Marshal.FreeHGlobal(entryPtr);
        }
    }

    /// <summary>
    /// Variante "native" utilisée par SpriteBatch et par Shader : sur D3D12 le HLSL est compilé directement en DXIL
    /// (les sémantiques COLOR0 / TEXCOORD0 sont conservées d'un étage à l'autre), sinon en SPIR-V.
    /// Passer par SPIR-V -> HLSL -> DXIL renommerait les sémantiques d'interface (TEXCOORD0/1) et casserait
    /// l'appariement entre le vertex shader du batch et les fragment shaders utilisateur.
    /// Retourne aussi le nombre de samplers / uniform buffers déclarés (réflexion SPIR-V).
    /// </summary>
    public static (IntPtr Shader, uint NumSamplers, uint NumUniformBuffers) FromHLSLNative(
        IntPtr device, string hlslCode, string entrypoint, ShaderCross.ShaderStage stage, string includeDir = "")
    {
        IntPtr srcPtr = Marshal.StringToCoTaskMemUTF8(hlslCode);
        IntPtr entryPtr = Marshal.StringToCoTaskMemUTF8(entrypoint);
        IntPtr dirPtr = Marshal.StringToCoTaskMemUTF8(includeDir);
        IntPtr spirv = IntPtr.Zero;
        IntPtr dxil = IntPtr.Zero;

        try
        {
            var info = new ShaderCross.HLSLInfo
            {
                Source = srcPtr,
                Entrypoint = entryPtr,
                IncludeDir = dirPtr,
                Defines = IntPtr.Zero,
                ShaderStage = stage,
                Props = 0
            };

            // SPIR-V : réflexion des ressources, et bytecode du backend Vulkan
            spirv = ShaderCross.CompileSPIRVFromHLSL(ref info, out UIntPtr spirvSize);
            if (spirv == IntPtr.Zero)
                throw new Exception($"Compilation HLSL ({stage}) : {SDL.GetError()}");

            IntPtr metaPtr = ShaderCross.ReflectGraphicsSPIRV(spirv, spirvSize, 0);
            if (metaPtr == IntPtr.Zero)
                throw new Exception($"Réflexion SPIR-V ({stage}) : {SDL.GetError()}");

            var resources = Marshal.PtrToStructure<ShaderCross.GraphicsShaderMetadata>(metaPtr).ResourceInfo;
            SDL.Free(metaPtr);

            IntPtr gpuShader;
            var formats = SDL.GetGPUShaderFormats(device);

            if ((formats & SDL.GPUShaderFormat.DXIL) != 0)
            {
                dxil = ShaderCross.CompileDXILFromHLSL(in info, out UIntPtr dxilSize);
                if (dxil == IntPtr.Zero)
                    throw new Exception($"Compilation DXIL ({stage}) : {SDL.GetError()}");

                var ci = new SDL.GPUShaderCreateInfo
                {
                    CodeSize = dxilSize,
                    Code = dxil,
                    _entrypoint = entryPtr,
                    Format = SDL.GPUShaderFormat.DXIL,
                    Stage = stage == ShaderCross.ShaderStage.Vertex ? SDL.GPUShaderStage.Vertex : SDL.GPUShaderStage.Fragment,
                    NumSamplers = resources.NumSamplers,
                    NumStorageTextures = resources.NumStorageTextures,
                    NumStorageBuffers = resources.NumStorageBuffers,
                    NumUniformBuffers = resources.NumUniformBuffers,
                    Props = 0
                };
                gpuShader = SDL.CreateGPUShader(device, in ci);
            }
            else
            {
                var spvInfo = new ShaderCross.SPIRVInfo
                {
                    ByteCode = spirv,
                    ByteCodeSize = spirvSize,
                    Entrypoint = entryPtr,
                    ShaderStage = stage,
                    Props = 0
                };
                gpuShader = ShaderCross.CompileGraphicsShaderFromSPIRV(device, ref spvInfo, ref resources, 0);
            }

            if (gpuShader == IntPtr.Zero)
                throw new Exception($"Création du shader GPU ({stage}) : {SDL.GetError()}");

            return (gpuShader, resources.NumSamplers, resources.NumUniformBuffers);
        }
        finally
        {
            if (spirv != IntPtr.Zero) SDL.Free(spirv);
            if (dxil != IntPtr.Zero) SDL.Free(dxil);
            Marshal.FreeCoTaskMem(srcPtr);
            Marshal.FreeCoTaskMem(entryPtr);
            Marshal.FreeCoTaskMem(dirPtr);
        }
    }
}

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
    bool isCube;   // cubemap : 6 faces, échantillonnée par direction (skybox)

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
        byte[] pixels = SurfaceToRgba(surface, out int width, out int height);
        return FromRgba(ctx, pixels, width, height, pixelArt, repeat);
    }

    /// <summary>Octets R,G,B,A d'une SDL_Surface (non détruite ici).</summary>
    static byte[] SurfaceToRgba(IntPtr surface, out int width, out int height)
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

            width = s.Width;
            height = s.Height;
            return pixels;
        }
        finally
        {
            SDL.DestroySurface(rgba);
        }
    }

    /// <summary>
    /// Cubemap RGBA 8 bits depuis 6 images (.png / .bmp) carrées et de même taille, dans l'ordre +X, -X, +Y, -Y, +Z, -Z.
    /// Sert à la skybox : on l'échantillonne avec une direction, pas avec des UV.
    /// </summary>
    public static GpuTexture CreateCubemap(GpuContext ctx, IReadOnlyList<string> facePaths)
    {
        if (facePaths.Count != 6)
            throw new ArgumentException("Un cubemap a besoin de 6 faces.");

        var faces = new byte[6][];
        int size = 0;

        for (int i = 0; i < 6; i++)
        {
            string path = facePaths[i];
            IntPtr surface = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".png" => SDL.LoadPNG(path),
                ".bmp" => SDL.LoadBMP(path),
                _ => IntPtr.Zero
            };

            if (surface == IntPtr.Zero)
                throw new Exception($"Impossible de charger la face '{path}' : {SDL.GetError()}");

            try
            {
                faces[i] = SurfaceToRgba(surface, out int width, out int height);

                if (width != height)
                    throw new Exception($"La face '{path}' n'est pas carrée ({width}x{height}).");
                if (i == 0) size = width;
                else if (width != size)
                    throw new Exception($"La face '{path}' fait {width}x{height} : les 6 faces doivent avoir la même taille ({size}x{size}).");
            }
            finally
            {
                SDL.DestroySurface(surface);
            }
        }

        var tex = new GpuTexture(ctx, false, false, false) { isCube = true, layers = 6 };
        tex.Allocate(size, size);

        try { tex.UploadFaces(faces); }
        catch { tex.Dispose(); throw; }

        return tex;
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
            Type = isCube ? SDL.GPUTextureType.TextureTypeCube
                 : layers > 1 ? SDL.GPUTextureType.TextureType2DArray : SDL.GPUTextureType.TextureType2D,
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

    /// <summary>Envoie les 6 faces d'un cubemap en une seule copie (une couche par face).</summary>
    unsafe void UploadFaces(byte[][] faces)
    {
        var device = ctx.Device;
        uint faceBytes = (uint)faces[0].Length;

        var transfer = SDL.CreateGPUTransferBuffer(device, new SDL.GPUTransferBufferCreateInfo
        {
            Usage = SDL.GPUTransferBufferUsage.Upload,
            Size = faceBytes * 6
        });

        IntPtr mapped = SDL.MapGPUTransferBuffer(device, transfer, cycle: false);
        for (int i = 0; i < 6; i++)
            fixed (byte* p = faces[i])
                Buffer.MemoryCopy(p, (byte*)mapped + i * faceBytes, faceBytes, faceBytes);
        SDL.UnmapGPUTransferBuffer(device, transfer);

        var cmd = SDL.AcquireGPUCommandBuffer(device);
        var copyPass = SDL.BeginGPUCopyPass(cmd);
        for (int i = 0; i < 6; i++)
        {
            SDL.UploadToGPUTexture(copyPass,
                new SDL.GPUTextureTransferInfo
                {
                    TransferBuffer = transfer,
                    Offset = (uint)(i * faceBytes),
                    PixelsPerRow = (uint)Width,
                    RowsPerLayer = (uint)Height
                },
                new SDL.GPUTextureRegion
                {
                    Texture = Handle,
                    Layer = (uint)i,
                    W = (uint)Width,
                    H = (uint)Height,
                    D = 1
                },
                cycle: false);
        }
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

/// <summary>
/// Render-to-texture (viewports Scene / Game / UI / aperçu d'animation) sur une GpuTexture.
/// Texture = GpuTexture.Handle : à passer tel quel à ImGui.Image.
/// Pendant BeginRender..EndRender, les draws du Renderer ciblent cette texture.
/// </summary>
public class RenderTexture
{
    readonly Renderer renderer;
    GpuTexture target;

    /// <summary>Buffer de profondeur de cette cible (créé à la première passe 3D).</summary>
    internal TargetDepth Depth { get; } = new();

    public IntPtr Texture => target.Handle;
    public int Width => target.Width;
    public int Height => target.Height;

    public RenderTexture(Renderer renderer, int width, int height)
    {
        this.renderer = renderer;
        target = GpuTexture.CreateRenderTarget(renderer.Gpu, Math.Max(1, width), Math.Max(1, height), pixelArt: true);
    }

    public void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        if (width == Width && height == Height) return;

        renderer.Flush(); // rien ne doit rester en attente vers l'ancienne texture
        target.Resize(width, height); // l'ancienne est libérée par SDL une fois les frames en vol terminées
    }

    /// <summary>Lie la texture comme cible et l'efface en transparent (composition propre dans ImGui).</summary>
    public void BeginRender()
    {
        renderer.CurrentTarget = this; // vide le batch de la cible précédente
        Clear(new SDL.FColor { R = 0, G = 0, B = 0, A = 0 });
    }

    /// <summary>Envoie les draws en attente vers cette texture, puis revient à l'écran.</summary>
    public void EndRender()
    {
        renderer.CurrentTarget = null; // vide le batch vers cette texture avant de changer de cible
        renderer.RenderScale = 1f;
    }

    /// <summary>Efface la texture avec une passe de rendu vide.</summary>
    internal void Clear(SDL.FColor color)
    {
        var gpu = renderer.Gpu;
        if (!gpu.InFrame) return;

        Depth.Cleared = false; // cible effacée : la profondeur le sera avec la prochaine passe 3D

        var info = new SDL.GPUColorTargetInfo
        {
            Texture = target.Handle,
            ClearColor = color,
            LoadOp = SDL.GPULoadOp.Clear,
            StoreOp = SDL.GPUStoreOp.Store
        };

        var pass = SDL.BeginGPURenderPass(gpu.CommandBuffer, [info], 1, IntPtr.Zero);
        SDL.EndGPURenderPass(pass);
    }

    public void Destroy()
    {
        target.Dispose();
        Depth.Texture?.Dispose();
    }
}
