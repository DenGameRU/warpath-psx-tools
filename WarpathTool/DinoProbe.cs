using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    /// <summary>
    /// Headless check of the same selection ShowDinoMesh performs, so we can see
    /// which GAF each dino BSD actually resolves to and how many clips it yields.
    /// </summary>
    static class DinoProbe
    {
        public static void Run(string gameRoot)
        {
            var archives = RscArchive.ScanGame(gameRoot);
            var bsds = RscArchive.ScanBsdFiles(gameRoot)
                .Where(p => p.IndexOf(@"\DINOS\", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            var rows = new List<string>();
            var byDir = new Dictionary<string, (string gaf, int frames, int clips, int size)>();

            foreach (var p in bsds)
            {
                string dir = Path.GetDirectoryName(p);
                if (byDir.ContainsKey(dir)) continue;

                var arcs = archives.Where(a =>
                    string.Equals(Path.GetDirectoryName(a.FilePath), dir, StringComparison.OrdinalIgnoreCase)).ToList();

                RscEntry gaf = null; RscArchive gafArc = null;
                foreach (var a in arcs)
                    foreach (var e in a.Entries)
                        if (e.Extension == "gaf")
                            if (gaf == null || e.Size > gaf.Size) { gaf = e; gafArc = a; }

                if (gaf == null) { byDir[dir] = ("<none>", 0, 0, 0); continue; }
                var m = GafModel.Load(gafArc.ReadEntry(gaf));
                int clips = ClipDetector.Detect(m).Count;
                byDir[dir] = (gaf.FileName, m.FrameCount, clips, (int)gaf.Size);
            }

            foreach (var kv in byDir.OrderBy(k => k.Key))
                rows.Add($"{Path.GetFileName(kv.Key),-10} -> {kv.Value.gaf,-16} fr={kv.Value.frames,4} clips={kv.Value.clips}  size={kv.Value.size}");

            File.WriteAllLines(Path.Combine(gameRoot, "WORK", "dinoprobe.txt"), rows);
            Console.WriteLine($"wrote {rows.Count} dino folders");
        }
    }
}
