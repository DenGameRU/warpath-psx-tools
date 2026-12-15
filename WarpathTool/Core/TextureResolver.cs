using System;
using System.IO;
using System.Linq;

namespace WarpathTool.Core
{
    /// <summary>
    /// Chooses the TIM texture that belongs to a GAF model inside one RSC archive.
    /// Warpath does not store an explicit link, so we match by file name within
    /// the same source folder, with a prefix match ("trex.gaf" -> "trex1a.tim")
    /// and a same-folder fallback.
    /// </summary>
    public static class TextureResolver
    {
        /// <summary>Index within the TAF of the last atlas chosen (for diagnostics).</summary>
        public static int LastPickIndex = -1;

        public static RscEntry FindEntry(RscEntry model, RscArchive arc)
        {
            string baseName = Path.GetFileNameWithoutExtension(model.FileName).ToLowerInvariant();
            string dir = Path.GetDirectoryName(model.SourcePath) ?? "";
            RscEntry best = null, sameDirFallback = null;
            int bestScore = -1;

            foreach (var e in arc.Entries)
            {
                if (e.Extension != "tim") continue;
                string nb = Path.GetFileNameWithoutExtension(e.FileName).ToLowerInvariant();
                string d2 = Path.GetDirectoryName(e.SourcePath) ?? "";
                bool sameDir = string.Equals(d2, dir, StringComparison.OrdinalIgnoreCase);
                if (sameDir && sameDirFallback == null) sameDirFallback = e;

                int score = 0;
                if (nb == baseName && sameDir) score = 100;
                else if (nb == baseName) score = 60;
                else if (nb.StartsWith(baseName) && sameDir) score = 40;
                else if (nb.StartsWith(baseName)) score = 25;
                else if (baseName.StartsWith(nb) && sameDir) score = 20;

                if (score > bestScore) { bestScore = score; best = e; }
            }
            if (best == null || bestScore < 20) best = sameDirFallback;
            return best;
        }

        public static TimImage Load(RscEntry model, RscArchive arc)
        {
            var e = FindEntry(model, arc);
            if (e == null) return null;
            try { return TimReader.Read(arc.ReadEntry(e)); }
            catch { return null; }
        }

        /// <summary>
        /// Load the atlas for a level: "DATA\BSD\ACT_3\3_1.BSD" pairs with
        /// "DATA\BSD\ACT_3\3_1.TAF" sitting next to it.
        ///
        /// A level TAF is a dump of the whole PSX texture area: sky backdrops,
        /// ground tiles, explosion sprites and UI icons all sit in one file.
        ///
        /// Picking "the biggest TIM" lands on a 256x128 sky backdrop. Matching by
        /// average colour to the arena tint is not enough either: it happily
        /// selects explosion sprites (orange fire) and radial lightmap glows
        /// (white blob on black), which then render every arena black. So the
        /// picker applies shape statistics that only ground tiles satisfy:
        ///
        ///   * 64x64-ish: square, and not a 256x128 backdrop
        ///   * fully opaque (sprites carry alpha cut-outs)
        ///   * desaturated: ground is grey/brown, fire and UI icons are not
        ///   * mid luminance: rejects near-black sprites and white glows
        ///   * low corner-vs-centre contrast: rejects radial lightmaps, whose
        ///     centre is bright and corners are black
        ///
        /// Ties are broken by TIM order, because the ground tiles sit early in
        /// every TAF (indices ~4..36) while effects and icons come last.
        /// </summary>
        public static TimImage LoadLevelAtlas(string bsdPath, out int atlasCount)
            => LoadLevelAtlas(bsdPath, null, out atlasCount);

        public static TimImage LoadLevelAtlas(string bsdPath, BsdLevel lvl, out int atlasCount)
        {
            atlasCount = 0;
            try
            {
                string taf = Path.ChangeExtension(bsdPath, ".TAF");
                if (!File.Exists(taf)) taf = Path.ChangeExtension(bsdPath, ".taf");
                if (!File.Exists(taf)) return null;

                var all = TimReader.ReadAllFromTaf(File.ReadAllBytes(taf));
                atlasCount = all.Count;
                if (all.Count == 0) return null;

                // Target colour = mean of the arena's baked vertex colours.
                double tr = 128, tg = 128, tb = 128;
                bool haveTarget = false;
                if (lvl != null && lvl.Colors != null && lvl.Colors.Length > 0)
                {
                    double sr = 0, sg = 0, sb = 0;
                    int n = 0;
                    foreach (int c in lvl.Colors)
                    {
                        sr += (c >> 16) & 0xFF;
                        sg += (c >> 8) & 0xFF;
                        sb += c & 0xFF;
                        n++;
                    }
                    if (n > 0)
                    {
                        tr = sr / n; tg = sg / n; tb = sb / n;
                        haveTarget = true;
                    }
                }

                // Accepted brightness window, relative to the arena's own tint.
                // A fixed window fails on night arenas: every ground tile in arena 8
                // sits at luminance 14..45, so an absolute "lum >= 55" rule rejected
                // the entire floor and fell through to a 128x128 foliage decal.
                double targetLum = 0.299 * tr + 0.587 * tg + 0.114 * tb;
                double lumLo = haveTarget ? Math.Max(6.0, targetLum * 0.40) : 30.0;
                double lumHi = haveTarget ? Math.Min(210.0, targetLum * 2.60) : 200.0;

                TimImage best = null;
                double bestScore = double.MaxValue;
                int bestIdx = -1;

                // First pass: strict. Second pass: relaxed, in case a level's TAF
                // genuinely has no tile that satisfies every rule.
                for (int pass = 0; pass < 2 && best == null; pass++)
                {
                    bool strict = pass == 0;
                    for (int idx = 0; idx < all.Count; idx++)
                    {
                        var t = all[idx];

                        // ground tiles are 64x64 (a few are 56..64 wide)
                        if (t.Width < 48 || t.Height < 40) continue;
                        if (strict ? (t.Width > 96 || t.Height > 96) : (t.Width > 160 || t.Height > 160)) continue;
                        if (Math.Abs(t.Width - t.Height) > 10) continue;

                        if (!SampleStats(t, out double mr, out double mg, out double mb,
                                            out double opaque, out double sat, out double cornerDelta))
                            continue;

                        if (opaque < 0.98) continue;      // sprites have cut-outs
                        if (sat > (strict ? 26 : 65)) continue;
                        double lum = 0.299 * mr + 0.587 * mg + 0.114 * mb;
                        if (lum < lumLo || lum > lumHi) continue;
                        if (cornerDelta > 55) continue;

                        if (!SampleVariance(t, out double sd)) continue;
                        if (sd < (strict ? 6.0 : 3.0)) continue;

                        // A tiling ground tile matches its own opposite edges; decals
                        // (corrugated metal, glow maps, foliage cards) do not.
                        double seam = EdgeSeam(t);
                        if (seam > (strict ? 26.0 : 34.0)) continue;

                        // Sparse sprites (a few bright specks on black) have a huge
                        // standard deviation but almost no mid-tone content. A real
                        // ground tile keeps most of its pixels in the middle of its
                        // own range, so require a healthy mid-tone share.
                        if (!SampleMidtone(t, out double mid)) continue;
                        if (mid < (strict ? 0.62 : 0.45)) continue;

                        double dist = haveTarget
                            ? Math.Sqrt((mr - tr) * (mr - tr) + (mg - tg) * (mg - tg) + (mb - tb) * (mb - tb))
                            : 0;
                        double score = dist
                                     + idx * 0.05
                                     + (64 - Math.Min(t.Width, t.Height)) * 0.8
                                     + sat * 0.15
                                     + seam * 0.6
                                     + (1.0 - mid) * 40.0;
                        if (score < bestScore) { bestScore = score; best = t; bestIdx = idx; }
                    }
                }

                LastPickIndex = bestIdx;
                if (best != null) return best;

                // fall back to a square-ish opaque page that is not a backdrop
                return all.Where(t => t.Width >= 48 && t.Width <= 128 && Math.Abs(t.Width - t.Height) <= 10)
                          .OrderByDescending(t => t.Width * t.Height)
                          .FirstOrDefault() ?? all[0];
            }
            catch { return null; }
        }

        /// <summary>
        /// Standard deviation of luminance across the tile. A flat colour page
        /// (plain concrete, plain grey) has sd near 0 and renders as an untextured
        /// slab, so the picker rejects those in favour of a speckled ground tile.
        /// </summary>
        static bool SampleVariance(TimImage t, out double sd)
        {
            sd = 0;
            int step = Math.Max(1, Math.Min(t.Width, t.Height) / 32);
            double sum = 0, sum2 = 0;
            int n = 0;
            for (int y = 0; y < t.Height; y += step)
                for (int x = 0; x < t.Width; x += step)
                {
                    int c = t.GetArgb(x, y);
                    if (((c >> 24) & 0xFF) < 8) continue;
                    double l = 0.299 * ((c >> 16) & 0xFF) + 0.587 * ((c >> 8) & 0xFF) + 0.114 * (c & 0xFF);
                    sum += l; sum2 += l * l; n++;
                }
            if (n < 4) return false;
            double mean = sum / n;
            double variance = sum2 / n - mean * mean;
            if (variance < 0) variance = 0;
            sd = Math.Sqrt(variance);
            return true;
        }

        /// <summary>
        /// Fraction of opaque pixels whose luminance falls in the middle half of the
        /// tile's own range. A ground texture is mostly mid-tone; a sparse sprite
        /// (bright specks on black) or a hard-edged decal is mostly extremes.
        /// </summary>
        static bool SampleMidtone(TimImage t, out double frac)
        {
            frac = 0;
            int step = Math.Max(1, Math.Min(t.Width, t.Height) / 32);
            var lum = new System.Collections.Generic.List<double>();
            for (int y = 0; y < t.Height; y += step)
                for (int x = 0; x < t.Width; x += step)
                {
                    int c = t.GetArgb(x, y);
                    if (((c >> 24) & 0xFF) < 8) continue;
                    lum.Add(0.299 * ((c >> 16) & 0xFF) + 0.587 * ((c >> 8) & 0xFF) + 0.114 * (c & 0xFF));
                }
            if (lum.Count < 8) return false;

            lum.Sort();
            double lo = lum[(int)(lum.Count * 0.25)];
            double hi = lum[(int)(lum.Count * 0.75)];
            if (hi - lo < 1.0) return false;

            double a = lo + (hi - lo) * 0.25;
            double b = lo + (hi - lo) * 0.75;
            int inside = 0;
            foreach (var v in lum) if (v >= a && v <= b) inside++;
            frac = inside / (double)lum.Count;
            return true;
        }

        /// <summary>
        /// Edge continuity: how well the tile wraps onto itself. A ground tile is
        /// authored to repeat, so its left edge matches its right edge and its top
        /// matches its bottom. Decals (a corrugated-metal sheet, a lightmap glow, a
        /// sky backdrop) do not wrap, so their edges jump.
        ///
        /// Returns the mean absolute difference between opposite edges, 0..255.
        /// </summary>
        static double EdgeSeam(TimImage t)
        {
            if (t.Width < 4 || t.Height < 4) return 255;
            double sum = 0;
            int n = 0;

            // left vs right column
            for (int y = 0; y < t.Height; y++)
            {
                int a = t.GetArgb(0, y), b = t.GetArgb(t.Width - 1, y);
                sum += Math.Abs(((a >> 16) & 0xFF) - ((b >> 16) & 0xFF));
                sum += Math.Abs(((a >> 8) & 0xFF) - ((b >> 8) & 0xFF));
                sum += Math.Abs((a & 0xFF) - (b & 0xFF));
                n += 3;
            }
            // top vs bottom row
            for (int x = 0; x < t.Width; x++)
            {
                int a = t.GetArgb(x, 0), b = t.GetArgb(x, t.Height - 1);
                sum += Math.Abs(((a >> 16) & 0xFF) - ((b >> 16) & 0xFF));
                sum += Math.Abs(((a >> 8) & 0xFF) - ((b >> 8) & 0xFF));
                sum += Math.Abs((a & 0xFF) - (b & 0xFF));
                n += 3;
            }
            return n > 0 ? sum / n : 255;
        }

        /// <summary>
        /// Mean colour, opaque fraction, mean saturation and the difference in
        /// luminance between the centre region and the four corners. A radial
        /// glow has a bright centre and black corners, so cornerDelta is large.
        /// </summary>
        static bool SampleStats(TimImage t, out double r, out double g, out double b,
                                out double opaqueFrac, out double sat, out double cornerDelta)
        {
            r = g = b = 0; opaqueFrac = 0; sat = 0; cornerDelta = 0;

            int step = Math.Max(1, Math.Min(t.Width, t.Height) / 32);
            int total = 0, opaque = 0;
            double sr = 0, sg = 0, sb = 0, ssat = 0;
            double cLum = 0; int cN = 0;

            int qw = Math.Max(1, t.Width / 4), qh = Math.Max(1, t.Height / 4);
            double cornerLum = 0; int corN = 0;

            for (int y = 0; y < t.Height; y += step)
                for (int x = 0; x < t.Width; x += step)
                {
                    int c = t.GetArgb(x, y);
                    total++;
                    if (((c >> 24) & 0xFF) < 8) continue;
                    opaque++;
                    int cr = (c >> 16) & 0xFF, cg = (c >> 8) & 0xFF, cb = c & 0xFF;
                    sr += cr; sg += cg; sb += cb;
                    ssat += Math.Max(cr, Math.Max(cg, cb)) - Math.Min(cr, Math.Min(cg, cb));

                    double l = 0.299 * cr + 0.587 * cg + 0.114 * cb;
                    bool inCentre = x >= qw && x < t.Width - qw && y >= qh && y < t.Height - qh;
                    bool inCorner = (x < qw || x >= t.Width - qw) && (y < qh || y >= t.Height - qh);
                    if (inCentre) { cLum += l; cN++; }
                    else if (inCorner) { cornerLum += l; corN++; }
                }

            if (total == 0 || opaque == 0) return false;
            r = sr / opaque; g = sg / opaque; b = sb / opaque;
            sat = ssat / opaque;
            opaqueFrac = opaque / (double)total;
            if (cN > 0 && corN > 0) cornerDelta = Math.Abs(cLum / cN - cornerLum / corN);
            return true;
        }
    }
}
