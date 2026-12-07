// The bodyguard crew (src/Net/GuardRecord.cs and GuardRules.cs hold the record and its rules): the men a player
// hired, saved to scripts\RDR2Coop.bodyguards.json so the same man comes back every session. This file owns the
// file, the slots, the waiting while a partner is in the game, and the menu; Bodyguard.cs drives one spawned man.
// Guests get no crew: enRage runs only in the host's game, so a guest's man could have no life there.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RDR2.Native;
using RDR2Coop.Net;
using Keys = System.Windows.Forms.Keys;

namespace RDR2Coop.Mod
{
    sealed class BodyguardCrew
    {
        public Keys Key;   // [Keys] Bodyguard: opens the crew (empty = the co-op menu's row only)

        static readonly string FilePath = Path.Combine("scripts", "RDR2Coop.bodyguards.json");
        static readonly Random _rng = new Random();

        readonly List<Bodyguard> _men = new List<Bodyguard>();      // everyone alive or waiting
        readonly List<GuardRecord> _fallen = new List<GuardRecord>();
        int _slots = 1;
        bool _loaded, _readable = true;
        bool _wasLoading;   // the last tick saw the load screen: its end means a save was loaded
        long _aloneSince = -1, _lastSave, _saveRetryAt;
        bool _wasAlone = true;

        public int Living => _men.Count;
        public int Spawned => _men.Count(m => m.Spawned);

        public void Load()
        {
            if (_loaded) return;
            _loaded = true;
            string json = null;
            try { if (File.Exists(FilePath)) json = File.ReadAllText(FilePath); }
            catch (Exception e)
            {
                // A locked file (antivirus, a sharing violation) must not look like an empty crew that the next save
                // then writes over. Nothing is saved this session until the file can be read.
                _readable = false;
                CoopScript.Log("bodyguard: couldn't read the save; leaving it alone this session: " + e.Message);
                CoopScript.Say("Co-op: your bodyguard save is locked; the crew won't be loaded or saved this session.");
                return;
            }

            var result = CrewFile.Read(json, out var save);
            if (result == CrewReadResult.Corrupt || result == CrewReadResult.TooNew)
            {
                try { File.Copy(FilePath, FilePath + ".bad", true); File.Delete(FilePath); }
                catch (Exception e) { CoopScript.Log("bodyguard: couldn't set the bad save aside: " + e.Message); }
                CoopScript.Log($"bodyguard: save was {result.ToString().ToLowerInvariant()}, starting a fresh crew");
                CoopScript.Say("Co-op: your bodyguard save couldn't be read; the old one is kept beside it as .bad");
            }

            _slots = GuardRules.SlotsFor(save.SlotsUnlocked, save.Men);
            long now = NowGameMinutes();
            foreach (var r in save.Men)
            {
                r.LaidUpUntil = GuardRules.OnLoadUntil(r.State, r.LaidUpUntil, now);
                r.State = GuardRules.OnLoad(r.State);
                _men.Add(new Bodyguard(r));
            }
            // The fallen belong to one save, not to the install: the list starts empty and only holds men who died
            // since this save was loaded (asked for, 6 Dec).
            if (save.Fallen != null && save.Fallen.Count > 0)
            {
                CoopScript.Log($"bodyguard: empty fallen list at the start ({save.Fallen.Count} old names dropped)");
                Save(0);
            }
        }

        public static long NowGameMinutes()
        {
            try
            {
                if (CLOCK.GET_CLOCK_YEAR() <= 0) return 0;
                return GuardRules.GameMinutes(CLOCK.GET_CLOCK_YEAR(), CLOCK.GET_CLOCK_MONTH(), CLOCK.GET_CLOCK_DAY_OF_MONTH(),
                    CLOCK.GET_CLOCK_HOURS(), CLOCK.GET_CLOCK_MINUTES());
            }
            catch (ArgumentOutOfRangeException) { return 0; }   // a clock mid-load can hand back an impossible date
        }

        public string MenuLabel(bool alone, bool playerDown, bool guest)
        {
            if (!Sync.Bodyguard || guest) return null;
            if (!alone) return "Bodyguards: waiting until you ride alone";
            if (playerDown) return null;
            if (_men.Count == 0) return "Hire a bodyguard";
            return $"Bodyguards ({_men.Count}/{_slots})";
        }

        public void MenuAct(bool alone, bool playerDown, bool guest, long now)
        {
            if (!Sync.Bodyguard || guest || MenuLabel(alone, playerDown, guest) == null) return;
            if (!alone) { CoopScript.Say("Your men are waiting until you ride alone."); return; }
            if (_men.Count == 0) { Hire(now); return; }
            Open(alone);
        }

        public bool OnKey(Keys key, bool alone, bool playerDown, bool guest, long now)
        {
            if (Key == Keys.None || key != Key || !Sync.Bodyguard || guest) return false;
            ServerBrowser.OpenOnTab(MenuModel.Bodyguards);
            return true;
        }

        public void Tick(bool alone, bool gateOpen, bool playerDown, long now)
        {
            Load();
            // A save just loaded: the fallen of the save you left are forgotten. A load screen also comes with fast
            // travel, so a man who died just before travelling is forgotten too (the price of not knowing the save).
            bool loading = DLC.GET_IS_LOADING_SCREEN_ACTIVE();
            if (_wasLoading && !loading) ForgetFallen(now);
            _wasLoading = loading;
            if (!Sync.Bodyguard) { if (Spawned > 0) { DespawnAll(); Save(now); } return; }

            long minute = NowGameMinutes();
            if (minute > 0) foreach (var m in _men) m.Recover(minute);

            if (!alone) { _wasAlone = false; _aloneSince = -1; }
            else
            {
                // First tick of the session: no waiting, the saved men ride with you straight away.
                if (_aloneSince < 0) _aloneSince = now - (_wasAlone ? GuardRules.BackAfterAloneMs : 0);
                _wasAlone = true;
            }
            bool ready = alone && gateOpen && now - _aloneSince >= GuardRules.BackAfterAloneMs;
            bool bleedPaused = GuardRules.BleedPaused(!gateOpen, Cutscenes.Playing, TableGames.Busy, playerDown, alone);

            foreach (var m in _men.ToList())
            {
                if (m.WantsRelease) { CoopScript.Say($"{m.Name} rides off for good."); _men.Remove(m); m.Despawn(); Save(now); continue; }
                if (m.Record.State == GuardState.Downed)
                {
                    if (!m.Spawned) { m.LostWhenDowned(); Save(now); continue; }   // a cull or a load never kills him
                    if (m.Tick(gateOpen, bleedPaused, now) == GuardTick.Died) Fall(m, now);
                    continue;
                }
                if (m.Record.State == GuardState.LaidUp || m.Record.State == GuardState.OffDuty)
                {
                    if (m.Spawned && m.ShouldDespawn(now)) m.Despawn();   // a revived man walks off first
                    else if (m.Spawned && m.Record.State == GuardState.OffDuty) m.Despawn();
                    continue;
                }
                if (m.Record.State != GuardState.Active) { if (m.Spawned) m.Despawn(); continue; }

                if (!m.Spawned)
                {
                    if (!ready || Spawned >= SpawnCap()) continue;
                    if (!m.TrySpawn(gateOpen, _men.IndexOf(m), now)) continue;
                    if (!m.AskedPage)
                    {
                        m.AskedPage = true;
                        string bio = EnrageCompanions.Bio(m.Record.Id, m.Name);
                        if (!string.IsNullOrEmpty(bio)) { m.Record.Bio = bio; m.Dirty = true; }
                    }
                }
                if (!alone) { m.StepAside(now); continue; }
                var what = m.Tick(gateOpen, bleedPaused, now);
                if (what == GuardTick.Died) Fall(m, now);
            }

            if (Spawned > 0 && now - _lastSave >= GuardRules.SaveEveryMs) Save(now);
            else if (_men.Any(m => m.Dirty)) Save(now);
            Track(now, minute);
        }

        // Fights, kills and days for every man's record; then a slot when one of them has earned it.
        void Track(long now, long minute)
        {
            int me = PLAYER.PLAYER_PED_ID();
            if (me != 0)
            {
                bool fight = PED.IS_PED_SHOOTING(me) || PED.IS_PED_IN_COMBAT(me, 0)
                    || _men.Any(m => m.Spawned && PED.IS_PED_IN_COMBAT(m.Handle, 0));
                var pos = Peds.Position(me);
                foreach (var m in _men)
                {
                    m.TrackFight(fight, now);
                    if (m.Spawned) m.TrackDay(minute, pos);
                }
            }
            ScanKills(now);
            PublishEnrage(now);
            DrainEnrageEvents(now);
            CheckSlots(now);
        }

        void PublishEnrage(long now)
        {
            var men = _men.Where(m => m.Spawned).Select(m => (m.Handle, m.Record.Id, m.Name, m.TitleLine, m.Record.State == GuardState.Downed)).ToList();
            EnrageCompanions.Publish(men, now);
        }

        void DrainEnrageEvents(long now)
        {
            bool fallenChanged = false;
            foreach (var e in EnrageCompanions.DrainEvents())
            {
                var m = _men.FirstOrDefault(x => x.Record.Id == e.id);
                var rec = m?.Record ?? _fallen.FirstOrDefault(f => f.Id == e.id);
                if (rec == null) continue;
                if (e.kind == "nemesis") rec.NemesesKilled++;
                else if (e.kind == "ambush") rec.AmbushesBeaten++;
                else continue;
                if (m != null) m.Dirty = true; else fallenChanged = true;
            }
            if (fallenChanged) Save(now);
        }

        long _lastKillScan;

        void ScanKills(long now)
        {
            if (Spawned == 0 || now - _lastKillScan < 500) return;
            _lastKillScan = now;
            if (MissionProbe.InMissionScene || Cutscenes.Playing) return;   // a scene tick takes no entity calls
            int me = PLAYER.PLAYER_PED_ID();
            if (me == 0) return;
            foreach (int ped in EntityScan.Peds(new[] { Peds.Position(me) }, 150f))
            {
                if (!ENTITY.IS_ENTITY_DEAD(ped) || !PED.IS_PED_HUMAN(ped)) continue;
                int source = PED.GET_PED_SOURCE_OF_DEATH(ped);
                if (source == 0) continue;
                foreach (var m in _men) m.CountKill(ped, source);
            }
        }

        void CheckSlots(long now)
        {
            int want = GuardRules.SlotsFor(_slots, _men.Select(m => m.Record));
            if (want <= _slots) return;
            _slots = want;
            var earner = _men.FirstOrDefault(m => GuardRules.SlotsFor(1, new[] { m.Record }) >= want)?.Name ?? "one of your men";
            CoopScript.Say($"Word gets around: {earner} vouches for a friend. You can hire another man.");
            CoopScript.Log($"bodyguard: slot unlocked: {_slots}");
            Save(now);
        }

        /// <summary>Testing only (the dev bridge): set the first living man's record and let a slot fall out of it.</summary>
        public void DevSetRecord(int fights, int days)
        {
            if (_men.Count == 0) return;
            _men[0].Record.FightsSurvived = fights;
            _men[0].Record.DaysRidden = days;
            _men[0].Dirty = true;
            CheckSlots(0);
        }

        /// <summary>Testing only (the dev bridge): hire a man the way the menu row does, and let him go again.</summary>
        public void DevHire(long now) => Hire(now);

        /// <summary>Testing only (the dev bridge): drop every man without saving anything to the fallen list.</summary>
        public void DevLetGo()
        {
            foreach (var m in _men) m.WantsRelease = true;
        }

        int SpawnCap() => GuardRules.SpawnCap(EnrageCompanions.CampCompanions());

        public void Draw(bool menusOpen) => _men.ForEach(m => m.Draw(menusOpen, EnrageCompanions.PatchHere));

        /// <summary>The revive key next to a downed man (CoopScript.HandleSupportInteraction).</summary>
        public bool TryReviveNear()
        {
            foreach (var m in _men)
                if (m.Record.State == GuardState.Downed && m.NearPlayer(2f)) { m.BeginRevive(); return true; }
            return false;
        }

        public void Clear()
        {
            DespawnAll();
            Save(0);
        }

        void DespawnAll() { foreach (var m in _men) m.Despawn(); }

        void ForgetFallen(long now)
        {
            if (_fallen.Count == 0) return;
            int n = _fallen.Count;
            _fallen.Clear();
            Save(now);
            CoopScript.Log($"bodyguard: a save was loaded: {n} fallen forgotten");
        }

        void Fall(Bodyguard m, long now)
        {
            if (!EnrageCompanions.SkullCards || EnrageOptions.CardsOff) CoopScript.Say($"{m.Name} is dead.");   // with patch 0.7.8 enRage leaves a skull on his card instead
            CoopScript.Log("bodyguard: died: " + m.Name);
            m.Record.State = GuardState.Dead;
            m.Record.DiedDay = (int)(NowGameMinutes() / GuardRules.LaidUpMinutes);
            m.Record.KilledBy = GuardRules.KilledByText(m.KilledByPlayer, EnrageCompanions.Died(m.Record.Id, m.KilledByHandle));
            m.DespawnAfterDeath();
            _men.Remove(m);
            _fallen.Add(m.Record);
            Save(now);
        }

        void Hire(long now)
        {
            if (!GuardRules.CanHire(_men.Count, _slots)) { CoopScript.Say("Every slot is taken. Let a man go first."); return; }
            string name = BodyguardRules.UniqueName(_rng, _men.Select(m => m.Name).Concat(_fallen.Select(f => f.Name)).ToList());
            if (name == null) { CoopScript.Say("No new names left to hire."); return; }
            var kit = BodyguardRules.PickLoadout(_rng);
            var rec = new GuardRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = name,
                State = GuardState.Active,
                Model = MISC.GET_HASH_KEY(Bodyguard.Models[Math.Abs(Environment.TickCount / 1000) % Bodyguard.Models.Length]),
                Sidearm = MISC.GET_HASH_KEY(kit.sidearm),
                LongGun = MISC.GET_HASH_KEY(kit.longGun),
                Horse = MISC.GET_HASH_KEY(Bodyguard.HorseModel),
                HiredDay = (int)(NowGameMinutes() / GuardRules.LaidUpMinutes),
            };
            _men.Add(new Bodyguard(rec));
            Save(now);
            CoopScript.Say($"You look around for a hired gun... {name} signs on: he'll follow and fight for you.");
            CoopScript.Log($"bodyguard: hired {rec.Model:X8} '{name}' {kit.longGun}/{kit.sidearm}");
        }

        /// <summary>The Bodyguards tab's rows (the menu overhaul): the setting, one row per man, the crew's orders, and
        /// the men who fell. Replaces the BODYGUARDS list, so the tab shows the same things one key press sooner.</summary>
        public void RegisterRows(Func<bool> alone, Func<bool> playerDown, Func<bool> guest)
        {
            string Section = MenuModel.Bodyguards;
            ServerBrowser.Extras.Add(MenuExtra.Switch(() => guest() ? null : "Bodyguards when alone",
                () => Sync.Bodyguard,
                () => SettingsTab.Save("Gameplay", "Bodyguard", Sync.Bodyguard ? "No" : "Yes"),
                Section, () => "Hire gunslingers while nobody else is in your game. They wait while a partner is here."));
            for (int i = 0; i < GuardRules.MaxMen; i++)
            {
                int slot = i;
                ServerBrowser.Extras.Add(MenuExtra.Open(
                    () => slot < _men.Count ? $"{_men[slot].Name} ({_men[slot].StateText})" : null,
                    () => { if (slot < _men.Count) _men[slot].Open(alone()); },
                    Section, () => "His orders, his record, and the way to let him go.",
                    blocked: () => alone() && !playerDown() ? null : "Your men wait until you ride alone, and not while you're down."));
            }
            ServerBrowser.Extras.Add(MenuExtra.Do(() => !Sync.Bodyguard || guest() ? null : "Hire a bodyguard",
                () => Hire(0), Section, () => "A new gunslinger signs on: he follows and fights for you.",
                blocked: () => !alone() ? "Only while nobody else is in your game."
                         : !GuardRules.CanHire(_men.Count, _slots) ? "Every slot is taken. Let a man go first." : null));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => SpawnedAny() ? "All: follow me" : null, () => CommandAll(BodyguardOrder.Follow), Section,
                blocked: () => alone() ? null : "Your men wait until you ride alone."));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => SpawnedAny() ? "All: hold this spot" : null, () => CommandAll(BodyguardOrder.Hold), Section,
                blocked: () => alone() ? null : "Your men wait until you ride alone."));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => SpawnedAny() ? "All: attack my target" : null, AttackAll, Section,
                blocked: () => alone() ? null : "Your men wait until you ride alone."));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => SpawnedAny() ? "All: mount up" : null, () => CommandAll(BodyguardOrder.Mount), Section,
                blocked: () => alone() ? null : "Your men wait until you ride alone."));
            ServerBrowser.Extras.Add(MenuExtra.Open(() => _fallen.Count > 0 ? $"Fallen ({_fallen.Count})" : null, OpenFallen, Section,
                () => "The men who died: where they fell and who did it."));
        }

        bool SpawnedAny() => _men.Any(m => m.Spawned);

        void Open(bool alone)
        {
            var rows = new List<(string, Action)>();
            foreach (var m in _men) rows.Add(($"{m.Name} ({m.StateText})", () => m.Open(alone)));
            if (alone && GuardRules.CanHire(_men.Count, _slots)) rows.Add(("Hire a bodyguard", () => Hire(0)));
            if (alone && _men.Any(m => m.Spawned))
            {
                rows.Add(("All: follow me", () => CommandAll(BodyguardOrder.Follow)));
                rows.Add(("All: hold this spot", () => CommandAll(BodyguardOrder.Hold)));
                rows.Add(("All: attack my target", AttackAll));
                rows.Add(("All: mount up", () => CommandAll(BodyguardOrder.Mount)));
            }
            if (_fallen.Count > 0) rows.Add(($"Fallen ({_fallen.Count})", OpenFallen));
            PickList.Open("BODYGUARDS", rows, null,
                alone ? "Each man has his own orders and record." : "Your men are waiting until you ride alone.");
        }

        void CommandAll(BodyguardOrder order)
        {
            foreach (var m in _men) m.Command(order);
        }

        void AttackAll()
        {
            foreach (var m in _men) m.AttackNow();
        }

        void OpenFallen()
        {
            var rows = new List<(string, Action)>();
            foreach (var f in _fallen)
                rows.Add(($"{f.Name}: {GuardRules.DayText(f.DiedDay)}, by {f.KilledBy ?? "a stranger"}", () => { }));
            PickList.Open("FALLEN", rows, null, "The men you lost. Their names are not used again.");
        }

        public void Save(long now)
        {
            if (!_loaded) Load();
            if (!_readable || now < _saveRetryAt) return;
            try
            {
                var save = new CrewSave
                {
                    Version = CrewSave.CurrentVersion,
                    SlotsUnlocked = _slots,
                    Men = _men.Select(m => m.Record).ToList(),
                    Fallen = _fallen.ToList(),
                };
                string tmp = FilePath + ".tmp";
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(tmp, CrewFile.Write(save));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
                foreach (var m in _men) m.Dirty = false;
                _lastSave = now;
            }
            catch (Exception e)
            {
                _saveRetryAt = now + GuardRules.SaveEveryMs;   // a read-only folder: one line a minute, not one a frame
                CoopScript.Log("bodyguard: couldn't save the crew: " + e.Message);
            }
        }
    }
}
