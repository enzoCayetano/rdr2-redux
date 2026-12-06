using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RDR2Coop.Net
{
    public enum HuntState : byte { Requested = 0, Arrived = 1, Ended = 2, Lapsed = 3 }

    public struct HuntRequestMsg
    {
        public int HuntId;
        public int Riders;
        public byte[] Targets;
        public byte? Tip;       // the betrayer, for a tip-off hunt
        public long PayCents;   // what that betrayal pays, on arrival
    }

    public struct BoardMsg
    {
        public long BountyCents;
        public uint Outfit, HorseModel, HorseCoat, LookSig;
        public bool Masked;
    }

    // NoticeKind.Hunt text lines, one version prefix like PosseJob's "J1". Fields after the ones a
    // version knows are ignored, so a newer partner can add fields without breaking an older one;
    // a malformed line of a known kind is refused whole rather than half-read.
    public static class HuntMessage
    {
        const string Prefix = "H1";

        public static string Request(HuntRequestMsg m)
        {
            var b = new StringBuilder();
            b.Append(Prefix).Append(" R ").Append(m.HuntId.ToString(CultureInfo.InvariantCulture))
                .Append(' ').Append(m.Riders.ToString(CultureInfo.InvariantCulture))
                .Append(' ').Append(Targets(m.Targets));
            if (m.Tip.HasValue) b.Append(" tip=").Append(m.Tip.Value.ToString(CultureInfo.InvariantCulture));
            if (m.PayCents > 0) b.Append(" pay=").Append(m.PayCents.ToString(CultureInfo.InvariantCulture));
            return b.ToString();
        }

        public static bool TryRequest(string s, out HuntRequestMsg m)
        {
            m = new HuntRequestMsg();
            string[] f = Fields(s, "R", 5);
            if (f == null) return false;
            if (!Int(f[2], out m.HuntId) || !Int(f[3], out m.Riders) || m.HuntId <= 0 || m.Riders <= 0) return false;
            var ids = new List<byte>();
            foreach (string part in f[4].Split(','))
            {
                if (!byte.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte id)) return false;
                ids.Add(id);
            }
            if (ids.Count == 0) return false;
            m.Targets = ids.ToArray();
            for (int i = 5; i < f.Length; i++)
            {
                if (f[i].StartsWith("tip=", StringComparison.Ordinal))
                {
                    if (!byte.TryParse(f[i].Substring(4), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte tip)) return false;
                    m.Tip = tip;
                }
                else if (f[i].StartsWith("pay=", StringComparison.Ordinal))
                {
                    if (!long.TryParse(f[i].Substring(4), NumberStyles.Integer, CultureInfo.InvariantCulture, out m.PayCents) || m.PayCents < 0)
                        return false;
                }
            }
            return true;
        }

        public static string State(int huntId, HuntState state, string with = null)
        {
            var b = new StringBuilder();
            b.Append(Prefix).Append(" S ").Append(huntId.ToString(CultureInfo.InvariantCulture))
                .Append(' ').Append(StateWord(state));
            if (!string.IsNullOrEmpty(with)) b.Append(" with=").Append(with);
            return b.ToString();
        }

        public static bool TryState(string s, out int huntId, out HuntState state, out string with)
        {
            huntId = 0;
            state = HuntState.Requested;
            with = null;
            string[] f = Fields(s, "S", 4);
            if (f == null || !Int(f[2], out huntId)) return false;
            switch (f[3])
            {
                case "requested": state = HuntState.Requested; break;
                case "arrived": state = HuntState.Arrived; break;
                case "ended": state = HuntState.Ended; break;
                case "lapsed": state = HuntState.Lapsed; break;
                default: return false;
            }
            for (int i = 4; i < f.Length; i++)
                if (f[i].StartsWith("with=", StringComparison.Ordinal)) with = f[i].Substring(5);
            return true;
        }

        public static string Kill(int huntId, byte killer) =>
            Prefix + " K " + huntId.ToString(CultureInfo.InvariantCulture) + " " + killer.ToString(CultureInfo.InvariantCulture);

        public static bool TryKill(string s, out int huntId, out byte killer)
        {
            huntId = 0; killer = 0;
            string[] f = Fields(s, "K", 4);
            return f != null && Int(f[2], out huntId) && byte.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out killer);
        }

        public static string Board(long bountyCents, uint outfit, uint horseModel, uint horseCoat, bool masked, uint lookSig)
        {
            var b = new StringBuilder();
            b.Append(Prefix).Append(" B ")
                .Append(bountyCents.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(outfit.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(horseModel.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(horseCoat.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(masked ? '1' : '0').Append(' ')
                .Append(lookSig.ToString(CultureInfo.InvariantCulture));
            return b.ToString();
        }

        public static bool TryBoard(string s, out BoardMsg m)
        {
            m = new BoardMsg();
            string[] f = Fields(s, "B", 8);
            if (f == null || (f[6] != "1" && f[6] != "0")) return false;
            if (!long.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out m.BountyCents) || m.BountyCents < 0) return false;
            if (!uint.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out m.Outfit)) return false;
            if (!uint.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out m.HorseModel)) return false;
            if (!uint.TryParse(f[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out m.HorseCoat)) return false;
            if (!uint.TryParse(f[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out m.LookSig)) return false;
            m.Masked = f[6] == "1";
            return true;
        }

        public static string Tip(int huntId, byte target, long payCents) =>
            Prefix + " T " + huntId.ToString(CultureInfo.InvariantCulture) + " " + target.ToString(CultureInfo.InvariantCulture)
            + " " + payCents.ToString(CultureInfo.InvariantCulture);

        public static bool TryTip(string s, out int huntId, out byte target, out long payCents)
        {
            huntId = 0; target = 0; payCents = 0;
            string[] f = Fields(s, "T", 5);
            return f != null && Int(f[2], out huntId)
                && byte.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out target)
                && long.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out payCents) && payCents >= 0;
        }

        static string Targets(byte[] targets) =>
            targets == null ? "" : string.Join(",", Array.ConvertAll(targets, t => t.ToString(CultureInfo.InvariantCulture)));

        // The field list when the line is ours and has at least `min` fields; null otherwise.
        static string[] Fields(string s, string tag, int min)
        {
            if (string.IsNullOrEmpty(s)) return null;
            string[] f = s.Split(' ');
            return f.Length >= min && f[0] == Prefix && f[1] == tag ? f : null;
        }

        static bool Int(string s, out int v) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

        static string StateWord(HuntState state) =>
            state == HuntState.Arrived ? "arrived" : state == HuntState.Ended ? "ended" : state == HuntState.Lapsed ? "lapsed" : "requested";
    }
}
