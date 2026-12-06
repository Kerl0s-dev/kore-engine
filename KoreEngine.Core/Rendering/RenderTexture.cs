using SDL3;

namespace KoreEngine;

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