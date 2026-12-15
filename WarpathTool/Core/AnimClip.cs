using System;
using System.Collections.Generic;

namespace WarpathTool.Core
{
    /// <summary>A named range of frames inside a GAF model's frame array.</summary>
    public class AnimClip
    {
        public string Name;
        public int Start;      // inclusive
        public int End;        // inclusive
        public int FrameCount => End - Start + 1;

        public override string ToString() => $"{Name}  ({FrameCount} кадров)";
    }

    /// <summary>
    /// Splits a flat GAF frame array into separate actions.
    ///
    /// Warpath stores animation as one continuous array of poses with no clip
    /// table. Long files hold several actions back to back; short files are a
    /// single loop.
    ///
    /// The reliable signal is the <b>return-to-rest curve</b>: the mean per-vertex
    /// distance between each frame and frame 0. Every action starts and ends at
    /// the animal's neutral stance, so this curve climbs through the action and
    /// dips back to ~0 at each boundary. Cutting at those dips recovers the
    /// original actions exactly.
    ///
    /// Measured on the shipped data (115-frame files):
    ///   trex.gaf    max 97.9, rest dips at frames 30 (2.01) and 74 (2.15) -> 3 actions
    ///   raptor.gaf  max 51.8, rest dips at frames 48 (1.91) and 77 (0.90) -> 3 actions
    ///
    /// A previous version used motion energy (frame-to-frame distance) with a
    /// median-based burst threshold. That split mid-action, because a single
    /// action contains several energy bursts (wind-up, strike, recover) and the
    /// threshold cut between them: trex came out as 4 clips with boundaries
    /// [0-49][49-67][67-89][94-114], none of which matched a real action.
    /// </summary>
    public static class ClipDetector
    {
        /// <summary>
        /// A frame counts as "at rest" when its distance from frame 0 is below
        /// this fraction of the file's maximum excursion.
        /// </summary>
        const double RestFraction = 0.18;

        /// <summary>Segments shorter than this are merged into a neighbour.</summary>
        const int MinClipFrames = 8;

        /// <summary>Sanity cap so a noisy file cannot produce dozens of clips.</summary>
        const int MaxClips = 12;

        public static List<AnimClip> Detect(GafModel m)
        {
            var clips = new List<AnimClip>();
            if (m == null || m.Frames == null || m.Frames.Length == 0)
            {
                clips.Add(new AnimClip { Name = "поза", Start = 0, End = 0 });
                return clips;
            }

            int nf = m.Frames.Length;
            if (nf < MinClipFrames * 2)
            {
                clips.Add(new AnimClip { Name = "цикл", Start = 0, End = nf - 1 });
                return clips;
            }

            // ---- 1. distance of every frame from the neutral pose -------------
            var d = new double[nf];
            double maxD = 0;
            for (int f = 0; f < nf; f++)
            {
                d[f] = MeanDistance(m.Frames[f], m.Frames[0]);
                if (d[f] > maxD) maxD = d[f];
            }
            if (maxD < 1e-4)
            {
                clips.Add(new AnimClip { Name = "цикл", Start = 0, End = nf - 1 });
                return clips;
            }

            // ---- 2. rest frames ------------------------------------------------
            // A rest frame is a local minimum of the curve that also sits below
            // RestFraction * maxD. Endpoints are excluded: frame 0 is trivially a
            // minimum and the last frame is not a boundary.
            double thr = maxD * RestFraction;
            var rests = new List<int>();
            for (int f = 2; f < nf - 2; f++)
            {
                if (d[f] > thr) continue;
                if (d[f] <= d[f - 1] && d[f] <= d[f + 1])
                {
                    // keep the deepest frame of a flat-bottomed dip
                    int best = f;
                    while (best + 1 < nf - 1 && d[best + 1] <= d[best]) best++;
                    rests.Add(best);
                    f = best;
                }
            }

            if (rests.Count == 0)
            {
                clips.Add(new AnimClip { Name = "цикл", Start = 0, End = nf - 1 });
                return clips;
            }

            // ---- 3. boundaries -------------------------------------------------
            var bounds = new List<int> { 0 };
            bounds.AddRange(rests);
            bounds.Add(nf - 1);

            // drop boundaries that would create a tiny segment
            var clean = new List<int> { bounds[0] };
            for (int i = 1; i < bounds.Count; i++)
            {
                if (bounds[i] - clean[clean.Count - 1] >= MinClipFrames)
                    clean.Add(bounds[i]);
            }
            if (clean.Count < 2)
            {
                clips.Add(new AnimClip { Name = "цикл", Start = 0, End = nf - 1 });
                return clips;
            }
            clean[clean.Count - 1] = nf - 1;

            // ---- 4. build clips ------------------------------------------------
            var segs = new List<AnimClip>();
            for (int i = 0; i + 1 < clean.Count; i++)
                segs.Add(new AnimClip { Start = clean[i], End = clean[i + 1] });

            if (segs.Count > MaxClips) segs.RemoveRange(MaxClips, segs.Count - MaxClips);

            if (segs.Count == 1)
                segs[0].Name = "цикл";
            else
                for (int i = 0; i < segs.Count; i++)
                    segs[i].Name = $"действие {i + 1}";

            clips.AddRange(segs);
            return clips;
        }

        static double MeanDistance(Vec3[] a, Vec3[] b)
        {
            int n = Math.Min(a.Length, b.Length);
            if (n == 0) return 0;
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double dx = a[i].X - b[i].X;
                double dy = a[i].Y - b[i].Y;
                double dz = a[i].Z - b[i].Z;
                sum += Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            return sum / n;
        }
    }
}
