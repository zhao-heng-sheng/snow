using System;
using System.IO;
using System.Reflection;

namespace SnowEffect
{
    /// <summary>
    /// The GPU bindings ship inside the executable as manifest resources, so a download of the
    /// single .exe is enough. The resolver is installed before any SharpDX-typed member is
    /// JIT-compiled; otherwise the runtime would fail to load the type before this class runs.
    /// </summary>
    internal static class EmbeddedAssemblies
    {
        private static readonly string[] Names = new string[]
        {
            "SharpDX.dll",
            "SharpDX.Mathematics.dll",
            "SharpDX.DXGI.dll",
            "SharpDX.Direct2D1.dll",
            "SharpDX.Direct3D11.dll",
            "SharpDX.DirectComposition.dll"
        };

        private static bool installed;

        public static void Install()
        {
            if (installed) return;
            installed = true;
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        }

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            string requested;
            try
            {
                requested = new AssemblyName(args.Name).Name + ".dll";
            }
            catch (Exception)
            {
                return null;
            }

            for (int i = 0; i < Names.Length; i++)
            {
                if (string.Equals(Names[i], requested, StringComparison.OrdinalIgnoreCase))
                {
                    return Load(Names[i]);
                }
            }
            return null;
        }

        private static Assembly Load(string name)
        {
            try
            {
                using (Stream stream = typeof(EmbeddedAssemblies).Assembly.GetManifestResourceStream(name))
                {
                    if (stream == null) return null;
                    byte[] buffer = new byte[stream.Length];
                    int read = 0;
                    while (read < buffer.Length)
                    {
                        int n = stream.Read(buffer, read, buffer.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read != buffer.Length)
                    {
                        Array.Resize(ref buffer, read);
                    }
                    return Assembly.Load(buffer);
                }
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("embedded assembly load failed: " + name + " " + ex.GetType().Name);
                return null;
            }
        }
    }
}
