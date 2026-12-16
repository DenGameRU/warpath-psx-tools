using System;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using WarpathTool.Core;

namespace WarpathTool
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--selftest")
            {
                RunSelfTest(args[1]);
                return;
            }
            if (args.Length >= 2 && args[0] == "--export-obj")
            {
                RunExportObj(args[1], args.Length > 2 ? args[2] : ".");
                return;
            }
            if (args.Length >= 2 && args[0] == "--export-anim")
            {
                RunExportAnim(args[1], args.Length > 2 ? args[2] : "*");
                return;
            }
            if (args.Length >= 2 && args[0] == "--test-levels")
            {
                RunTestLevels(args[1]);
                return;
            }
            if (args.Length >= 2 && args[0] == "--dump-taf")
            {
                RunDumpTaf(args[1], args.Length > 2 ? args[2] : "*");
                return;
            }
            if (args.Length >= 1 && args[0] == "--clips")
            {
                ClipProbe.Run();
                return;
            }
            if (args.Length >= 1 && args[0] == "--dinos")
            {
                DinoProbe.Run(@"D:\Warpath Jurassic Park");
                return;
            }
            if (args.Length >= 1 && args[0] == "--anims")
            {
                AnimProbe.Run(@"D:\Warpath Jurassic Park");
                return;
            }
            if (args.Length >= 1 && args[0] == "--align")
            {
                AlignProbe.Run(@"D:\Warpath Jurassic Park", args.Length > 1 ? args[1] : "TREX");
                return;
            }
            if (args.Length >= 1 && args[0] == "--rsc")
            {
                RscListProbe.Run(@"D:\Warpath Jurassic Park", args.Length > 1 ? args[1] : "TREX.RSC");
                return;
            }
            if (args.Length >= 1 && args[0] == "--gafinv")
            {
                GafInventory.Run(@"D:\Warpath Jurassic Park");
                return;
            }
            if (args.Length >= 1 && args[0] == "--dinoopen")
            {
                DinoOpenProbe.Run(@"D:\Warpath Jurassic Park");
                return;
            }
            if (args.Length >= 1 && args[0] == "--quality")
            {
                LevelQuality.Run(@"D:\Warpath Jurassic Park");
                return;
            }
            if (args.Length >= 1 && args[0] == "--extent")
            {
                ExtentProbe.Run(@"D:\Warpath Jurassic Park");
                return;
            }
            if (args.Length >= 1 && args[0] == "--tint")
            {
                TintProbe.Run(@"D:\Warpath Jurassic Park");
                return;
            }
            if (args.Length >= 1 && args[0] == "--cliprender")
            {
                ClipRender.Run(@"D:\Warpath Jurassic Park",
                    args.Length > 1 ? args[1] : "TREX.RSC",
                    args.Length > 2 ? args[2] : "trex.gaf",
                    args.Length > 3 ? args[3] : "../clips_trex");
                return;
            }
            if (args.Length >= 1 && args[0] == "--loop")
            {
                LoopProbe.Run(@"D:\Warpath Jurassic Park",
                    args.Length > 1 ? args[1] : "TREX.RSC",
                    args.Length > 2 ? args[2] : "trex.gaf");
                return;
            }
            if (args.Length >= 1 && args[0] == "--energy")
            {
                EnergyProbe.Run(@"D:\Warpath Jurassic Park",
                    args.Length > 1 ? args[1] : "TREX.RSC",
                    args.Length > 2 ? args[2] : "trex.gaf");
                return;
            }


            if (args.Length >= 1 && args[0] == "--texregress")
            {
                TexRegress.Run(args.Length > 1 ? args[1] : "texregress");
                return;
            }

            string openFolder = null, selectName = null;
            bool play = false;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--open") openFolder = args[i + 1];
                else if (args[i] == "--select") selectName = args[i + 1];
            }
            foreach (var a in args) if (a == "--play") play = true;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form = new MainForm(openFolder, selectName, play);
            Application.Run(form);
        }

        /// <summary>
        /// Headless validation: parse every TIM and GAF under the game folder,
        /// render a few models to PNG so the renderer can be verified without
        /// opening the window.
        /// </summary>
        static void RunSelfTest(string outDir)
        {
            Directory.CreateDirectory(outDir);
            string game = @"D:\Warpath Jurassic Park";
            var archives = RscArchive.ScanGame(game);
            int timOk = 0, timFail = 0, gafOk = 0, gafFail = 0, trisTotal = 0;
            var log = new System.Text.StringBuilder();

            foreach (var a in archives)
            {
                foreach (var e in a.Entries)
                {
                    try
                    {
                        byte[] d = a.ReadEntry(e);
                        if (e.Extension == "tim")
                        {
                            if (TimReader.IsTim(d)) { TimReader.Read(d); timOk++; }
                        }
                        else if (e.Extension == "gaf")
                        {
                            var m = GafModel.Load(d);
                            gafOk++;
                            trisTotal += m.Triangles.Count;
                            if (m.VertexCount > 200 && m.FrameCount > 0 && gafOk <= 3)
                            {
                                TimImage tex = null;
                                var timEntry = a.Entries.FirstOrDefault(x => x.Extension == "tim" &&
                                    Path.GetFileNameWithoutExtension(x.FileName).ToLowerInvariant() ==
                                    Path.GetFileNameWithoutExtension(e.FileName).ToLowerInvariant());
                                if (timEntry != null) tex = TimReader.Read(a.ReadEntry(timEntry));
                                var rnd = new MeshRenderer();
                                rnd.Resize(720, 720);
                                rnd.Render(m, m.Positions, tex);
                                using (var bmp = rnd.ToBitmap())
                                    bmp.Save(Path.Combine(outDir, Path.GetFileNameWithoutExtension(e.FileName) + "_pose.png"), ImageFormat.Png);
                                if (m.FrameCount > 3)
                                {
                                    var pose = m.GetPose(m.FrameCount / 2);
                                    m.ComputeNormals(pose);
                                    rnd.Render(m, pose, tex);
                                    using (var bmp = rnd.ToBitmap())
                                        bmp.Save(Path.Combine(outDir, Path.GetFileNameWithoutExtension(e.FileName) + "_anim.png"), ImageFormat.Png);
                                }
                                log.AppendLine($"rendered {e.FileName}: nv={m.VertexCount} tris={m.Triangles.Count} frames={m.FrameCount} tex={(tex != null ? tex.Width + "x" + tex.Height : "none")}");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        if (e.Extension == "tim") timFail++;
                        else if (e.Extension == "gaf") { gafFail++; log.AppendLine("FAIL " + e.FileName + ": " + ex.Message); }
                    }
                }
            }
            log.Insert(0, $"archives={archives.Count} tim ok={timOk} fail={timFail} gaf ok={gafOk} fail={gafFail} tris={trisTotal}\r\n");
            File.WriteAllText(Path.Combine(outDir, "selftest.log"), log.ToString());
        }

        /// <summary>Parse every BSD level, report stats and render a preview of each.</summary>
        static void RunTestLevels(string outDir)
        {
            Directory.CreateDirectory(outDir);
            string game = @"D:\Warpath Jurassic Park";
            var bsds = RscArchive.ScanBsdFiles(game);
            var log = new System.Text.StringBuilder();
            int ok = 0, fail = 0;

            foreach (var p in bsds)
            {
                string rel = p.Substring(game.Length).TrimStart('\\');
                // dino BSDs are GTE display lists; they are covered by the GAF
                // archives and would only produce garbage here.
                if (p.IndexOf(@"\DINOS\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                try
                {
                    var lvl = BsdLevel.Load(File.ReadAllBytes(p));
                    ok++;
                    log.AppendLine($"OK   {rel}  nv={lvl.VertexCount} tris={lvl.TriangleCount}");

                    // ---- build the real VRAM canvas -------------------------------
                    // The level references texture pages (28..31), not TIM files, so
                    // composing every TIM of the TAF at its own VRAM address is the
                    // only model that can reproduce the game.
                    string tafPath = Path.ChangeExtension(p, ".TAF");
                    if (!File.Exists(tafPath)) tafPath = Path.ChangeExtension(p, ".taf");
                    VramAtlas atlas = null;
                    int timCount = 0;
                    if (File.Exists(tafPath))
                    {
                        var tims = TimReader.ReadAllFromTaf(File.ReadAllBytes(tafPath));
                        timCount = tims.Count;
                        atlas = VramAtlas.Build(tims);
                    }

                    var rnd = new MeshRenderer();
                    rnd.Resize(560, 560);
                    rnd.Yaw = 0.6f; rnd.Pitch = 0.75f;
                    rnd.RenderLevelAtlas(lvl, atlas);
                    string safe = rel.Replace('\\', '_').Replace(".BSD", "").Replace(".bsd", "");
                    using (var bmp = rnd.ToBitmap())
                        bmp.Save(Path.Combine(outDir, safe + ".png"), ImageFormat.Png);

                    // Save the crop of VRAM the arena actually addresses.
                    int usedX = int.MaxValue, usedY = int.MaxValue, usedX2 = 0, usedY2 = 0;
                    foreach (var t in lvl.Triangles)
                    {
                        VramAtlas.PageOrigin(t.Unk1, out int px, out int py);
                        if (px < usedX) usedX = px;
                        if (py < usedY) usedY = py;
                        if (px + 256 > usedX2) usedX2 = px + 256;
                        if (py + 256 > usedY2) usedY2 = py + 256;
                    }
                    if (atlas != null && usedX2 > usedX)
                    {
                        using (var tb = atlas.ToBitmap(usedX, usedY, usedX2 - usedX, usedY2 - usedY))
                            tb.Save(Path.Combine(outDir, safe + "_vram.png"), ImageFormat.Png);
                    }

                    var pages = lvl.Triangles.GroupBy(t => (int)t.Unk1).OrderBy(g => g.Key)
                                   .Select(g => g.Key + "x" + g.Count());
                    log.AppendLine($"     vram: {timCount} TIM, pages [{string.Join(",", pages)}], crop {usedX2 - usedX}x{usedY2 - usedY}");
                }
                catch (Exception ex)
                {
                    fail++;
                    log.AppendLine($"FAIL {rel}: {ex.Message}");
                }
            }
            log.Insert(0, $"bsd ok={ok} fail={fail}\r\n");
            File.WriteAllText(Path.Combine(outDir, "levels.log"), log.ToString());
        }

        /// <summary>Dump every TIM inside the level TAF atlases as PNG for inspection.</summary>
        static void RunDumpTaf(string outDir, string filter)
        {
            Directory.CreateDirectory(outDir);
            string game = @"D:\Warpath Jurassic Park";
            var log = new System.Text.StringBuilder();
            foreach (var p in RscArchive.ScanTafFiles(game))
            {
                if (p.IndexOf(@"\DINOS\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (filter != "*" && !Path.GetFileName(p).ToLowerInvariant().Contains(filter.ToLowerInvariant())) continue;
                try
                {
                    var all = TimReader.ReadAllFromTaf(File.ReadAllBytes(p));
                    string sub = Path.GetFileNameWithoutExtension(p);
                    string dir = Path.Combine(outDir, sub);
                    Directory.CreateDirectory(dir);
                    for (int i = 0; i < all.Count; i++)
                    {
                        var t = all[i];
                        using (var bmp = t.ToBitmap())
                            bmp.Save(Path.Combine(dir, $"tim{i:D3}_{t.Width}x{t.Height}.png"), ImageFormat.Png);
                    }
                    log.AppendLine($"{sub}: {all.Count} TIM");
                }
                catch (Exception ex) { log.AppendLine($"FAIL {p}: {ex.Message}"); }
            }
            File.WriteAllText(Path.Combine(outDir, "taf.log"), log.ToString());
        }

        /// <summary>Bulk-export every GAF model in the game as an animated point-cache set.</summary>
        static void RunExportAnim(string outDir, string filter)
        {
            Directory.CreateDirectory(outDir);
            var archives = RscArchive.ScanGame(@"D:\Warpath Jurassic Park");
            int ok = 0, fail = 0, frames = 0;
            var log = new System.Text.StringBuilder();
            foreach (var a in archives)
            {
                foreach (var e in a.Entries)
                {
                    if (e.Extension != "gaf") continue;
                    if (filter != "*" && !e.FileName.ToLowerInvariant().Contains(filter.ToLowerInvariant())) continue;
                    try
                    {
                        var m = GafModel.Load(a.ReadEntry(e));
                        TimImage tex = TextureResolver.Load(e, a);
                        string name = Path.GetFileNameWithoutExtension(e.FileName);
                        string sub = Path.GetFileNameWithoutExtension(a.FilePath);
                        string dir = Path.Combine(outDir, sub, name);
                        frames += AnimExporter.Export(m, tex, dir, name);
                        ok++;
                    }
                    catch (Exception ex) { fail++; log.AppendLine("FAIL " + e.FileName + ": " + ex.Message); }
                }
            }
            log.Insert(0, $"exported={ok} failed={fail} frames={frames}\r\n");
            File.WriteAllText(Path.Combine(outDir, "export_anim.log"), log.ToString());
        }

        /// <summary>Bulk-export every GAF model in the game as OBJ+MTL+PNG.</summary>
        static void RunExportObj(string outDir, string filter)
        {
            Directory.CreateDirectory(outDir);
            var archives = RscArchive.ScanGame(@"D:\Warpath Jurassic Park");
            int ok = 0, fail = 0;
            var log = new System.Text.StringBuilder();
            foreach (var a in archives)
            {
                foreach (var e in a.Entries)
                {
                    if (e.Extension != "gaf") continue;
                    if (filter != "*" && !e.FileName.ToLowerInvariant().Contains(filter.ToLowerInvariant())) continue;
                    try
                    {
                        var m = GafModel.Load(a.ReadEntry(e));
                        TimImage tex = TextureResolver.Load(e, a);
                        string name = Path.GetFileNameWithoutExtension(e.FileName);
                        string sub = Path.GetFileNameWithoutExtension(a.FilePath);
                        string dir = Path.Combine(outDir, sub);
                        Directory.CreateDirectory(dir);
                        ObjExporter.Export(m, tex, Path.Combine(dir, name + ".obj"), name);
                        ok++;
                    }
                    catch (Exception ex) { fail++; log.AppendLine("FAIL " + e.FileName + ": " + ex.Message); }
                }
            }
            log.Insert(0, $"exported={ok} failed={fail}\r\n");
            File.WriteAllText(Path.Combine(outDir, "export.log"), log.ToString());
        }
    }
}
