using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    /// <summary>
    /// Renders the middle frame of every detected clip so the action split can be
    /// checked visually: if the three poses differ clearly, the segmentation is
    /// finding real actions rather than slicing one animation at random.
    /// </summary>
    static class ClipRender
    {
        public static void Run(string gameRoot, string arcName, string gafName, string outDir)
        {
            Directory.CreateDirectory(outDir);
            var arcs = RscArchive.ScanGame(gameRoot);
            foreach (var a in arcs)
            {
                if (!string.Equals(Path.GetFileName(a.FilePath), arcName, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var e in a.Entries)
                {
                    if (!string.Equals(e.FileName, gafName, StringComparison.OrdinalIgnoreCase)) continue;
                    var m = GafModel.Load(a.ReadEntry(e));
                    var tex = TextureResolver.Load(e, a);
                    var clips = ClipDetector.Detect(m);

                    Console.WriteLine($"{e.FileName}: {m.FrameCount} frames -> {clips.Count} clips");
                    foreach (var c in clips)
                        Console.WriteLine($"   {c.Name}: frames {c.Start}..{c.End}");

                    var rnd = new MeshRenderer();
                    rnd.Resize(420, 420);
                    rnd.Yaw = 0.55f; rnd.Pitch = 0.18f;

                    for (int i = 0; i < clips.Count; i++)
                    {
                        var c = clips[i];
                        // three samples per clip: start, middle, end
                        int[] picks = { c.Start, (c.Start + c.End) / 2, c.End };
                        for (int k = 0; k < picks.Length; k++)
                        {
                            var pose = m.GetPose(picks[k]);
                            m.ComputeNormals(pose);
                            rnd.Render(m, pose, tex);
                            using (var bmp = rnd.ToBitmap())
                                bmp.Save(Path.Combine(outDir,
                                    $"clip{i + 1}_{k}_f{picks[k]:D3}.png"), ImageFormat.Png);
                        }
                    }
                }
            }
        }
    }
}
