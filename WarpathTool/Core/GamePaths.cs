using System;
using System.IO;

namespace WarpathTool.Core
{
    /// <summary>
    /// Locates the game installation.
    ///
    /// The path is never baked into the repository: it is resolved at run time,
    /// in this order:
    ///
    ///   1. the WARPATH_DIR environment variable;
    ///   2. a "game" folder next to the executable;
    ///   3. walking up from the executable looking for a folder with DATA/ in it
    ///      (covers running straight out of the game's WORK/ subfolder);
    ///   4. a few conventional install locations.
    ///
    /// A candidate only counts if it actually contains DATA/, so a stale or
    /// unrelated path is rejected instead of producing confusing parse errors.
    /// </summary>
    public static class GamePaths
    {
        /// <summary>Resolved game root, or null when nothing was found.</summary>
        public static string Root
        {
            get
            {
                string env = Environment.GetEnvironmentVariable("WARPATH_DIR");
                if (IsGame(env)) return env;

                string exe = AppDomain.CurrentDomain.BaseDirectory;

                string local = Path.Combine(exe, "game");
                if (IsGame(local)) return local;

                // Walk up: bin/Debug/net8.0-windows -> ... -> <game>/WORK/WarpathTool
                var dir = new DirectoryInfo(exe);
                for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
                {
                    if (IsGame(dir.FullName)) return dir.FullName;
                    // also accept "<parent>/Warpath Jurassic Park" style siblings
                    foreach (var sub in SafeDirs(dir.FullName))
                        if (IsGame(sub)) return sub;
                }

                foreach (var d in new[] { @"D:\Warpath Jurassic Park", @"C:\Warpath Jurassic Park" })
                    if (IsGame(d)) return d;

                return null;
            }
        }

        /// <summary>Same as Root, but throws a helpful message instead of returning null.</summary>
        public static string Require()
        {
            string r = Root;
            if (r == null)
                throw new DirectoryNotFoundException(
                    "Game folder not found. Set the WARPATH_DIR environment variable to the " +
                    "folder that contains DATA/ (e.g. the one with SLUS_009.76).");
            return r;
        }

        public static bool IsGame(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            try { return Directory.Exists(Path.Combine(dir, "DATA")); }
            catch { return false; }
        }

        static string[] SafeDirs(string path)
        {
            try { return Directory.GetDirectories(path); }
            catch { return Array.Empty<string>(); }
        }
    }
}
