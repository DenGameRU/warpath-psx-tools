using System;
using System.Collections.Generic;

namespace WarpathTool.Core
{
    public struct Vec3
    {
        public float X, Y, Z;
        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public float Length => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        public Vec3 Normalized()
        {
            float l = Length;
            return l > 1e-6f ? new Vec3(X / l, Y / l, Z / l) : new Vec3(0, 0, 0);
        }
        public static Vec3 Cross(Vec3 a, Vec3 b) =>
            new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    }

    public class GafTri
    {
        public ushort A, B, C;      // vertex indices
        public byte U0, V0, U1, V1, U2, V2;   // UV in 8-bit texture space (0..255)
        public byte R, G, Bl;       // vertex color / shade
        public ushort Unk0, Unk1;   // attribute words
        public Vec3 Normal;         // face normal, computed

        /// <summary>
        /// High-precision UVs, used for BSD levels. The 8-bit U/V fields above are
        /// enough for GAF models (which sample a small atlas region) but too coarse
        /// for a level: storing a tiled coordinate in a byte leaves only ~50 steps
        /// per tile, which aliases into a moiré grid. Levels therefore use these
        /// floats and ignore the byte fields.
        /// </summary>
        public float FU0, FV0, FU1, FV1, FU2, FV2;
        public bool UseFloatUv;
    }

    /// <summary>
    /// Warpath "GAF" (geometry + animation) model.
    ///
    /// Header (16 bytes):
    ///   0x00 u32 nv      number of vertices
    ///   0x04 u32 nv2     duplicate of nv
    ///   0x08 u32 vt      number of triangles
    ///   0x0C u32 nf      number of animation frames
    ///
    /// Then, back to back:
    ///   0x10                 nv * 8   vertex positions   (3 x int16 + 0x007A pad)
    ///   +nv*8                nv * 8   vertex normals     (3 x int16 + 0x007A pad)
    ///   +nv*16               vt * 36  triangles
    ///   +vt*36               nf * nv * 8 animation frames (3 x int16 + 0xCDCD pad)
    ///
    /// Triangle record (36 bytes):
    ///   +0  u16      always 0x0013 (tag)
    ///   +2  u16 x3   vertex indices (repeated at +8)
    ///   +14 u8  x6   UV pairs for the 3 corners, 0..255
    ///   +20 u8  x3   colour (usually 128,128,128)
    ///   +32 u16 x2   attribute words
    ///
    /// Frames are stored frame-major: frame f is nv consecutive records.
    /// Animated coordinates are ~2x the bind pose, hence AnimScale = 0.5.
    /// Y axis points down in the original data (PSX screen space).
    /// </summary>
    public class GafModel
    {
        public int VertexCount;
        public int FrameCount;
        public int TriangleCount;
        public int HeaderField;       // the duplicated "nv" field, kept for reference

        public Vec3[] Positions;      // static / bind pose
        public Vec3[] Normals;
        public List<GafTri> Triangles = new List<GafTri>();
        public Vec3[][] Frames;       // [frame][vertex] for clip 0 (the mesh animation)

        public float AnimScale = 0.5f;

        public static GafModel Load(byte[] d)
        {
            if (d == null || d.Length < 0x10) throw new InvalidDataExceptionLite("GAF too small");
            var m = new GafModel();
            m.VertexCount = (int)BitConverter.ToUInt32(d, 0);
            m.HeaderField = (int)BitConverter.ToUInt32(d, 4);
            m.TriangleCount = (int)BitConverter.ToUInt32(d, 8);
            m.FrameCount = (int)BitConverter.ToUInt32(d, 12);

            int nv = m.VertexCount, vt = m.TriangleCount;
            if (nv <= 0 || vt <= 0 || nv > 100000 || vt > 100000)
                throw new InvalidDataExceptionLite("GAF header looks wrong");

            // Frame count must be plausible for the remaining bytes.
            long animStart = 0x10L + nv * 8L + nv * 8L + vt * 36L;
            int maxFrames = (int)Math.Max(0, (d.Length - animStart) / (nv * 8L));
            if (m.FrameCount <= 0 || m.FrameCount > maxFrames) m.FrameCount = maxFrames;

            long need = 0x10L + nv * 8L + nv * 8L + vt * 36L;
            if (need > d.Length) throw new InvalidDataExceptionLite("GAF truncated");

            int p = 0x10;
            m.Positions = new Vec3[nv];
            for (int i = 0; i < nv; i++, p += 8)
                m.Positions[i] = new Vec3(
                    BitConverter.ToInt16(d, p), BitConverter.ToInt16(d, p + 2), BitConverter.ToInt16(d, p + 4));

            m.Normals = new Vec3[nv];
            for (int i = 0; i < nv; i++, p += 8)
                m.Normals[i] = new Vec3(
                    BitConverter.ToInt16(d, p), BitConverter.ToInt16(d, p + 2), BitConverter.ToInt16(d, p + 4));

            for (int i = 0; i < vt; i++, p += 36)
            {
                var t = new GafTri
                {
                    A = BitConverter.ToUInt16(d, p + 2),
                    B = BitConverter.ToUInt16(d, p + 4),
                    C = BitConverter.ToUInt16(d, p + 6),
                    U0 = d[p + 14], V0 = d[p + 15],
                    U1 = d[p + 16], V1 = d[p + 17],
                    U2 = d[p + 18], V2 = d[p + 19],
                    R = d[p + 20], G = d[p + 21], Bl = d[p + 22],
                    Unk0 = BitConverter.ToUInt16(d, p + 32),
                    Unk1 = BitConverter.ToUInt16(d, p + 34),
                };
                if (t.A >= nv || t.B >= nv || t.C >= nv) continue;
                m.Triangles.Add(t);
            }

            // Animation: FrameCount frames * nv vertices of 8 bytes each.
            long animBytes = (long)m.FrameCount * nv * 8;
            if (m.FrameCount > 0 && p + animBytes <= d.Length)
            {
                m.Frames = new Vec3[m.FrameCount][];
                for (int f = 0; f < m.FrameCount; f++)
                {
                    var pose = new Vec3[nv];
                    for (int v = 0; v < nv; v++)
                    {
                        int o = p + (f * nv + v) * 8;
                        if (o + 6 > d.Length) { pose[v] = m.Positions[v]; continue; }
                        pose[v] = new Vec3(
                            BitConverter.ToInt16(d, o), BitConverter.ToInt16(d, o + 2), BitConverter.ToInt16(d, o + 4));
                    }
                    m.Frames[f] = pose;
                }
            }

            m.ComputeNormals(m.Positions);
            m.FixOrientation();
            return m;
        }

        /// <summary>
        /// Warpath stores Y downward (PSX screen space). Flip it once on load so
        /// the model stands upright in a Y-up viewer, and rebuild the frames too.
        /// </summary>
        void FixOrientation()
        {
            for (int i = 0; i < Positions.Length; i++)
                Positions[i] = new Vec3(Positions[i].X, -Positions[i].Y, Positions[i].Z);
            for (int i = 0; i < Normals.Length; i++)
                Normals[i] = new Vec3(Normals[i].X, -Normals[i].Y, Normals[i].Z);
            if (Frames != null)
            {
                for (int f = 0; f < Frames.Length; f++)
                {
                    var pose = Frames[f];
                    for (int i = 0; i < pose.Length; i++)
                        pose[i] = new Vec3(pose[i].X, -pose[i].Y, pose[i].Z);
                }
            }
            ComputeNormals(Positions);
        }

        public void ComputeNormals(Vec3[] pos)
        {
            foreach (var t in Triangles)
            {
                Vec3 n = Vec3.Cross(pos[t.B] - pos[t.A], pos[t.C] - pos[t.A]).Normalized();
                t.Normal = n;
            }
        }

        public Vec3[] GetPose(int frame)
        {
            if (Frames == null || Frames.Length == 0) return Positions;
            if (frame < 0) frame = 0;
            if (frame >= Frames.Length) frame %= Frames.Length;
            var src = Frames[frame];
            var dst = new Vec3[src.Length];
            for (int i = 0; i < src.Length; i++) dst[i] = src[i] * AnimScale;
            return dst;
        }
    }
}
