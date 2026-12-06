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
