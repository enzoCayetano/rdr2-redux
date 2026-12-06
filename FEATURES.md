# RDR2 Redux: what you get

The full feature list. [FORK.md](FORK.md) explains how this fork differs from upstream and why.
Every release's changes are in [CHANGELOG.md](CHANGELOG.md).

## The F10 menu

A side panel on the game's own materials, so the world stays visible beside it. The chosen row
wears the game's red ink frame, on/off settings are tick boxes that change without closing the menu,
and the arrows and "11 of 42" show there is more of the list. Tabs run Session, Bodyguards, Games,
Settings, Misc, Cheats and Debug; Settings opens by category (Profile, Hosting, Gameplay, Law,
Story & missions, HUD & menu, Partner tools and two Advanced pages) and Back returns to the list.
Risky rows (clearing an area, failing a mission, rolling back) need Enter or A held for a second.
The menu reopens where you left it, and the Games tab appears only when there is a game to list.

![The Settings tab: the chosen row in the game's selection frame, tick boxes beside each setting, both scroll arrows and "11 of 42"](art/screenshots/coop-menu.jpg)

Pick-lists use the same panel, such as choosing the character your partners see or how much money
to hand over.

!["Partners see me as" as a pick-list in the same side panel](art/screenshots/pick-list.jpg)

**Controllers**: holding RB+Y (about half a second) opens the menu; the D-pad moves, A picks, B goes
back, LB/RB switch tabs. The game's own prompts ask yes/no (hold D-pad Up or Down) and revive a
downed partner ("Revive <name>"), and revive and teleport have rows in the menu. The hints
show button names while a pad is in use (`[Convenience] Controller=No` turns it off, and
`ControllerMenu` changes the combo).

Partners' names use the game's overhead markers, so they read like the game's own. They show for a
few seconds when you tap the HUD reveal (Alt / D-pad down), the same gesture that shows honor and
money, and stay up while you hold it. `[Gameplay] Name tags always on=Yes` keeps them up all the time.

![A partner across the yard with "Bot1" over their head](art/screenshots/name-tags.jpg)

## Going down and getting up

A downed partner gets the game's revive marker, and a note says how to help.

![A downed partner with the revive marker over them and the note "Press F7 to revive Bot1"](art/screenshots/revive-note.jpg)

Going down yourself shows a panel with the time left, how far the nearest partner is and a
revive's progress, in place of the old note that was cut off, and you can still look around while
you wait. The picture loses colour as the bleed-out closes in (`[Visuals] DownedEffect=No` keeps it
normal).

![The downed panel: DOWNED, 2:58, Getting up in 8, "B4 is 2 m away" and "[F9] Watch partner"](art/screenshots/downed-panel.jpg)

![The same panel in its last 30 seconds: red clock at 0:18 and a red bar, with lawmen still shooting](art/screenshots/downed-bleed-out.jpg)

## Everything else

- **Settings in the menu**: the everyday ini settings are rows in the F10 Settings tab and save as
  you change them.
- **A bodyguard when you're alone**: with nobody else in your game, the co-op menu hires a
  gunslinger who follows you on foot or horseback, fights whoever fights you and takes cover. He
  takes orders from a short list (follow, hold this spot, attack my target, stay close, mount up,
  send off duty). He is saved: the same man (name, face, guns and horse) rides with you again next
  session, with a record of the days and fights you shared. Shot down, he can be revived; he is then
  laid up for a game day. Left bleeding, shot again while down, or killed outright, he is gone for
  good. Up to three men ride with you, as slots unlock through a man's record. They wait while a
  partner is in your game and come back when you're alone (`[Gameplay] Bodyguard`, and `[Keys]
  Bodyguard` for the crew). They ride in your wagon or carriage outside story missions, shoot from
  the seat, and a dead horse is replaced. With friendly fire on you can shoot them (they won't shoot
  back). With enRage 0.9.7.1 and the co-op patch that ships with the mod, each man also has a page in
  enRage's Van der Linde gang, a name card with his role line, and enRage writes his past.
- **Partners see me as**: pick the story character your partners see you as.
- **Shared slow motion**: one player's Dead Eye slows every game (the weapon wheel stays at normal
  speed; off by default).
- **Erekle's beta.22 features**, merged in full: bigger gunfights for guests (192 sent people out to
  424 m, mission enemies fight guests), a pause pauses everyone, mission scene following, the
  posse HUD, gang hideout and posse bounty jobs, shared free-roam loot, opt-in shared law, timed
  revives and supplies, the group rest/fast-travel vote, and the opt-in localhost dev bridge and
  watchdog.
- **Partners' reloads and drunkenness, and a mission complete card**: a partner's stand-in plays
  their reload and sways when they are drunk; when the host's main story mission is completed, the
  party sees a card with the time, the money each guest was paid, the kills and headshots
  (`[Visuals] MissionCard`).
- **Four BigCheese 0.9.1-beta.4 fixes**, ported by hand: the short script read that threw every
  tick, partners stuck walking on the spot, story saves found outside Documents, and the mudtown3b
  recording that crashed the game. Thanks, BigCheese.

Inherited from Erekle's fork: mission dialogue for guests, mission objectives on their maps, UDP
hole punching and Playit/Tailscale support, friendly fire, tackling, shared campfires.
