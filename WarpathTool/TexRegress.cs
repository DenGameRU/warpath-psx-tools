using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using WarpathTool.Core;

namespace WarpathTool
{
    /// <summary>
    /// Regression guard for shared-renderer state leakage.
    ///
    /// The window owns ONE MeshRenderer and reuses it for arenas and dinosaurs.
    /// Opening an arena used to leave UseAtlas/Exposure set, so the next dinosaur
    /// was sampled through the arena's VRAM canvas and came out untextured.
    /// This probe reproduces that exact order on a single instance and fails if
    /// the dinosaur render is not actually textured.
    /// </summary>
    static class TexRegress
    {
        public static void Run(string outDir)
        {
            Directory.CreateDirectory(outDir);
            string game = GamePaths.Require();
            var log = new System.Text.StringBuilder();

            // 1. render an arena first (this is what sets the stale state)
            string bsd = Directory.GetFiles(Path.Combine(game, "DATA", "BSD", "ACT_13"), "*.BSD").First();
            var lvl = BsdLevel.Load(File.ReadAllBytes(bsd));
            string taf = Path.ChangeExtension(bsd, ".TAF");
            var atlas = VramAtlas.Build(TimReader.ReadAllFromTaf(File.ReadAllBytes(taf)));

            var rnd = new MeshRenderer();
            rnd.Resize(420, 420);
            rnd.RenderLevelAtlas(lvl, atlas);
            using (var b = rnd.ToBitmap()) b.Save(Path.Combine(outDir, "step1_arena.png"), ImageFormat.Png);
            log.AppendLine($"step1 arena: UseAtlas={rnd.UseAtlas} Exposure={rnd.Exposure:F2}");

            // 2. now a dinosaur on the SAME renderer instance
            var arc = RscArchive.Open(Path.Combine(game, "DATA", "DINOS", "TREX", "TREX.RSC"));
            var gafE = arc.Entries.First(x => x.Extension == "gaf");
            var texE = arc.Entries.First(x => x.Extension == "tim");
            var model = GafModel.Load(arc.ReadEntry(gafE));
            var tex = TimReader.Read(arc.ReadEntry(texE));

            rnd.Yaw = 0.7f; rnd.Pitch = 0.2f;
            var pose = model.GetPose(0);
            model.ComputeNormals(pose);
            rnd.Render(model, pose, tex);
            using (var b = rnd.ToBitmap()) b.Save(Path.Combine(outDir, "step2_dino.png"), ImageFormat.Png);
            log.AppendLine($"step2 dino : UseAtlas={rnd.UseAtlas} Exposure={rnd.Exposure:F2}");

            // 3. measure: a textured model has many distinct colours, an
            //    untextured/vertex-coloured one collapses to very few.
            using (var bmp = new Bitmap(Path.Combine(outDir, "step2_dino.png")))
            {
                var set = new System.Collections.Generic.HashSet<int>();
                int fg = 0;
                for (int y = 0; y < bmp.Height; y++)
                    for (int x = 0; x < bmp.Width; x++)
                    {
                        int c = bmp.GetPixel(x, y).ToArgb() & 0xFFFFFF;
                        // skip the dark background gradient
                        int r = (c >> 16) & 0xFF, g = (c >> 8) & 0xFF, bl = c & 0xFF;
                        if (r < 70 && g < 70 && bl < 80 && Math.Abs(r - g) < 12) continue;
                        fg++; set.Add(c);
                    }
                log.AppendLine($"dino pixels={fg} uniqueColours={set.Count}");
                bool pass = set.Count >= 300;
                log.AppendLine(pass ? "RESULT: PASS — dinosaur is textured" : "RESULT: FAIL — dinosaur lost its texture");
            }

            File.WriteAllText(Path.Combine(outDir, "texregress.log"), log.ToString());
        }
    }
}
