# Unofficial enRage co-op patch - changelog

For enRage 0.9.7.1 (Nexus mod 10967). Needs RDR2 Co-op; host only. For enRage 0.9.6, use patch 0.5.0;
for 0.9.5.2, patch 0.4.3; for 0.9.5.1, patch 0.4.1.

## 0.7.9 (6 Dec 2026) - for enRage 0.9.7.1; needs RDR2 Co-op 0.10.0-beta.19.5 or newer
- A name card says how hurt its man is instead of showing a health bar: Grazed, Wounded, or Badly hurt
  (the name takes a touch of red), and a downed bodyguard's card says Bleeding out. Off, bodyguards
  only, or everyone, as before (HealthBars).
- A knocked-out man keeps his own card, greyed, with "Out cold" and the game's dazed mark instead of
  the dead man's skull. If he really dies, the skull card comes as usual.
- How long a dead nemesis's or bodyguard's card stays up is now a setting (FallenCardSeconds): Off,
  5, 15, 30, 60 or 120 seconds. Off leaves no skull card, and the death line says he died.
- Both settings show on the co-op mod's F10 > Settings > enRage page, next to enRage's own menu.

## 0.7.8 (6 Dec 2026) - for enRage 0.9.7.1; needs RDR2 Co-op 0.10.0-beta.19.5 or newer
- A name card puts the man's name on the game's prompt (bottom right) as soon as the card shows it,
  instead of after he introduces himself.
- A man's card who dies in front of you stays up, greyed, with a skull: half a minute for a nemesis
  or a bodyguard, a second for anyone else. The "is dead." line is left out (you saw it happen); a
  death out of sight still posts its line.
- A card shows a thin health bar while its man is hurt: off, bodyguards only, or everyone, in the
  settings (HealthBars). A downed bodyguard's bar blinks empty until he is revived or dies.

## 0.7.7 (5 Dec 2026) - for enRage 0.9.7.1; needs RDR2 Co-op 0.10.0-beta.19.5 or newer

First release of the fork's patch line: everything below is new since BigCheeseThe3st's 0.5.0.

**Bodyguards**
- Works with the co-op mod's bodyguards: enRage shows each man's real name on its name cards, writes
  his past from the same life stories as everyone else, and counts his kills and damage as yours
  (grudges, news and nemeses follow your man's work).
- Each bodyguard has his own page in the Van der Linde gang, next to the story cast: his name, past,
  rank and whether he is alive or dead, kept between sessions. He carries no gang hate and reads as a
  man who rides with you, not a nemesis who hunts you.
- His name card gets a subtitle (hired gun - days rode - kills), and his record counts the nemeses he
  helped kill and the ambushes he came through.
- When a bodyguard dies, enRage says so and its name cards show the killer's name.

**Name cards**
- They appear only while you hold the HUD reveal (Alt / D-pad down), the way the game's honor and
  money do, and disappear a few seconds after a tap.
- With the co-op mod's Name tags always on setting, they stay on all the time.

**For enRage 0.9.7.1**
- Works with enRage 0.9.7.1 (background file saving, PDOR support, Brazilian Portuguese, the combat
  and town fixes).
- enRage writes its files in the background: pressing Insert still ends that writer cleanly once its
  queue is empty, so no thread is left behind.
- enRage's built-in English text stays in (the upstream 0.9.6 patch lost it when it was rebuilt; this
  one keeps every embedded resource byte-for-byte).
- Everything patch 0.5.0 did is carried over: your partners' kills and damage count as yours, grudges
  are per player, news and grudge notices reach the right player, ambushes plan for a far partner, and
  partners and the copies of the host's people are never named or turned into nemeses.

## 0.5.0 (30 Oct 2026) - for enRage 0.9.6; needs RDR2 Co-op 0.7.66-rc.2 or 0.9.0-beta.8.4.3 or newer
- Works with enRage 0.9.6 (life stories, townsfolk you can talk to,
  families, newspapers, translations). Everything the co-op patch did for
  0.9.5.2 is carried over: your partners' kills and damage count as yours,
  grudges are per player (a nemesis hunts the partner he hates most), news
  and grudge notices reach the right player, ambushes plan for a far partner,
  and partners and the copies of the host's people are never named or turned
  into nemeses.
- The new 0.9.6 parts follow the same rule: a townsperson killed by your
  partner counts as killed by you (their family hears), and your partners'
  characters don't get names, life stories or families of their own.

## 0.4.3 (27 Oct 2026) - for enRage 0.9.5.2; needs RDR2 Co-op 0.7.62 or 0.9.0-beta.8.4 or newer for the full fix
- Pressing Insert (reload) no longer leaves the old enRage running in the
  background with the mod's own loader: enRage's file-saving thread now ends
  when enRage stops (anything still being saved is finished first).
- No more "two copies of enRage" warning after Insert with the mod's own loader:
  the copy check no longer counts the copy left behind by the reload (on modern
  .NET it can stay in memory, because .NET's shared array pool keeps a hook to
  enRage's own types). A real second copy in scripts\ is still reported.

## 0.4.2 (24 Oct 2026) - for enRage 0.9.5.2; needs RDR2 Co-op 0.4.0 or newer (tested with 0.7.2)
- Works with enRage 0.9.5.2, the current version on Nexus (0.4.1 needs 0.9.5.1).
- The same co-op changes as 0.4.1, applied to 0.9.5.2: partners' kills and wounds
  count as yours, per-player grudges, ambushes on far-away partners, nemesis names
  and F11 lists for partners.

## 0.4.1 (23 Oct 2026) - needs RDR2 Co-op 0.4.0 or newer (tested with 0.6.0)
- No change to the patch itself (the patched enRage is byte-identical to 0.4.0).
- Tested with RDR2 Co-op 0.6.0 (server built into the host's game, server browser).
- The readme covers both installers: the Windows RDR2CoopSetup.exe and the Linux
  setup.py (both in the GitHub downloads), since the patch has to be applied to
  your own enRage file.

## 0.4.0 (23 Oct 2026) - needs RDR2 Co-op 0.4.0
- A partner's non-fatal hits (shots, punches, knives) start grudges like
  yours: the co-op mod now says which weapon each relayed hit came from.
- Names of nemeses and people you've met show over them on partners' screens.

## 0.3.0 (23 Oct 2026) - needs RDR2 Co-op 0.3.0
- Far-away partners get ambushed too: a nemesis who hates a partner most comes
  for them when they're over 300 m from the host (enRage's own ambush interval
  and chance), staged in the partner's game. Killing him there counts with
  enRage's rules: he can cheat death and carry their scar. Experimental.
- When enRage's men regroup or rejoin a fight, they go after the player their
  nemesis hates most, not always the host.

## 0.2.0 (23 Oct 2026) - needs RDR2 Co-op 0.2.0
- Per-player grudges: each nemesis remembers which co-op player earned his
  hate (saved with enRage's own files and rolled back with its save points).
- An ambushing nemesis and his crew go after the player he hates most, when
  that player is within 250 m of the host.
- Grudge notices go to the player who caused them (shown on the host's screen
  with their name); death and world news go to every partner.
- Partners can list their nemeses (F11 in RDR2 Co-op).

## 0.1.0 (23 Oct 2026) - needs RDR2 Co-op 0.1.0
First release.
- Partners' kills, wounds and knockouts count as the player's own.
- Co-op characters and copied NPCs are never named, scanned or made into nemeses.
