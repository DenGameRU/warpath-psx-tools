using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    static class ClipProbe
    {
        public static void Run()
        {
            string game = @"D:\Warpath Jurassic Park";
            var archives = RscArchive.ScanGame(game);
            var rows = new List<string>();
            foreach (var a in archives)
            {
                foreach (var e in a.Entries)
                {
                    if (e.Extension != "gaf") continue;
                    if (e.FileName.IndexOf("trex", StringComparison.OrdinalIgnoreCase) < 0 &&
                        e.FileName.IndexOf("raptor", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    try
                    {
                        var m = GafModel.Load(a.ReadEntry(e));
                        var clips = ClipDetector.Detect(m);
                        string segs = string.Join(" ", clips.Select(c => $"[{c.Start}-{c.End}]"));
                        rows.Add($"{Path.GetFileName(a.FilePath),-14} {e.FileName,-16} nv={m.VertexCount,4} fr={m.FrameCount,4} clips={clips.Count}  {segs}");
                    }
                    catch (Exception ex)
                    {
                        rows.Add($"{Path.GetFileName(a.FilePath),-14} {e.FileName,-16} ERR {ex.Message}");
                    }
                }
            }
            File.WriteAllLines(Path.Combine(Environment.CurrentDirectory, "clipprobe.txt"), rows);
            Console.WriteLine($"wrote {rows.Count} rows");
        }
    }
}
