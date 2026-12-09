using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>
    /// Small pool of 32bpp top-down DIB sections. Monitors with identical pixel geometry share
    /// one bitmap: overlays are presented one after another, so the contents can be reused
    /// between UpdateLayeredWindow calls without extra copies.
    /// </summary>
    internal static class DibPool
    {
        internal sealed class Surface
        {
            public IntPtr Hdc;
            public IntPtr Bitmap;
            public IntPtr OldObject;
            public IntPtr Bits;
            public int Width;
            public int Height;
            public int Refs;
        }

        private static readonly List<Surface> Surfaces = new List<Surface>();

        public static Surface Acquire(int width, int height)
        {
            for (int i = 0; i < Surfaces.Count; i++)
            {
                Surface s = Surfaces[i];
                if (s.Width == width && s.Height == height)
                {
                    s.Refs++;
                    return s;
                }
            }

            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            IntPtr hdc = Native.CreateCompatibleDC(screenDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);

            Native.BITMAPINFO bmi = new Native.BITMAPINFO();
            bmi.bmiHeader.biSize = 40;
            bmi.bmiHeader.biWidth = width;
            bmi.bmiHeader.biHeight = -height;
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = 0;

            IntPtr bits;
            IntPtr bitmap = Native.CreateDIBSection(hdc, ref bmi, 0, out bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero)
            {
                Native.DeleteDC(hdc);
                throw new InvalidOperationException("CreateDIBSection failed: " + Marshal.GetLastWin32Error());
            }
            Surface created = new Surface();
            created.Hdc = hdc;
            created.Bitmap = bitmap;
            created.Bits = bits;
            created.OldObject = Native.SelectObject(hdc, bitmap);
            created.Width = width;
            created.Height = height;
            created.Refs = 1;
            Surfaces.Add(created);
            return created;
        }

        public static void Release(Surface surface)
        {
            if (surface == null) return;
            surface.Refs--;
            if (surface.Refs > 0) return;
            Surfaces.Remove(surface);
            Native.SelectObject(surface.Hdc, surface.OldObject);
            Native.DeleteObject(surface.Bitmap);
            Native.DeleteDC(surface.Hdc);
        }
    }
}