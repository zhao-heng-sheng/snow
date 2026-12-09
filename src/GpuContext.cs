using System;
using System.Runtime.InteropServices;
using SharpDX;
using SharpDX.Mathematics.Interop;
using D3D11 = SharpDX.Direct3D11;
using DXGI = SharpDX.DXGI;
using D2D1 = SharpDX.Direct2D1;
using DComp = SharpDX.DirectComposition;

namespace SnowEffect
{
    /// <summary>
    /// Shared GPU pipeline: one D3D11 device, one DirectComposition device and one Direct2D
    /// device context, used by every monitor overlay. Composition swap chains are rendered on
    /// the GPU, so the CPU only submits a handful of draw calls per frame.
    /// </summary>
    public sealed class GpuContext : IDisposable
    {
        /// <summary>
        /// The colour of the snow: #EBF2FF. Pure white disappears on a light background,
        /// a slightly cool tint reads as snow on a dark one and stays visible on a light one.
        /// </summary>
        public const float SnowColorR = 0.92f;
        public const float SnowColorG = 0.95f;
        public const float SnowColorB = 1.0f;

        public D3D11.Device D3d;
        public DXGI.Device Dxgi;
        public DXGI.Factory2 Factory;
        public D2D1.Factory1 D2dFactory;
        public D2D1.Device D2dDevice;
        public D2D1.DeviceContext Context;
        public D2D1.SolidColorBrush Brush;

        private IntPtr compDevice;
        private bool disposed;

        [DllImport("dcomp.dll")]
        private static extern int DCompositionCreateDevice(IntPtr dxgiDevice, ref Guid iid, out IntPtr dcompDevice);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateTargetDelegate(IntPtr self, IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out IntPtr target);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateVisualDelegate(IntPtr self, out IntPtr visual);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CommitDelegate(IntPtr self);

        private static IntPtr VtableMethod(IntPtr comObject, int index)
        {
            IntPtr vtable = Marshal.ReadIntPtr(comObject);
            return Marshal.ReadIntPtr(vtable, index * IntPtr.Size);
        }

        public static GpuContext TryCreate()
        {
            GpuContext context = new GpuContext();
            try
            {
                context.Init();
                return context;
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("gpu init failed: " + ex.GetType().Name + " " + ex.Message);
                context.Dispose();
                return null;
            }
        }

        private void Init()
        {
            D3d = new D3D11.Device(SharpDX.Direct3D.DriverType.Hardware, D3D11.DeviceCreationFlags.BgraSupport);
            Dxgi = D3d.QueryInterface<DXGI.Device>();
            Factory = new DXGI.Factory2(false);

            Guid iid = new Guid("C37EA93A-E7AA-450D-B16F-9746CB0407F3");
            int hr = DCompositionCreateDevice(Dxgi.NativePointer, ref iid, out compDevice);
            if (hr != 0 || compDevice == IntPtr.Zero)
            {
                throw new InvalidOperationException("DCompositionCreateDevice hr=" + hr);
            }

            D2dFactory = new D2D1.Factory1();
            D2dDevice = new D2D1.Device(D2dFactory, Dxgi);
            Context = new D2D1.DeviceContext(D2dDevice, D2D1.DeviceContextOptions.None);
            // Snow is not pure white: a slightly cool tint still reads as snow on a dark
            // background, but unlike pure white it stays visible on a light one.
            Brush = new D2D1.SolidColorBrush(Context, new Color4(SnowColorR, SnowColorG, SnowColorB, 1f));
            Brush.Opacity = 0.9f;
        }

        public DXGI.SwapChain1 CreateSwapChain(int width, int height)
        {
            DXGI.SwapChainDescription1 desc = new DXGI.SwapChainDescription1();
            desc.Width = width;
            desc.Height = height;
            desc.Format = DXGI.Format.B8G8R8A8_UNorm;
            desc.Stereo = false;
            desc.SampleDescription = new DXGI.SampleDescription(1, 0);
            desc.Usage = DXGI.Usage.RenderTargetOutput;
            desc.BufferCount = 2;
            desc.Scaling = DXGI.Scaling.Stretch;
            desc.SwapEffect = DXGI.SwapEffect.FlipSequential;
            desc.AlphaMode = DXGI.AlphaMode.Premultiplied;
            desc.Flags = DXGI.SwapChainFlags.None;
            return new DXGI.SwapChain1(Factory, D3d, ref desc);
        }

        public D2D1.Bitmap1 CreateTargetBitmap(DXGI.SwapChain1 swapChain)
        {
            using (DXGI.Surface surface = swapChain.GetBackBuffer<DXGI.Surface>(0))
            {
                D2D1.BitmapProperties1 props = new D2D1.BitmapProperties1();
                props.PixelFormat = new D2D1.PixelFormat(DXGI.Format.B8G8R8A8_UNorm, D2D1.AlphaMode.Premultiplied);
                props.DpiX = 96;
                props.DpiY = 96;
                props.BitmapOptions = D2D1.BitmapOptions.Target | D2D1.BitmapOptions.CannotDraw;
                return new D2D1.Bitmap1(Context, surface, props);
            }
        }

        public DComp.Target CreateTarget(IntPtr hwnd)
        {
            CreateTargetDelegate fn = (CreateTargetDelegate)Marshal.GetDelegateForFunctionPointer(
                VtableMethod(compDevice, 6), typeof(CreateTargetDelegate));
            IntPtr targetPtr;
            int hr = fn(compDevice, hwnd, true, out targetPtr);
            if (hr != 0 || targetPtr == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateTargetForHwnd hr=" + hr);
            }
            return new DComp.Target(targetPtr);
        }

        public DComp.Visual CreateVisual()
        {
            CreateVisualDelegate fn = (CreateVisualDelegate)Marshal.GetDelegateForFunctionPointer(
                VtableMethod(compDevice, 7), typeof(CreateVisualDelegate));
            IntPtr visualPtr;
            int hr = fn(compDevice, out visualPtr);
            if (hr != 0 || visualPtr == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateVisual hr=" + hr);
            }
            return new DComp.Visual(visualPtr);
        }

        public void Commit()
        {
            CommitDelegate fn = (CommitDelegate)Marshal.GetDelegateForFunctionPointer(
                VtableMethod(compDevice, 3), typeof(CommitDelegate));
            fn(compDevice);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (Brush != null) Brush.Dispose();
            if (Context != null) Context.Dispose();
            if (D2dDevice != null) D2dDevice.Dispose();
            if (D2dFactory != null) D2dFactory.Dispose();
            if (Factory != null) Factory.Dispose();
            if (Dxgi != null) Dxgi.Dispose();
            if (D3d != null) D3d.Dispose();
            if (compDevice != IntPtr.Zero)
            {
                Marshal.Release(compDevice);
                compDevice = IntPtr.Zero;
            }
        }
    }
}