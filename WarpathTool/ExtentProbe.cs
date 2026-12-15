using System;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    static class ExtentProbe
    {
        public static void Run(string gameRoot)
        {
            var bsds = RscArchive.ScanBsdFiles(gameRoot)
                .Where(p => p.IndexOf(@"\DINOS\", StringComparison.OrdinalIgnoreCase) < 0);
            foreach (var p in bsds)
            {
                var l = BsdLevel.Load(File.ReadAllBytes(p));
                float minX = l.Vertices.Min(v => v.X), maxX = l.Vertices.Max(v => v.X);
                float minZ = l.Vertices.Min(v => v.Z), maxZ = l.Vertices.Max(v => v.Z);
                float minY = l.Vertices.Min(v => v.Y), maxY = l.Vertices.Max(v => v.Y);
                Console.WriteLine($"{Path.GetFileName(p),-12} X {maxX-minX,7:F0}  Y {maxY-minY,7:F0}  Z {maxZ-minZ,7:F0}");
            }
        }
    }
}
