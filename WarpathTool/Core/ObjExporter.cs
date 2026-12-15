using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Drawing.Imaging;

namespace WarpathTool.Core
{
    /// <summary>
    /// Writes a GAF model out as Wavefront OBJ + MTL + PNG texture so it can be
    /// opened in Blender, Maya, 3ds Max or any other DCC tool.
    /// </summary>
    public static class ObjExporter
    {
        public static void Export(GafModel m, TimImage tex, string objPath, string baseName)
        {
            string dir = Path.GetDirectoryName(objPath);
            if (string.IsNullOrEmpty(dir)) dir = ".";
            string mtlName = baseName + ".mtl";
            string pngName = baseName + "_texture.png";

            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();

            sb.AppendLine("# Warpath: Jurassic Park model exported by WarpathTool");
            sb.AppendLine($"# vertices: {m.VertexCount}  triangles: {m.Triangles.Count}  frames: {m.FrameCount}");
            sb.AppendLine($"mtllib {mtlName}");
            sb.AppendLine("o " + baseName);

            var pos = m.Positions;
            for (int i = 0; i < pos.Length; i++)
                sb.AppendLine("v " + F(pos[i].X) + " " + F(pos[i].Y) + " " + F(pos[i].Z));

            for (int i = 0; i < m.Normals.Length; i++)
                sb.AppendLine("vn " + F(m.Normals[i].X) + " " + F(m.Normals[i].Y) + " " + F(m.Normals[i].Z));

            // UVs: one per triangle corner (no vertex sharing in the source data)
            int uvIndex = 0;
            var uvs = new System.Collections.Generic.List<float[]>();
            foreach (var t in m.Triangles)
            {
                // PSX V axis points down, OBJ expects up
                uvs.Add(new[] { t.U0 / 255f, 1f - t.V0 / 255f });
                uvs.Add(new[] { t.U1 / 255f, 1f - t.V1 / 255f });
                uvs.Add(new[] { t.U2 / 255f, 1f - t.V2 / 255f });
            }
            foreach (var uv in uvs)
                sb.AppendLine("vt " + F(uv[0]) + " " + F(uv[1]));

            sb.AppendLine("usemtl WarpathSkin");
            sb.AppendLine("s 1");

            uvIndex = 1;
            foreach (var t in m.Triangles)
            {
                // OBJ indices are 1-based
                sb.Append("f ");
                sb.Append($"{t.A + 1}/{uvIndex}/{t.A + 1} ");
                sb.Append($"{t.B + 1}/{uvIndex + 1}/{t.B + 1} ");
                sb.Append($"{t.C + 1}/{uvIndex + 2}/{t.C + 1}");
                sb.AppendLine();
                uvIndex += 3;
            }

            File.WriteAllText(objPath, sb.ToString(), Encoding.ASCII);

            // MTL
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
        }

        static string F(float v) => v.ToString("0.######", CultureInfo.InvariantCulture);

        /// <summary>
        /// Export a BSD level as OBJ. Levels are vertex-coloured, so the colour is
        /// written as both a material per vertex-shade group and as vertex colours
        /// where possible; a single neutral material keeps it viewable everywhere.
        /// </summary>
        public static void ExportLevel(BsdLevel lvl, string objPath, string baseName)
        {
            string dir = Path.GetDirectoryName(objPath);
            if (string.IsNullOrEmpty(dir)) dir = ".";
            string mtlName = baseName + ".mtl";
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(1 << 20);

            sb.AppendLine("# Warpath: Jurassic Park level exported by WarpathTool");
            sb.AppendLine($"# vertices: {lvl.VertexCount}  triangles: {lvl.TriangleCount}");
            sb.AppendLine($"mtllib {mtlName}");
            sb.AppendLine("o " + baseName);

            foreach (var v in lvl.Vertices)
                sb.AppendLine("v " + F(v.X) + " " + F(v.Y) + " " + F(v.Z));

            // per-vertex colour lines (widely supported extension)
            for (int i = 0; i < lvl.VertexCount; i++)
            {
                int c = lvl.Colors[i];
                float r = ((c >> 16) & 0xFF) / 255f;
                float g = ((c >> 8) & 0xFF) / 255f;
                float b = (c & 0xFF) / 255f;
                sb.AppendLine("vc " + F(r) + " " + F(g) + " " + F(b));
            }

            foreach (var t in lvl.Triangles)
                sb.AppendLine("vn " + F(t.Normal.X) + " " + F(t.Normal.Y) + " " + F(t.Normal.Z));

            sb.AppendLine("usemtl WarpathLevel");
            sb.AppendLine("s off");

            for (int i = 0; i < lvl.Triangles.Count; i++)
            {
                var t = lvl.Triangles[i];
                int n = i + 1;
                sb.AppendLine($"f {t.A + 1}//{n} {t.B + 1}//{n} {t.C + 1}//{n}");
            }

            File.WriteAllText(objPath, sb.ToString(), Encoding.ASCII);

            var mtl = new StringBuilder();
            mtl.AppendLine("newmtl WarpathLevel");
            mtl.AppendLine("Ka 0.6 0.6 0.6");
            mtl.AppendLine("Kd 0.7 0.75 0.65");
            mtl.AppendLine("Ks 0.0 0.0 0.0");
            mtl.AppendLine("d 1.0");
            mtl.AppendLine("illum 1");
            File.WriteAllText(Path.Combine(dir, mtlName), mtl.ToString(), Encoding.ASCII);
        }
    }
}
