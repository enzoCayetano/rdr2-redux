// One number for how far apart the games are (next-steps plan S1, section 6). Pure, so the tests run without the game.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace RDR2Coop.Net
{
    public struct DesyncReport
    {
        public float StandIn, Copy, Missing, Unconfirmed;
        public float Total { get { return StandIn + Copy + Missing + Unconfirmed; } }

        public string Line()
        {
            return string.Format(CultureInfo.InvariantCulture, "desync {0} (stand-in {1:F1}, copies {2:F1}, npcs {3:F1}, hits {4:F1})",
                (int)Math.Round(Total, MidpointRounding.AwayFromZero), StandIn, Copy, Missing, Unconfirmed);
        }
    }

    public sealed class DesyncScore
    {
        public const long WindowMs = 60000;
        public const int PartMax = 25;

        /// <summary>About a minute at 60 Hz; the window drops most of it, the cap keeps memory bounded on a time jump.</summary>
        const int MaxSamples = 4000;

        struct Sample
        {
            public float Meters;
            public long Ms;
        }

        readonly List<Sample> _standIn = new List<Sample>(), _copy = new List<Sample>();
        readonly List<long> _hits = new List<long>();
        int _advertised, _shown;

        public void AddStandInDrift(float meters, long now) { Add(_standIn, meters, now); }
        public void AddCopyDrift(float meters, long now) { Add(_copy, meters, now); }

        // The latest reading stands until another replaces it: a reading older than the window still counts.
        public void SetNpcs(int advertised, int shown, long now) { _advertised = advertised; _shown = shown; }

        public void AddUnconfirmedHit(long now)
        {
            _hits.Add(now);
            PruneHits(now);
        }

        public DesyncReport Compute(long now)
        {
            Prune(_standIn, now);
            Prune(_copy, now);
            PruneHits(now);
            var r = new DesyncReport();
            r.StandIn = Part(P95(_standIn), 4f);
            r.Copy = Part(P95(_copy), 4f);
            int missing = _advertised - _shown;
            r.Missing = Part(missing > 0 ? missing : 0, 10f);
            r.Unconfirmed = Part(_hits.Count, 5f);
            return r;
        }

        public void Clear()
        {
            _standIn.Clear();
            _copy.Clear();
            _hits.Clear();
            _advertised = 0;
            _shown = 0;
        }

        static float Part(float at, float cap)
        {
            float f = at / cap;
            if (float.IsNaN(f)) return 0f;
            return PartMax * (f > 1f ? 1f : f < 0f ? 0f : f);
        }

        void Add(List<Sample> list, float meters, long now)
        {
            list.Add(new Sample { Meters = meters, Ms = now });
            Prune(list, now);
            if (list.Count > MaxSamples) list.RemoveRange(0, list.Count - MaxSamples);
        }

        /// <summary>A sample exactly WindowMs old is out: it falls outside the rolling minute.</summary>
        static void Prune(List<Sample> list, long now)
        {
            int n = 0;
            while (n < list.Count && now - list[n].Ms >= WindowMs) n++;
            if (n > 0) list.RemoveRange(0, n);
        }

        void PruneHits(long now)
        {
            int n = 0;
            while (n < _hits.Count && now - _hits[n] >= WindowMs) n++;
            if (n > 0) _hits.RemoveRange(0, n);
            if (_hits.Count > MaxSamples) _hits.RemoveRange(0, _hits.Count - MaxSamples);
        }

        /// <summary>Nearest rank over the samples that are in the window; nothing measured is zero, not unknown.</summary>
        static float P95(List<Sample> list)
        {
            int n = list.Count;
            if (n == 0) return 0f;
            var v = new float[n];
            for (int i = 0; i < n; i++) v[i] = list[i].Meters;
            Array.Sort(v);
            int at = (int)Math.Ceiling(0.95f * n) - 1;
            if (at < 0) at = 0;
            if (at >= n) at = n - 1;
            return v[at];
        }
    }
}
