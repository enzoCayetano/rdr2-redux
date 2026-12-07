# RDR2 Redux

A fork of [Erekle's fork](https://github.com/Erekle2909/rdr2-coop) at 0.9.0-beta.22, itself a
fork of [BigCheeseThe3st/rdr2-coop](https://github.com/BigCheeseThe3st/rdr2-coop) started from
its 0.9.0-beta.8.7 source. Maintained by enzoCayetano. All credit for the original mod to its
author; this fork isn't made or supported by either upstream.
The licence stays GPL-3.0, and LICENSE, NOTICE and the attribution stay as they are.

The idea is to keep the foundation from upstream and Erekle's fork as it is and build on top of
it, so the parts below are where this fork goes its own way.

## What this fork adds

- **The co-op UI in the game's own look.** Partners' names use the game's overhead markers, and
  co-op notes go out as the game's right-side notifications. The F10 menu and the pick-lists are
  a side panel on the game's ink, header plaque, red selection frame, tick boxes and scroll
  arrows, in its own fonts (`src/Mod/SidePanel.cs`, `src/Mod/Ui.cs`).
- **Settings in the menu.** Everyday ini settings are rows in the F10 Settings tab, saved as they
  change (`src/Mod/SettingsTab.cs`).
- **Partners see me as.** Pick the story character your partners see you as.
- **Shared slow motion.** One player's Dead Eye slows every game. Off by default; the weapon wheel
  and satchel stay at normal speed, which is where this fork's version differs from Erekle's and
  upstream's.
- **Erekle's beta.22 features** (merged in full, on top of the above): bigger gunfights for guests
  (192 sent people out to 424 m, mission enemies fight guests), a pause pauses everyone, mission
  scene following, the posse HUD, gang hideout and posse bounty jobs, shared free-roam loot and
  opt-in shared law, timed revives and supply sharing, the group rest/fast-travel vote, and the
  opt-in localhost dev bridge and watchdog.
- **Four BigCheese 0.9.1-beta.4 fixes, ported by hand** (not merged): the short script read that
  threw every tick, partners stuck walking on the spot, story saves found outside Documents, and
  the mudtown3b recording that crashed the game.
- **Erekle's beta.25 to beta.27 stability fixes, picked by hand** (not merged): one search volume
  instead of one per scan, pause and slow motion kept out of scenes and fades, a hidden stand-in
  shown again, and no spawning while the world is rebuilt. His beta.23 and beta.24 invite card was
  not taken: the join address works as before, and if it ever needs showing up front it should be
  drawn with `SidePanel`.

## What differs from upstream (inherited from Erekle's fork)

- **No calls to upstream's services.** The mod and `server/relay.py` have no default online room
  list, so games are found on the LAN unless `ListServer=` / `--list-server` names one you run.
  Upstream's ko-fi row and Discord pointers are gone, and help goes to this repository's issues.
- **Name.** "RDR2 Redux" in the README, README-PLAYERS, INSTALL-GUIDE and
  FORK (NOTICE keeps the lineage). File, folder and zip names are unchanged, because the loader
  and `setup.py` depend on them.
- **Features merged there.** These were sent upstream as PRs #27–#41 and are closed there with
  integration notes: saddle look, AppearAs docs, explosion ragdolls, fire bottles, mission
  waypoint note, F10 hardening, horseback aiming, NPC hit stagger, corpse carrying, wagon
  explosions, fishing, cutscene sync, campfires, horse stowing and tackling. Friendly fire is
  offered upstream as PR #42.
- **Updates and logs are off.** `UpdateCheck=No`, `AutoUpdate=No` and `LogStore=Off` ship in
  `RDR2Coop.ini`: this fork never phones home. Players update by hand, the same way they
  installed it, and keep the group on the same version. The inherited updater and log sender
  stay in the source (`src/Mod/Updater.cs`, `src/Mod/LogSender.cs`) but do nothing while those
  settings are off.

## Decisions to keep

- `NoticeKind.Campfire = 27`, `NoticeKind.HorseStow = 28`. Upstream's PRs both used 27. If upstream
  ever ships them with other numbers, players mixing the two builds won't see each other's
  campfires or stowed items.
- A hit on a player (`Hit.EntityId == 0`) is a partner's friendly-fire shot only when `Hit.Weapon`
  is above 1, which means a weapon hash, or `weapon_unarmed` for fists. 0 and `Hit.RagdollFlag`
  (1) are NPC hits. `FriendlyFireRules.IsPartnerHit` is the one place that decides this.
- `NoticeKind.Pause = 32` and `NoticeKind.SlowMo = 33`. Upstream (BigCheese 0.9.1-beta.1) sends a pause
  as 28 and slow motion as 27, which are HorseStow and Campfire here, so upstream players swapping builds
  lose each other's pause and slow motion. Erekle's fork and this one both use 32 and 33.
- `PoseFlags.FriendlyFire = 512` advertises the setting. Friendly fire applies only when both
  players have it on.
- `PoseFlags.Cover = 16384` and `PoseFlags.CoverLeft = 8192`, taken from the top down after `Reloading`.
  Upstream 0.9.1-beta.5 uses 512 for cover, which is our friendly fire, so mixing builds loses cover
  (our 512 reads as friendly fire to them, and their cover reads as friendly fire here). Renumbering
  friendly fire would break Erekle's fork, which sends 512 too.
- After every player goes down, the game's own death waits 8 s (`EveryoneDown.GraceMs`) so a partner
  still being brought back from their death can get up. This fork's DownState holds the death back
  through the whole grace.
- The protocol is still 14. Upstream 0.9.0-beta.8.7 players can join, and the newer features
  simply don't show for them.
- Nothing of ours sets the time scale while `SceneQuiet.Now` is true (story scene, fade, loading, our
  black screen): that includes `NoSlowMo`, which Erekle's fork leaves out because its defaults never
  run it in a fade. A future merge of beta.25 that drops `SceneQuiet.Now` from `NoSlowMo.cs` brings
  back the host hang it fixed.
- `NoticeKind.Leash = 201` and `NoticeKind.Ready = 202` are this fork's own, numbered from 200 up
  (200 was this fork's old slow motion and is never reused). The mission leash holds a guest by
  `PED.SET_PED_MAX_MOVE_BLEND_RATIO` 0 on them (or their horse) and by blocking the forward controls
  while they face away: writing their velocity or their coordinates did nothing (or launched them),
  measured 4 Dec 2026. Driven vehicles keep warnings only.
- Every automatic move to the host (the party fetch, after the host's scene, the story restore) goes through
  `src/Mod/HostMove.cs`: it waits for collision at the host before releasing the guest
  (`src/Net/LandingWait.cs`, 2 s with collision but no floor, 10 s at most) and refuses while the guest's own
  story mission runs or for 3 s after it ends (`src/Net/OwnMissionHold.cs`).
- The ready check is soft: it never stops the host starting. Answers last until the next check, so a
  mission that starts without a marker reuses them.
- Two Y/N questions never share a key press: the mission ready check goes first, and while it is up
  (host or guest side) the rest/travel vote waits; while a vote runs, the ready check and its menu
  row wait (`ReadyUp.HostAsking`, `PosseTravel.Voting`).
- Defaults that differ from Erekle's fork: `SharedSlowMotion=No` (upstream: Yes),
  `DifficultyScale=Off` (upstream: Balanced), `CompanionAppearance=No` (upstream: Yes, until it has a
  two-PC check). `HostPauseForAll=Yes`, `SharedLoot=Yes`, `SharedLaw=No` and `PosseHud=Yes` as upstream.
- Story saves outside `Documents\Rockstar Games\...\Profiles` are searched once a session
  (`src/Net/SaveSearch.cs`). A profile is guarded only when it is the one written since the game
  started, or the only one: two candidates with no clear winner keeps the host's story out
  (guarding the wrong folder would let the host's world overwrite the real saves). `[Gameplay]
  SaveFolder=` names the folder when the search fails.
- A partner's item use shows on their stand-in (`src/Mod/PartnerActions.cs`): the item and the game's
  step of it ride on the end of the status report, and the receiving game runs the same item task. Looting
  and skinning are detected but not replayed: the loot dictionaries (`mech_pickup@loot_body@*`,
  `mech_skin@duck@carcass_loot`) play nothing on a player ped through `TASK_PLAY_ANIM`, and the real loot
  task would loot our own copy of the body (tried in game 5 Dec).
- A note for the feed: explicit notes still use the game's notification (`[Visuals] NativeUi`),
  questions stay in the notes box, and routine posse updates use the box while the posse HUD is on.
- `PoseFlags.Reloading = 32768`, `NoticeKind.Drunk = 204` and `NoticeKind.MissionCard = 203` are this
  fork's own. Pose flags are numbered from the top down because upstream's next free one is 1024, so a
  merge never hands the two forks different meanings for one bit.
- The mission complete card covers the 79 main story missions only, and only when the save's record
  says done (state 5, or 6 after a retry or a checkpoint). Side jobs and replayed missions get none: their record can't tell a win from a
  quit. Kills are the posse's total (the host's game credits every kill in its area), the money is
  what each guest was paid, and the honor is the host's alone, so the card names its direction and
  never a number.

## Upstream code that isn't used here

`bug-sync/`, `rooms-server/`, `list-server/` and `log-server/` are upstream's and Erekle's
Cloudflare workers and Discord tooling, deployed under their accounts. They're kept for
reference and so a future maintainer could deploy their own. Nothing in the mod or the server
points at their deployments. `tools/publish-nexus.py` is upstream's tool for its Nexus page,
unused here too.

## Taking fixes from upstream

```text
git fetch erekle
git merge erekle/main
```

Erekle publishes one snapshot commit per release, so expect conflicts. The beta.22 merge touched 20
files: `VERSION`, `CHANGELOG.md`, `RDR2Coop.ini`, `CoopScript.cs`, `Feed.cs`, `MissionParty.cs`,
`NameTags.cs`, `NoSlowMo.cs`, `ServerBrowser.cs`, `SettingsTab.cs`, `SlowMo.cs`, `TableGames.cs`,
`Ui.cs`, `Visuals.cs`, `Ini.cs`, `Protocol.cs`, `SlowMoShare.cs`, `tests/NetTests.cs`,
`tools/FakePlayer.cs` and `tools/FakePlayer.csproj`. Keep this fork's side for: `VERSION`,
`CHANGELOG.md`, the `LogStore=` / `UpdateCheck=` lines, `Updater.cs`, `UpdateCheck.cs`
(`ReleaseKey`), `LogSender.cs`, `RoomList.cs` / `DefaultListServer`, relay.py's
`DEFAULT_LIST_SERVER`, README*, NOTICE and the F10 footer. Keep ours too for the F10 menu files,
the mission leash and ready check, the two ready questions' rules and shared slow motion's
detector and weapon-wheel rule. In `SlowMoShare.cs` ours wins; the merge only brings Erekle's
thresholds, which we rejected (x0.7 for 20 frames, not x0.8 for 6).

BigCheese's fixes are ported by hand, not merged: read `git log` there, take each fix's test and
code into `src/Net` + `src/Mod`, and credit BigCheese in `CHANGELOG.md`. Don't merge
`bigcheese/main`: it shares our old base and would undo the UI work.

The next `erekle/main` merge brings the beta.23 and beta.24 invite card (`InviteBanner.cs`,
`ClipboardText.cs`, `JoinAddress.InviteNote`/`InviteLabel`/`InviteHelp` and the card drawn in
`ServerBrowser`). That card uses the old menu's `Frame`/`Width`/`Cap` helpers, which this fork's
`SidePanel` menu replaced, so it has to be redrawn on `SidePanel` or dropped. `ClipboardText.cs` and
the `JoinAddress` helpers are independent of the menu and can be kept as they are. Also keep ours
for `CHANGELOG.md`, `VERSION` and the F10 footer; take `BUILDING.md`'s test-tool section, and drop
`.github/FUNDING.yml` (not used here).

Then run all the tests and `python tools/ingame.py ff`. The net48 build needs ScriptHookRDRNetAPI
installed (Linux releases build it with `build.sh`).

If `host/RDR2Coop.cpp` changed, the installed loader no longer matches the source, and
`tools/pack-release.py` refuses to pack it until the loader is rebuilt (`host/build.sh`, Linux: zig,
mono) and deployed to the game folder. `host/build.sh` bakes in the source's hash for that check.

## Releasing

Releases live on the repository's Releases page. The newest is published as latest, not as a pre-release:
`docs/index.html`, `docs/guide.html`, `docs/app.js` and `Updater.cs` all read `releases/latest`, which a
pre-release is left out of. The "beta" in the version is enough to say it isn't stable. To make one:

1. Release the number already in `VERSION`: pick one bump for the release and write it with its
   CHANGELOG.md entry (`AGENTS.md` › Every release). The fork has its own version line, not
   upstream's.
2. Run the tests: `dotnet run --project tests/NetTests.csproj -c Release`,
   `dotnet api/CoreTests/bin/Release/net9.0/CoreTests.dll`, and in `server/`,
   `python -m unittest test_relay`.
3. Test in game: `python tools/ingame.py ff` (it builds, deploys, reloads and checks, with no keys
   to press).
4. Commit, then push main and an annotated `v<version>` tag.
5. Run `python tools/pack-release.py --draft` (Windows), look over the draft, then publish it. It
   packs the mod built here, plus the loader and runtime from the game folder's install (rebuilt from
   this source, see above), signed
   with the release key. Upstream's `tools/make-release.sh` builds the Linux zips instead and needs
   the private enRage build for the .NET 4.8 mod.
6. Put the download on the repository's Releases page and keep the release notes honest: installed
   players update themselves in game (F10 twice > Update), so the download below is mainly for new
   players. The download holds
   `RDR2Redux-<version>.zip` (the mod and the Windows installer `RDR2ReduxSetup.exe`),
   `RDR2Redux-Server-<version>.zip` (standalone server) and
   `RDR2Redux-Linux-Installer-<version>.zip` (`python3 setup.py`).

## The release key

Erekle's updater reads `UpdateCheck.ReleaseKey` and only installs builds signed with the matching
private key. With `UpdateCheck=No` and `AutoUpdate=No` this fork never runs that path, so the key
is only needed if you turn the inherited updater back on. If you do, keep the private key out of
the repository, back it up, and remember that a lost key means every player has to update by hand
to a build with a new one.
