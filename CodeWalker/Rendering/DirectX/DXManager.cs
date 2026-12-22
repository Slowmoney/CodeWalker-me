using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Color = CodeWalker.Mathematics.Color;
using MapFlags = Vortice.Direct3D11.MapFlags;
using System.Threading;
using System.Windows.Forms;
using System.Numerics;
using CodeWalker.Mathematics;
using Vortice.Direct3D;

namespace CodeWalker.Rendering
{
    public class DXManager
    {
        private DXForm dxform;
        //the control the swap chain is bound to: the host's render control when it has one, else the form itself
        private Control Surface { get { return (dxform as IDXHost)?.RenderControl ?? dxform.Form; } }

        public ID3D11Device device { get; private set; }
        public ID3D11DeviceContext context { get; private set; }
        public IDXGISwapChain swapchain { get; private set; }
        public ID3D11Texture2D backbuffer { get; private set; }
        public ID3D11Texture2D depthbuffer { get; private set; }
        public ID3D11RenderTargetView targetview { get; private set; }
        public ID3D11DepthStencilView depthview { get; private set; }

        private volatile bool Running = false;
        private volatile bool Rendering = false;
        private volatile bool Resizing = false;
        private volatile bool CleanedUp = false;
        private object syncroot = new object(); //for thread safety
        public int multisamplecount { get; private set; } = 4; //should be a setting..
        public int multisamplequality { get; private set; } = 0; //should be a setting...
        public Color clearcolour { get; private set; } = new Color(0.2f, 0.4f, 0.6f, 1.0f); //gross
        private System.Drawing.Size beginSize;
        private Vortice.Mathematics.Viewport Viewport;
        private bool autoStartLoop = false;

        private static Control SurfaceOf(DXForm f) { return (f as IDXHost)?.RenderControl ?? f.Form; }

        private static readonly FeatureLevel[] levels = new FeatureLevel[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };

        //Vortice reports failures as a Result instead of throwing like SharpDX did
        private static void CreateDeviceAndSwapChain(SwapChainDescription scd, out ID3D11Device dev, out IDXGISwapChain sc)
        {
            DeviceCreationFlags flags = DeviceCreationFlags.None;
            //#if DEBUG
            //    flags = DeviceCreationFlags.Debug;
            //#endif
            D3D11.D3D11CreateDeviceAndSwapChain(null, DriverType.Hardware, flags, levels, scd, out sc, out dev, out _, out var ctx).CheckError();
            ctx?.Dispose(); //the device hands out the same immediate context again
        }

        public bool Init(DXForm form, bool autostart = true)
        {
            dxform = form;
            autoStartLoop = autostart;

            try
            {
                var size = SurfaceOf(form).ClientSize;
                SwapChainDescription scd = new SwapChainDescription()
                {
                    BufferCount = 2,
                    Flags = SwapChainFlags.None,
                    Windowed = true,
                    BufferDescription = new ModeDescription((uint)size.Width, (uint)size.Height, new Rational(0, 0), Format.R8G8B8A8_UNorm),
                    OutputWindow = SurfaceOf(form).Handle,
                    SampleDescription = new SampleDescription((uint)multisamplecount, (uint)multisamplequality),
                    SwapEffect = SwapEffect.Discard,
                    BufferUsage = Usage.RenderTargetOutput
                };

                ID3D11Device dev = null;
                IDXGISwapChain sc = null;
                Exception exc = null;

                bool success = false;
                try
                {
                    CreateDeviceAndSwapChain(scd, out dev, out sc);
                    success = true;
                }
                catch(Exception ex) { exc = ex; }

                if (!success)
                {
                    multisamplecount = 1;
                    multisamplequality = 0;
                    scd.SampleDescription = new SampleDescription(1, 0); //try no AA
                    try
                    {
                        CreateDeviceAndSwapChain(scd, out dev, out sc);
                        success = true;
                    }
                    catch (Exception ex) { exc = ex; }
                }

                if (!success)
                {
                    var msg = "CodeWalker was unable to initialise the graphics device. Please ensure your system meets the minimum requirements and that your graphics drivers and DirectX are up to date.";
                    if (exc != null)
                    {
                        msg += "\n\nException info: " + exc.ToString();
                    }
                    throw new Exception(msg);
                }

                device = dev;
                swapchain = sc;


                using (var factory = swapchain.GetParent<IDXGIFactory>()) //ignore windows events...
                {
                    factory.MakeWindowAssociation(SurfaceOf(form).Handle, WindowAssociationFlags.IgnoreAll);
                }



                context = device.ImmediateContext;



                CreateRenderBuffers();



                dxform.Form.Load += Dxform_Load;
                dxform.Form.FormClosing += Dxform_FormClosing;
                Surface.ClientSizeChanged += Dxform_ClientSizeChanged;
                dxform.Form.ResizeBegin += DxForm_ResizeBegin;
                dxform.Form.ResizeEnd += DxForm_ResizeEnd;

                if (autostart)
                {
                    dxform.InitScene(device);
                }

                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Unable to initialise DirectX11.\n" + ex.Message, "CodeWalker - Error!");
                return false;
            }
        }


        private void Cleanup()
        {
            Running = false;
            int count = 0;
            while (Rendering && (count < 1000))
            {
                Thread.Sleep(1); //try to gracefully exit...
                count++;
            }

            dxform.CleanupScene();

            if (context != null) context.ClearState();

            //dipose of all objects
            if (depthview != null) depthview.Dispose();
            if (depthbuffer != null) depthbuffer.Dispose();
            if (targetview != null) targetview.Dispose();
            if (backbuffer != null) backbuffer.Dispose();
            if (swapchain != null) swapchain.Dispose();
            if (context != null) context.Dispose();
            CleanedUp = true;

            if (device != null) device.Dispose();

            GC.Collect();
        }
        private void CreateRenderBuffers()
        {
            if (targetview != null) targetview.Dispose();
            if (backbuffer != null) backbuffer.Dispose();
            if (depthview != null) depthview.Dispose();
            if (depthbuffer != null) depthbuffer.Dispose();


            backbuffer = swapchain.GetBuffer<ID3D11Texture2D>(0);
            targetview = device.CreateRenderTargetView(backbuffer);

            var bbdesc = backbuffer.Description;
            depthbuffer = device.CreateTexture2D(new Texture2DDescription()
            {
                Format = Format.D32_Float,
                ArraySize = 1,
                MipLevels = 1,
                Width = bbdesc.Width,
                Height = bbdesc.Height,
                SampleDescription = new SampleDescription((uint)multisamplecount, 0),
                Usage = ResourceUsage.Default,
                BindFlags = BindFlags.DepthStencil,
                CPUAccessFlags = CpuAccessFlags.None,
                MiscFlags = ResourceOptionFlags.None
            });

            depthview = device.CreateDepthStencilView(depthbuffer);

            Viewport.Width = (float)bbdesc.Width;
            Viewport.Height = (float)bbdesc.Height;
            Viewport.MinDepth = 0.0f;
            Viewport.MaxDepth = 1.0f;
            Viewport.X = 0;
            Viewport.Y = 0;
        }
        private void Resize()
        {
            if (Resizing) return;
            Monitor.Enter(syncroot);

            int width = Surface.ClientSize.Width;
            int height = Surface.ClientSize.Height;

            if (targetview != null) targetview.Dispose();
            if (backbuffer != null) backbuffer.Dispose();
            targetview = null;
            backbuffer = null;

            swapchain.ResizeBuffers(1, (uint)Math.Max(width, 0), (uint)Math.Max(height, 0), Format.Unknown, SwapChainFlags.AllowModeSwitch);

            CreateRenderBuffers();

            Monitor.Exit(syncroot);

            dxform.BuffersResized(width, height);
        }

        private void Dxform_Load(object sender, EventArgs e)
        {
            if (autoStartLoop)
            {
                StartRenderLoop();
            }
        }
        private void Dxform_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (!e.Cancel)
            {
                if (!dxform.ConfirmQuit())
                {
                    e.Cancel = true;
                }
            }
            if (!e.Cancel)
            {
                Cleanup();
            }
        }
        private void Dxform_ClientSizeChanged(object sender, EventArgs e)
        {
            Resize();
        }
        private void DxForm_ResizeBegin(object sender, EventArgs e)
        {
            beginSize = Surface.ClientSize;
            Resizing = true;
        }
        private void DxForm_ResizeEnd(object sender, EventArgs e)
        {
            Resizing = false;
            if (Surface.ClientSize != beginSize)
            {
                Resize();
            }
        }


        public void Start()
        {
            dxform.InitScene(device);
            StartRenderLoop();
        }
        private void StartRenderLoop()
        {
            Running = true;
            new Thread(new ThreadStart(RenderLoop)).Start();
        }
        private void RenderLoop()
        {
            while (Running)
            {
                while (Resizing)
                {
                    swapchain.Present(1, PresentFlags.None); //just flip buffers when resizing; don't draw
                }
                while (dxform.Form.WindowState == FormWindowState.Minimized)
                {
                    Thread.Sleep(10); //don't hog CPU when minimised
                    if (dxform.Form.IsDisposed) return; //if closed while minimised
                }
                if (Form.ActiveForm == null)
                {
                    Thread.Sleep(100); //reduce the FPS when the app isn't active (maybe this should be configurable?)
                    if (CleanedUp) return; //if form closed while sleeping (eg from rightclick on taskbar)
                }

                Rendering = true;
                if(!Monitor.TryEnter(syncroot, 50))
                {
                    Thread.Sleep(10); //don't hog CPU when not able to render...
                    continue;
                }

                bool ok = true;
                try
                {
                    context.OMSetRenderTargets(targetview, depthview);
                    context.RSSetViewport(0, 0, Surface.ClientSize.Width, Surface.ClientSize.Height);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Error setting main render target!\n" + ex.ToString());
                    ok = false;
                }

                if (ok)
                {
                    if (dxform.Form.IsDisposed)
                    {
                        Monitor.Exit(syncroot);
                        Rendering = false;
                        return; //the form was closed... stop!!
                    }

                    dxform.RenderScene(context);

                    TryCaptureFrame();

                    var res = swapchain.Present(1, PresentFlags.None);
                    if (res.Failure)
                    {
                        MessageBox.Show("Error presenting swap chain!\n" + res.ToString());
                    }
                }

                Monitor.Exit(syncroot);
                Rendering = false;

            }
        }


        //---- frame capture (used by the MCP server to take screenshots of what is being rendered) ----

        private readonly object captureLock = new object();
        private TaskCompletionSource<System.Drawing.Bitmap> captureRequest;

        /// <summary>
        /// Requests a copy of the next rendered frame. The task completes from the render thread, right after
        /// the scene has been drawn and before it is presented. It never completes if the window isn't rendering
        /// (e.g. minimised), so callers should wait with a timeout.
        /// </summary>
        public Task<System.Drawing.Bitmap> CaptureNextFrame()
        {
            var tcs = new TaskCompletionSource<System.Drawing.Bitmap>();
            lock (captureLock)
            {
                captureRequest?.TrySetCanceled();
                captureRequest = tcs;
            }
            return tcs.Task;
        }

        private void TryCaptureFrame()
        {
            TaskCompletionSource<System.Drawing.Bitmap> tcs;
            lock (captureLock)
            {
                tcs = captureRequest;
                captureRequest = null;
            }
            if (tcs == null) return;

            ID3D11Texture2D resolved = null;
            ID3D11Texture2D staging = null;
            try
            {
                var desc = backbuffer.Description;
                int width = (int)desc.Width;
                int height = (int)desc.Height;
                ID3D11Texture2D src = backbuffer;
                if (desc.SampleDescription.Count > 1)
                {
                    resolved = device.CreateTexture2D(new Texture2DDescription()
                    {
                        Width = desc.Width,
                        Height = desc.Height,
                        MipLevels = 1,
                        ArraySize = 1,
                        Format = desc.Format,
                        SampleDescription = new SampleDescription(1, 0),
                        Usage = ResourceUsage.Default,
                        BindFlags = BindFlags.ShaderResource,
                        CPUAccessFlags = CpuAccessFlags.None,
                        MiscFlags = ResourceOptionFlags.None
                    });
                    context.ResolveSubresource(resolved, 0, backbuffer, 0, desc.Format); //Vortice: destination first
                    src = resolved;
                }
                staging = device.CreateTexture2D(new Texture2DDescription()
                {
                    Width = desc.Width,
                    Height = desc.Height,
                    MipLevels = 1,
                    ArraySize = 1,
                    Format = desc.Format,
                    SampleDescription = new SampleDescription(1, 0),
                    Usage = ResourceUsage.Staging,
                    BindFlags = BindFlags.None,
                    CPUAccessFlags = CpuAccessFlags.Read,
                    MiscFlags = ResourceOptionFlags.None
                });
                context.CopyResource(staging, src); //Vortice: destination first

                var bmp = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                var box = context.Map(staging, 0, MapMode.Read, MapFlags.None);
                try
                {
                    var bd = bmp.LockBits(new System.Drawing.Rectangle(0, 0, width, height), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    var row = new byte[width * 4];
                    bool bgra = (desc.Format == Format.B8G8R8A8_UNorm) || (desc.Format == Format.B8G8R8A8_UNorm_SRgb);
                    for (int y = 0; y < height; y++)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(box.DataPointer + y * (int)box.RowPitch, row, 0, row.Length);
                        for (int x = 0; x < row.Length; x += 4)
                        {
                            if (!bgra)
                            {
                                var r = row[x];
                                row[x] = row[x + 2];
                                row[x + 2] = r;
                            }
                            row[x + 3] = 255;
                        }
                        System.Runtime.InteropServices.Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, row.Length);
                    }
                    bmp.UnlockBits(bd);
                }
                finally
                {
                    context.Unmap(staging, 0);
                }
                tcs.TrySetResult(bmp);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            finally
            {
                staging?.Dispose();
                resolved?.Dispose();
            }
        }


        public void ClearRenderTarget(ID3D11DeviceContext ctx)
        {
            ctx.ClearRenderTargetView(targetview, clearcolour);
            ctx.ClearDepthStencilView(depthview, DepthStencilClearFlags.Depth, 0.0f, 0);
        }
        public void ClearDepth(ID3D11DeviceContext ctx)
        {
            ctx.ClearDepthStencilView(depthview, DepthStencilClearFlags.Depth, 0.0f, 0);
        }
        public void SetDefaultRenderTarget(ID3D11DeviceContext ctx)
        {
            ctx.OMSetRenderTargets(targetview, depthview);
            ctx.RSSetViewport(Viewport);
            //ctx.Rasterizer.State = RasterizerStateSolid;
        }





    }
}
