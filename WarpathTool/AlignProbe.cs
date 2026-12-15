using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    /// <summary>
    /// Works out how the 115-frame trex.gaf is composed. For each 25-frame stub
    /// animation (trex1a/1b/1c/2a/2b/2c) we search trex.gaf for the frame whose
    /// pose is closest to the stub's frame 0, then report the offset and the
    /// residual. If every stub lands on a distinct offset, trex.gaf is a
    /// concatenation of the per-variant actions and those offsets are the real
    /// action boundaries — far more trustworthy than energy heuristics.
    /// </summary>
    static class AlignProbe
    {
        static double Dist(Vec3[] a, Vec3[] b)
        {
            int n = Math.Min(a.Length, b.Length);
            if (n == 0) return double.MaxValue;
            double s = 0;
            for (int i = 0; i < n; i++)
            {
                double dx = a[i].X - b[i].X, dy = a[i].Y - b[i].Y, dz = a[i].Z - b[i].Z;
                s += Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            return s / n;
        }

        public static void Run(string gameRoot, string folder)
        {
            var archives = RscArchive.ScanGame(gameRoot);
            var arcs = archives.Where(a =>
                string.Equals(Path.GetDirectoryName(a.FilePath),
                              Path.Combine(gameRoot, "DATA", "DINOS", folder),
                              StringComparison.OrdinalIgnoreCase)).ToList();

            GafModel main = null;
            var stubs = new List<(string name, GafModel m)>();

            foreach (var a in arcs)
                foreach (var e in a.Entries)
                {
                    if (e.Extension != "gaf") continue;
                    var m = GafModel.Load(a.ReadEntry(e));
                    // the long one is the combined file
                    if (m.FrameCount > 60) main = m;
                    else stubs.Add((e.FileName, m));
                }

            if (main == null) { Console.WriteLine("no long gaf found"); return; }

            var rows = new List<string>();
            rows.Add($"main: {main.FrameCount} frames, nv={main.VertexCount}");
            rows.Add("");

            foreach (var (name, m) in stubs)
            {
                // best offset for this stub's frame 0 anywhere in main
                double best = double.MaxValue; int bestF = -1;
                for (int f = 0; f + m.FrameCount <= main.FrameCount; f++)
                {
                    double d = Dist(main.Frames[f], m.Frames[0]);
                    if (d < best) { best = d; bestF = f; }
                }
                // residual if the whole stub sits at bestF
                double resid = 0;
                if (bestF >= 0)
                    for (int k = 0; k < m.FrameCount; k++)
                        resid += Dist(main.Frames[bestF + k], m.Frames[k]);
                if (bestF >= 0) resid /= m.FrameCount;

                rows.Add($"{name,-14} fr={m.FrameCount,3}  bestFrame0={bestF,3}  d0={best,7:F2}  meanResid={resid,7:F2}");
            }

            File.WriteAllLines(Path.Combine(gameRoot, "WORK", $"align_{folder}.txt"), rows);
            foreach (var r in rows) Console.WriteLine(r);
        }
    }
}
