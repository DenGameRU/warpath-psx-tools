using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WarpathTool.Core
{
    /// <summary>
    /// Reader for Warpath: Jurassic Park .RSC resource archives.
    ///
    /// Layout (little endian):
    ///   0x00  char[0x80]  archive path as it was on the build machine
    ///   0x80  u32         entry count
    ///   0x84  u32         "checksum"/id (not used)
    ///   0x88  Entry[count]  each entry is 0x90 bytes:
    ///           +0x00 char[0x80]  full source path of the file
    ///           +0x80 u32         index
    ///           +0x84 u32         size in bytes
    ///           +0x88 u32         absolute offset in the archive
    ///           +0x8C u32         zero
    /// </summary>
    public class RscEntry
    {
        public int Index;
        public string SourcePath;
        public uint Size;
        public uint Offset;

        public string FileName
        {
            get
            {
                int i = SourcePath.LastIndexOf('\\');
                return i >= 0 ? SourcePath.Substring(i + 1) : SourcePath;
            }
        }

        public string Extension
        {
            get
            {
                string n = FileName;
                int i = n.LastIndexOf('.');
                return i >= 0 ? n.Substring(i + 1).ToLowerInvariant() : "";
            }
        }
    }

    public class RscArchive
    {
        public string FilePath;
        public string InternalPath;
        public readonly List<RscEntry> Entries = new List<RscEntry>();

        public static RscArchive Open(string path)
        {
            var arc = new RscArchive { FilePath = path };
            byte[] d = File.ReadAllBytes(path);

            if (d.Length < 0x90) throw new InvalidDataException("RSC file too small: " + path);

            arc.InternalPath = ReadCString(d, 0, 0x80);
            uint count = BitConverter.ToUInt32(d, 0x80);

            // Sanity check the table fits inside the file.
            long tableEnd = 0x88L + (long)count * 0x90;
            if (count == 0 || tableEnd > d.Length)
                throw new InvalidDataException("RSC table does not fit: " + path);

            for (int i = 0; i < count; i++)
            {
                int o = (int)(0x88 + i * 0x90);
                var e = new RscEntry
                {
                    SourcePath = ReadCString(d, o, 0x80),
                    Index = (int)BitConverter.ToUInt32(d, o + 0x80),
                    Size = BitConverter.ToUInt32(d, o + 0x84),
                    Offset = BitConverter.ToUInt32(d, o + 0x88),
                };
                if ((long)e.Offset + e.Size > d.Length) continue; // skip corrupt entry
                arc.Entries.Add(e);
            }
            return arc;
        }

        public byte[] ReadEntry(RscEntry e)
        {
            using (var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                fs.Seek(e.Offset, SeekOrigin.Begin);
                byte[] buf = new byte[e.Size];
                int read = 0;
                while (read < buf.Length)
                {
                    int n = fs.Read(buf, read, buf.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                return buf;
            }
        }

        static string ReadCString(byte[] d, int off, int max)
        {
            int end = off;
            int limit = Math.Min(d.Length, off + max);
            while (end < limit && d[end] != 0) end++;
            return Encoding.ASCII.GetString(d, off, end - off);
        }

        /// <summary>Finds every .RSC under a game root, mapping "DATA\DINOS\TREX\TREX.RSC" style keys.</summary>
        public static List<RscArchive> ScanGame(string gameRoot)
        {
            var list = new List<RscArchive>();
            string dataDir = Path.Combine(gameRoot, "DATA");
            if (!Directory.Exists(dataDir)) dataDir = gameRoot;
            foreach (string f in Directory.GetFiles(dataDir, "*.RSC", SearchOption.AllDirectories))
            {
                try { list.Add(Open(f)); }
                catch { /* ignore broken archives */ }
            }
            list.Sort((a, b) => string.Compare(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        /// <summary>
        /// Every standalone BSD file (levels and dino body meshes). These live on disk
        /// outside the RSC archives.
        /// </summary>
        public static List<string> ScanBsdFiles(string gameRoot)
        {
            var list = new List<string>();
            string dataDir = Path.Combine(gameRoot, "DATA");
            if (!Directory.Exists(dataDir)) dataDir = gameRoot;
            foreach (string f in Directory.GetFiles(dataDir, "*.BSD", SearchOption.AllDirectories))
                list.Add(f);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>Every standalone TAF file (hi-res texture atlases).</summary>
        public static List<string> ScanTafFiles(string gameRoot)
        {
            var list = new List<string>();
            string dataDir = Path.Combine(gameRoot, "DATA");
            if (!Directory.Exists(dataDir)) dataDir = gameRoot;
            foreach (string f in Directory.GetFiles(dataDir, "*.TAF", SearchOption.AllDirectories))
                list.Add(f);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }
    }
}
