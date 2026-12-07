using System;
using System.Collections.Generic;
using System.Globalization;

namespace RDR2Coop.Net
{
    // What one entry on a town's wanted board says. The game side (src/Mod/WantedBoards.cs) fills it
    // from the player's own bookings and from a partner's H1 B line (src/Net/HuntMessage.cs).
    public sealed class BoardEntry
    {
        public byte Id;
        public string Name;
        public long BountyCents;
        public uint Outfit, HorseModel, HorseCoat, LookSig;
        public bool Masked;
        public bool FromHearsay;   // the look shown is the partner's current one, not the one at the crime
    }

    static class HuntBoardRules
    {
        public static string Headline(BoardEntry e) =>
            "Wanted: " + (e.Masked ? "unknown masked rider" : e.Name) + " - " + Dollars(e.BountyCents);

        // Never empty: a poster with nothing on it reads like a mistake.
        public static List<string> Details(BoardEntry e)
        {
            var lines = new List<string>
            {
                e.Outfit != 0 ? "Outfit on file" : "No description of the outfit",
                e.HorseModel != 0 ? "Horse: described" : "No horse described",
            };
            if (e.Masked) lines.Add("No face on this poster");
            if (e.FromHearsay) lines.Add("Likeness from hearsay");
            return lines;
        }

        // The four parts of a poster as it is read: the title, who it names, the reward, and what was seen.
        public struct PosterText
        {
            public string Title, Name, Reward;
            public List<string> Details;
        }

        public static PosterText PosterLines(BoardEntry e) => new PosterText
        {
            Title = "WANTED",
            Name = e.Masked ? "unknown masked rider" : e.Name,
            Reward = Dollars(e.BountyCents),
            Details = Details(e),
        };

        public static List<string> Lines(IList<BoardEntry> entries)
        {
            var all = new List<string>();
            if (entries == null) return all;
            foreach (var e in entries)
            {
                all.Add(Headline(e));
                all.AddRange(Details(e));
            }
            return all;
        }

        static string Dollars(long cents) =>
            "$" + (cents / 100).ToString(CultureInfo.InvariantCulture) + "." + (cents % 100).ToString("00", CultureInfo.InvariantCulture);

        // A board line is live state: a partner who turns hunts off stops sending, and a stale line
        // would keep them in every hunt from then on (review).
        public const long LiveMs = 90000;

        public static bool Fresh(long now, long receivedMs) => now - receivedMs <= LiveMs;
    }
}
