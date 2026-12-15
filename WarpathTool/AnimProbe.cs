using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using WarpathTool.Core;

namespace WarpathTool
{
    /// <summary>
    /// For every dino folder, list every GAF in every RSC archive with its frame
    /// count and an MD5 over the raw frame bytes. If the 6 per-dino archives hold
    /// different hashes, each archive is a separate action and the tool must read
    /// all of them to expose more than one animation.
    /// </summary>
    static class AnimProbe
    {
        public static void Run(string gameRoot)
        {
            var archives = RscArchive.ScanGame(gameRoot);
            var rows = new List<string>();

            var byDir = archives
                .Where(a => a.FilePath.IndexOf(@"\DINOS\", StringComparison.OrdinalIgnoreCase) >= 0)
                .GroupBy(a => Path.GetDirectoryName(a.FilePath))
                .OrderBy(g => g.Key);

            foreach (var g in byDir)
            {
                rows.Add($"=== {Path.GetFileName(g.Key)} ===");
                foreach (var a in g.OrderBy(x => x.FilePath))
                {
                    foreach (var e in a.Entries)
                    {
                        if (e.Extension != "gaf") continue;
                        try
                        {
                            var m = GafModel.Load(a.ReadEntry(e));
                            // hash the frame array only (geometry+tex vary, motion is what matters)
                            byte[] h;
                            using (var md5 = MD5.Create())
                            {
                                var ms = new MemoryStream();
                                for (int f = 0; f < m.Frames.Length; f++)
                                    for (int v = 0; v < m.Frames[f].Length; v++)
                                    {
                                        ms.Write(BitConverter.GetBytes(m.Frames[f][v].X), 0, 4);
                                        ms.Write(BitConverter.GetBytes(m.Frames[f][v].Y), 0, 4);
                                        ms.Write(BitConverter.GetBytes(m.Frames[f][v].Z), 0, 4);
                                    }
                                h = md5.ComputeHash(ms.ToArray());
                            }
                            string hash = BitConverter.ToString(h).Replace("-", "").Substring(0, 10);
                            int clips = ClipDetector.Detect(m).Count;
                            rows.Add($"  {Path.GetFileName(a.FilePath),-14} {e.FileName,-14} fr={m.FrameCount,4} nv={m.VertexCount,4} clips={clips} anim={hash}");
                        }
                        catch (Exception ex)
                        {
                            rows.Add($"  {Path.GetFileName(a.FilePath),-14} {e.FileName,-14} ERR {ex.Message}");
                        }
                    }
                }
                rows.Add("");
            }

            File.WriteAllLines(Path.Combine(gameRoot, "WORK", "animprobe.txt"), rows);
            Console.WriteLine($"wrote {rows.Count} lines");
        }
    }
}
