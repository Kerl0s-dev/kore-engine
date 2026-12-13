// Editor/ImGuiBackend.cs
using ImGuiNET;
using SDL3;
using System.Runtime.InteropServices;

namespace KoreEngine;

/// <summary>
/// Backend ImGui sur SDL_GPU : texture de police GPU, un pipeline alpha-blendé,
/// vertex/index buffers dynamiques et un scissor par commande de dessin.
/// Les TextureId ImGui sont des GpuTexture.Handle (le sampler est retrouvé via GpuTexture.FromHandle).
/// </summary>
public class ImGuiBackend
{
    readonly GpuContext ctx;
    GpuTexture? fontTexture;
    bool initialized = false;

    IntPtr pipeline;
    IntPtr vertexBuffer, indexBuffer, transferBuffer;
    uint vertexCapacity, indexCapacity, transferCapacity;

    const string FontFile = "RobotoMono-VariableFont_wght.ttf";

    const string VertexShaderHLSL = @"
        cbuffer Uniforms : register(b0, space1)
        {
            float4 ScaleTranslate; // xy = échelle, zw = translation (pixels ImGui -> NDC)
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
            float2 UV  : TEXCOORD0;
            float4 Col : TEXCOORD1;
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
            float2 UV  : TEXCOORD0;
            float4 Col : TEXCOORD1;
        };

        float4 main(PSInput input) : SV_Target0
        {
            return input.Col * Tex.Sample(Samp, input.UV);
        }";

    public ImGuiBackend(GpuContext ctx)
    {
        this.ctx = ctx;
        CreatePipeline();
    }

    unsafe void CreatePipeline()
    {
        IntPtr vs = GpuShaderCompiler.FromHLSL(ctx.Device, VertexShaderHLSL, "main", ShaderCross.ShaderStage.Vertex);
        IntPtr fs = GpuShaderCompiler.FromHLSL(ctx.Device, FragmentShaderHLSL, "main", ShaderCross.ShaderStage.Fragment);

        var colorTarget = new SDL.GPUColorTargetDescription
        {
            Format = ctx.SwapchainFormat,
            BlendState = new SDL.GPUColorTargetBlendState
            {
                EnableBlend = true,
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
            Pitch = (uint)sizeof(ImDrawVert),
            InputRate = SDL.GPUVertexInputRate.Vertex
        };

        SDL.GPUVertexAttribute[] attributes =
        [
            new() { Location = 0, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float2,     Offset = 0  }, // pos
            new() { Location = 1, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Float2,     Offset = 8  }, // uv
            new() { Location = 2, BufferSlot = 0, Format = SDL.GPUVertexElementFormat.Ubyte4Norm, Offset = 16 }, // col (R en octet de poids faible)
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
                    CullMode = SDL.GPUCullMode.None,
                    FrontFace = SDL.GPUFrontFace.CounterClockwise
                },
                TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo
                {
                    ColorTargetDescriptions = (IntPtr)(&colorTarget),
                    NumColorTargets = 1
                }
            };

            pipeline = SDL.CreateGPUGraphicsPipeline(ctx.Device, in info);
        }

        SDL.ReleaseGPUShader(ctx.Device, vs);
        SDL.ReleaseGPUShader(ctx.Device, fs);

        if (pipeline == IntPtr.Zero)
            throw new Exception($"Pipeline ImGui impossible à créer : {SDL.GetError()}");
    }

    public void Init(int windowWidth, int windowHeight)
    {
        ImGui.CreateContext();
        var io = ImGui.GetIO();

        io.DisplaySize = new System.Numerics.Vector2(windowWidth, windowHeight);
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;

        // Active le docking
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;

        ImGui.StyleColorsDark();
        BuildFontAtlas();
        initialized = true;
    }

    unsafe void BuildFontAtlas()
    {
        var io = ImGui.GetIO();

        io.Fonts.Clear();

        // Police principale — couvre le Latin étendu (accents français inclus)
        // que la police par défaut d'ImGui ne gère pas correctement.
        string mainFontPath = Path.Combine(AppContext.BaseDirectory, "Fonts", FontFile);
        if (File.Exists(mainFontPath))
            io.Fonts.AddFontFromFileTTF(mainFontPath, 16f, IntPtr.Zero, io.Fonts.GetGlyphRangesDefault());
        else
            io.Fonts.AddFontDefault(); // fallback si la police système est introuvable

        io.Fonts.GetTexDataAsRGBA32(out IntPtr pixels, out int width, out int height, out int bytesPerPixel);

        fontTexture?.Dispose();
        fontTexture = GpuTexture.FromRgba(ctx,
            new ReadOnlySpan<byte>((void*)pixels, width * height * bytesPerPixel),
            width, height, pixelArt: false);

        io.Fonts.SetTexID(fontTexture.Handle);
        io.Fonts.ClearTexData();
    }

    public void NewFrame(int windowWidth, int windowHeight)
    {
        if (!initialized) return;

        var io = ImGui.GetIO();
        io.DisplaySize = new System.Numerics.Vector2(windowWidth, windowHeight);
        // Temps réel écoulé depuis la frame précédente (Time.deltaTime est calculé juste avant, dans la boucle principale).
        // Borné à 0.1 s : après un blocage (chargement, déplacement de la fenêtre), ImGui ne doit pas recevoir un énorme pas de temps.
        io.DeltaTime = Math.Clamp(Time.deltaTime, 0.0001f, 0.1f);

        ImGui.NewFrame();
    }

    public void HandleEvent(SDL.Event e)
    {
        if (!initialized) return;
        var io = ImGui.GetIO();

        switch ((SDL.EventType)e.Type)
        {
            case SDL.EventType.MouseMotion:
                io.AddMousePosEvent(e.Motion.X, e.Motion.Y);
                break;

            case SDL.EventType.MouseButtonDown:
            case SDL.EventType.MouseButtonUp:
                bool down = e.Type == (uint)SDL.EventType.MouseButtonDown;
                int btn = e.Button.Button switch
                {
                    1 => 0, // gauche
                    2 => 2, // milieu
                    3 => 1, // droite
                    _ => -1
                };
                if (btn >= 0) io.AddMouseButtonEvent(btn, down);
                break;

            case SDL.EventType.MouseWheel:
                io.AddMouseWheelEvent(e.Wheel.X, e.Wheel.Y);
                break;

            case SDL.EventType.KeyDown:
            case SDL.EventType.KeyUp:
                bool keyDown = e.Type == (uint)SDL.EventType.KeyDown;
                io.AddKeyEvent(SDLKeycodeToImGui(e.Key.Key), keyDown);
                io.AddKeyEvent(ImGuiKey.ModCtrl, (e.Key.Mod & SDL.Keymod.Ctrl) != 0);
                io.AddKeyEvent(ImGuiKey.ModShift, (e.Key.Mod & SDL.Keymod.Shift) != 0);
                io.AddKeyEvent(ImGuiKey.ModAlt, (e.Key.Mod & SDL.Keymod.Alt) != 0);
                break;

            case SDL.EventType.TextInput:
                unsafe
                {
                    io.AddInputCharactersUTF8(Marshal.PtrToStringUTF8(e.Text.Text) ?? "");
                }
                break;
        }
    }

    public void Render()
    {
        if (!initialized) return;

        // ImGui.Render() doit toujours être appelé pour clore la frame ImGui,
        // même si la fenêtre est minimisée (pas de swapchain) et qu'on ne dessine rien.
        ImGui.Render();
        var drawData = ImGui.GetDrawData();

        if (ctx.InFrame)
            RenderDrawData(drawData);
    }

    void EnsureBuffers(uint vertexBytes, uint indexBytes)
    {
        var device = ctx.Device;

        if (vertexBuffer == IntPtr.Zero || vertexCapacity < vertexBytes)
        {
            if (vertexBuffer != IntPtr.Zero) SDL.ReleaseGPUBuffer(device, vertexBuffer);
            vertexCapacity = (uint)Math.Max(vertexBytes + vertexBytes / 2, 64 * 1024);
            vertexBuffer = SDL.CreateGPUBuffer(device, new SDL.GPUBufferCreateInfo
            {
                Usage = SDL.GPUBufferUsageFlags.Vertex,
                Size = vertexCapacity
            });
        }

        if (indexBuffer == IntPtr.Zero || indexCapacity < indexBytes)
        {
            if (indexBuffer != IntPtr.Zero) SDL.ReleaseGPUBuffer(device, indexBuffer);
            indexCapacity = (uint)Math.Max(indexBytes + indexBytes / 2, 32 * 1024);
            indexBuffer = SDL.CreateGPUBuffer(device, new SDL.GPUBufferCreateInfo
            {
                Usage = SDL.GPUBufferUsageFlags.Index,
                Size = indexCapacity
            });
        }

        uint transferNeeded = vertexBytes + indexBytes;
        if (transferBuffer == IntPtr.Zero || transferCapacity < transferNeeded)
        {
            if (transferBuffer != IntPtr.Zero) SDL.ReleaseGPUTransferBuffer(device, transferBuffer);
            transferCapacity = (uint)Math.Max(transferNeeded + transferNeeded / 2, 96 * 1024);
            transferBuffer = SDL.CreateGPUTransferBuffer(device, new SDL.GPUTransferBufferCreateInfo
            {
                Usage = SDL.GPUTransferBufferUsage.Upload,
                Size = transferCapacity
            });
        }
    }

    unsafe void RenderDrawData(ImDrawDataPtr drawData)
    {
        if (drawData.CmdListsCount == 0 || drawData.TotalVtxCount == 0) return;

        var device = ctx.Device;
        var cmdBuf = ctx.CommandBuffer;

        // Les coordonnées ImGui sont en pixels logiques ; la swapchain est en pixels physiques.
        // Les sommets passent par la projection (NDC), seul le scissor a besoin de ce facteur.
        float fbScaleX = drawData.DisplaySize.X > 0 ? ctx.SwapchainWidth / drawData.DisplaySize.X : 1f;
        float fbScaleY = drawData.DisplaySize.Y > 0 ? ctx.SwapchainHeight / drawData.DisplaySize.Y : 1f;

        uint vertexBytes = (uint)(drawData.TotalVtxCount * sizeof(ImDrawVert));
        uint indexBytes = (uint)(drawData.TotalIdxCount * sizeof(ushort));
        EnsureBuffers(vertexBytes, indexBytes);

        // ---- Copie CPU -> transfer buffer : sommets d'abord, indices ensuite ----
        IntPtr mapped = SDL.MapGPUTransferBuffer(device, transferBuffer, cycle: true);
        byte* vtxDst = (byte*)mapped;
        byte* idxDst = (byte*)mapped + vertexBytes;

        for (int n = 0; n < drawData.CmdListsCount; n++)
        {
            var cmdList = drawData.CmdLists[n];

            uint vb = (uint)(cmdList.VtxBuffer.Size * sizeof(ImDrawVert));
            uint ib = (uint)(cmdList.IdxBuffer.Size * sizeof(ushort));

            Buffer.MemoryCopy((void*)cmdList.VtxBuffer.Data, vtxDst, vb, vb);
            Buffer.MemoryCopy((void*)cmdList.IdxBuffer.Data, idxDst, ib, ib);

            vtxDst += vb;
            idxDst += ib;
        }
        SDL.UnmapGPUTransferBuffer(device, transferBuffer);

        // ---- Transfer buffer -> buffers GPU ----
        var copyPass = SDL.BeginGPUCopyPass(cmdBuf);
        SDL.UploadToGPUBuffer(copyPass,
            new SDL.GPUTransferBufferLocation { TransferBuffer = transferBuffer, Offset = 0 },
            new SDL.GPUBufferRegion { Buffer = vertexBuffer, Offset = 0, Size = vertexBytes },
            cycle: true);
        SDL.UploadToGPUBuffer(copyPass,
            new SDL.GPUTransferBufferLocation { TransferBuffer = transferBuffer, Offset = vertexBytes },
            new SDL.GPUBufferRegion { Buffer = indexBuffer, Offset = 0, Size = indexBytes },
            cycle: true);
        SDL.EndGPUCopyPass(copyPass);

        // ---- Passe de rendu par-dessus la swapchain (LoadOp.Load : on garde ce qui est déjà dessiné) ----
        var target = new SDL.GPUColorTargetInfo
        {
            Texture = ctx.SwapchainTexture,
            LoadOp = SDL.GPULoadOp.Load,
            StoreOp = SDL.GPUStoreOp.Store
        };
        var pass = SDL.BeginGPURenderPass(cmdBuf, [target], 1, IntPtr.Zero);

        SDL.BindGPUGraphicsPipeline(pass, pipeline);
        SDL.BindGPUVertexBuffers(pass, 0, [new SDL.GPUBufferBinding { Buffer = vertexBuffer, Offset = 0 }], 1);
        SDL.BindGPUIndexBuffer(pass, new SDL.GPUBufferBinding { Buffer = indexBuffer, Offset = 0 },
            SDL.GPUIndexElementSize.IndexElementSize16Bit);

        // Pixels ImGui -> NDC : x' = x * 2/W - 1 - L*2/W ; y' = 1 + T*2/H - y * 2/H
        float L = drawData.DisplayPos.X, T = drawData.DisplayPos.Y;
        float W = drawData.DisplaySize.X, H = drawData.DisplaySize.Y;
        float* scaleTranslate = stackalloc float[4]
        {
            2f / W, -2f / H,
            -1f - L * 2f / W, 1f + T * 2f / H
        };
        SDL.PushGPUVertexUniformData(cmdBuf, 0, (IntPtr)scaleTranslate, 16);

        int vtxBase = 0, idxBase = 0;
        IntPtr lastTexture = IntPtr.Zero;

        for (int n = 0; n < drawData.CmdListsCount; n++)
        {
            var cmdList = drawData.CmdLists[n];

            for (int i = 0; i < cmdList.CmdBuffer.Size; i++)
            {
                var cmd = cmdList.CmdBuffer[i];

                if (cmd.UserCallback != IntPtr.Zero) continue;

                // Clip rect -> scissor en pixels physiques, borné à la swapchain
                float x0 = Math.Max(0f, (cmd.ClipRect.X - L) * fbScaleX);
                float y0 = Math.Max(0f, (cmd.ClipRect.Y - T) * fbScaleY);
                float x1 = Math.Min(ctx.SwapchainWidth, (cmd.ClipRect.Z - L) * fbScaleX);
                float y1 = Math.Min(ctx.SwapchainHeight, (cmd.ClipRect.W - T) * fbScaleY);
                if (x1 <= x0 || y1 <= y0) continue;

                var scissor = new SDL.Rect { X = (int)x0, Y = (int)y0, W = (int)(x1 - x0), H = (int)(y1 - y0) };
                SDL.SetGPUScissor(pass, in scissor);

                IntPtr texId = cmd.GetTexID();
                if (texId != lastTexture)
                {
                    var tex = GpuTexture.FromHandle(texId);
                    if (tex == null) continue; // texture détruite entre-temps : on saute la commande
                    SDL.BindGPUFragmentSamplers(pass, 0,
                        [new SDL.GPUTextureSamplerBinding { Texture = tex.Handle, Sampler = tex.Sampler }], 1);
                    lastTexture = texId;
                }

                SDL.DrawGPUIndexedPrimitives(pass, cmd.ElemCount, 1,
                    (uint)(cmd.IdxOffset + idxBase), (int)(cmd.VtxOffset + vtxBase), 0);
            }

            vtxBase += cmdList.VtxBuffer.Size;
            idxBase += cmdList.IdxBuffer.Size;
        }

        SDL.EndGPURenderPass(pass);
    }

    public void Shutdown()
    {
        ctx.WaitIdle();

        fontTexture?.Dispose();
        fontTexture = null;

        var device = ctx.Device;
        if (pipeline != IntPtr.Zero) SDL.ReleaseGPUGraphicsPipeline(device, pipeline);
        if (vertexBuffer != IntPtr.Zero) SDL.ReleaseGPUBuffer(device, vertexBuffer);
        if (indexBuffer != IntPtr.Zero) SDL.ReleaseGPUBuffer(device, indexBuffer);
        if (transferBuffer != IntPtr.Zero) SDL.ReleaseGPUTransferBuffer(device, transferBuffer);
        pipeline = vertexBuffer = indexBuffer = transferBuffer = IntPtr.Zero;

        ImGui.DestroyContext();
    }

    ImGuiKey SDLKeycodeToImGui(SDL.Keycode key)
    {
        // Lettres A-Z : les deux enums (SDL.Keycode et ImGuiKey) sont contigus
        // et alphabétiques sur cette plage, donc un simple offset les fait
        // correspondre sans énumérer les 26 cas un par un.
        if (key >= SDL.Keycode.A && key <= SDL.Keycode.Z)
            return (ImGuiKey)((int)ImGuiKey.A + ((int)key - (int)SDL.Keycode.A));

        return key switch
        {
            SDL.Keycode.Tab => ImGuiKey.Tab,
            SDL.Keycode.Left => ImGuiKey.LeftArrow,
            SDL.Keycode.Right => ImGuiKey.RightArrow,
            SDL.Keycode.Up => ImGuiKey.UpArrow,
            SDL.Keycode.Down => ImGuiKey.DownArrow,
            SDL.Keycode.Return => ImGuiKey.Enter,
            SDL.Keycode.Escape => ImGuiKey.Escape,
            SDL.Keycode.Backspace => ImGuiKey.Backspace,
            SDL.Keycode.Delete => ImGuiKey.Delete,
            SDL.Keycode.Space => ImGuiKey.Space,
            _ => ImGuiKey.None
        };
    }
}