using System;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    static class RscListProbe
    {
        public static void Run(string gameRoot, string name)
        {
            var arcs = RscArchive.ScanGame(gameRoot);
            foreach (var a in arcs)
            {
                if (!string.Equals(Path.GetFileName(a.FilePath), name, StringComparison.OrdinalIgnoreCase)) continue;
                Console.WriteLine($"=== {a.FilePath}  ({new FileInfo(a.FilePath).Length} bytes, {a.Entries.Count} entries) ===");
                foreach (var e in a.Entries)
                    Console.WriteLine($"  idx={e.Index,3} size={e.Size,8} off=0x{e.Offset:X6}  {e.SourcePath}");
            }
        }
    }
}
