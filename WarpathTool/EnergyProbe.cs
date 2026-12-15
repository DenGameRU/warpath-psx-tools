using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    /// <summary>
    /// Dumps the per-frame motion-energy curve for the multi-action GAFs so the
    /// clip segmentation thresholds can be tuned against real numbers.
    /// </summary>
    static class EnergyProbe
    {
        static float MeanDist(Vec3[] a, Vec3[] b)
        {
            int n = Math.Min(a.Length, b.Length);
            if (n == 0) return 0f;
            double s = 0;
            for (int i = 0; i < n; i++)
            {
                float dx = a[i].X - b[i].X, dy = a[i].Y - b[i].Y, dz = a[i].Z - b[i].Z;
                s += Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            return (float)(s / n);
        }

        public static void Run(string gameRoot, string arcName, string gafName)
        {
            var archives = RscArchive.ScanGame(gameRoot);
            foreach (var a in archives)
            {
                if (!string.Equals(Path.GetFileName(a.FilePath), arcName, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var e in a.Entries)
                {
                    if (!string.Equals(e.FileName, gafName, StringComparison.OrdinalIgnoreCase)) continue;
                    var m = GafModel.Load(a.ReadEntry(e));
                    int nf = m.Frames.Length;
                    var rows = new List<string>();
                    var e2 = new float[nf];
                    for (int f = 0; f < nf - 1; f++) e2[f] = MeanDist(m.Frames[f], m.Frames[f + 1]);
                    e2[nf - 1] = e2[nf - 2];

                    var sorted = (float[])e2.Clone(); Array.Sort(sorted);
                    float med = sorted[sorted.Length / 2];
                    rows.Add($"file={e.FileName} frames={nf} median={med:F3}");

                    for (int f = 0; f < nf; f++)
                    {
                        int bars = (int)Math.Round(e2[f] * 2);
                        if (bars > 60) bars = 60;
                        rows.Add($"{f,4}  {e2[f],7:F3}  {new string('#', bars)}");
                    }
                    File.WriteAllLines(Path.Combine(gameRoot, "WORK", $"energy_{Path.GetFileNameWithoutExtension(e.FileName)}.txt"), rows);
                    Console.WriteLine($"wrote energy_{Path.GetFileNameWithoutExtension(e.FileName)}.txt ({nf} frames, median {med:F3})");
                }
            }
        }
    }
}
