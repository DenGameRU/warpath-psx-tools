using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WarpathTool.Core
{
    /// <summary>
    /// Software rasterizer for textured, z-buffered, flat-shaded meshes.
    /// Camera sits at -Z looking towards +Z; projection is perspective.
    /// Interpolation is perspective-correct (1/w).
    ///
    /// Works for both GAF models (textured) and BSD levels (vertex-coloured).
    /// </summary>
    public class MeshRenderer
    {
        public int Width = 1, Height = 1;
        public int[] ColorBuf = new int[1];
        public float[] ZBuf = new float[1];

        public float Yaw = 0.7f, Pitch = 0.25f;
        public float Zoom = 1f;
        public float PanX, PanY;
        public bool Wireframe, Textured = true, ShadeByNormal = true, BackfaceCull = true;
        /// <summary>Bilinear texture filtering; off = nearest neighbour.</summary>
        public bool Bilinear = true;

        /// <summary>Set by RenderLevel; makes the rasterizer use per-vertex colours.</summary>
        public bool UseVertexColors;

        /// <summary>
        /// Set by RenderLevelAtlas. When present, every triangle is sampled from
        /// this VRAM canvas using its own texture page id, instead of from a single
        /// TIM. A level reads from four pages at once, so this is the only correct
        /// model.
        /// </summary>
        public VramAtlas Atlas;
        public bool UseAtlas;

        /// <summary>
        /// Brightness gain applied to atlas samples. Arenas differ enormously in
        /// baked light: arena 13 samples at mean luminance ~110 while arena 6 sits
        /// at ~35, so a fixed exposure renders the night arenas as black slabs.
        /// The caller sets this from the atlas's own statistics so every arena is
        /// legible while keeping its relative light and dark areas intact.
        /// </summary>
        public float Exposure = 1f;

        public void Resize(int w, int h)
        {
            Width = Math.Max(1, w);
            Height = Math.Max(1, h);
            ColorBuf = new int[Width * Height];
            ZBuf = new float[Width * Height];
        }

        // ---------------- public entry points ----------------

        public void Render(GafModel m, Vec3[] pose, TimImage tex)
        {
            if (pose == null || pose.Length < m.VertexCount) pose = m.Positions;
            UseVertexColors = false;
            // Must be cleared explicitly. This renderer instance is shared by the
            // whole window, so opening an arena first leaves UseAtlas = true with
            // that arena's canvas still attached. A GAF triangle's Unk1 is an
            // attribute word, not a texture-page id, so the atlas branch would
            // sample the arena's VRAM with dinosaur UVs and the model came out
            // untextured. Every entry point owns its texture state.
            UseAtlas = false;
            Atlas = null;
            Exposure = 1f;
            RenderMesh(pose, m.Triangles, tex, null);
        }

        /// <summary>
        /// Render an arena.
        ///
        /// Each triangle record carries real per-corner UVs at +10 / +14 / +18,
        /// packed as (v &lt;&lt; 8) | u with each component 0..255 and typically a
        /// multiple of 64 — a 4x4 sub-tile grid inside the page. Those are used
        /// directly, so the arena is textured exactly as the game does it.
        /// </summary>
        public void RenderLevel(BsdLevel lvl, TimImage tex)
        {
            UseVertexColors = true;
            UseAtlas = false;
            Atlas = null;
            Exposure = 1f;
            // Level geometry has no consistent winding order (it is a heightfield-like
            // arena), so backface culling would eat most of the mesh. Force it off.
            bool savedCull = BackfaceCull;
            BackfaceCull = false;
            try
            {
                RenderMesh(lvl.Vertices, lvl.Triangles, tex, lvl.Colors);
            }
            finally { BackfaceCull = savedCull; }
        }

        /// <summary>
        /// Render an arena from its reconstructed VRAM canvas.
        ///
        /// Each face carries a texture page id (28..31) and three UV pairs whose
        /// components are 0..255. Sampling is therefore
        ///   texelX = PageOrigin(page).x + u
        ///   texelY = PageOrigin(page).y + v
        /// with no scaling: the byte <i>is</i> a texel offset inside the page.
        /// This replaces the earlier "stretch one 64x64 tile across the arena"
        /// approach, which could never reproduce the game because an arena draws
        /// from four different pages simultaneously.
        /// </summary>
        public void RenderLevelAtlas(BsdLevel lvl, VramAtlas atlas)
        {
            UseVertexColors = true;
            UseAtlas = atlas != null;
            Atlas = atlas;
            Exposure = 1f;
            if (atlas != null) Exposure = AutoExposure(lvl, atlas);
            bool savedCull = BackfaceCull;
            BackfaceCull = false;
            try
            {
                RenderMesh(lvl.Vertices, lvl.Triangles, null, lvl.Colors);
            }
            finally { BackfaceCull = savedCull; }
        }

        /// <summary>
        /// Choose a gain that brings the arena's own texture samples to a comfortable
        /// mid-tone. Only the pages the level actually addresses are measured, so a
        /// bright sky backdrop elsewhere in the TAF cannot skew the result.
        ///
        /// Gain is clamped to 1..3.2: never darken (the game's own light is the
        /// reference) and never blow out a daylight arena.
        /// </summary>
        static float AutoExposure(BsdLevel lvl, VramAtlas atlas)
        {
            double sum = 0; int n = 0;
            foreach (var t in lvl.Triangles)
            {
                VramAtlas.PageOrigin(t.Unk1, out int px, out int py);
                int cu = (t.U0 + t.U1 + t.U2) / 3;
                int cv = (t.V0 + t.V1 + t.V2) / 3;
                int c = atlas.Get(px + cu, py + cv);
                sum += 0.299 * ((c >> 16) & 0xFF) + 0.587 * ((c >> 8) & 0xFF) + 0.114 * (c & 0xFF);
                n++;
            }
            if (n == 0) return 1f;
            double mean = sum / n;
            if (mean < 1) mean = 1;
            float gain = (float)(105.0 / mean);
            if (gain < 1f) gain = 1f;
            if (gain > 3.2f) gain = 3.2f;
            return gain;
        }

        /// <summary>
        /// Generate UVs by projecting the arena onto its XZ footprint.
        ///
        /// The tile is repeated a small fixed number of times across the arena's
        /// <b>larger</b> axis, with the other axis scaled proportionally so the
        /// texture is never stretched. A fixed world-units-per-tile value does not
        /// work here: arenas range from 13 000 to 62 000 units across, so a constant
        /// size gave 1 repeat in the small ones and 23 in the large ones (a dense
        /// moiré grid). A constant repeat count keeps the ground detail at the same
        /// visual density everywhere.
        /// </summary>
        public void ApplyPlanarUv(BsdLevel lvl, float repeats = 2.5f)
        {
            if (lvl.Vertices == null || lvl.Vertices.Length == 0) return;

            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var v in lvl.Vertices)
            {
                if (v.X < minX) minX = v.X;
                if (v.X > maxX) maxX = v.X;
                if (v.Z < minZ) minZ = v.Z;
                if (v.Z > maxZ) maxZ = v.Z;
            }

            float sx = Math.Max(1e-3f, maxX - minX);
            float sz = Math.Max(1e-3f, maxZ - minZ);
            float maxDim = Math.Max(sx, sz);
            if (repeats < 1f) repeats = 1f;

            // UV is normalised (0..1 = one tile), so scale world units straight into
            // `repeats` tiles across the larger axis.
            float inv = repeats / maxDim;

            foreach (var t in lvl.Triangles)
            {
                if (t.A >= lvl.Vertices.Length || t.B >= lvl.Vertices.Length || t.C >= lvl.Vertices.Length) continue;
                SetUv(t, 0, lvl.Vertices[t.A], minX, minZ, inv);
                SetUv(t, 1, lvl.Vertices[t.B], minX, minZ, inv);
                SetUv(t, 2, lvl.Vertices[t.C], minX, minZ, inv);
            }
        }

        static void SetUv(GafTri t, int corner, Vec3 v, float minX, float minZ, float inv)
        {
            // Tiled, world-space UV kept in float. Storing it in the 8-bit U/V
            // fields would quantise a repeated tile to ~50 steps and alias into a
            // moiré grid, so level triangles use the float fields instead.
            //
            // Wrapping is correct here: the ground tile is meant to repeat. The
            // "rainbow stripes" seen earlier came from a broken colour blend in the
            // rasteriser (channels overflowing into each other), not from the wrap.
            float u = (v.X - minX) * inv;
            float w = (v.Z - minZ) * inv;

            switch (corner)
            {
                case 0: t.FU0 = u; t.FV0 = w; break;
                case 1: t.FU1 = u; t.FV1 = w; break;
                default: t.FU2 = u; t.FV2 = w; break;
            }
            t.UseFloatUv = true;
        }

        // ---------------- core ----------------

        void RenderMesh(Vec3[] pos, List<GafTri> tris, TimImage tex, int[] vcol)
        {
            if (ColorBuf.Length != Width * Height) Resize(Width, Height);

            // background gradient
            for (int y = 0; y < Height; y++)
            {
                int c = Lerp(unchecked((int)0xFF171A20), unchecked((int)0xFF2C313C), y / (float)Height);
                int o = y * Width;
                for (int x = 0; x < Width; x++) { ColorBuf[o + x] = c; ZBuf[o + x] = float.MaxValue; }
            }

            int nv = pos.Length;
            if (nv == 0) return;

            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i < nv; i++)
            {
                var p = pos[i];
                if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
                if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z;
            }
            float cx = (minX + maxX) * .5f, cy = (minY + maxY) * .5f, cz = (minZ + maxZ) * .5f;
            float ext = Math.Max(Math.Max(maxX - minX, maxY - minY), maxZ - minZ);
            if (ext < 1e-3f) ext = 1f;

            // Camera distance is fixed relative to the model size (keeps perspective stable
            // while zooming); the zoom itself only scales the focal length.
            float dist = ext * 2.10f;

            float sy = (float)Math.Sin(Yaw), cyw = (float)Math.Cos(Yaw);
            float sp = (float)Math.Sin(Pitch), cp = (float)Math.Cos(Pitch);

            var view = new Vec3[nv];
            for (int i = 0; i < nv; i++)
            {
                float x = pos[i].X - cx, y = pos[i].Y - cy, z = pos[i].Z - cz;
                float x1 = x * cyw + z * sy;
                float z1 = -x * sy + z * cyw;
                float y1 = y * cp - z1 * sp;
                float z2 = y * sp + z1 * cp;
                view[i] = new Vec3(x1, y1, z2);
            }

            // ---- pass 1: projected bounding rectangle in normalised (x/w, y/w) units.
            // Fitting this rectangle (rather than a radius from the bbox centre) makes the
            // mesh fill the viewport whatever its aspect ratio, and lets us auto-centre.
            float nxMin = float.MaxValue, nxMax = float.MinValue;
            float nyMin = float.MaxValue, nyMax = float.MinValue;
            int valid = 0;
            for (int i = 0; i < nv; i++)
            {
                float w = view[i].Z + dist;
                if (w < 0.05f) continue;
                float nx = view[i].X / w;
                float ny = view[i].Y / w;
                if (nx < nxMin) nxMin = nx; if (nx > nxMax) nxMax = nx;
                if (ny < nyMin) nyMin = ny; if (ny > nyMax) nyMax = ny;
                valid++;
            }
            if (valid == 0) { nxMin = nxMax = nyMin = nyMax = 0f; }

            float extX = Math.Max(1e-5f, nxMax - nxMin);
            float extY = Math.Max(1e-5f, nyMax - nyMin);

            // 0.86 => ~86% of the viewport is used, leaving a comfortable margin
            float zf = Math.Max(0.05f, Zoom);
            float focal = Math.Min(Width * 0.86f / extX, Height * 0.86f / extY) * zf;

            float bboxCx = (nxMin + nxMax) * 0.5f;
            float bboxCy = (nyMin + nyMax) * 0.5f;

            Vec3 ldir = new Vec3(0.30f, 0.62f, -0.72f).Normalized();
            float halfW = Width * 0.5f - bboxCx * focal + PanX;
            float halfH = Height * 0.5f + bboxCy * focal + PanY;

            for (int ti = 0; ti < tris.Count; ti++)
            {
                var t = tris[ti];
                if (t.A >= nv || t.B >= nv || t.C >= nv) continue;
                Vec3 a = view[t.A], b = view[t.B], c = view[t.C];

                Vec3 fn = Vec3.Cross(b - a, c - a);
                if (BackfaceCull && fn.Z > 0f) continue;

                float w0 = a.Z + dist, w1 = b.Z + dist, w2 = c.Z + dist;
                if (w0 < 0.01f || w1 < 0.01f || w2 < 0.01f) continue;

                float sx0 = halfW + a.X * focal / w0, sy0 = halfH - a.Y * focal / w0;
                float sx1 = halfW + b.X * focal / w1, sy1 = halfH - b.Y * focal / w1;
                float sx2 = halfW + c.X * focal / w2, sy2 = halfH - c.Y * focal / w2;

                int bright = 200;
                int baseCol = 0;
                if (ShadeByNormal)
                {
                    float d = Math.Abs(Vec3.Dot(fn.Normalized(), ldir));
                    bright = (int)(255 * (0.55f + 0.55f * d));
                    if (bright > 255) bright = 255;
                }

                if (UseVertexColors && vcol != null)
                {
                    int ca = vcol[t.A], cb = vcol[t.B], cc = vcol[t.C];
                    int r = (((ca >> 16) & 0xFF) + ((cb >> 16) & 0xFF) + ((cc >> 16) & 0xFF)) / 3;
                    int g = (((ca >> 8) & 0xFF) + ((cb >> 8) & 0xFF) + ((cc >> 8) & 0xFF)) / 3;
                    int bl = ((ca & 0xFF) + (cb & 0xFF) + (cc & 0xFF)) / 3;
                    baseCol = (r << 16) | (g << 8) | bl;
                }

                int pageX = -1, pageY = 0;
                if (UseAtlas)
                {
                    // page id -> texel origin of its 256x256 region (4bpp)
                    VramAtlas.PageOrigin(t.Unk1, out pageX, out pageY);
                }

                RasterTri(tex, bright, baseCol, sx0, sy0, sx1, sy1, sx2, sy2, w0, w1, w2,
                          t.UseFloatUv ? t.FU0 : t.U0 / 255f,
                          t.UseFloatUv ? t.FV0 : t.V0 / 255f,
                          t.UseFloatUv ? t.FU1 : t.U1 / 255f,
                          t.UseFloatUv ? t.FV1 : t.V1 / 255f,
                          t.UseFloatUv ? t.FU2 : t.U2 / 255f,
                          t.UseFloatUv ? t.FV2 : t.V2 / 255f,
                          pageX, pageY);
            }
        }

        void RasterTri(TimImage tex, int bright, int baseCol,
                       float x0, float y0, float x1, float y1, float x2, float y2,
                       float w0, float w1, float w2,
                       float u0, float v0, float u1, float v1, float u2, float v2,
                       int pageX = -1, int pageY = 0)
        {
            int minX = (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2)));
            int maxX = (int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2)));
            int minY = (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2)));
            int maxY = (int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2)));
            if (minX < 0) minX = 0; if (minY < 0) minY = 0;
            if (maxX > Width - 1) maxX = Width - 1;
            if (maxY > Height - 1) maxY = Height - 1;
            if (minX > maxX || minY > maxY) return;

            float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
            if (Math.Abs(area) < 1e-7f) return;
            float invArea = 1f / area;

            if (Wireframe)
            {
                int wc = unchecked((int)0xC0FFFFFF);
                Line(x0, y0, x1, y1, wc); Line(x1, y1, x2, y2, wc); Line(x2, y2, x0, y0, wc);
            }

            bool useTex = Textured && tex != null;
            bool useCol = !useTex && UseVertexColors;

            // Atlas mode: UV components are already texel offsets inside a page,
            // so no scaling is applied. `u0..v2` arrive as 0..1 fractions of 255
            // (see the call site) and are multiplied back up here.
            bool useAtlas = UseAtlas && Atlas != null && pageX >= 0;

            // 1/w for perspective correction
            float rw0 = 1f / w0, rw1 = 1f / w1, rw2 = 1f / w2;
            float iw0 = u0 * rw0, iw1 = u1 * rw1, iw2 = u2 * rw2;
            float jw0 = v0 * rw0, jw1 = v1 * rw1, jw2 = v2 * rw2;

            int tw = tex != null ? tex.Width : 1;
            int th = tex != null ? tex.Height : 1;

            int br = (baseCol >> 16) & 0xFF, bg = (baseCol >> 8) & 0xFF, bb = baseCol & 0xFF;

            for (int y = minY; y <= maxY; y++)
            {
                float py = y + 0.5f;
                int row = y * Width;
                for (int x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f;

                    // edge functions (signed); inside when all share the sign of `area`
                    float e0 = (x1 - x0) * (py - y0) - (y1 - y0) * (px - x0);
                    float e1 = (x2 - x1) * (py - y1) - (y2 - y1) * (px - x1);
                    float e2 = (x0 - x2) * (py - y2) - (y0 - y2) * (px - x2);

                    if (area > 0f)
                    {
                        if (e0 < 0f || e1 < 0f || e2 < 0f) continue;
                    }
                    else
                    {
                        if (e0 > 0f || e1 > 0f || e2 > 0f) continue;
                    }

                    float la = e1 * invArea;
                    float lb = e2 * invArea;
                    float lc = e0 * invArea;

                    float rw = la * rw0 + lb * rw1 + lc * rw2;
                    if (rw <= 0f) continue;
                    float depth = 1f / rw;
                    if (depth >= ZBuf[row + x]) continue;

                    int col;
                    if (useAtlas)
                    {
                        // uu/vv are 0..1 fractions of the 0..255 byte range, so the
                        // texel offset inside the page is uu*255. Add the page origin
                        // and read the VRAM canvas directly — this is what the GTE
                        // primitive would have addressed.
                        float uu = (la * iw0 + lb * iw1 + lc * iw2) / rw;
                        float vv = (la * jw0 + lb * jw1 + lc * jw2) / rw;
                        int tc = SampleAtlas(pageX + uu * 255f, pageY + vv * 255f);
                        int r = (((tc >> 16) & 0xFF) * bright) >> 8;
                        int g = (((tc >> 8) & 0xFF) * bright) >> 8;
                        int bl = ((tc & 0xFF) * bright) >> 8;
                        if (Exposure != 1f)
                        {
                            r = (int)(r * Exposure); g = (int)(g * Exposure); bl = (int)(bl * Exposure);
                            if (r > 255) r = 255;
                            if (g > 255) g = 255;
                            if (bl > 255) bl = 255;
                        }
                        if (UseVertexColors)
                        {
                            r = (r * 3 + ((r * br) >> 8)) >> 2;
                            g = (g * 3 + ((g * bg) >> 8)) >> 2;
                            bl = (bl * 3 + ((bl * bb) >> 8)) >> 2;
                            if (r > 255) r = 255;
                            if (g > 255) g = 255;
                            if (bl > 255) bl = 255;
                        }
                        col = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | bl;
                    }
                    else if (useTex)
                    {
                        float uu = (la * iw0 + lb * iw1 + lc * iw2) / rw;
                        float vv = (la * jw0 + lb * jw1 + lc * jw2) / rw;
                        int tx = (int)(uu * tw); if (tx < 0) tx = 0; else if (tx >= tw) tx = tw - 1;
                        int ty = (int)(vv * th); if (ty < 0) ty = 0; else if (ty >= th) ty = th - 1;
                        int tc;
                        if (Bilinear)
                        {
                            tc = SampleBilinear(tex, uu * tw, vv * th);
                        }
                        else tc = tex.GetArgb(tx, ty);
                        int r = (((tc >> 16) & 0xFF) * bright) >> 8;
                        int g = (((tc >> 8) & 0xFF) * bright) >> 8;
                        int bl = ((tc & 0xFF) * bright) >> 8;
                        // Arenas combine texture detail with the baked vertex colour.
                        // The baked colours are mostly near-black (they encode zone
                        // tint rather than albedo), so blend towards the texture
                        // instead of multiplying, otherwise the level goes black.
                        //
                        // NOTE: this must be  tex*3/4 + tex*tint/4/255 . The earlier
                        // form "(r * 3 + r * br) >> 2" evaluated to r*(3+br)/4, i.e.
                        // r*32 for br=128 — channels then overflowed past 255 and
                        // bled into each other in the packing below, which is what
                        // produced the saturated red/cyan rainbow on every arena.
                        if (UseVertexColors)
                        {
                            r = (r * 3 + ((r * br) >> 8)) >> 2;
                            g = (g * 3 + ((g * bg) >> 8)) >> 2;
                            bl = (bl * 3 + ((bl * bb) >> 8)) >> 2;
                            if (r > 255) r = 255;
                            if (g > 255) g = 255;
                            if (bl > 255) bl = 255;
                        }
                        col = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | bl;
                    }
                    else if (useCol)
                    {
                        int r = (br * bright) >> 8;
                        int g = (bg * bright) >> 8;
                        int bl = (bb * bright) >> 8;
                        col = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | bl;
                    }
                    else
                    {
                        col = unchecked((int)0xFF000000) | (bright << 16) | (bright << 8) | bright;
                    }

                    ZBuf[row + x] = depth;
                    ColorBuf[row + x] = col;
                }
            }
        }

        /// <summary>
        /// Fetch from the reconstructed VRAM canvas. Coordinates are absolute texel
        /// positions; the atlas clamps at its own bounds. No wrapping, because the
        /// PSX page clamp is what the hardware did — a face that crosses a page
        /// boundary was never authored to tile across it.
        /// </summary>
        int SampleAtlas(float fx, float fy)
        {
            if (!Bilinear) return Atlas.Get((int)fx, (int)fy);
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
            float ax = fx - x0, ay = fy - y0;
            int c00 = Atlas.Get(x0, y0), c10 = Atlas.Get(x0 + 1, y0);
            int c01 = Atlas.Get(x0, y0 + 1), c11 = Atlas.Get(x0 + 1, y0 + 1);
            // Bil() interpolates ONE channel and returns it; all three are needed.
            // Returning a single Bil() result put the red channel straight into the
            // blue slot, which is why every arena rendered as flat navy.
            int r = Bil(c00, c10, c01, c11, 16, ax, ay);
            int g = Bil(c00, c10, c01, c11, 8, ax, ay);
            int b = Bil(c00, c10, c01, c11, 0, ax, ay);
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
        }

        /// <summary>
        /// Bilinear texture fetch. The software rasteriser has no mipmapping, so a
        /// 64x64 ground tile stretched across a whole arena samples sparsely and
        /// aliases badly; interpolating the four neighbouring texels smooths it out
        /// for a fraction of the cost of building a mip chain.
        /// </summary>
        static int SampleBilinear(TimImage tex, float fx, float fy)
        {
            int w = tex.Width, h = tex.Height;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
            float ax = fx - x0, ay = fy - y0;

            // wrap, so a repeating tile has no visible seam
            int x1 = x0 + 1, y1 = y0 + 1;
            x0 = ((x0 % w) + w) % w;
            x1 = ((x1 % w) + w) % w;
            y0 = ((y0 % h) + h) % h;
            y1 = ((y1 % h) + h) % h;

            int c00 = tex.GetArgb(x0, y0), c10 = tex.GetArgb(x1, y0);
            int c01 = tex.GetArgb(x0, y1), c11 = tex.GetArgb(x1, y1);

            int r = Bil(c00, c10, c01, c11, 16, ax, ay);
            int g = Bil(c00, c10, c01, c11, 8, ax, ay);
            int b = Bil(c00, c10, c01, c11, 0, ax, ay);
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
        }

        static int Bil(int c00, int c10, int c01, int c11, int shift, float ax, float ay)
        {
            float v00 = (c00 >> shift) & 0xFF, v10 = (c10 >> shift) & 0xFF;
            float v01 = (c01 >> shift) & 0xFF, v11 = (c11 >> shift) & 0xFF;
            float top = v00 + (v10 - v00) * ax;
            float bot = v01 + (v11 - v01) * ax;
            float v = top + (bot - top) * ay;
            int i = (int)(v + 0.5f);
            if (i < 0) i = 0; else if (i > 255) i = 255;
            return i;
        }

        void Line(float x0, float y0, float x1, float y1, int col)
        {
            int ax = (int)Math.Round(x0), ay = (int)Math.Round(y0);
            int bx = (int)Math.Round(x1), by = (int)Math.Round(y1);
            int dx = Math.Abs(bx - ax), sx = ax < bx ? 1 : -1;
            int dy = -Math.Abs(by - ay), sy = ay < by ? 1 : -1;
            int err = dx + dy, guard = 0;
            while (guard++ < 8000)
            {
                if (ax >= 0 && ay >= 0 && ax < Width && ay < Height) ColorBuf[ay * Width + ax] = col;
                if (ax == bx && ay == by) break;
                int e2 = err * 2;
                if (e2 >= dy) { err += dy; ax += sx; }
                if (e2 <= dx) { err += dx; ay += sy; }
            }
        }

        static int Lerp(int a, int b, float t)
        {
            int ar = (a >> 16) & 0xFF, ag = (a >> 8) & 0xFF, ab = a & 0xFF;
            int br = (b >> 16) & 0xFF, bg = (b >> 8) & 0xFF, bb = b & 0xFF;
            int r = (int)(ar + (br - ar) * t);
            int g = (int)(ag + (bg - ag) * t);
            int bl = (int)(ab + (bb - ab) * t);
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | bl;
        }

        public Bitmap ToBitmap()
        {
            var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < Height; y++)
                    Marshal.Copy(ColorBuf, y * Width, data.Scan0 + y * data.Stride, Width);
            }
            finally { bmp.UnlockBits(data); }
            return bmp;
        }
    }
}
