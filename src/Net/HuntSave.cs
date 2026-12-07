using System;
using System.Globalization;
using System.Text;

namespace RDR2Coop.Net
{
    // What a player's bounty hunts remember between sessions. Pure: the game side reads and writes
    // the file (src/Mod/HuntsSave.cs), the way the bodyguard crew splits its record.
    public sealed class HuntSave
    {
        public int Version;
        public double Pressure;
        public long BountyCents;
        public long MaskedCents;       // heat with no name on it, from crimes done in a mask
        public long QuietRemainingMs;
        public long TornRemainingMs;   // how much of the torn-poster day is left
        public bool FirstHuntDone;
    }

    public static class HuntFile
    {
        public const int CurrentVersion = 1;

        public static string Write(HuntSave s)
        {
            var b = new StringBuilder();
            b.Append("hunts v").Append(CurrentVersion.ToString(CultureInfo.InvariantCulture)).Append('\n');
            b.Append("pressure=").Append(s.Pressure.ToString("0.###", CultureInfo.InvariantCulture)).Append('\n');
            b.Append("bounty=").Append(s.BountyCents.ToString(CultureInfo.InvariantCulture)).Append('\n');
            b.Append("masked=").Append(s.MaskedCents.ToString(CultureInfo.InvariantCulture)).Append('\n');
            b.Append("quiet=").Append(s.QuietRemainingMs.ToString(CultureInfo.InvariantCulture)).Append('\n');
            b.Append("torn=").Append(s.TornRemainingMs.ToString(CultureInfo.InvariantCulture)).Append('\n');
            b.Append("first=").Append(s.FirstHuntDone ? '1' : '0').Append('\n');
            return b.ToString();
        }

        // A file from another version, or a half-written one, is refused whole: a pressure read as
        // zero would quietly hand a wanted player a fresh start.
        public static bool TryRead(string text, out HuntSave s)
        {
            s = new HuntSave { Version = CurrentVersion };
            if (string.IsNullOrEmpty(text)) return false;
            string[] lines = text.Replace("\r", "").Split('\n');
            if (lines.Length < 6 || lines[0] != "hunts v" + CurrentVersion.ToString(CultureInfo.InvariantCulture)) return false;
            bool sawPressure = false, sawBounty = false, sawQuiet = false;
            for (int i = 1; i < lines.Length; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq <= 0) continue;
                string key = lines[i].Substring(0, eq), value = lines[i].Substring(eq + 1);
                switch (key)
                {
                    case "pressure":
                        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out s.Pressure)) return false;
                        sawPressure = true;
                        break;
                    case "bounty":
                        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.BountyCents)) return false;
                        sawBounty = true;
                        break;
                    case "masked":
                        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.MaskedCents)) return false;
                        break;
                    case "quiet":
                        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.QuietRemainingMs)) return false;
                        sawQuiet = true;
                        break;
                    case "torn":
                        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.TornRemainingMs)) return false;
                        break;
                    case "first":
                        s.FirstHuntDone = value == "1";
                        break;
                }
            }
            s.Version = CurrentVersion;
            return sawPressure && sawBounty && sawQuiet;
        }
    }
}
