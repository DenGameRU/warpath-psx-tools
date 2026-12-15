using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WarpathTool.Core
{
    /// <summary>
    /// A reconstruction of the PSX texture area for one arena.
    ///
    /// A level TAF is not "a texture": it is a dump of every TIM the arena needs,
    /// each one carrying its own VRAM destination in its image-block header. The
    /// level's triangles do not reference a TIM at all — each 20-byte face record
    /// carries a <b>texture page id</b> (28..31 in every arena) plus three UV pairs
    /// whose components are 0..255.
    ///
    /// A PSX texture page for 4-bit textures is 256x256 texels, addressed as
    ///   texelX = (page & 0xF) * 256
    ///   texelY = ((page >> 4) & 1) * 256
    /// and the UV pair is a texel offset inside that page. So the whole arena is
    /// textured from a 4096x512 texel slice of VRAM (1024 halfwords wide, 4 texels
    /// per halfword at 4bpp).
    ///
    /// Building that canvas and sampling by page+UV is what the hardware does, and
    /// it is the only model that can be correct: picking "the" TIM for an arena is
    /// a category error, because a single arena reads from four different pages.
    /// </summary>
    public class VramAtlas
    {
        public const int Width = 4096;    // texels at 4bpp (1024 halfwords * 4)
        public const int Height = 512;

        public int[] Pixels = new int[Width * Height];
        public int TimCount;
        public readonly List<string> Notes = new List<string>();

        public int Get(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return unchecked((int)0xFF202020);
            int c = Pixels[y * Width + x];
            // 0 = nothing was written here. PSX treats unpopulated VRAM as black,
            // but black reads as a hole in a preview, so use a neutral dark grey.
            return c == 0 ? unchecked((int)0xFF202020) : c;
        }

        /// <summary>Page id -> texel origin, for 4-bit pages.</summary>
        public static void PageOrigin(int page, out int x, out int y)
        {
            x = (page & 0xF) * 256;
            y = ((page >> 4) & 1) * 256;
        }

        /// <summary>
        /// Compose every TIM of a level TAF into the canvas at its own VRAM address.
        /// 4bpp/8bpp/16bpp differ only in how many texels one halfword holds, which
        /// is exactly the multiplier applied to the header's halfword coordinate.
        /// </summary>
        public static VramAtlas Build(List<TimImage> tims)
        {
            var a = new VramAtlas();
            if (tims == null) return a;

            foreach (var t in tims)
            {
                int perHw = t.Bpp == 0 ? 4 : t.Bpp == 1 ? 2 : 1;
                int ox = t.VramX * perHw;
                int oy = t.VramY;
                if (t.Width <= 0 || t.Height <= 0) continue;

                for (int y = 0; y < t.Height; y++)
                {
                    int cy = oy + y;
                    if (cy < 0 || cy >= Height) continue;
                    int row = cy * Width;
                    for (int x = 0; x < t.Width; x++)
                    {
                        int cx = ox + x;
                        if (cx < 0 || cx >= Width) continue;
                        int c = t.GetArgb(x, y);
                        // keep the first writer: later TAF entries are effects/icons
                        // that often overlap, and the ground tiles come first
                        if (a.Pixels[row + cx] == 0) a.Pixels[row + cx] = c;
                    }
                }
                a.TimCount++;
            }
            return a;
        }

        /// <summary>
        /// Decode the page id's bpp from the TIMs that actually live at that page
        /// base. Levels are 4-bit everywhere, but reading it beats assuming.
        /// </summary>
        public static int DetectBpp(List<TimImage> tims, int page, int outX, int outY)
        {
            int best = 0, bestOverlap = -1;
            foreach (var t in tims)
            {
                int perHw = t.Bpp == 0 ? 4 : t.Bpp == 1 ? 2 : 1;
                int ox = t.VramX * perHw, oy = t.VramY;
                int ix = Math.Max(ox, outX), iy = Math.Max(oy, outY);
                int ax = Math.Min(ox + t.Width, outX + 256), ay = Math.Min(oy + t.Height, outY + 256);
                int ov = Math.Max(0, ax - ix) * Math.Max(0, ay - iy);
                if (ov > bestOverlap) { bestOverlap = ov; best = t.Bpp; }
            }
            return best;
        }

        /// <summary>Write the canvas out for inspection, cropped to the used pages.</summary>
        public Bitmap ToBitmap(int cropX, int cropY, int cropW, int cropH)
        {
            if (cropW <= 0) { cropX = 0; cropY = 0; cropW = Width; cropH = Height; }
            var bmp = new Bitmap(cropW, cropH, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, cropW, cropH),
                                    ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                var line = new int[cropW];
                for (int y = 0; y < cropH; y++)
                {
                    for (int x = 0; x < cropW; x++) line[x] = Get(cropX + x, cropY + y);
                    Marshal.Copy(line, 0, data.Scan0 + y * data.Stride, cropW);
                }
            }
            finally { bmp.UnlockBits(data); }
            return bmp;
        }
    }
}
