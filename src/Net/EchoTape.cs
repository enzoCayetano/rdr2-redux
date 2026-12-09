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
            public int Ms;          // since the recording started
            public byte[] Packet;
        }

        public readonly List<Frame> Frames = new List<Frame>();

        public int EndMs { get { return Frames.Count == 0 ? 0 : Frames[Frames.Count - 1].Ms; } }

        public void Clear() { Frames.Clear(); }

        public void Add(int ms, byte[] packet) { Frames.Add(new Frame { Ms = ms, Packet = packet }); }

        public void Save(string path)
        {
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(Frames.Count);
                foreach (var f in Frames)
                {
                    w.Write(f.Ms);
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
                        int ms = r.ReadInt32();
                        int len = r.ReadInt32();
                        if (len <= 0 || len > 4096) break;
                        var packet = r.ReadBytes(len);
                        if (packet.Length != len) break;
                        tape.Add(ms, packet);
                    }
                }
            }
            catch (System.Exception) { tape.Clear(); }   // a half-written file from a crash: no replay
            return tape;
        }
    }
}
