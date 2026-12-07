// The everyday on/off settings of scripts\RDR2Coop.ini (2 Dec 2026: "set settings on the fly via the F10 menu"), each
// with the category it sits under in the menu's Settings tab. src/Mod/SettingsTab.cs turns these into rows and writes
// them; this table is here because the tests (tests/NetTests.cs) check that every switch has one category and no page
// outgrows the panel.
using System;

namespace RDR2Coop.Net
{
    public sealed class SettingDef
    {
        public string Section, Key, Label, Help, Category;
        public bool Default, NextGame;
    }

    public static class SettingsCatalog
    {
        // The Settings tab's list, in this order. BodyguardTab is the Bodyguards tab's own switch, not a page.
        public const string Profile = "Profile", Hosting = "Hosting", Gameplay = "Gameplay", Law = "Law",
                            Story = "Story & missions", Hud = "HUD & menu", Partner = "Partner tools",
                            AdvWorld = "Advanced: shared world", AdvLook = "Advanced: partners' look",
                            BodyguardTab = "Bodyguards", Enrage = "enRage";

        public static readonly string[] Categories = { Profile, Hosting, Gameplay, Law, Story, Hud, Partner, AdvWorld, AdvLook, Enrage };

        /// <summary>The rows the Profile page adds beside its toggles: your name, your game's name, and the character
        /// your partners see.</summary>
        public const int ProfileRows = 3;

        /// <summary>The enRage page's rows (Mod/EnrageOptions.cs): health on name cards, and a dead man's card time.</summary>
        public const int EnrageRows = 2;

        /// <summary>enRage's own HealthBars setting: 0 off, 1 bodyguards, 2 everyone (its default).</summary>
        public static readonly string[] HealthChoices = { "Off", "Bodyguards", "Everyone" };

        /// <summary>enRage's FallenCardSeconds setting: how long a dead nemesis's or bodyguard's card stays up.</summary>
        public static readonly int[] CardChoices = { 0, 5, 15, 30, 60, 120 };

        public static string HealthText(int v) => v >= 0 && v < HealthChoices.Length ? HealthChoices[v] : HealthChoices[2];

        public static string CardText(int s) => s <= 0 ? "Off" : s + " s";

        /// <summary>No page may need more rows than the panel shows at once.</summary>
        public const int MaxPerCategory = 12;

        static SettingDef S(string category, string section, string key, string label, string help, bool on, bool next) =>
            new SettingDef { Category = category, Section = section, Key = key, Label = label, Help = help, Default = on, NextGame = next };

        public static readonly SettingDef[] Toggles =
        {
            S(Hosting, "Coop", "UPnP", "Ask my router to open the port", "When you host: asks your router to open UDP 27460 so friends can join.", true, true),
            S(Hosting, "Coop", "HolePunch", "Hole punching", "When you host behind CGNAT or two routers: opens the way to friends directly (public STUN).", true, true),
            S(Hosting, "Coop", "PreferHost", "Prefer to host the story", "Your story, missions and enRage world are the shared ones whenever you're in the game.", false, true),
            S(Story, "Gameplay", "Markers", "Host's mission markers on my map", "Where the host's story missions start.", true, false),
            S(Story, "Gameplay", "MissionSteps", "Call the host to a mission marker", "In a mission party, a guest at a marker can call the host over.", true, false),
            S(Story, "Gameplay", "MissionLeash", "Keep guests near in missions", "In the host's story missions, guests can't go more than about 200 m from the host. Set it on the host.", true, false),
            S(Story, "Gameplay", "ReadyCheck", "Ready check before missions", "When you host and get near one of your mission markers, guests are asked if they're coming. You can start anyway.", true, false),
            S(Story, "Gameplay", "Cutscenes", "See the host's cutscenes", "In a mission party, guests see the host's story cutscenes (Off: a black screen while the host watches).", true, false),
            S(Gameplay, "Gameplay", "SharedSlowMotion", "Shared slow motion", "When one player's game slows (Dead Eye and the like), everyone's slows with it. The weapon wheel and satchel stay at normal speed. Everyone needs it on; NoSlowMotion is ignored while this is on.", false, false),
            S(Gameplay, "Gameplay", "HostPauseForAll", "A pause pauses everyone", "When any player opens the pause menu, every player's game pauses too (\"<name> paused the game\").", true, false),
            S(Story, "Gameplay", "CompanionAppearance", "Look like my mission companion", "As a guest, wear the mission companion's face and outfit; your own look returns at the cutscene handoff, mission end or disconnect. Off until it has had a two-PC check.", false, false),
            S(Gameplay, "Gameplay", "FriendlyFire", "Friendly fire", "Partners can shoot and hurt each other; both players need it on.", false, false),
            S(BodyguardTab, "Gameplay", "Bodyguard", "Bodyguards when alone", "Hire gunslingers from the co-op menu while nobody else is in your game. They are saved, can be revived and ride again; they wait while a partner is here.", true, false),
            S(Hud, "Gameplay", "NamesAlways", "Name tags always on", "Show partners' and bodyguards' names all the time instead of on the HUD reveal (Alt / D-pad down).", false, false),
            S(Gameplay, "Gameplay", "SplitAggro", "Enemies go for guests too", "In a fight, the area's enemies go for the guests too, not only the host. Mission enemies only once the fight is on; the law and personal quarrels stay with that player.", true, false),
            S(Gameplay, "Gameplay", "PosseDifficulty", "Harder fights with more partners", "Enemies hit harder and shoot straighter for each partner in the area (up to three). Set it on the host.", false, false),
            S(Gameplay, "Gameplay", "SharedLoot", "Share loot with nearby partners", "A nearby partner gets a matching share of cash you loot in free roam; the person who found it keeps it.", true, false),
            S(Law, "Gameplay", "SharedLaw", "Shared law", "Answer as an accomplice when someone witnesses a nearby partner's crime.", false, false),
            S(Story, "Gameplay", "MissionDialogue", "Partners hear mission dialogue", "In a mission party, guests hear the host's mission dialogue in their own game.", true, false),
            S(AdvWorld, "Gameplay", "Campfires", "Shared campfires", "Wilderness campfires set up by a player show for partners.", true, false),
            S(AdvWorld, "Gameplay", "Explosions", "Shared explosions and fire", "Dynamite and fire reach everyone's game.", true, false),
            S(AdvWorld, "Gameplay", "Brawling", "Shared fist fights", "An NPC fighting a player fights them in every game.", true, false),
            S(AdvWorld, "Gameplay", "Lasso", "Shared lasso", "A lassoed NPC shows on the rope in every game.", true, false),
            S(AdvWorld, "Gameplay", "Talk", "Shared NPC talk", "Greeting, antagonizing or defusing an NPC reaches the real one.", true, false),
            S(Law, "Gameplay", "Law", "Crimes count for who did them", "The law goes after the player who did it.", true, false),
            S(Law, "Gameplay", "LawFilesCheck", "Warn when law mods differ", "Say so when a partner's law files (Crime and Law Rebalance, our tuning) don't match yours.", true, false),
            S(Law, "Gameplay", "Masks", "Masks hide who you are", "A masked crime is booked as an unknown suspect: no bounty on your name, unless someone sees you take the mask off.", true, false),
            S(Law, "Gameplay", "LawRidesIn", "Lawmen ride in", "Outside story missions, lawmen answering a crime appear further away and ride in, instead of spawning right behind you.", true, false),
            S(AdvWorld, "Gameplay", "Doors", "Shared doors", "Doors and broken things match.", true, false),
            S(AdvWorld, "Gameplay", "Trains", "Shared trains", "Trains players drive, and ones the mod didn't know.", true, false),
            S(AdvWorld, "Gameplay", "MiniGames", "Step back for mini-games", "Co-op stands back while you play poker, fish, bathe and the like.", true, false),
            S(Hud, "Visuals", "Names", "Names over players", "Your partners' names over their heads.", true, false),
            S(Hud, "Visuals", "PartnerArrows", "Arrows to partners", "An arrow with their name and distance when a partner is out of view.", true, false),
            S(Hud, "Visuals", "Animations", "Menu animations", "Menus and panels slide and fade in and out.", true, false),
            S(Hud, "Visuals", "NativeUi", "Game-style co-op notes", "Joins, gifts and downs use the game's own right-side notification. Off: the mod's notes box. Only matters while co-op notes are kept off the subtitles.", true, false),
            S(AdvLook, "Visuals", "Aiming", "Partners' aiming and shots", "They raise their gun, and you see and hear their shots.", true, false),
            S(AdvLook, "Visuals", "Horses", "Partners' horses stay put", "Their horse stays where they leave it.", true, false),
            S(AdvLook, "Visuals", "Stance", "Partners' stance", "Crouching, jumping, climbing, swimming, falling, and being drunk.", true, false),
            S(Story, "Visuals", "MissionCard", "Mission complete card", "When the host's story mission is completed, everyone in the mission party sees the time, the money and the kills.", true, false),
            S(Hud, "Visuals", "DownedEffect", "Fading picture when down", "The picture loses colour and darkens as you bleed out.", true, false),
            S(AdvLook, "Visuals", "Carrying", "What partners carry", "Bodies, hogtied people, pelts and carcasses.", true, false),
            S(AdvLook, "Visuals", "Wear", "Partners' wet or dirty clothes", "Wet, dirty or bloody clothes.", true, false),
            S(Hud, "Visuals", "HitFeedback", "Hit markers", "A small marker shows each hit (white) and kill (red, with a sound) in an area another player's game runs.", true, false),
            S(Hud, "Visuals", "Feed", "Keep co-op notes off the subtitles", "Notes show on the right, so the subtitle line stays free for the story. Off: every note uses the subtitle line.", true, false),
            S(AdvLook, "Visuals", "Emotes", "Partners sitting and leaning", "Benches, chairs, rails, campfires and bedrolls.", true, false),
            S(AdvLook, "Visuals", "Actions", "Partners' eating and drinking", "Eating, drinking, smoking and the journal show on their stand-in.", true, false),
            S(Hud, "Convenience", "Controller", "Controller buttons", "Use the co-op menu, its lists and the Y/N questions with a controller: hold RB+Y (half a second, or [Convenience] ControllerMenu) to open the menu; the game's own prompts answer questions and revive partners.", true, false),
            S(Partner, "Convenience", "Waypoint", "Partners' waypoints", "Your partners' map waypoints show on your map.", true, false),
            S(Story, "Convenience", "MissionObjectives", "Host's mission objectives on my map", "In a mission party, where the host's story mission sends you shows on your map too, with a GPS route (needs Waypoint on).", true, false),
            S(Hud, "Convenience", "PartyList", "Party list", "Who's in the session, their health, who's down, how far away.", true, false),
            S(Partner, "Convenience", "RideDouble", "Ride double", "Sit behind a partner on their horse.", true, false),
            S(Partner, "Convenience", "Ping", "Pings", "A 'look here' marker your partners see for 12 s.", true, false),
            S(Partner, "Convenience", "GiveMoney", "Give money", "Hand a partner some of your cash.", true, false),
            S(Partner, "Convenience", "Scoreboard", "Scoreboard", "The session's kills, downs, wins and winnings.", true, false),
            S(Partner, "Convenience", "Spectate", "Watch a partner when down", "Watch a partner while you're down or dead.", true, false),
            S(Partner, "Convenience", "EmoteMenu", "Emotes (wave, tip hat...)", "The mod's emotes. Off: you don't see your partners' either.", true, false),
            S(Hud, "HUD", "PosseHud", "Posse HUD", "Partner health, distance, downed alerts, companion roles and the host's objective, in one panel.", true, false),
            S(Gameplay, "Comfort", "CombatRolls", "Useful dodge rolls", "A roll shrugs off bullets for a moment, and enemies aim worse at you for a second. Not more than once every 1.2 s.", true, false),
            S(Gameplay, "Comfort", "FastLoot", "Faster looting and skinning", "Searching a body and skinning a carcass play at nearly twice the speed. Partners still see you as usual.", true, false),
            S(Gameplay, "Comfort", "HorseWhistleRange", "Your horse hears you from far", "A whistle brings your horse from up to 120 m away, out of sight behind you, instead of only when it is close.", true, false),
            S(Gameplay, "Comfort", "SlowWeaponWear", "Guns wear out slowly", "A gun loses condition a quarter as fast. Cleaning still matters, and still costs what it did.", true, false),
        };

        public static SettingDef Find(string key)
        {
            foreach (var t in Toggles) if (t.Key == key) return t;
            return null;
        }

        /// <summary>One line under a category's name: how many switches, and the first few by name, lower case.</summary>
        public static string Summary(string category)
        {
            int n = 0;
            var names = new System.Collections.Generic.List<string>();
            foreach (var t in Toggles)
            {
                if (t.Category != category) continue;
                n++;
                if (names.Count < 3) names.Add(t.Label.ToLowerInvariant());
            }
            if (category == Profile) n += ProfileRows;
            if (category == Enrage) { n += EnrageRows; names.Add("health on name cards"); names.Add("dead man's card"); }   // the page has no switches
            return n + (n == 1 ? " setting: " : " settings: ") + string.Join(", ", names) + (n > names.Count ? "..." : "");
        }
    }
}
