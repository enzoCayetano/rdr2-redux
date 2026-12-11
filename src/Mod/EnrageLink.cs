// enRage (with its unofficial co-op patch) in the host's game talks to the
// other players through us: its news and grudge notices are queued in the
// script domain and sent to the right player, and a guest's F11 asks the
// host's enRage which nemeses hold a grudge against them.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using RDR2.UI;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class EnrageLink
    {
        const string QueueKey = "rdr2coop.noticeQueue", ListKey = "rdr2coop.nemesesFor";
        const int PanelMs = 12000;

        readonly ConcurrentQueue<string[]> _queue;
        readonly FarEncounter _far = new FarEncounter();
        string[] _panel;
        long _panelUntil;
        Dictionary<ushort, string> _names = new Dictionary<ushort, string>();
        byte _namesFrom;

        public EnrageLink()
        {
            _queue = AppDomain.CurrentDomain.GetData(QueueKey) as ConcurrentQueue<string[]> ?? new ConcurrentQueue<string[]>();
            AppDomain.CurrentDomain.SetData(QueueKey, _queue);
        }

        // enRage runs in this game (its own F11 menu is then the one to use).
        // Set by enRage itself (its copy check) when it runs in this loader.
        public static bool EnrageHere => !StoppedForGuest && AppDomain.CurrentDomain.GetData("enRAGE.active") != null;

        /// <summary>enRage is installed here but stopped while we're a guest (EnrageGuest): F11 asks the host's.</summary>
        public static bool StoppedForGuest { get; set; }

        // Name tags over the copies of the area owner's named NPCs.
        public void DrawNames(byte owner, Func<ushort, int> handleOf)
        {
            if (!NameTags.HudShown) return;   // the same hold that shows the game's HUD reveals names
            if (owner != _namesFrom || _names.Count == 0) return;
            var me = RDR2.Game.Player.Character.Position;
            foreach (var kv in _names)
            {
                int h = handleOf(kv.Key);
                if (h == 0) continue;
                var at = Peds.Position(h);
                if (at.DistanceTo(me) > 30f || !RDR2.Native.ENTITY.IS_ENTITY_ON_SCREEN(h)) continue;
                DrawTag(kv.Value, at + new RDR2.Math.Vector3(0f, 0f, 1.1f));
            }
        }

        static unsafe void DrawTag(string text, RDR2.Math.Vector3 at)
        {
            float x = 0f, y = 0f;
            if (!RDR2.Native.GRAPHICS.GET_SCREEN_COORD_FROM_WORLD_COORD(at, &x, &y)) return;
            Ui.Text(text, x - text.Length * 0.0028f, y, 0.32f, Color.FromArgb((int)(235 * NameTags.RevealAlpha), 240, 225, 200));   // roughly centred over them
        }

        public void Tick(ServerLink link, bool downed, long now)
        {
            while (_queue.TryDequeue(out var n))
            {
                if (n == null || n.Length < 2) continue;
                var kind = n.Length > 2 && n[2] == "encounter" ? NoticeKind.Encounter : NoticeKind.Text;
                if (n[0] == "*") { link.SendNotice(Protocol.Broadcast, kind, n[1]); continue; }
                var to = link.Roster.FirstOrDefault(e => e.Name == n[0]);
                if (to.Id != 0) link.SendNotice(to.Id, kind, n[1]);
            }
            _far.Tick(link, downed, now);
            if (_panel != null && now < _panelUntil) Draw(_panel);
        }

        public void OnNotice(byte from, NoticeMsg m, ServerLink link, long now)
        {
            switch (m.Kind)
            {
                case NoticeKind.Text:
                    if (!TableGames.Hold(m.Text)) Feed.Say(m.Text);
                    CoopScript.Log("enRage: " + m.Text);
                    break;
                case NoticeKind.NemesesRequest:   // we host: ask our enRage
                    var list = AppDomain.CurrentDomain.GetData(ListKey) as Func<string, string[]>;
                    string[] lines = list == null ? new[] { "enRage (with the co-op patch) isn't running in the host's game." }
                                                  : list(link.NameOf(from));
                    if (lines.Length == 0) lines = new[] { "No nemesis holds a grudge against you yet." };
                    link.SendNotice(from, NoticeKind.Nemeses, string.Join("\n", lines));
                    break;
                case NoticeKind.Encounter when from == link.HostId:   // a nemesis comes for us out here
                    _far.OnPlan(from, m.Text, link, now);
                    break;
                case NoticeKind.EncounterResult:                      // we host: tell our enRage
                    (AppDomain.CurrentDomain.GetData("rdr2coop.encounterResult") as Action<string, string>)?.Invoke(link.NameOf(from), m.Text);
                    break;
                case NoticeKind.Names:
                    _namesFrom = from;
                    _names = (m.Text ?? "").Split('\n').Where(l => l.Contains("="))
                        .Select(l => (ok: ushort.TryParse(l.Substring(0, l.IndexOf('=')), out ushort id), id, name: l.Substring(l.IndexOf('=') + 1)))
                        .Where(t => t.ok).GroupBy(t => t.id).ToDictionary(g => g.Key, g => g.First().name);
                    break;
                case NoticeKind.Nemeses when from == link.HostId:
                    _panel = new[] { "Your nemeses (in " + link.NameOf(from) + "'s enRage world)" }.Concat(m.Text.Split('\n')).ToArray();
                    _panelUntil = now + PanelMs;
                    break;
            }
        }

        public void Clear() => _far.Clear();

        // Guest's key: ask the host's enRage. False when enRage runs here.
        public bool RequestList(ServerLink link)
        {
            if (EnrageHere || link.IAmHost) return false;
            link.SendNotice(link.HostId, NoticeKind.NemesesRequest, "");
            return true;
        }

        static void Draw(string[] lines) =>
            Ui.Panel(lines.Select((l, i) => (l, i == 0 ? Color.FromArgb(255, 200, 40, 40) : Color.White)).ToList(), 560f);
    }

    // enRage off while we're a guest (the author, 31 Oct: "off whenever a guest"). A guest's enRage runs its own world and
    // starts its own fights next to them; shown the host's world, those people are hidden and attacked unseen (the author's
    // O'Driscolls and Lemoyne Raiders, enRage's log, 31 Oct). The loader stops just enRage (on its way out it saves and
    // despawns its people) and starts it again, co-op patch and all, once we've been no guest for a while.
    static class EnrageGuest
    {
        const string Nemesis = "NemesisMod.dll";

        static readonly EnrageGuestRule _rule = new EnrageGuestRule();
        static string _file;             // enRage's file while we have it stopped
        static bool _unavailable;        // the loader can't do it here: said once, then left alone this session

        public static void Tick(bool guest, long now)
        {
            if (_unavailable) return;
            try
            {
                // The rule reads enrageRunning only as a guest that isn't stopped yet, so don't scan the loader's scripts otherwise.
                string running = null;
                bool found = guest && !_rule.Stopped && TryFindEnrage(out running);
                switch (_rule.Tick(guest, found, now))
                {
                    case EnrageGuestStep.Stop:
                        Abort(running);   // before the flags: a throw leaves us not claiming enRage is stopped
                        _file = running;
                        EnrageLink.StoppedForGuest = true;
                        CoopScript.Log("enRage: stopped while we're a guest (its own fights would start next to us, hidden in the host's world); back when we host or leave");
                        CoopScript.Say("Co-op: enRage is off while you're a guest (it runs on the host). It comes back when you host or leave.");
                        break;
                    case EnrageGuestStep.Start:
                        string file = _file;
                        Start(file);   // before the flags: a throw leaves us not claiming enRage is back
                        _file = null;
                        EnrageLink.StoppedForGuest = false;
                        CoopScript.Log("enRage: started again (no longer a guest)");
                        break;
                }
            }
            catch (Exception e)
            {
                var x = (e as TargetInvocationException)?.InnerException ?? e;   // reflection wraps the loader's own throw
                Unavailable(x.GetType().Name + ": " + x.Message);   // never let a loader throw escape our tick
            }
        }

        static void Unavailable(string why)
        {
            if (_unavailable) return;
            _unavailable = true;
            CoopScript.Log("enRage: the guest stop isn't available with this ScriptHookRDR2DotNet (" + why + ")");
        }

#if !NET48
        static bool TryFindEnrage(out string file)
        {
            file = null;
            var domain = RDR2DN.ScriptDomain.CurrentDomain;
            if (domain == null || domain.RunningScripts == null) return false;
            var s = domain.RunningScripts.FirstOrDefault(x => x.IsRunning && x.FileName != null
                && System.IO.Path.GetFileName(x.FileName).Equals(Nemesis, StringComparison.OrdinalIgnoreCase));
            if (s == null) return false;
            file = s.FileName;
            return true;
        }

        static void Abort(string file) => RDR2DN.ScriptDomain.CurrentDomain.AbortScripts(file);
        static void Start(string file) => RDR2DN.ScriptDomain.CurrentDomain.StartScripts(file);
#else
        // This build doesn't reference the loader's core (ScriptHookRDRDotNet.asi, RDR2DN.ScriptDomain): reach it by reflection.
        static bool _resolved;
        static PropertyInfo _currentDomain, _runningScripts, _fileName, _isRunning;
        static MethodInfo _abort, _start;

        static bool TryFindEnrage(out string file)
        {
            file = null;
            if (!Resolve()) return false;
            try
            {
                object domain = _currentDomain.GetValue(null, null);
                if (domain == null) return false;
                foreach (object script in (System.Collections.IEnumerable)_runningScripts.GetValue(domain, null))
                {
                    if (script == null || !(bool)_isRunning.GetValue(script, null)) continue;
                    var f = _fileName.GetValue(script, null) as string;
                    if (f == null || !System.IO.Path.GetFileName(f).Equals(Nemesis, StringComparison.OrdinalIgnoreCase)) continue;
                    file = f;
                    return true;
                }
                return false;
            }
            catch (Exception e)
            {
                var x = (e as TargetInvocationException)?.InnerException ?? e;
                Unavailable(x.GetType().Name + ": " + x.Message);
                return false;
            }
        }

        static void Abort(string file) => _abort.Invoke(_currentDomain.GetValue(null, null), new object[] { file });
        static void Start(string file) => _start.Invoke(_currentDomain.GetValue(null, null), new object[] { file });

        static bool Resolve()
        {
            if (_resolved) return !_unavailable;
            _resolved = true;
            var t = Type.GetType("RDR2DN.ScriptDomain, ScriptHookRDRDotNet");
            if (t == null)
                t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("RDR2DN.ScriptDomain", false))
                    .FirstOrDefault(x => x != null);
            if (t == null) { Unavailable("no RDR2DN.ScriptDomain"); return false; }
            const BindingFlags Any = BindingFlags.Public | BindingFlags.Instance;
            _currentDomain = t.GetProperty("CurrentDomain", BindingFlags.Public | BindingFlags.Static);
            _runningScripts = t.GetProperty("RunningScripts", Any);
            _abort = t.GetMethod("AbortScripts", new[] { typeof(string) });
            _start = t.GetMethod("StartScripts", new[] { typeof(string) });
            // Script[] (or a list of them): its FileName and IsRunning.
            var script = _runningScripts?.PropertyType.GetElementType()
                ?? (_runningScripts == null ? null : _runningScripts.PropertyType.GetGenericArguments().FirstOrDefault());
            _fileName = script?.GetProperty("FileName", Any);
            _isRunning = script?.GetProperty("IsRunning", Any);
            string missing = _currentDomain == null ? "no CurrentDomain"
                : _runningScripts == null ? "no RunningScripts"
                : _abort == null ? "no AbortScripts"
                : _start == null ? "no StartScripts"
                : _fileName == null ? "no Script.FileName"
                : _isRunning == null ? "no Script.IsRunning"
                : null;
            if (missing != null) { Unavailable(missing); return false; }
            return true;
        }
#endif
    }
}
