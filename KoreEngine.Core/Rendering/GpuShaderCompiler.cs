using System.Runtime.InteropServices;
using SDL3;

namespace KoreEngine;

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
}