// A recorded walk for the echo: one recording, many replays, one file format.
using System.IO;
using RDR2Coop.Net;

static class EchoTapeTests
{
    public static void Run(System.Action<bool, string> check)
    {
        var path = Path.Combine(Path.GetTempPath(), "rdr2coop-echotape-test.bin");
        try
        {
            var tape = new EchoTape();
            tape.Add(0, new byte[] { 1, 2, 3 });
            tape.Add(50, new byte[] { 4, 5 });
            tape.Add(120, new byte[] { 6 });
            check(tape.EndMs == 170 && tape.Frames.Count == 3, "tape: gaps add up to the recording's length");
            tape.Save(path);

            var back = EchoTape.Load(path);
            check(back.Frames.Count == 3 && back.EndMs == 170, "tape: the recording comes back whole");
            check(back.Frames[1].DtMs == 50 && back.Frames[1].Packet.Length == 2 && back.Frames[1].Packet[1] == 5,
                "tape: a frame keeps its gap and bytes");
            check(back.Frames[0].DtMs == 0, "tape: the first frame has no gap before it");

            var stall = new EchoTape();
            stall.Add(-5, new byte[1]);
            stall.Add(60000, new byte[1]);
            check(stall.EndMs == 1000, "tape: a stall in the recording is clamped, not replayed as a minute");

            File.WriteAllBytes(path, new byte[] { 0xFF, 0xFF, 0xFF, 0x7F });   // a count nothing could satisfy
            var bad = EchoTape.Load(path);
            check(bad.Frames.Count == 0, "tape: a nonsense count replays nothing");

            File.WriteAllBytes(path, new byte[] { 1, 0, 0, 0, 10, 0, 0, 0, 50, 0, 0, 0, 1, 2 });   // frame says 50 bytes, has 2
            var cut = EchoTape.Load(path);
            check(cut.Frames.Count == 0, "tape: a truncated frame is refused, not half replayed");

            check(EchoTape.Load(Path.Combine(Path.GetTempPath(), "rdr2coop-no-such-tape.bin")).Frames.Count == 0,
                "tape: a missing file is an empty tape");
        }
        finally { try { File.Delete(path); } catch { } }
    }
}
