using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    /// <summary>
    /// Simulates exactly what MainForm does when a dinosaur is opened: pick the
    /// BSD's folder, take the largest GAF, then apply the "full action set"
    /// upgrade, and report the clip count the user will actually see.
    /// </summary>
    static class DinoOpenProbe
    {
        public static void Run(string gameRoot)
        {
            var archives = RscArchive.ScanGame(gameRoot);
            var bsds = RscArchive.ScanBsdFiles(gameRoot)
                .Where(p => p.IndexOf(@"\DINOS\", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            var seen = new HashSet<string>();
            var rows = new List<string>();

            foreach (var bsd in bsds)
            {
                string dir = Path.GetDirectoryName(bsd);
                if (!seen.Add(dir)) continue;

                var arcs = archives.Where(a =>
                    string.Equals(Path.GetDirectoryName(a.FilePath), dir, StringComparison.OrdinalIgnoreCase)).ToList();

                // step 1: largest gaf in the folder (what ShowDinoMesh does)
                RscEntry gaf = null; RscArchive gafArc = null;
                foreach (var a in arcs)
                    foreach (var e in a.Entries)
                        if (e.Extension == "gaf" && (gaf == null || e.Size > gaf.Size)) { gaf = e; gafArc = a; }
                if (gaf == null) { rows.Add($"{Path.GetFileName(dir),-9} no gaf"); continue; }

                var m1 = GafModel.Load(gafArc.ReadEntry(gaf));
                int c1 = ClipDetector.Detect(m1).Count;

                // step 2: the auto-upgrade in ShowResource
                RscEntry best = null; RscArchive bestArc = null;
                foreach (var a in arcs)
                {
                    if (!string.Equals(Path.GetDirectoryName(a.FilePath), dir, StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var e in a.Entries)
                    {
                        if (e.Extension != "gaf") continue;
                        if (ReferenceEquals(e, gaf)) continue;
                        if (e.Size <= gaf.Size * 1.5) continue;
                        if (best == null || e.Size > best.Size) { best = e; bestArc = a; }
                    }
                }

                string finalName = gaf.FileName;
                int frames = m1.FrameCount, clips = c1;
                if (best != null)
                {
                    var m2 = GafModel.Load(bestArc.ReadEntry(best));
                    if (m2.FrameCount > m1.FrameCount)
                    {
                        finalName = best.FileName; frames = m2.FrameCount;
                        clips = ClipDetector.Detect(m2).Count;
                    }
                }

                rows.Add($"{Path.GetFileName(dir),-9} opens {finalName,-14} fr={frames,4} clips={clips}  (was {gaf.FileName} {m1.FrameCount}fr/{c1}clip)");
            }

            File.WriteAllLines(Path.Combine(gameRoot, "WORK", "dinoopen.txt"), rows);
            foreach (var r in rows) Console.WriteLine(r);
        }
    }
}
