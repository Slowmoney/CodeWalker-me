using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Vortice.Direct3D11;
using System.IO;
using CodeWalker.GameFiles;
using CodeWalker.World;
using System.Numerics;
using CodeWalker.Mathematics;
using Matrix = System.Numerics.Matrix4x4;
using Vortice.DXGI;

namespace CodeWalker.Rendering
{

    public struct DeferredLightVSVars
    {
        public Matrix ViewProj;
        public Vector4 CameraPos;
        public uint LightType; //0=directional, 1=Point, 2=Spot, 4=Capsule
        public uint IsLOD; //useful or not?
        public uint Pad0;
        public uint Pad1;
    }
    public struct DeferredLightPSVars
    {
        public ShaderGlobalLightParams GlobalLights;
        public Matrix ViewProjInv;
        public Vector4 CameraPos;
        public uint EnableShadows;
        public uint RenderMode;//0=default, 1=normals, 2=tangents, 3=colours, 4=texcoords, 5=diffuse, 6=normalmap, 7=spec, 8=direct
        public uint RenderModeIndex; //colour/texcoord index
        public uint RenderSamplerCoord; //which texcoord to use in single texture mode
        public uint LightType; //0=directional, 1=Point, 2=Spot, 4=Capsule
        public uint IsLOD; //useful or not?
        public uint SampleCount;//for MSAA
        public float SampleMult;//for MSAA
        public uint LookMode; //0=default, 1=the game look (LightPS.hlsli GameLookDirectional)
        public uint LookAoScale; //0 = no AO, else G-buffer px per AO px
        public float LookAoPower;
        public uint LookPad2;
        public Vector4 LookArtificialIntUp;
        public Vector4 LookArtificialIntDown;
        public Vector4 LookDirAmbDir;
        public Vector4 LookAmbParams;
    }
    public struct DeferredLightInstVars
    {
        public Vector3 InstPosition;
        public float InstIntensity;
        public Vector3 InstColour;
        public float InstFalloff;
        public Vector3 InstDirection;
        public float InstFalloffExponent;
        public Vector3 InstTangentX;
        public float InstConeInnerAngle;
        public Vector3 InstTangentY;
        public float InstConeOuterAngle;
        public Vector3 InstCapsuleExtent;
        public uint InstType;
        public Vector3 InstCullingPlaneNormal;
        public float InstCullingPlaneOffset;
        public uint InstCullingPlaneEnable;
        public uint InstUnused1;
        public uint InstUnused2;
        public uint InstUnused3;
    }

    public struct DeferredSSAAPSVars
    {
        public uint SampleCount;
        public float SampleMult;
        public float TexelSizeX;
        public float TexelSizeY;
    }


    public class DeferredScene
    {
        /// <summary>Debug: lights are lit as if none of them had a culling plane (compare before / after)</summary>
        public static volatile bool IgnoreCullPlanes;


        public GpuMultiTexture GBuffers; // diffuse, normals, specular, irradiance
        public GpuTexture SceneColour; //final scene colour buffer

        ID3D11SamplerState SampleStatePoint;
        ID3D11SamplerState SampleStateLinear;
        ID3D11BlendState BlendState;
        long WindowSizeVramUsage = 0;
        int Width = 0;
        int Height = 0;
        Vortice.Mathematics.Viewport Viewport;

        ID3D11VertexShader DirLightVS;
        ID3D11PixelShader DirLightPS;
        ID3D11PixelShader DirLightMSPS;
        ID3D11VertexShader LodLightVS;
        ID3D11PixelShader LodLightPS;
        ID3D11PixelShader LodLightMSPS;
        ID3D11VertexShader LightVS;
        ID3D11PixelShader LightPS;
        ID3D11PixelShader LightMSPS;
        LightCone LightCone;
        UnitSphere LightSphere;
        UnitCapsule LightCapsule;
        UnitQuad LightQuad;
        ID3D11InputLayout LightQuadLayout;


        GpuVarsBuffer<DeferredLightVSVars> LightVSVars;
        GpuVarsBuffer<DeferredLightPSVars> LightPSVars;
        GpuVarsBuffer<GameLookFogVars> LookFogVars; //the game look's fog, b3
        SSAOPass LookSSAO; //the game look's AO, t7
        ID3D11Device Device;
        GpuVarsBuffer<DeferredLightInstVars> LightInstVars;



        ID3D11VertexShader FinalVS;
        ID3D11PixelShader SSAAPS;
        GpuVarsBuffer<DeferredSSAAPSVars> SSAAPSVars;
        public int SSAASampleCount = 1;


        public int MSAASampleCount = 4;




        public long VramUsage
        {
            get
            {
                return WindowSizeVramUsage + (LookSSAO?.VramUsage ?? 0);
            }
        }



        public DeferredScene(DXManager dxman)
        {
            var device = dxman.device;

            byte[] bDirLightVS = PathUtil.ReadAllBytes("Shaders\\DirLightVS.cso");
            byte[] bDirLightPS = PathUtil.ReadAllBytes("Shaders\\DirLightPS.cso");
            byte[] bDirLightMSPS = PathUtil.ReadAllBytes("Shaders\\DirLightPS_MS.cso");
            byte[] bLodLightVS = PathUtil.ReadAllBytes("Shaders\\LodLightsVS.cso");
            byte[] bLodLightPS = PathUtil.ReadAllBytes("Shaders\\LodLightsPS.cso");
            byte[] bLodLightMSPS = PathUtil.ReadAllBytes("Shaders\\LodLightsPS_MS.cso");
            byte[] bLightVS = PathUtil.ReadAllBytes("Shaders\\LightVS.cso");
            byte[] bLightPS = PathUtil.ReadAllBytes("Shaders\\LightPS.cso");
            byte[] bLightMSPS = PathUtil.ReadAllBytes("Shaders\\LightPS_MS.cso");
            byte[] bFinalVS = PathUtil.ReadAllBytes("Shaders\\PPFinalPassVS.cso");
            byte[] bSSAAPS = PathUtil.ReadAllBytes("Shaders\\PPSSAAPS.cso");

            DirLightVS = device.CreateVertexShader(bDirLightVS);
            DirLightPS = device.CreatePixelShader(bDirLightPS);
            LodLightVS = device.CreateVertexShader(bLodLightVS);
            LodLightPS = device.CreatePixelShader(bLodLightPS);
            LightVS = device.CreateVertexShader(bLightVS);
            LightPS = device.CreatePixelShader(bLightPS);

            try
            {
                //error could happen here if the device isn't supporting feature level 10.1
                DirLightMSPS = device.CreatePixelShader(bDirLightMSPS);
                LodLightMSPS = device.CreatePixelShader(bLodLightMSPS);
                LightMSPS = device.CreatePixelShader(bLightMSPS);
            }
            catch
            {
                MSAASampleCount = 1; //can't do MSAA without at least 10.1 support
            }


            LightCone = new LightCone(device, bLodLightVS, 2);
            LightSphere = new UnitSphere(device, bLodLightVS, 3, true);
            LightCapsule = new UnitCapsule(device, bLodLightVS, 4, false);
            LightQuad = new UnitQuad(device, true);
            LightQuadLayout = device.CreateInputLayout(new[]
            {
                new InputElementDescription("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 16, 0),
            }, bDirLightVS);

            LightVSVars = new GpuVarsBuffer<DeferredLightVSVars>(device);
            LightPSVars = new GpuVarsBuffer<DeferredLightPSVars>(device);
            LookFogVars = new GpuVarsBuffer<GameLookFogVars>(device);
            LookSSAO = new SSAOPass(device);
            Device = device;
            LightInstVars = new GpuVarsBuffer<DeferredLightInstVars>(device);


            FinalVS = device.CreateVertexShader(bFinalVS);
            SSAAPS = device.CreatePixelShader(bSSAAPS);

            SSAAPSVars = new GpuVarsBuffer<DeferredSSAAPSVars>(device);

            TextureAddressMode a = TextureAddressMode.Clamp;
            Color4 b = new Color4(0.0f, 0.0f, 0.0f, 0.0f);
            ComparisonFunction c = ComparisonFunction.Always;
            SampleStatePoint = DXUtility.CreateSamplerState(device, a, b, c, Filter.MinMagMipPoint, 0, 1.0f, 1.0f, 0.0f);
            SampleStateLinear = DXUtility.CreateSamplerState(device, a, b, c, Filter.MinMagMipLinear, 0, 1.0f, 1.0f, 0.0f);

            BlendState = DXUtility.CreateBlendState(device, false, BlendOperation.Add, Blend.One, Blend.Zero, BlendOperation.Add, Blend.One, Blend.Zero, ColorWriteEnable.All);

        }
        public void Dispose()
        {
            DisposeBuffers();

            if (BlendState != null)
            {
                BlendState.Dispose();
                BlendState = null;
            }
            if (SampleStateLinear != null)
            {
                SampleStateLinear.Dispose();
                SampleStateLinear = null;
            }
            if (SampleStatePoint != null)
            {
                SampleStatePoint.Dispose();
                SampleStatePoint = null;
            }
            if (LightVSVars != null)
            {
                LightVSVars.Dispose();
                LightVSVars = null;
            }
            LookFogVars?.Dispose();
            LookFogVars = null;
            LookSSAO?.Dispose();
            LookSSAO = null;
            if (LightPSVars != null)
            {
                LightPSVars.Dispose();
                LightPSVars = null;
            }
            if (LightInstVars != null)
            {
                LightInstVars.Dispose();
                LightInstVars = null;
            }
            if (LightQuadLayout != null)
            {
                LightQuadLayout.Dispose();
                LightQuadLayout = null;
            }
            if (LightQuad != null)
            {
                LightQuad.Dispose();
                LightQuad = null;
            }
            if (LightCone != null)
            {
                LightCone.Dispose();
                LightCone = null;
            }
            if (LightSphere != null)
            {
                LightSphere.Dispose();
                LightSphere = null;
            }
            if (LightCapsule != null)
            {
                LightCapsule.Dispose();
                LightCapsule = null;
            }
            if (DirLightPS != null)
            {
                DirLightPS.Dispose();
                DirLightPS = null;
            }
            if (DirLightMSPS != null)
            {
                DirLightMSPS.Dispose();
                DirLightMSPS = null;
            }
            if (DirLightVS != null)
            {
                DirLightVS.Dispose();
                DirLightVS = null;
            }
            if (LodLightPS != null)
            {
                LodLightPS.Dispose();
                LodLightPS = null;
            }
            if (LodLightMSPS != null)
            {
                LodLightMSPS.Dispose();
                LodLightMSPS = null;
            }
            if (LodLightVS != null)
            {
                LodLightVS.Dispose();
                LodLightVS = null;
            }
            if (LightPS != null)
            {
                LightPS.Dispose();
                LightPS = null;
            }
            if (LightMSPS != null)
            {
                LightMSPS.Dispose();
                LightMSPS = null;
            }
            if (LightVS != null)
            {
                LightVS.Dispose();
                LightVS = null;
            }
            if (SSAAPSVars != null)
            {
                SSAAPSVars.Dispose();
                SSAAPSVars = null;
            }
            if (SSAAPS != null)
            {
                SSAAPS.Dispose();
                SSAAPS = null;
            }
            if (FinalVS != null)
            {
                FinalVS.Dispose();
                FinalVS = null;
            }
        }

        public void OnWindowResize(DXManager dxman)
        {
            DisposeBuffers();

            var device = dxman.device;



            int uw = Width = (int)dxman.backbuffer.Description.Width * SSAASampleCount;
            int uh = Height = (int)dxman.backbuffer.Description.Height * SSAASampleCount;
            Viewport = new Vortice.Mathematics.Viewport();
            Viewport.Width = (float)uw;
            Viewport.Height = (float)uh;
            Viewport.MinDepth = 0.0f;
            Viewport.MaxDepth = 1.0f;
            Viewport.X = 0.0f;
            Viewport.Y = 0.0f;


            GBuffers = new GpuMultiTexture(device, uw, uh, 4, Format.R8G8B8A8_UNorm, true, Format.D32_Float, MSAASampleCount);
            WindowSizeVramUsage += GBuffers.VramUsage;

            SceneColour = new GpuTexture(device, uw, uh, Format.R32G32B32A32_Float, 1, 0, true, Format.D32_Float);
            WindowSizeVramUsage += SceneColour.VramUsage;
        }
        /// <summary>Frees what only the game look uses (the AO textures); they come back when it's used again.</summary>
        public void ReleaseLookBuffers()
        {
            LookSSAO?.Release();
        }

        public void DisposeBuffers()
        {
            LookSSAO?.Release();
            if (GBuffers != null)
            {
                GBuffers.Dispose();
                GBuffers = null;
            }
            if (SceneColour != null)
            {
                SceneColour.Dispose();
                SceneColour = null;
            }
            WindowSizeVramUsage = 0;
        }

        public void Clear(ID3D11DeviceContext context)
        {
            GBuffers.Clear(context, new Color4(0.0f, 0.0f, 0.0f, 0.0f));
            SceneColour.Clear(context, new Color4(0.2f, 0.4f, 0.6f, 0.0f));
        }
        public void ClearDepth(ID3D11DeviceContext context)
        {
            GBuffers.ClearDepth(context);
            SceneColour.ClearDepth(context);
        }
        public void SetGBuffers(ID3D11DeviceContext context)
        {
            GBuffers.SetRenderTargets(context);
            context.RSSetViewport(Viewport);
        }
        public void SetSceneColour(ID3D11DeviceContext context)
        {
            SceneColour.SetRenderTarget(context);
            context.RSSetViewport(Viewport);
        }

        public uint DebugMode = 0; //the sun pass shows a vertex lighting view instead of the lit scene (see VertexLightDebug in LightPS.hlsli)

        public void RenderLights(ID3D11DeviceContext context, Camera camera, Shadowmap globalShadows, ShaderGlobalLights globalLights)
        {

            //first full-screen directional light pass, for sun/moon
            //discard pixels where scene depth is 0, since nothing was rendered there
            //blend mode: overwrite

            var ps = (MSAASampleCount > 1) ? DirLightMSPS : DirLightPS;

            context.VSSetShader(DirLightVS);
            context.PSSetShader(ps);

            LightVSVars.Vars.ViewProj = Matrix.Identity;
            LightVSVars.Vars.CameraPos = Vector4.Zero;
            LightVSVars.Vars.LightType = 0;
            LightVSVars.Vars.IsLOD = 0;
            LightVSVars.Vars.Pad0 = 0;
            LightVSVars.Vars.Pad1 = 0;
            LightVSVars.Update(context);
            LightVSVars.SetVSCBuffer(context, 0);

            LightPSVars.Vars.GlobalLights = globalLights.Params;
            LightPSVars.Vars.ViewProjInv = Matrix.Transpose(camera.ViewProjInvMatrix);
            LightPSVars.Vars.CameraPos = Vector4.Zero;
            LightPSVars.Vars.EnableShadows = (globalShadows != null) ? 1u : 0u;
            LightPSVars.Vars.RenderMode = DebugMode; //0, or 9-12: the vertex lighting views
            LightPSVars.Vars.RenderModeIndex = 1;
            LightPSVars.Vars.RenderSamplerCoord = 0;
            LightPSVars.Vars.LightType = 0;
            LightPSVars.Vars.IsLOD = 0;
            LightPSVars.Vars.SampleCount = (uint)MSAASampleCount;
            LightPSVars.Vars.SampleMult = 1.0f / MSAASampleCount;
            var look = globalLights.Look; //kept for the lamp passes below (they reuse these vars)
            LightPSVars.Vars.LookMode = look.HasValue ? 1u : 0u;
            LightPSVars.Vars.LookAoScale = 0;
            if (look.HasValue && (LookSSAO != null) && LookSSAO.Ensure(Device, Width, Height, SSAOPass.Active(look.Value.AoQuality, look.Value.AoPower) ? look.Value.AoQuality : AoQuality.Off))
            {
                LookSSAO.Render(context, GBuffers, camera, DirLightVS, LightQuadLayout, LightQuad);
                SetSceneColour(context); //back to the scene target and viewport
                context.VSSetShader(DirLightVS);
                context.PSSetShader(ps);
                LightPSVars.Vars.LookAoScale = (uint)LookSSAO.Scale;
                LightPSVars.Vars.LookAoPower = look.Value.AoPower;
            }
            else if (!look.HasValue)
            {
                LookSSAO?.Release();
            }
            if (look.HasValue)
            {
                LightPSVars.Vars.LookArtificialIntUp = look.Value.ArtificialIntUp;
                LightPSVars.Vars.LookArtificialIntDown = look.Value.ArtificialIntDown;
                LightPSVars.Vars.LookDirAmbDir = look.Value.DirAmbDir;
                LightPSVars.Vars.LookAmbParams = look.Value.AmbParams;
                var w = globalLights.Weather;
                LookFogVars.Vars = ((w != null) && w.Inited)
                    ? GameLookParams.ComputeFog(w.GetLookValue, globalLights.CurrentSunDir, globalLights.CurrentMoonDir, camera.Position.Z)
                    : new GameLookFogVars();
                LookFogVars.Update(context);
            }
            LightPSVars.Update(context);
            LightPSVars.SetPSCBuffer(context, 0);

            if (LightPSVars.Vars.LookMode == 1) LookFogVars.SetPSCBuffer(context, 3); //the game look's fog
            context.PSSetShaderResources(0, GBuffers.DepthSRV);
            context.PSSetShaderResources(2, GBuffers.SRVs);

            if (globalShadows != null)
            {
                globalShadows.SetFinalRenderResources(context);
            }
            if (LightPSVars.Vars.LookAoScale > 0)
            {
                context.PSSetShaderResources(7, LookSSAO.SRV);
            }

            context.IASetInputLayout(LightQuadLayout);
            LightQuad.Draw(context);
            context.PSSetShaderResources(7, (ID3D11ShaderResourceView)null);


            context.VSSetShader(null);
            context.PSSetShader(null);
            context.PSSetShaderResources(0, null, null, null, null, null, null);
            context.PSSetSamplers(0, null, null);
        }

        public void RenderLights(ID3D11DeviceContext context, Camera camera, List<RenderableLODLights> lodlights)
        {
            //instanced rendering of all other lights, using appropriate shapes
            //blend mode: additive

            var ps = (MSAASampleCount > 1) ? LodLightMSPS : LodLightPS;

            context.VSSetShader(LodLightVS);
            context.PSSetShader(ps);

            LightVSVars.Vars.ViewProj = Matrix.Transpose(camera.ViewProjMatrix);
            LightVSVars.Vars.CameraPos = new Vector4(camera.Position, 0.0f);
            LightVSVars.Vars.LightType = 0;
            LightVSVars.Vars.IsLOD = 0;
            LightVSVars.Vars.Pad0 = 0;
            LightVSVars.Vars.Pad1 = 0;

            LightPSVars.Vars.ViewProjInv = Matrix.Transpose(camera.ViewProjInvMatrix);
            LightPSVars.Vars.CameraPos = new Vector4(camera.Position, 0.0f);
            LightPSVars.Vars.EnableShadows = 0;
            LightPSVars.Vars.RenderMode = 0;
            LightPSVars.Vars.RenderModeIndex = 1;
            LightPSVars.Vars.RenderSamplerCoord = 0;
            LightPSVars.Vars.LightType = 0;
            LightPSVars.Vars.IsLOD = 0;
            LightPSVars.Vars.SampleCount = (uint)MSAASampleCount;
            LightPSVars.Vars.SampleMult = 1.0f / MSAASampleCount;

            if (LightPSVars.Vars.LookMode == 1) LookFogVars.SetPSCBuffer(context, 3); //the game look's fog
            context.PSSetShaderResources(0, GBuffers.DepthSRV);
            context.PSSetShaderResources(2, GBuffers.SRVs);


            foreach (var rll in lodlights)
            {
                if (rll.PointsBuffer != null)
                {
                    context.VSSetShaderResources(0, rll.PointsBuffer.SRV);
                    context.PSSetShaderResources(6, rll.PointsBuffer.SRV);
                    LightVSVars.Vars.LightType = 1;
                    LightVSVars.Update(context);
                    LightVSVars.SetVSCBuffer(context, 0);
                    LightPSVars.Vars.LightType = 1;
                    LightPSVars.Update(context);
                    LightPSVars.SetPSCBuffer(context, 0);
                    LightSphere.DrawInstanced(context, rll.PointsBuffer.StructCount);
                }
                if (rll.SpotsBuffer != null)
                {
                    context.VSSetShaderResources(0, rll.SpotsBuffer.SRV);
                    context.PSSetShaderResources(6, rll.SpotsBuffer.SRV);
                    LightVSVars.Vars.LightType = 2;
                    LightVSVars.Update(context);
                    LightVSVars.SetVSCBuffer(context, 0);
                    LightPSVars.Vars.LightType = 2;
                    LightPSVars.Update(context);
                    LightPSVars.SetPSCBuffer(context, 0);
                    LightCone.DrawInstanced(context, rll.SpotsBuffer.StructCount);
                }
                if (rll.CapsBuffer != null)
                {
                    context.VSSetShaderResources(0, rll.CapsBuffer.SRV);
                    context.PSSetShaderResources(6, rll.CapsBuffer.SRV);
                    LightVSVars.Vars.LightType = 4;
                    LightVSVars.Update(context);
                    LightVSVars.SetVSCBuffer(context, 0);
                    LightPSVars.Vars.LightType = 4;
                    LightPSVars.Update(context);
                    LightPSVars.SetPSCBuffer(context, 0);
                    LightCapsule.DrawInstanced(context, rll.CapsBuffer.StructCount);
                }
            }


            context.VSSetShader(null);
            context.VSSetShaderResources(0, null, null, null);
            context.PSSetShader(null);
            context.PSSetShaderResources(0, null, null, null, null, null, null, null);
            context.PSSetSamplers(0, null, null);
        }

        public void RenderLights(ID3D11DeviceContext context, Camera camera, List<RenderableLightInst> lights)
        {
            //instanced rendering of all other lights, using appropriate shapes
            //blend mode: additive


            var ps = (MSAASampleCount > 1) ? LightMSPS : LightPS;

            context.VSSetShader(LightVS);
            context.PSSetShader(ps);

            LightVSVars.Vars.ViewProj = Matrix.Transpose(camera.ViewProjMatrix);
            LightVSVars.Vars.CameraPos = new Vector4(camera.Position, 0.0f);
            LightVSVars.Vars.LightType = 0;
            LightVSVars.Vars.IsLOD = 0;
            LightVSVars.Vars.Pad0 = 0;
            LightVSVars.Vars.Pad1 = 0;
            LightVSVars.Update(context);
            LightVSVars.SetVSCBuffer(context, 0);

            LightPSVars.Vars.ViewProjInv = Matrix.Transpose(camera.ViewProjInvMatrix);
            LightPSVars.Vars.CameraPos = new Vector4(camera.Position, 0.0f);
            LightPSVars.Vars.EnableShadows = 0;
            LightPSVars.Vars.RenderMode = 0;
            LightPSVars.Vars.RenderModeIndex = 1;
            LightPSVars.Vars.RenderSamplerCoord = 0;
            LightPSVars.Vars.LightType = 0;
            LightPSVars.Vars.IsLOD = 0;
            LightPSVars.Vars.SampleCount = (uint)MSAASampleCount;
            LightPSVars.Vars.SampleMult = 1.0f / MSAASampleCount;
            LightPSVars.Update(context);
            LightPSVars.SetPSCBuffer(context, 0);

            if (LightPSVars.Vars.LookMode == 1) LookFogVars.SetPSCBuffer(context, 3); //the game look's fog
            context.PSSetShaderResources(0, GBuffers.DepthSRV);
            context.PSSetShaderResources(2, GBuffers.SRVs);


            for (int i = 0; i < lights.Count; i++)
            {
                var li = lights[i];
                var rl = li.Light;

                var pos = rl.Position;
                var dir = rl.Direction;
                var tx = rl.TangentX;
                var ty = rl.TangentY;
                if (rl.Bone != null)
                {
                    var xform = rl.Bone.AnimTransform;
                    pos = xform.Multiply(pos);
                    dir = xform.MultiplyRot(dir);
                    tx = xform.MultiplyRot(tx);
                    ty = xform.MultiplyRot(ty);
                }

                LightInstVars.Vars.InstPosition = li.EntityPosition + li.EntityRotation.Multiply(pos) - camera.Position;
                LightInstVars.Vars.InstDirection = li.EntityRotation.Multiply(dir);
                LightInstVars.Vars.InstTangentX = li.EntityRotation.Multiply(tx);
                LightInstVars.Vars.InstTangentY = li.EntityRotation.Multiply(ty);
                LightInstVars.Vars.InstCapsuleExtent = li.EntityRotation.Multiply(rl.CapsuleExtent);
                LightInstVars.Vars.InstCullingPlaneNormal = li.EntityRotation.Multiply(rl.CullingPlaneNormal);
                LightInstVars.Vars.InstColour = rl.Colour;
                LightInstVars.Vars.InstIntensity = rl.Intensity;
                LightInstVars.Vars.InstFalloff = rl.Falloff;
                LightInstVars.Vars.InstFalloffExponent = rl.FalloffExponent;
                LightInstVars.Vars.InstConeInnerAngle = rl.ConeInnerAngle;
                LightInstVars.Vars.InstConeOuterAngle = rl.ConeOuterAngle;
                LightInstVars.Vars.InstType = (uint)rl.Type;
                LightInstVars.Vars.InstCullingPlaneOffset = rl.CullingPlaneOffset;
                LightInstVars.Vars.InstCullingPlaneEnable = (((rl.Flags & 0x40000) != 0) && !IgnoreCullPlanes) ? 1u : 0u;
                LightInstVars.Update(context);
                LightInstVars.SetVSCBuffer(context, 1);
                LightInstVars.SetPSCBuffer(context, 2);

                switch (rl.Type)
                {
                    case LightType.Point:
                        LightSphere.Draw(context);
                        break;
                    case LightType.Spot:
                        LightCone.Draw(context);
                        break;
                    case LightType.Capsule:
                        LightCapsule.Draw(context);
                        break;
                    default:
                        break;
                }

            }


            context.VSSetShader(null);
            context.VSSetShaderResources(0, null, null, null);
            context.PSSetShader(null);
            context.PSSetShaderResources(0, null, null, null, null, null, null, null);
            context.PSSetSamplers(0, null, null);
        }


        public void SSAAPass(ID3D11DeviceContext context)
        {
            //do antialiasing from SceneColour

            context.VSSetShader(FinalVS);
            context.PSSetShader(SSAAPS);

            context.PSSetShaderResources(0, SceneColour.SRV);
            context.PSSetSamplers(0, SampleStatePoint);

            SSAAPSVars.Vars.SampleCount = (uint)SSAASampleCount;
            SSAAPSVars.Vars.SampleMult = 1.0f / (SSAASampleCount * SSAASampleCount);
            SSAAPSVars.Vars.TexelSizeX = 1.0f / Width;
            SSAAPSVars.Vars.TexelSizeY = 1.0f / Height;
            SSAAPSVars.Update(context);
            SSAAPSVars.SetPSCBuffer(context, 0);

            context.IASetInputLayout(LightQuadLayout);
            LightQuad.Draw(context);

            context.VSSetShader(null);
            context.PSSetShader(null);
            context.PSSetShaderResources(0, null, null, null);
            context.PSSetSamplers(0, null, null);

        }


    }
}
