// The co-op menu's rules, with no game in them (0.11.0 menu overhaul): which tabs show, which rows a tab holds, what
// Enter does to a row and whether the menu stays open, where the cursor goes when a row goes away, the hold that runs a
// risky action, and how fast a held Up/Down scrolls. src/Mod/ServerBrowser.cs draws and routes keys through this;
// tests/NetTests.cs covers it without the game.
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public enum RowKind { Switch, Action, Opener }

    /// <summary>What Enter on a row leads to (ServerBrowser.OnKey decides what that runs).</summary>
    public enum Activation { None, Flip, Run, Open, Blocked, HoldStart }

    public static class MenuModel
    {
        // The tabs' names, left to right. A tab's rows carry the name in MenuExtra.Section.
        public const string Session = "Session", Bodyguards = "Bodyguards", Games = "Games", Settings = "Settings",
                            Misc = "Misc", Cheats = "Cheats", Debug = "Debug";
        public static readonly string[] AllTabs = { Session, Bodyguards, Games, Settings, Misc, Cheats, Debug };

        /// <summary>How long a risky action's key is held before it runs.</summary>
        public const int HoldMs = 1000;
        /// <summary>Held this long, a held Up/Down scrolls at RepeatFastEveryMs instead of PadMap.RepeatEveryMs.</summary>
        public const int RepeatFastAfterMs = 1500, RepeatFastEveryMs = 50;

        /// <summary>The Games tab shows when it has something to list: the online list, a LAN game, or a search.</summary>
        public static bool GamesShown(bool onlineListOn, int roomsFound, string filter) =>
            onlineListOn || roomsFound > 0 || !string.IsNullOrEmpty(filter);

        /// <summary>Every tab to show now, in AllTabs order.</summary>
        public static string[] VisibleTabs(bool games, bool bodyguards, bool cheats)
        {
            var tabs = new List<string>(AllTabs.Length);
            foreach (var t in AllTabs)
            {
                if (t == Games && !games) continue;
                if (t == Bodyguards && !bodyguards) continue;
                if ((t == Cheats || t == Debug) && !cheats) continue;
                tabs.Add(t);
            }
            return tabs.ToArray();
        }

        /// <summary>The tab to open after the tab strip changed: the same one by name, else Session.</summary>
        public static int TabAfterChange(string[] before, int at, string[] after)
        {
            string was = at >= 0 && before != null && at < before.Length ? before[at] : null;
            int now = was == null ? -1 : Array.IndexOf(after, was);
            if (now >= 0) return now;
            int session = Array.IndexOf(after, Session);
            return session >= 0 ? session : 0;
        }

        /// <summary>The row to put the cursor on: the remembered one by id, else the first; -1 when there are none.</summary>
        public static int Reselect(IList<string> rowIds, string rememberedId)
        {
            if (rowIds == null || rowIds.Count == 0) return -1;
            if (!string.IsNullOrEmpty(rememberedId))
                for (int i = 0; i < rowIds.Count; i++) if (rowIds[i] == rememberedId) return i;
            return 0;
        }

        /// <summary>What Enter does to a row of this kind.</summary>
        public static Activation Activate(RowKind kind, bool blocked, bool hold)
        {
            if (blocked) return Activation.Blocked;
            if (kind == RowKind.Switch) return Activation.Flip;
            if (kind == RowKind.Opener) return Activation.Open;
            return hold ? Activation.HoldStart : Activation.Run;
        }

        /// <summary>Whether the menu stays open after the press. A setting flips in place; a category page is still
        /// the menu, but a picker or the keyboard takes it over.</summary>
        public static bool KeepsOpen(Activation a, bool opensCategory) =>
            a == Activation.Flip || a == Activation.None || a == Activation.Blocked || (a == Activation.Open && opensCategory);

        /// <summary>A row that is a real game to join, not one of the menu's own rows: what the Games tab counts.</summary>
        public static bool ServerRoom(Room r) => r != null && !r.Update && !r.HostHere && r.Category == null && r.Extra < 0;

        /// <summary>Whether a Settings row shows in the tab now: a page's own row only in the list of pages, a setting
        /// only on its page.</summary>
        public static bool RowOnPage(string category, bool isPageRow, string openPage) =>
            isPageRow ? openPage == null : category != null && category == openPage;

        /// <summary>Whether a Settings row shows in the search page: a setting, in a page, whose name or help
        /// matches. The page rows themselves and rows with no page never show.</summary>
        public static bool RowOnSearch(string category, bool isPageRow, bool matches) => !isPageRow && category != null && matches;

        /// <summary>A setting matches a search when every word typed appears in its name, what it does, or its page's
        /// name, in any order and any case. Nothing typed matches nothing.</summary>
        public static bool SettingMatches(string query, string label, string help, string page)
        {
            if (string.IsNullOrWhiteSpace(query)) return false;
            string all = (label ?? "") + "\n" + (help ?? "") + "\n" + (page ?? "");
            foreach (var word in query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))   // null: any whitespace
                if (all.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        /// <summary>How often a held Up/Down scrolls, in ms, after being held heldMs.</summary>
        public static int RepeatEveryMs(long heldMs) => heldMs >= RepeatFastAfterMs ? RepeatFastEveryMs : PadMap.RepeatEveryMs;
    }

    /// <summary>A risky row's hold: the same row, the key kept down, for MenuModel.HoldMs. Letting go or moving off the
    /// row cancels it. Step it once a frame from the menu's tick.</summary>
    public sealed class HoldState
    {
        string _rowId;
        long _since;
        bool _fired;

        public string RowId => _rowId;

        /// <summary>Starts the hold. Starting it again on the same row (the keyboard repeating Enter) changes nothing,
        /// so the 1 s counts from the first press.</summary>
        public void Begin(string rowId, long now)
        {
            if (_rowId == rowId && !_fired) return;
            _rowId = rowId; _since = now; _fired = false;
        }

        public void Cancel() { _rowId = null; _fired = false; }

        /// <summary>0 to 1 while held, 0 when idle: what the ring around the key fills with.</summary>
        public float Progress(long now) =>
            _rowId == null ? 0f : Math.Max(0f, Math.Min(1f, (now - _since) / (float)MenuModel.HoldMs));

        /// <summary>True once, when the key has been held long enough on the same row. A key that is up cancels.</summary>
        public bool Done(string rowId, bool keyDown, long now)
        {
            if (_rowId == null || rowId != _rowId) return false;
            if (!keyDown) { Cancel(); return false; }
            if (_fired || now - _since < MenuModel.HoldMs) return false;
            _fired = true;
            return true;
        }
    }
}
