// One number for how far apart the games are (next-steps plan S1, section 6). Pure, so the tests run without the game.
// STUB: the worker for S1 replaces the bodies; the signatures are fixed by tests/DesyncScoreTests.cs.
using System;

namespace RDR2Coop.Net
{
    public struct DesyncReport
    {
        public float StandIn, Copy, Missing, Unconfirmed;
        public float Total { get { return StandIn + Copy + Missing + Unconfirmed; } }
        public string Line() { throw new NotImplementedException(); }
    }

    public sealed class DesyncScore
    {
        public const long WindowMs = 60000;
        public const int PartMax = 25;

        public void AddStandInDrift(float meters, long now) { throw new NotImplementedException(); }
        public void AddCopyDrift(float meters, long now) { throw new NotImplementedException(); }
        public void SetNpcs(int advertised, int shown, long now) { throw new NotImplementedException(); }
        public void AddUnconfirmedHit(long now) { throw new NotImplementedException(); }
        public DesyncReport Compute(long now) { throw new NotImplementedException(); }
        public void Clear() { throw new NotImplementedException(); }
    }
}
