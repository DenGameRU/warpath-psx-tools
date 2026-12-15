using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    /// <summary>
    /// Game-wide inventory of GAF frame counts. Tells us whether the long
    /// multi-action files exist for every dinosaur or only for a few.
    /// </summary>
    static class GafInventory
    {
        public static void Run(string gameRoot)
        {
            var arcs = RscArchive.ScanGame(gameRoot);
            var rows = new List<string>();
            var buckets = new Dictionary<string, int>();

            foreach (var a in arcs)
                foreach (var e in a.Entries)
                {
                    if (e.Extension != "gaf") continue;
                    try
                    {
                        var m = GafModel.Load(a.ReadEntry(e));
                        string rel = a.FilePath.Substring(gameRoot.Length).TrimStart('\\');
                        rows.Add($"{m.FrameCount,5} fr {m.VertexCount,5} nv  {e.Size,8} B  {rel}");
                        string key = m.FrameCount > 60 ? "LONG (>60)" : "SHORT (<=60)";
                        buckets.TryGetValue(key, out int n); buckets[key] = n + 1;
                    }
                    catch { }
                }

            rows.Sort((x, y) => int.Parse(y.Substring(0, 5).Trim()).CompareTo(int.Parse(x.Substring(0, 5).Trim())));
            File.WriteAllLines(Path.Combine(gameRoot, "WORK", "gaf_inventory.txt"), rows);
            Console.WriteLine($"{rows.Count} gaf files");
            foreach (var kv in buckets) Console.WriteLine($"  {kv.Key}: {kv.Value}");
            Console.WriteLine();
            foreach (var r in rows.Take(14)) Console.WriteLine(r);
        }
    }
}
