using System;
using System.IO;

namespace SnowEffect
{
    /// <summary>
    /// Tiny append-only diagnostics log next to the executable. Verbose tracing is only
    /// enabled when the SNOW_DEBUG environment variable is set to 1; warnings and errors
    /// are always recorded.
    /// </summary>
    internal static class DebugLog
    {
        private static readonly object Sync = new object();
        private static readonly string LogPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "snow-effect.log");
        private static readonly bool Verbose = Environment.GetEnvironmentVariable("SNOW_DEBUG") == "1";

        /// <summary>True when SNOW_DEBUG=1, so callers can skip building verbose messages.</summary>
        public static bool Enabled { get { return Verbose; } }

        public static void Write(string message)
        {
            if (!Verbose) return;
            Append(message);
        }

        public static void WriteAlways(string message)
        {
            Append(message);
        }

        private static void Append(string message)
        {
            try
            {
                lock (Sync)
                {
                    File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine);
                }
            }
            catch (Exception)
            {
            }
        }
    }
}