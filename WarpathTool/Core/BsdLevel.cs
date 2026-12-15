using System;
using System.Collections.Generic;

namespace WarpathTool.Core
{
    /// <summary>
    /// Parser for Warpath's BSD level ("arena") files.
    ///
    /// A BSD level is a flat arena mesh stored as two parallel arrays plus a
    /// colour table. There is no header table of offsets — the arrays are found
    /// structurally, which is reliable because every record has a fixed layout:
    ///
    ///   vertex record (8 bytes)
    ///     +0 s16 x
    ///     +2 s16 y
    ///     +4 s16 z
    ///     +6 u8  pad 0x7A (0x7B for some arenas)
    ///     +7 u8  0x00
    ///
    ///   triangle record (20 bytes)
    ///     +0  u16 marker: 0x0003 for most faces, 0x0007 for others
    ///     +2  u16 triangle index
    ///     +4  u16 a       vertex index
    ///     +6  u16 b
    ///     +8  u16 c
    ///     +10 u16 corner0 UV, packed (v &lt;&lt; 8) | u, each 0..255
    ///     +12 u16 per-face word
    ///     +14 u16 corner1 UV
    ///     +16 u16 texture page index (20..31)
    ///     +18 u16 corner2 UV
    ///
    ///   colour table (4 bytes per vertex, immediately after the vertices)
    ///     BGR + alpha (0xFF, or 0x01 in some arenas)
    ///
    /// IMPORTANT, two separate traps in the shipped data:
    ///  * the pad byte is 0x7A in arenas 1,3,6,8,10 and 0x7B in 2,4,5,7,9,11..14;
    ///  * the triangle marker is 0x0003 for some faces and 0x0007 for others.
    /// Getting either wrong splits the mesh into fragments or drops faces, which
    /// is exactly why levels used to render as spikes and holes.
    ///
    /// Geometry is stored with Y pointing down (PSX convention), so Y is negated
    /// on load. Coordinates are in whole world units (roughly centimetres).
    /// </summary>
    public class BsdLevel
    {
        public int VertexCount;
        public int TriangleCount;
        public Vec3[] Vertices;
        public int[] Colors;                 // ARGB per vertex
        public List<GafTri> Triangles = new List<GafTri>();

        /// <summary>Pad bytes used by static level geometry at record +6.</summary>
        public static readonly byte[] PadStaticBytes = { 0x7A, 0x7B };

        public static BsdLevel Load(byte[] d)
        {
            if (d == null || d.Length < 0x400)
                throw new InvalidDataExceptionLite("BSD too small");

            // ---- 1. locate the vertex array by its pad signature --------------
            // This is the authoritative anchor: the pad word repeats for every
            // vertex, so the run length *is* the vertex count. Deriving nv from
            // the triangle indices instead breaks on files whose sub-meshes use
            // separate index spaces.
            int vOff = FindPadRun(d, out int nv);

            var runs = FindTriangleRuns(d);

            if (vOff < 0)
            {
                // No pad run: fall back to the largest triangle index.
                if (runs.Count == 0)
                    throw new InvalidDataExceptionLite("BSD: no triangle records found");

                int maxIndex = 0;
                foreach (var r in runs)
                    if (r.MaxIndex > maxIndex) maxIndex = r.MaxIndex;

                nv = maxIndex + 1;
                vOff = FindVertexArray(d, nv);
                if (vOff < 0)
                    throw new InvalidDataExceptionLite("BSD: vertex array not found");
            }

            if (nv <= 0)
                throw new InvalidDataExceptionLite("BSD: empty vertex array");

            var lvl = new BsdLevel
            {
                VertexCount = nv,
                Vertices = new Vec3[nv],
                Colors = new int[nv],
            };

            for (int i = 0; i < nv; i++)
            {
                int o = vOff + i * 8;
                short x = BitConverter.ToInt16(d, o);
                short y = BitConverter.ToInt16(d, o + 2);
                short z = BitConverter.ToInt16(d, o + 4);
                // PSX Y-down -> Y-up
                lvl.Vertices[i] = new Vec3(x, -y, z);
            }

            // ---- 3. colours follow the vertex array ---------------------------
            int cOff = vOff + nv * 8;
            for (int i = 0; i < nv; i++)
            {
                int o = cOff + i * 4;
                if (o + 4 > d.Length) { lvl.Colors[i] = unchecked((int)0xFF808080); continue; }
                int b = d[o], g = d[o + 1], r = d[o + 2], a = d[o + 3];
                if (a == 0) a = 0xFF;
                lvl.Colors[i] = (a << 24) | (r << 16) | (g << 8) | b;
            }

            // ---- 4. triangles -------------------------------------------------
            foreach (var r in runs)
            {
                for (int k = 0; k < r.Count; k++)
                {
                    int o = r.Start + k * 20;
                    ushort a = BitConverter.ToUInt16(d, o + 4);
                    ushort b = BitConverter.ToUInt16(d, o + 6);
                    ushort c = BitConverter.ToUInt16(d, o + 8);
                    if (a >= nv || b >= nv || c >= nv) continue;

                    // Per-corner UVs ARE present, packed as one byte pair per corner
                    // at +10 / +14 / +18: (v << 8) | u, each component 0..255 into
                    // the level's texture page.
                    //
                    // An earlier test concluded these were not UVs because a vertex
                    // shared by two triangles carried different pairs. That argument
                    // is wrong: the 20-byte record is per-face, so a vertex on a seam
                    // between two texture regions legitimately has different UVs in
                    // each adjacent face. Using the stored values textures the arena
                    // exactly as the game does.
                    ushort w10 = BitConverter.ToUInt16(d, o + 10);
                    ushort w14 = BitConverter.ToUInt16(d, o + 14);
                    ushort w18 = BitConverter.ToUInt16(d, o + 18);

                    lvl.Triangles.Add(new GafTri
                    {
                        A = a, B = b, C = c,
                        U0 = (byte)(w10 & 0xFF), V0 = (byte)(w10 >> 8),
                        U1 = (byte)(w14 & 0xFF), V1 = (byte)(w14 >> 8),
                        U2 = (byte)(w18 & 0xFF), V2 = (byte)(w18 >> 8),
                        Unk0 = BitConverter.ToUInt16(d, o + 12),   // per-face word
                        Unk1 = BitConverter.ToUInt16(d, o + 16),   // 28..31 = page/sub-palette
                    });
                }
            }
            lvl.TriangleCount = lvl.Triangles.Count;

            lvl.ComputeNormals();
            return lvl;
        }

        public void ComputeNormals()
        {
            foreach (var t in Triangles)
            {
                Vec3 n = Vec3.Cross(Vertices[t.B] - Vertices[t.A], Vertices[t.C] - Vertices[t.A]).Normalized();
                t.Normal = n;
            }
        }

        /// <summary>
        /// Find the vertex array by scanning for the longest run of 8-byte
        /// records sharing one of the static pad words (0x7A00 / 0x7B00).
        /// Returns the run offset, or -1.
        /// </summary>
        public static int FindPadRun(byte[] d, out int count)
        {
            count = 0;
            int bestOff = -1, bestLen = 0;

            for (int o = 0x100; o + 8 <= d.Length; o += 2)
            {
                if (!IsPadWord(d, o + 6)) continue;

                int padOff = o + 6;
                int n = 0, p = o;
                while (p + 8 <= d.Length && SameBytes(d, p + 6, padOff))
                {
                    n++; p += 8;
                }

                if (n > bestLen) { bestLen = n; bestOff = o; }
                o = p - 2;   // continue after the run (loop adds 2)
            }

            if (bestLen < 20) return -1;   // too short to be a real mesh
            count = bestLen;
            return bestOff;
        }

        static bool IsPadWord(byte[] d, int o)
        {
            if (o + 2 > d.Length) return false;
            // Bytes are 7A 00 / 7B 00, i.e. 0x007A / 0x007B little-endian.
            if (d[o + 1] != 0x00) return false;
            return d[o] == 0x7A || d[o] == 0x7B;
        }

        static bool SameBytes(byte[] d, int a, int b)
            => d[a] == d[b] && d[a + 1] == d[b + 1];

        public struct TriRun
        {
            public int Start;
            public int Count;
            public int MaxIndex;
        }

        /// <summary>
        /// Scan the file for maximal runs of 20-byte records that start with a
        /// triangle marker and contain three distinct plausible vertex indices.
        ///
        /// NOTE: two markers occur in the shipped data — 0x0003 for most faces and
        /// 0x0007 for others. Accepting only 0x0003 split contiguous triangle
        /// arrays into dozens of fragments and dropped a chunk of the mesh, which
        /// is what made arenas 7, 9, 11 and 14 render as holes and spikes.
        /// </summary>
        public static List<TriRun> FindTriangleRuns(byte[] d)
        {
            var runs = new List<TriRun>();
            int o = 0x100;
            while (o + 20 <= d.Length)
            {
                if (IsTriMarker(d, o))
                {
                    int a = BitConverter.ToUInt16(d, o + 4);
                    int b = BitConverter.ToUInt16(d, o + 6);
                    int c = BitConverter.ToUInt16(d, o + 8);
                    if (a < 8000 && b < 8000 && c < 8000 && Distinct(a, b, c))
                    {
                        int start = o, count = 0, maxIdx = 0;
                        while (o + 20 <= d.Length && IsTriMarker(d, o))
                        {
                            int a2 = BitConverter.ToUInt16(d, o + 4);
                            int b2 = BitConverter.ToUInt16(d, o + 6);
                            int c2 = BitConverter.ToUInt16(d, o + 8);
                            if (!(a2 < 8000 && b2 < 8000 && c2 < 8000) || !Distinct(a2, b2, c2)) break;
                            if (a2 > maxIdx) maxIdx = a2;
                            if (b2 > maxIdx) maxIdx = b2;
                            if (c2 > maxIdx) maxIdx = c2;
                            count++; o += 20;
                        }
                        if (count >= 3)
                        {
                            runs.Add(new TriRun { Start = start, Count = count, MaxIndex = maxIdx });
                            continue;
                        }
                    }
                }
                o += 2;
            }
            return runs;
        }

        static bool IsTriMarker(byte[] d, int o)
        {
            ushort w = BitConverter.ToUInt16(d, o);
            return w == 0x0003 || w == 0x0007;
        }

        static bool Distinct(int a, int b, int c) => a != b && b != c && a != c;

        /// <summary>
        /// Fallback: find a vertex array of nv records followed by nv ARGB
        /// colours whose alpha byte is 0xFF (some levels use 0x01).
        /// </summary>
        public static int FindVertexArray(byte[] d, int nv)
        {
            int need = nv * 8 + nv * 4;
            if (need <= 0 || need > d.Length) return -1;

            int bestOff = -1;
            double bestScore = 0;

            for (int off = 0x100; off + need <= d.Length; off += 2)
            {
                int cOff = off + nv * 8;

                int sampled = 0, okAlpha = 0;
                for (int i = 0; i < nv; i += 5)
                {
                    sampled++;
                    byte a = d[cOff + i * 4 + 3];
                    if (a == 0xFF || a == 0x01) okAlpha++;
                }
                if (sampled == 0) continue;
                double frac = okAlpha / (double)sampled;
                if (frac < 0.90) continue;

                bool sane = true;
                for (int i = 0; i < nv; i += 7)
                {
                    int o = off + i * 8;
                    int x = BitConverter.ToInt16(d, o);
                    int z = BitConverter.ToInt16(d, o + 4);
                    if (Math.Abs(x) > 20000 || Math.Abs(z) > 30000) { sane = false; break; }
                }
                if (!sane) continue;

                if (frac > bestScore) { bestScore = frac; bestOff = off; }
            }
            return bestOff;
        }
    }
}
