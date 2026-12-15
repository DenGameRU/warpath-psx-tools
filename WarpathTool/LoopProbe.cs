using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    /// <summary>
    /// Answers "how many actions are really in trex.gaf?" by measuring how close
    /// each frame is to frame 0. If the file is a concatenation of independent
    /// actions, every action starts near frame 0's pose and the curve dips back
    /// to ~0 at each action boundary.
    /// </summary>
    static class LoopProbe
    {
        static double Dist(Vec3[] a, Vec3[] b)
        {
            int n = Math.Min(a.Length, b.Length);
            if (n == 0) return 0;
            double s = 0;
            for (int i = 0; i < n; i++)
            {
                double dx = a[i].X - b[i].X, dy = a[i].Y - b[i].Y, dz = a[i].Z - b[i].Z;
                s += Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            return s / n;
        }

        public static void Run(string gameRoot, string arcName, string gafName)
        {
            var arcs = RscArchive.ScanGame(gameRoot);
            foreach (var a in arcs)
            {
                if (!string.Equals(Path.GetFileName(a.FilePath), arcName, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var e in a.Entries)
                {
                    if (!string.Equals(e.FileName, gafName, StringComparison.OrdinalIgnoreCase)) continue;
                    var m = GafModel.Load(a.ReadEntry(e));
                    var rows = new List<string>();
                    int nf = m.FrameCount;

                    // distance of every frame from frame 0, and from frame 1 (avoids a
                    // pathological rest pose at 0)
                    rows.Add("frame  d(f0)   d(f1)   d(prev)  bar");
                    double maxD = 0;
                    var d0 = new double[nf];
                    var d1 = new double[nf];
                    var dp = new double[nf];
                    for (int f = 0; f < nf; f++)
                    {
                        d0[f] = Dist(m.Frames[f], m.Frames[0]);
                        d1[f] = Dist(m.Frames[f], m.Frames[1]);
                        dp[f] = f > 0 ? Dist(m.Frames[f], m.Frames[f - 1]) : 0;
                        if (d0[f] > maxD) maxD = d0[f];
                    }
                    for (int f = 0; f < nf; f++)
                    {
                        int bars = maxD > 0 ? (int)Math.Round(60 * d0[f] / maxD) : 0;
                        rows.Add($"{f,4}  {d0[f],7:F2} {d1[f],7:F2} {dp[f],7:F2}  {new string('#', bars)}");
                    }
                    string outp = Path.Combine(gameRoot, "WORK", $"loop_{Path.GetFileNameWithoutExtension(gafName)}.txt");
                    File.WriteAllLines(outp, rows);
                    Console.WriteLine($"wrote {Path.GetFileName(outp)}  frames={nf} maxDist={maxD:F1}");

                    // print the local minima of d0 (candidate action starts)
                    var mins = new List<(int f, double v)>();
                    for (int f = 2; f < nf - 2; f++)
                        if (d0[f] < d0[f - 1] && d0[f] <= d0[f + 1] && d0[f] < maxD * 0.35)
                            mins.Add((f, d0[f]));
                    Console.WriteLine("  candidate rest points (d(f0) < 35% max):");
                    foreach (var (f, v) in mins) Console.WriteLine($"    frame {f,3}  d={v,7:F2}");
                }
            }
        }
    }
}
