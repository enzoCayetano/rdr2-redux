![RDR2 Redux: story co-op, reworked](art/header-1300x372.png)

# RDR2 Redux

Play Red Dead Redemption 2's story mode with up to 3 friends: ride, fight and revive each other.
Unofficial mod, early beta, built on ScriptHookRDR2, so it runs alongside other script mods.

[![Latest release](https://img.shields.io/github/v/release/enzoCayetano/rdr2-redux?include_prereleases&label=release&color=555)](https://github.com/enzoCayetano/rdr2-redux/releases/latest)
[![Licence: GPL-3.0](https://img.shields.io/badge/licence-GPL--3.0-555)](LICENSE)
[![Website](https://img.shields.io/badge/website-enzocayetano.github.io%2Frdr2--redux-555)](https://enzocayetano.github.io/rdr2-redux/)

![Two players at a camp, with the partner's name over them](art/screenshots/coop-partner.jpg)

## What you get

- **The F10 menu** in the game's style: partners' names over their heads as the game's own markers,
  tick boxes that change a setting where it sits, Settings that opens by category, a **Bodyguards**
  tab, and a **"Partners see me as"** pick-list.
- **Shared slow motion** (one player's Dead Eye slows every game; off by default) and **shared
  pause, law, loot and story missions**.
- **Down, not out**: a panel with the time left and the revive in progress, then back on your feet.
- **A mission complete card** with the time, pay, kills and headshots.

[FEATURES.md](FEATURES.md) has the rest with screenshots, [CHANGELOG.md](CHANGELOG.md) every change,
and [FORK.md](FORK.md) where this project goes its own way.

![The F10 Settings tab](art/screenshots/coop-menu.jpg)

## Install

**Required:** ScriptHookRDR2 (https://www.dev-c.com/rdr2/scripthookrdr2/). The setup downloads it if it's
missing. The mod brings its own .NET and script host, so install nothing else for it. Don't install
ScriptHookRDR2DotNet (`ScriptHookRDRDotNet.asi`): it runs enRage and the co-op link is off.

**Highly recommended:** enRage 0.9.7.1, the official one from
[Nexus Mods](https://www.nexusmods.com/reddeadredemption2/mods/10967). The mod ships a co-op patch
for it and applies it in memory at each start. With enRage your bodyguards get pages in its Van der
Linde gang, name cards, health bars and a written history. Other enRage versions may not match the
patch; the game says so on screen.

**Optional:** Lenny's Mod Loader and Crime and Law Rebalance, for the tuned law system (see below).

1. Download `RDR2Redux-<version>.zip` from [Releases](https://github.com/enzoCayetano/rdr2-redux/releases)
   (not `Source code`) and extract it outside the game folder.
2. Run `RDR2ReduxSetup.exe` and follow it. Every player installs; the one whose story you play hosts.
3. Load a story save (any chapter, also to join someone). Friends join via the saved address, or press
   `F10` twice -> `F` and type the host's address.

The [website](https://enzocayetano.github.io/rdr2-redux/) has the same steps with pictures and
[INSTALL-GUIDE.md](INSTALL-GUIDE.md) every option by hand. Building: [BUILDING.md](BUILDING.md).

Everyone loads their own save and shares the host's story; joining does not advance a guest's own
campaign, but their cash and items may still be saved. Any save can join, Chapter 1 or none at all: a
guest's own story mission (all of Chapter 1 is one) is ended once they're in the host's story, and
comes back when they leave.

For the tuned law system, install Lenny's Mod Loader and Crime and Law Rebalance first, on every
player's machine; links and folders are under
[law overhaul](INSTALL-GUIDE.md#law-overhaul-requirements-optional-for-the-tuned-law-system)
in the guide. Co-op works without them, but the game says the law overhaul is off.

## Playing online

Same-network games are found automatically. Over the internet, host through Playit or Tailscale, or
let the mod punch through CGNAT itself; [INSTALL-GUIDE.md](INSTALL-GUIDE.md) covers both. For 24/7
hosting, see [server/README-SERVER.md](server/README-SERVER.md).

Settings live in `scripts/RDR2Coop.ini` and logs in `scripts/`. The file names keep the RDR2Coop
name so an existing install keeps working.

## Known issues

- **Bodyguards come back with a different face.** Name, model, clothes, guns and horse return; the
  game re-randomises facial hair on a fresh spawn.
- **Partner animations are partial.** Eating, drinking, smoking and the journal show; looting,
  skinning and horse care don't, because the game plays nothing for those on a player character.
- **Insert (reload) with enRage warns about another copy.** For a few seconds after each reload
  enRage says "1 other copy": it's the same file, don't delete anything, and the last holder isn't
  found yet. Restart the game to clear it.

### Untested in this release

These build and load, but haven't been played through enough to call them proven:

- **Running into a partner** no longer knocks their stand-in down in your game only; when they
  really fall you still see it (from BigCheese's 0.9.1-beta.8). Not tried in game yet.
- **Playing as a companion** (`[Gameplay] CompanionAppearance`) stays off by default until it has a
  two-PC check.
- **A partner at a poker table** plays the game's own seated idles. Seen only through a bot, which
  walks off the chair, so the real look at a table with another person is still to check.

## Is it safe?

- Everything is built from the source here (GPL-3.0), so there is nothing to trust beyond it.
- **No update check, no automatic install, no log upload**: they are off, and the mod does not
  contact a release or log server. `UpdateCheck` and `AutoUpdate` stay in the ini if you want the
  inherited updater back on.
- Besides the games you join or host, your router (UPnP) and any `ListServer=` you set, the mod talks
  to public STUN (`stun.l.google.com`, `stun.cloudflare.com`) and a hashed `ntfy.sh` topic for CGNAT
  hole punching (`HolePunch=No` turns both off). Logs stay on your PC unless you share them.

## Something wrong?

[Open an issue](https://github.com/enzoCayetano/rdr2-redux/issues) with the log zip: press `F10`
twice -> `Misc` -> **Save logs to the Desktop**. Include your version, whether you host or join, and
what happened.

## Credits and licence

RDR2 Redux grew out of [Erekle's fork](https://github.com/Erekle2909/rdr2-coop) of
[BigCheeseThe3st/rdr2-coop](https://github.com/BigCheeseThe3st/rdr2-coop), and keeps their history
and credit. All credit to the original authors; report this project's problems on its own tracker.

- **[RAZORRZR0](https://github.com/RAZORRZR0)**: CGNAT UDP hole punching (`src/Net/Punch.cs`),
  `:`-free addresses, password-box address guards and the 20-second no-answer check.
- The menu's alignment and selection frame adapt [RDR2-Native-Menu-Base](https://github.com/Halen84/RDR2-Native-Menu-Base)
  (MIT; licence in `NOTICE`). The .NET 9 script host ports ScriptHookRDR2DotNet V2 by crosire and
  Halen84.

GPL-3.0 ([LICENSE](LICENSE); third-party notes in [NOTICE](NOTICE)).
