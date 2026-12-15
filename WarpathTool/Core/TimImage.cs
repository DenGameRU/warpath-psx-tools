using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WarpathTool.Core
{
    /// <summary>
    /// PlayStation TIM texture reader.
    ///
    /// Header:
    ///   0x00 u32 magic = 0x10
    ///   0x04 u32 flags: bits0-1 = bpp (0=4bit,1=8bit,2=16bit,3=24bit), bit3 = has CLUT
    /// If CLUT:  u32 blockLen, u16 x,y,w,h, then w*h u16 colors (BGR555)
    /// Image:    u32 blockLen, u16 x,y,w,h, then pixel data
    /// Note: w/h in the image header are in 16-bit words, so real width = w*2 (4bpp)
    /// or w*4 (8bpp) or w (16bpp).
    /// </summary>
    public class TimImage
    {
        public int Bpp;              // 0=4,1=8,2=16,3=24
        public int Width;            // pixels
        public int Height;
        public ushort[] Clut;        // 16-bit BGR555 palette, may be null
        public ushort[] Pixels16;    // for 16bpp
        public byte[] Indices;       // for 4/8bpp
        public uint[] Pixels24;      // for 24bpp

        // VRAM placement from the TIM image block header. A level TAF is a
        // dump of the texture area, so these coordinates are what the level's
        // texture-page indices actually address.
        public int VramX, VramY;
        public int ClutX, ClutY;

        public Bitmap ToBitmap()
        {
            var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int[] line = new int[Width];
                for (int y = 0; y < Height; y++)
                {
                    for (int x = 0; x < Width; x++)
                        line[x] = GetArgb(x, y);
                    Marshal.Copy(line, 0, data.Scan0 + y * data.Stride, Width);
                }
            }
            finally { bmp.UnlockBits(data); }
            return bmp;
        }

        public int GetArgb(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return unchecked((int)0xFF000000);
            switch (Bpp)
            {
                case 2:
                    return Bgr555ToArgb(Pixels16[y * Width + x]);
                case 3:
                    return unchecked((int)Pixels24[y * Width + x]) | unchecked((int)0xFF000000);
                default:
                {
                    if (Clut == null) return unchecked((int)0xFFFF00FF);
                    int idx = Indices[y * Width + x];
                    if (idx >= Clut.Length) return unchecked((int)0xFF000000);
                    return Bgr555ToArgb(Clut[idx]);
                }
            }
        }

        public static int Bgr555ToArgb(ushort v)
        {
            int r = (v & 0x1F) * 255 / 31;
            int g = ((v >> 5) & 0x1F) * 255 / 31;
            int b = ((v >> 10) & 0x1F) * 255 / 31;
            // bit15 is the PSX semi-transparency flag, not alpha; treat as opaque
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
        }
    }

    public static class TimReader
    {
        public static bool IsTim(byte[] d, int off = 0)
        {
            if (d == null || off + 8 > d.Length) return false;
            uint magic = BitConverter.ToUInt32(d, off);
            uint flags = BitConverter.ToUInt32(d, off + 4);
            if (magic != 0x10) return false;
            // only bpp/flags bits are meaningful here
            return (flags & ~0x1Fu) == 0;
        }

        public static TimImage Read(byte[] d, int off = 0)
        {
            if (!IsTim(d, off)) throw new InvalidDataExceptionLite("Not a TIM image");
            var tim = new TimImage();
            uint flags = BitConverter.ToUInt32(d, off + 4);
            tim.Bpp = (int)(flags & 3);
            bool hasClut = (flags & 8) != 0;
            int p = off + 8;

            if (hasClut)
            {
                uint len = BitConverter.ToUInt32(d, p);
                int cx = BitConverter.ToUInt16(d, p + 4);
                int cy = BitConverter.ToUInt16(d, p + 6);
                int w = BitConverter.ToUInt16(d, p + 8);
                int h = BitConverter.ToUInt16(d, p + 10);
                tim.ClutX = cx; tim.ClutY = cy;
                p += 12;
                int n = w * h;
                tim.Clut = new ushort[n];
                for (int i = 0; i < n; i++) tim.Clut[i] = BitConverter.ToUInt16(d, p + i * 2);
                p += (int)len - 12;
            }

            {
                uint len = BitConverter.ToUInt32(d, p);
                int ix = BitConverter.ToUInt16(d, p + 4);
                int iy = BitConverter.ToUInt16(d, p + 6);
                int w = BitConverter.ToUInt16(d, p + 8);
                int h = BitConverter.ToUInt16(d, p + 10);
                tim.VramX = ix; tim.VramY = iy;
                p += 12;
                int dataLen = (int)len - 12;
                if (p + dataLen > d.Length) dataLen = d.Length - p;

                switch (tim.Bpp)
                {
                    case 0: // 4bpp: w is in 16-bit words -> pixels = w*4
                        tim.Width = w * 4;
                        tim.Height = h;
                        tim.Indices = new byte[tim.Width * tim.Height];
                        for (int y = 0; y < h; y++)
                        {
                            for (int x = 0; x < tim.Width; x++)
                            {
                                int byteIdx = p + y * (w * 2) + (x >> 1);
                                if (byteIdx >= d.Length) break;
                                byte b = d[byteIdx];
                                tim.Indices[y * tim.Width + x] = (byte)((x & 1) == 0 ? (b & 0x0F) : (b >> 4));
                            }
                        }
                        break;
                    case 1: // 8bpp: w in words -> pixels = w*2
                        tim.Width = w * 2;
                        tim.Height = h;
                        tim.Indices = new byte[tim.Width * tim.Height];
                        for (int y = 0; y < h; y++)
                            for (int x = 0; x < tim.Width; x++)
                            {
                                int byteIdx = p + y * tim.Width + x;
                                if (byteIdx >= d.Length) break;
                                tim.Indices[y * tim.Width + x] = d[byteIdx];
                            }
                        break;
                    case 2: // 16bpp
                        tim.Width = w;
                        tim.Height = h;
                        tim.Pixels16 = new ushort[tim.Width * tim.Height];
                        for (int i = 0; i < tim.Pixels16.Length; i++)
                        {
                            int idx = p + i * 2;
                            if (idx + 1 >= d.Length) break;
                            tim.Pixels16[i] = BitConverter.ToUInt16(d, idx);
                        }
                        break;
                    default: // 24bpp
                        tim.Width = w * 2 / 3;
                        tim.Height = h;
                        tim.Pixels24 = new uint[tim.Width * tim.Height];
                        for (int i = 0; i < tim.Pixels24.Length; i++)
                        {
                            int idx = p + i * 3;
                            if (idx + 2 >= d.Length) break;
                            tim.Pixels24[i] = (uint)(d[idx] | (d[idx + 1] << 8) | (d[idx + 2] << 16));
                        }
                        break;
                }
            }
            return tim;
        }

        /// <summary>
        /// TAF files are a concatenation of TIM images (hi-res texture atlases).
        /// Returns every TIM found, in order.
        /// </summary>
        public static List<TimImage> ReadAllFromTaf(byte[] d)
        {
            var list = new List<TimImage>();
            if (d == null) return list;
            int p = 0;
            int guard = 0;
            while (p + 8 <= d.Length && guard++ < 4096)
            {
                if (!IsTim(d, p)) { p += 2; continue; }
                try
                {
                    var t = Read(d, p);
                    if (t.Width > 0 && t.Height > 0) list.Add(t);
                    // advance past this TIM block
                    uint flags = BitConverter.ToUInt32(d, p + 4);
                    int q = p + 8;
                    if ((flags & 8) != 0) q += (int)BitConverter.ToUInt32(d, q);
                    q += (int)BitConverter.ToUInt32(d, q);
                    if (q <= p) break;
                    p = q;
                }
                catch { p += 2; }
            }
            return list;
        }
    }

    public class InvalidDataExceptionLite : Exception
    {
        public InvalidDataExceptionLite(string msg) : base(msg) { }
    }
}
