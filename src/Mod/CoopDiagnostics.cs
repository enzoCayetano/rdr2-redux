using System;
using System.Collections.Generic;
using System.Linq;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        readonly CoopWatchdog _watchdog = new CoopWatchdog();
        bool _watchdogEnabled;
        long _nextWatchdogMs;
        int _watchMirrors, _watchHidden, _watchSamples, _watchExpected;
        readonly DesyncScore _desync = new DesyncScore();
        long _nextDesyncMs;
        int _desyncHits;

        /// <summary>How far apart the games are (next-steps plan S1/S5): the dev bridge and the F10 line read it.</summary>
        public DesyncScore Desync => _desync;

        // Twice a second, cheap: what the session's own drift, missing copies and unanswered hits add up to.
        void DesyncTick(long now)
        {
            if (now < _nextDesyncMs) return;
            _nextDesyncMs = now + 500;
            if (_link == null || _link.State != LinkState.Connected) { _desync.Clear(); _desyncHits = 0; return; }
            if (Echo.On && _echo.Ped != 0) _desync.AddStandInDrift(_echo.Drift, now);   // Echo.Measure's drift, every frame there
            float worst = -1f;
            foreach (var copy in _mirror.CopiesNow())
            {
                if (!Peds.Exists(copy.ped)) continue;
                float d = Peds.Position(copy.ped).DistanceTo(ToGame(copy.state.Position));
                if (d > worst) worst = d;
            }
            if (worst >= 0f) _desync.AddCopyDrift(worst, now);
            _desync.SetNpcs(_mirror.AdvertisedCount + _bubbleMirrors.Values.Sum(m => m.AdvertisedCount),
                            _mirror.Count + _bubbleMirrors.Values.Sum(m => m.Count), now);
            for (int i = _desyncHits; i < _mirror.UnconfirmedHits; i++) _desync.AddUnconfirmedHit(now);
            _desyncHits = _mirror.UnconfirmedHits;
        }

        void SampleWatchdog(long now)
        {
            _nextWatchdogMs = now + 500;
            bool connected = _link.State == LinkState.Connected;
            bool hostScene = connected && _remotes.TryGetValue(_link.HostId, out var host) && host.HasLast && now - host.HeardMs < 4000
                             && (host.Last.Flags & StateFlags.InCutscene) != 0;
            bool inScene = MissionProbe.InMissionScene || _cutscenes.HasGuestScene || hostScene;
            bool black = CAM.IS_SCREEN_FADED_OUT() && !inScene && !HostWorld.Swapping && !DLC.GET_IS_LOADING_SCREEN_ACTIVE()
                         && !CAM.IS_DEATH_FAIL_CAMERA_RUNNING() && !HUD.IS_PAUSE_MENU_ACTIVE();
            var drift = new Dictionary<byte, float>();
            foreach (var entry in _remotes)
            {
                var remote = entry.Value;
                if (!remote.HasLast || now - remote.HeardMs > 1500 || remote.CutsceneHid || inScene ||
                    remote.Puppet == null || !remote.Puppet.Exists || MissionCompanion.Playing.Contains(entry.Key) ||
                    (remote.Last.Flags & (StateFlags.Dead | StateFlags.InCutscene | StateFlags.ScreenFaded)) != 0) continue;
                drift[entry.Key] = remote.Puppet.Position.DistanceTo(ToGame(remote.Last.Position));
            }
            _watchMirrors = _mirror.Count + _bubbleMirrors.Values.Sum(m => m.Count);
            _watchHidden = _mirror.HiddenCount + _bubbleMirrors.Values.Sum(m => m.HiddenCount) + _doubles.Hidden.Count();
            int expected = _mirror.AdvertisedCount + _bubbleMirrors.Values.Sum(m => m.AdvertisedCount);
            _watchExpected = expected;
            _desync.SetNpcs(expected, _watchMirrors, now);   // the same advertised/shown pair as "partner NPCs missing"
            int previous = _watchdog.AlertCount;
            _watchdog.Sample(now, black, (!connected || _link.IAmHost) && _hostWorld.InHostStory, _watchMirrors, expected, _watchHidden, drift);
            _watchSamples++;
            if (previous != _watchdog.AlertCount) Log("watchdog: " + string.Join(", ", _watchdog.Active));
        }

        DevHttpReply DeveloperQuery(DevHttpRequest request)
        {
            if (request.Path == "/watchdog")
            {
                string alerts = string.Join(",", _watchdog.Active.Select(TestBridge.JsonStr));
                return new DevHttpReply(200, "{\"enabled\":" + (_watchdogEnabled ? "true" : "false") +
                    ",\"samples\":" + _watchSamples + ",\"alertCount\":" + _watchdog.AlertCount +
                    ",\"active\":[" + alerts + "],\"lastAlert\":" + TestBridge.JsonStr(_watchdog.LastAlert) +
                    ",\"mirrors\":" + _watchMirrors + ",\"hiddenPeds\":" + _watchHidden + "," + NpcCoverage.JsonFields(_watchExpected, _watchMirrors, _watchHidden) + "}");
            }
            if (request.Path == "/net")
            {
                var peers = _link.Roster.Select(r =>
                {
                    int ped = r.Id == _link.MyId ? PLAYER.PLAYER_PED_ID() :
                        _remotes.TryGetValue(r.Id, out var remote) && remote.Puppet != null && remote.Puppet.Exists ? remote.Puppet.Handle : 0;
                    return "{\"id\":" + r.Id + ",\"role\":" + TestBridge.JsonStr(r.Role.ToString()) +
                           ",\"name\":" + TestBridge.JsonStr(r.Name) + ",\"ped\":" + ped + "}";
                });
                return new DevHttpReply(200, "{\"protocol\":" + Protocol.Version + ",\"connection\":" + TestBridge.JsonStr(_link.State.ToString()) +
                    ",\"playerId\":" + _link.MyId + ",\"hostId\":" + _link.HostId + ",\"roster\":[" + string.Join(",", peers) + "]}");
            }
            if (request.Path == "/act/support")
            {
                var args = DevActionArgs.Parse(request.Path, request.Arguments);
                bool ok = args.Action == "interact" ? HandleSupportInteraction() :
                    SupportInputAvailable() && _support.Offer((byte)args.Target, args.Action == "tonic" ? SupportItem.Tonic : SupportItem.Ammo);
                return ok ? new DevHttpReply(200, "{\"ok\":true}") : DevHttpReply.Error(409, "Support interaction unavailable");
            }
            return DevActions.Handle(request, handle => _owned?.IdOf(handle) ?? (ushort)0);
        }

        bool SupportInputAvailable() => _link != null && _link.State == LinkState.Connected && !_browser.IsOpen && !PickList.IsOpen;
        bool HandleSupportInteraction()
        {
            if (!SupportInputAvailable()) return false;
            var me = RDR2.Game.Player.Character;
            if (me == null || !me.Exists()) return false;
            if (_crew.TryReviveNear()) return true;   // a downed man of ours first: no partner needed
            _support.Interact(DownedNear());
            return true;
        }
    }
}
