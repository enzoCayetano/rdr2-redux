// The bodyguards as enRage sees them (the patch side, 0.7.0, is built in the private enRage workspace): the crew
// publishes its spawned men through the script domain, the same channel EnrageLink.cs uses for partners. enRage
// then gives each man his name card and backstory, counts his kills as the player's, and remembers his death.
// With an older patch (or no enRage) the men are shared as copies instead, which 0.6.0 already leaves alone.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class EnrageCompanions
    {
        const string VersionKey = "rdr2coop.patch";
        const string HandlesKey = "rdr2coop.companions";
        const string IdsKey = "rdr2coop.companionIds";
        const string NamesKey = "rdr2coop.companionNames";
        const string TitlesKey = "rdr2coop.companionTitles";
        const string DownedKey = "rdr2coop.companionDowned";
        const string CampKey = "rdr2coop.enrageCompanions";
        const string BioKey = "rdr2coop.companionBio";
        const string DiedKey = "rdr2coop.companionDied";
        const string EventsKey = "rdr2coop.companionEvents";
        const string NamesAlwaysKey = "rdr2coop.namesAlways";

        static bool _namesAlwaysPublished;

        static int[] _handles = new int[0], _publishedHandles = new int[0];
        static string[] _ids = new string[0], _names = new string[0], _titles = new string[0];
        static string[] _publishedIds = new string[0], _publishedNames = new string[0], _publishedTitles = new string[0];
        static bool[] _downed = new bool[0], _publishedDowned = new bool[0];
        static long _lastPublish;

        /// <summary>enRage runs here with patch 0.7.0 or newer: it knows bodyguards, so our own tag steps aside.</summary>
        public static bool PatchHere
        {
            get
            {
                if (!EnrageLink.EnrageHere) return false;
                string v = AppDomain.CurrentDomain.GetData(VersionKey) as string;
                return Version.TryParse(v, out var version) && version >= new Version(0, 7, 0);
            }
        }

        /// <summary>enRage runs here with patch 0.7.8 or newer: a death it saw gets a skull card instead of a line.</summary>
        public static bool SkullCards
        {
            get
            {
                if (!EnrageLink.EnrageHere) return false;
                string v = AppDomain.CurrentDomain.GetData(VersionKey) as string;
                return Version.TryParse(v, out var version) && version >= new Version(0, 7, 8);
            }
        }

        public static IEnumerable<int> AsCopies() => PatchHere ? Enumerable.Empty<int>() : _handles.Where(h => h != 0);

        /// <summary>The men as raw copy handles, no LINQ: the every-tick enRage share check (ShareWithEnrage).</summary>
        public static void AddHandlesTo(List<int> into)
        {
            if (PatchHere) return;
            foreach (int h in _handles)
                if (h != 0) into.Add(h);
        }

        public static int CampCompanions()
        {
            try { return AppDomain.CurrentDomain.GetData(CampKey) is Func<int> f ? Math.Max(0, f()) : 0; }
            catch (Exception e) { LogOnce("companions count", e); return 0; }
        }

        public static string Bio(string id, string name)
        {
            try { return AppDomain.CurrentDomain.GetData(BioKey) is Func<string, string, string> f ? f(id, name) : null; }
            catch (Exception e) { LogOnce("a backstory", e); return null; }
        }

        /// <summary>The killer's name as enRage knows it, or null; called once by the crew when a man dies.</summary>
        public static string Died(string id, int killer)
        {
            try { return AppDomain.CurrentDomain.GetData(DiedKey) is Func<string, int, string> f ? f(id, killer) : null; }
            catch (Exception e) { LogOnce("a death", e); return null; }
        }

        /// <summary>enRage's news about a man: {id, kind, detail}, kind being "nemesis" or "ambush".</summary>
        public static IEnumerable<(string id, string kind, string detail)> DrainEvents()
        {
            if (!(AppDomain.CurrentDomain.GetData(EventsKey) is ConcurrentQueue<string[]> queue)) yield break;
            while (queue.TryDequeue(out var e))
                if (e != null && e.Length >= 2) yield return (e[0], e[1], e.Length > 2 ? e[2] : null);
        }

        /// <summary>Shares the spawned men; new arrays only when they change, like ShareWithEnrage.</summary>
        public static void Publish(IReadOnlyList<(int handle, string id, string name, string title, bool downed)> men, long now)
        {
            _handles = men.Select(m => m.handle).ToArray();
            bool always = Visuals.NamesAlways;
            if (always != _namesAlwaysPublished)
            {
                _namesAlwaysPublished = always;
                AppDomain.CurrentDomain.SetData(NamesAlwaysKey, always);
            }
            if (now - _lastPublish < 250) return;
            _lastPublish = now;
            _ids = men.Select(m => m.id).ToArray();
            _names = men.Select(m => m.name).ToArray();
            _titles = men.Select(m => m.title).ToArray();
            _downed = men.Select(m => m.downed).ToArray();
            if (!_ids.SequenceEqual(_publishedIds)) { _publishedIds = _ids; AppDomain.CurrentDomain.SetData(IdsKey, _ids); }
            if (!_names.SequenceEqual(_publishedNames)) { _publishedNames = _names; AppDomain.CurrentDomain.SetData(NamesKey, _names); }
            if (!_titles.SequenceEqual(_publishedTitles)) { _publishedTitles = _titles; AppDomain.CurrentDomain.SetData(TitlesKey, _titles); }
            if (!_downed.SequenceEqual(_publishedDowned)) { _publishedDowned = _downed; AppDomain.CurrentDomain.SetData(DownedKey, _downed); }
            if (!_handles.SequenceEqual(_publishedHandles)) { _publishedHandles = _handles; AppDomain.CurrentDomain.SetData(HandlesKey, _handles); }
        }

        static readonly HashSet<string> _logged = new HashSet<string>();

        static void LogOnce(string what, Exception e)
        {
            if (_logged.Add(what)) CoopScript.Log($"enRage: {what} failed: {e.Message}");
        }
    }
}
