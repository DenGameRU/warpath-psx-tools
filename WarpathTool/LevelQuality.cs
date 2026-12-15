using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    /// <summary>
    /// Geometry quality report per arena: how many vertices the triangle list
    /// actually references, how many triangles are degenerate, and the edge-ratio
    /// spread. A mesh that is missing triangle runs shows low vertex coverage
    /// (a chunk of the vertex array is never indexed).
    /// </summary>
    static class LevelQuality
    {
        public static void Run(string gameRoot)
        {
            var bsds = RscArchive.ScanBsdFiles(gameRoot)
                .Where(p => p.IndexOf(@"\DINOS\", StringComparison.OrdinalIgnoreCase) < 0)
                .ToList();

            var rows = new List<string>();
            rows.Add("level        nv    tris   used%  degen%  medRatio  maxRatio");

            foreach (var p in bsds)
            {
                try
                {
                    var lvl = BsdLevel.Load(File.ReadAllBytes(p));
                    int nv = lvl.VertexCount;
                    var used = new bool[nv];
                    int degen = 0;
                    var ratios = new List<double>();

                    foreach (var t in lvl.Triangles)
                    {
                        used[t.A] = used[t.B] = used[t.C] = true;
                        Vec3 a = lvl.Vertices[t.A], b = lvl.Vertices[t.B], c = lvl.Vertices[t.C];
                        double e0 = (b - a).Length, e1 = (c - b).Length, e2 = (a - c).Length;
                        double mx = Math.Max(e0, Math.Max(e1, e2));
                        double mn = Math.Min(e0, Math.Min(e1, e2));
                        if (mx < 1e-3 || mn < 1e-6) { degen++; continue; }
                        ratios.Add(mx / mn);
                    }

                    int usedN = used.Count(x => x);
                    ratios.Sort();
                    double med = ratios.Count > 0 ? ratios[ratios.Count / 2] : 0;
                    double max = ratios.Count > 0 ? ratios[ratios.Count - 1] : 0;
                    double degenPct = lvl.Triangles.Count > 0 ? 100.0 * degen / lvl.Triangles.Count : 0;

                    string name = Path.GetFileName(p);
                    rows.Add($"{name,-12} {nv,5} {lvl.TriangleCount,5}  {100.0*usedN/nv,5:F1}  {degenPct,6:F2}  {med,8:F2}  {max,8:F1}");
                }
                catch (Exception ex)
                {
                    rows.Add($"{Path.GetFileName(p),-12} ERR {ex.Message}");
                }
            }

            File.WriteAllLines(Path.Combine(gameRoot, "WORK", "level_quality.txt"), rows);
            foreach (var r in rows) Console.WriteLine(r);
        }
    }
}
