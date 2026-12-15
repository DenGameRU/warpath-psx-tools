using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Drawing.Imaging;

namespace WarpathTool.Core
{
    /// <summary>
    /// Exports a GAF model's per-vertex ("morph target") animation.
    ///
    /// Because Warpath does NOT use a skeleton, the only faithful representation is
    /// a baked point cache: every animation frame is a complete set of vertex
    /// positions. This writer produces
    ///   * an OBJ sequence  (base_f000.obj, base_f001.obj, ...) for inspection, and
    ///   * a LightWave MDD point cache (base.mdd) which Blender imports natively
    ///     through the "Mesh Cache" modifier or the MDD importer.
    /// </summary>
    public static class AnimExporter
    {
        public static int Export(GafModel m, TimImage tex, string dir, string baseName)
        {
            Directory.CreateDirectory(dir);

            string mtlName = baseName + ".mtl";
            string pngName = baseName + "_texture.png";

            // ---- shared material + texture
            var mtl = new StringBuilder();
            mtl.AppendLine("newmtl WarpathSkin");
            mtl.AppendLine("Ka 1.000 1.000 1.000");
            mtl.AppendLine("Kd 1.000 1.000 1.000");
            mtl.AppendLine("Ks 0.000 0.000 0.000");
            mtl.AppendLine("d 1.0");
            mtl.AppendLine("illum 1");
            if (tex != null)
            {
                using (var bmp = tex.ToBitmap())
                    bmp.Save(Path.Combine(dir, pngName), ImageFormat.Png);
                mtl.AppendLine("map_Kd " + pngName);
            }
            File.WriteAllText(Path.Combine(dir, mtlName), mtl.ToString(), Encoding.ASCII);

            // ---- UV list is identical for every frame (UVs never animate)
            var uvs = new List<float[]>(m.Triangles.Count * 3);
            foreach (var t in m.Triangles)
            {
                uvs.Add(new[] { t.U0 / 255f, 1f - t.V0 / 255f });
                uvs.Add(new[] { t.U1 / 255f, 1f - t.V1 / 255f });
                uvs.Add(new[] { t.U2 / 255f, 1f - t.V2 / 255f });
            }

            int frames = (m.Frames != null && m.Frames.Length > 0) ? m.Frames.Length : 1;

            for (int f = 0; f < frames; f++)
            {
                Vec3[] pose = (m.Frames != null && m.Frames.Length > 0) ? m.GetPose(f) : m.Positions;
                string objPath = Path.Combine(dir, $"{baseName}_f{f:000}.obj");
                WriteObj(m, pose, uvs, objPath, $"{baseName}_f{f:000}", mtlName);
            }

            WriteMdd(m, Path.Combine(dir, baseName + ".mdd"), frames);
            WriteReadme(dir, baseName, frames);

            return frames;
        }

        static void WriteObj(GafModel m, Vec3[] pose, List<float[]> uvs,
                             string path, string objName, string mtlName)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(1 << 20);

            sb.AppendLine("# Warpath: Jurassic Park - per-vertex animation frame");
            sb.AppendLine($"# vertices {m.VertexCount}  triangles {m.Triangles.Count}");
            sb.AppendLine("mtllib " + mtlName);
            sb.AppendLine("o " + objName);

            for (int i = 0; i < pose.Length; i++)
                sb.AppendLine("v " + F(pose[i].X, ci) + " " + F(pose[i].Y, ci) + " " + F(pose[i].Z, ci));

            for (int i = 0; i < m.Normals.Length; i++)
                sb.AppendLine("vn " + F(m.Normals[i].X, ci) + " " + F(m.Normals[i].Y, ci) + " " + F(m.Normals[i].Z, ci));

            foreach (var uv in uvs)
                sb.AppendLine("vt " + F(uv[0], ci) + " " + F(uv[1], ci));

            sb.AppendLine("usemtl WarpathSkin");
            sb.AppendLine("s 1");

            int u = 1;
            foreach (var t in m.Triangles)
            {
                sb.Append("f ");
                sb.Append($"{t.A + 1}/{u}/{t.A + 1} ");
                sb.Append($"{t.B + 1}/{u + 1}/{t.B + 1} ");
                sb.Append($"{t.C + 1}/{u + 2}/{t.C + 1}");
                sb.AppendLine();
                u += 3;
            }

            File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
        }

        /// <summary>
        /// LightWave MDD point cache: big-endian int32 point count, big-endian int32
        /// frame count, then float32 x,y,z per point per frame.
        /// </summary>
        static void WriteMdd(GafModel m, string path, int frames)
        {
            int nv = m.VertexCount;
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(BE(nv));
                bw.Write(BE(frames));
                for (int f = 0; f < frames; f++)
                {
                    Vec3[] pose = (m.Frames != null && m.Frames.Length > 0) ? m.GetPose(f) : m.Positions;
                    for (int i = 0; i < nv; i++)
                    {
                        bw.Write(BEF(pose[i].X));
                        bw.Write(BEF(pose[i].Y));
                        bw.Write(BEF(pose[i].Z));
                    }
                }
            }
        }

        static byte[] BE(int v)
        {
            var b = BitConverter.GetBytes(v);
            if (BitConverter.IsLittleEndian) Array.Reverse(b);
            return b;
        }

        static byte[] BEF(float v)
        {
            var b = BitConverter.GetBytes(v);
            if (BitConverter.IsLittleEndian) Array.Reverse(b);
            return b;
        }

        static void WriteReadme(string dir, string baseName, int frames)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{baseName} - per-vertex animation ({frames} frames)");
            sb.AppendLine();
            sb.AppendLine("Warpath does not use a skeleton: every frame stores a complete set of");
            sb.AppendLine("vertex positions. There is nothing to rig, but the motion can be replayed");
            sb.AppendLine("exactly as a point cache.");
            sb.AppendLine();
            sb.AppendLine("Blender:");
            sb.AppendLine($"  1. Import {baseName}_f000.obj  (this is frame 0).");
            sb.AppendLine($"  2. add Modifier > Mesh Cache, set file format MDD,");
            sb.AppendLine($"     open {baseName}.mdd, Point count = {frames} frames already match.");
            sb.AppendLine("     (or use the 'NewTek MDD format' importer from Add-ons)");
            sb.AppendLine();
            sb.AppendLine("Alternative: import the OBJ sequence with the free 'Stop Motion OBJ' addon.");
            File.WriteAllText(Path.Combine(dir, "README.txt"), sb.ToString(), Encoding.ASCII);
        }

        static string F(float v, CultureInfo ci) => v.ToString("0.######", ci);
    }
}
