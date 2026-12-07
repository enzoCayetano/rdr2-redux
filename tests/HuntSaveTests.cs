using System;
using RDR2Coop.Net;

static class HuntSaveTests
{
    public static void Run(Action<bool, string> check)
    {
        var save = new HuntSave { Pressure = 42.5, BountyCents = 150000, QuietRemainingMs = 60000, TornRemainingMs = 120000, FirstHuntDone = true };
        check(HuntFile.TryRead(HuntFile.Write(save), out var back)
              && back.Pressure == 42.5 && back.BountyCents == 150000 && back.QuietRemainingMs == 60000
              && back.TornRemainingMs == 120000 && back.FirstHuntDone, "a saved hunt state reads back the same");

        var fresh = new HuntSave { Pressure = 0, BountyCents = 0, QuietRemainingMs = 0, TornRemainingMs = 0 };
        check(HuntFile.TryRead(HuntFile.Write(fresh), out var none) && none.TornRemainingMs == 0, "a fresh state keeps its zeroes");

        var masked = new HuntSave { Pressure = 10, BountyCents = 0, MaskedCents = 8000, QuietRemainingMs = 1, TornRemainingMs = 0 };
        check(HuntFile.TryRead(HuntFile.Write(masked), out var backMasked) && backMasked.MaskedCents == 8000,
              "masked heat is saved");
        check(HuntFile.TryRead("hunts v1\npressure=10\nbounty=0\nquiet=0\ntorn=0\nfirst=0\n", out var legacy)
              && legacy.MaskedCents == 0, "a file from before masks still reads");

        string good = HuntFile.Write(save);
        check(!HuntFile.TryRead(good.Substring(0, good.Length / 2), out _), "a half-written file is refused");
        check(!HuntFile.TryRead("hunts v9\npressure=1\nbounty=1\nquiet=1\ntorn=0\nfirst=0\n", out _), "another version is refused");
        check(!HuntFile.TryRead("hunts v1\nbounty=1\nquiet=1\n", out _), "a file without the pressure is refused");
        check(!HuntFile.TryRead(null, out _), "no file is refused, not a crash");
    }
}
