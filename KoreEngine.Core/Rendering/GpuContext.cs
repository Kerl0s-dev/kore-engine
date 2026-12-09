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