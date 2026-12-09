// A recorded walk for the echo (testing only, plan step 3.3): the State packets our own playback sent, kept
// so the same walk can be replayed into the copy as often as a fix needs. One recording, many measurements:
// judging each steering change against a different walk is how several walks produced one conclusion.
//
// Pure format, so the tests run without the game; Echo writes and reads the file.
using System.Collections.Generic;
using System.IO;

namespace RDR2Coop.Net
{
    public sealed class EchoTape
    {
        public struct Frame
        {
            public int DtMs;        // since the frame before it; a replay waits this long, then sends it
            public byte[] Packet;
        }

        public readonly List<Frame> Frames = new List<Frame>();
        int _totalMs;

        /// <summary>How long the recording runs: the sum of its frame gaps.</summary>
        public int EndMs { get { return _totalMs; } }

        public void Clear() { Frames.Clear(); _totalMs = 0; }

        public void Add(int dtMs, byte[] packet)
        {
            if (dtMs < 0) dtMs = 0;
            if (dtMs > 1000) dtMs = 1000;   // a stall in the recording is not part of the walk
            _totalMs += dtMs;
            Frames.Add(new Frame { DtMs = dtMs, Packet = packet });
        }

        public void Save(string path)
        {
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(Frames.Count);
                foreach (var f in Frames)
                {
                    w.Write(f.DtMs);
                    w.Write(f.Packet.Length);
                    w.Write(f.Packet);
                }
            }
        }

        /// <summary>An empty tape for a missing, truncated or hand-edited file: a replay that does nothing, never a hang.</summary>
        public static EchoTape Load(string path)
        {
            var tape = new EchoTape();
            if (!File.Exists(path)) return tape;
            try
            {
                using (var r = new BinaryReader(File.OpenRead(path)))
                {
                    int n = r.ReadInt32();
                    if (n < 0 || n > 200000) return tape;
                    for (int i = 0; i < n; i++)
                    {
                        int dt = r.ReadInt32();
                        int len = r.ReadInt32();
                        if (len <= 0 || len > 4096) break;
                        var packet = r.ReadBytes(len);
                        if (packet.Length != len) break;
                        tape.Add(dt, packet);
                    }
                }
            }
            catch (System.Exception) { tape.Clear(); }   // a half-written file from a crash: no replay
            return tape;
        }
    }
}
