using System;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    static class TintProbe
    {
        public static void Run(string gameRoot)
        {
            foreach (var p in RscArchive.ScanBsdFiles(gameRoot)
                        .Where(x => x.IndexOf(@"\DINOS\", StringComparison.OrdinalIgnoreCase) < 0))
            {
                var l = BsdLevel.Load(File.ReadAllBytes(p));
                double r = 0, g = 0, b = 0;
                foreach (int c in l.Colors)
                {
                    r += (c >> 16) & 0xFF; g += (c >> 8) & 0xFF; b += c & 0xFF;
                }
                int n = l.Colors.Length;
                r /= n; g /= n; b /= n;
                double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                Console.WriteLine($"{Path.GetFileName(p),-12} tint=({r,5:F0},{g,5:F0},{b,5:F0}) lum={lum,6:F1}  win=[{Math.Max(6, lum * 0.40):F0}..{Math.Min(210, lum * 2.60):F0}]");
            }
        }
    }
}
