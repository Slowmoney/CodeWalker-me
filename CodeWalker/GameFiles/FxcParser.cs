using Vortice.D3DCompiler;
using Vortice.Direct3D11.Shader;
using System;
using System.Runtime.InteropServices;

namespace CodeWalker.GameFiles
{

    public static class FxcParser
    {

        public static bool ParseShader(FxcShader shader)
        {
            try
            {
                var bytecode = shader.ByteCode;

                //what SharpDX's ShaderBytecode.GetVersion() read: the reflected D3D11_SHVER value
                uint version;
                using (var reflection = Compiler.Reflect<ID3D11ShaderReflection>(bytecode))
                {
                    version = reflection.Description.Version;
                }
                var type = (ShaderVersionType)((version >> 16) & 0xFFFF);

                switch (type)
                {
                    case ShaderVersionType.VertexShader:
                    case ShaderVersionType.PixelShader:
                    case ShaderVersionType.GeometryShader:
                        //VersionMajor = br.ReadByte();//4,5 //appears to be shader model version
                        //VersionMinor = br.ReadByte(); //perhaps shader minor version
                        break;
                    default:
                        shader.VersionMajor = (byte)((version >> 4) & 0xF);
                        shader.VersionMinor = (byte)(version & 0xF);
                        break;
                }

                var handle = GCHandle.Alloc(bytecode, GCHandleType.Pinned);
                try
                {
                    using (var blob = Compiler.Disassemble(handle.AddrOfPinnedObject(), (nuint)bytecode.Length, DisasmFlags.None, null))
                    {
                        shader.Disassembly = blob.AsString();
                    }
                }
                finally
                {
                    handle.Free();
                }

            }
            catch (Exception ex)
            {
                shader.LastError += ex.ToString() + "\r\n";
                return false;
            }

            return true;
        }

    }

}
