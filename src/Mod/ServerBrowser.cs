// The in-game server browser (the status key twice, F10 F10, by default): co-op servers on this network
// and rooms listed online, picked with the arrow keys; Enter asks for the
// room's password with the game's own keyboard. Searching runs on a
// background thread; drawing and the keyboard run from the game's tick. F narrows the list to
// names containing what you type (the author: "let's add a search box for the server browser").
// Features add their own rows (0.9.0): ServerBrowser.Extras, one MenuExtra each, registered in CoopScript.Start;
// a row whose label comes back null is hidden for now (e.g. "Join the poker table" when there is none).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using RDR2;
using RDR2.Native;
using RDR2.UI;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    // A row a feature adds to the co-op menu: its label now (null = not shown), what Enter does, and what kind of row it
    // is. The menu model (src/Net/MenuModel.cs) decides from the kind whether the menu stays open: a switch flips in
    // place with the game's tick box, everything else runs and closes it.
    sealed class MenuExtra
    {
        public const string PlayTogether = "Play together", Settings = "Settings";

        /// <summary>Its place in ServerBrowser.Extras, made once: the row's id while this game runs, so the menu can
        /// reopen on the same row after a flip moves the labels around.</summary>
        public readonly RowKind Kind;
        public readonly Func<string> Label;
        public readonly Func<string> Help;      // what it does, for the menu's details panel (null: the label says it)
        public readonly Func<string> Blocked;   // why it can't be used right now (null: it can); greyed with that reason
        public readonly Func<bool> IsOn;        // a switch's value (null on other rows)
        public readonly Action Act;
        public readonly string Section;         // the tab it's listed under
        public readonly string Category;        // a Settings row's page under the Settings tab
        public readonly bool Hold;              // Enter/A must be held for MenuModel.HoldMs before it runs

        MenuExtra(RowKind kind, Func<string> label, Func<string> help, Action act, string section, Func<bool> isOn = null,
                  Func<string> blocked = null, string category = null, bool hold = false)
        {
            Kind = kind; Label = label; Help = help; Act = act; Section = section ?? PlayTogether; IsOn = isOn;
            Blocked = blocked; Category = category; Hold = hold;
        }

        /// <summary>A plain row: it runs and the menu closes.</summary>
        public static MenuExtra Do(Func<string> label, Action act, string section = PlayTogether, Func<string> help = null,
                                   Func<string> blocked = null, bool hold = false, string category = null) =>
            new MenuExtra(RowKind.Action, label, help, act, section, null, blocked, category, hold);

        /// <summary>An on/off row: the tick box flips it and the menu stays open.</summary>
        public static MenuExtra Switch(Func<string> label, Func<bool> isOn, Action flip, string section = PlayTogether,
                                       Func<string> help = null, Func<string> blocked = null, string category = null) =>
            new MenuExtra(RowKind.Switch, label, help, flip, section, isOn, blocked, category);

        /// <summary>A row that opens a picker, the keyboard or a category page.</summary>
        public static MenuExtra Open(Func<string> label, Action act, string section = PlayTogether, Func<string> help = null,
                                     Func<string> blocked = null, string category = null) =>
            new MenuExtra(RowKind.Opener, label, help, act, section, null, blocked, category);

        public string Id(int index) => Section + "#" + index;
    }

    sealed class ServerBrowser
    {
        public static readonly List<MenuExtra> Extras = new List<MenuExtra>();
        public static Func<string> Status;   // one line under the title: connected or not, who's here, whose world this is
        const string Session = "Session", Games = "Games";

        enum Mode { Closed, List, Password, Search }
        const int KeyboardPassword = 2;   // KTEXTTYPE_PASSWORD
        const int KeyboardText = 0;       // KTEXTTYPE_DEFAULT
        const int SearchChars = 64;   // room names, or an address like name.ply.gg:12345

        readonly string _listServer;          // empty: online list off
        readonly Func<Room, bool> _isOwn;     // our own built-in server, left out
        readonly Func<bool> _canHost;         // not running our own server: offer to
        readonly Func<string> _hostPassword;  // our own room's password, offered again
        readonly Func<string> _updateLabel;   // the update row's text, null when there is none
        readonly Action _update;
        readonly Keys _closeKey;
        Mode _mode;
        volatile List<Room> _rooms;
        volatile string _message;   // the Games tab's line: searching, none found, the list is off
        string _note;               // one line above any tab's list (a greyed row's reason), for a few seconds
        long _noteUntil;
        int _selected;
        int _tab;   // index into Tabs
        string _filter = "";
        string _category;   // which Settings page is open (null: the list of pages)
        string _settingsSearch;   // the Settings tab's search text (null: not searching)
        bool _searchSettings;     // the keyboard open now is for settings, not games
        readonly HoldState _hold = new HoldState();   // a risky row's key, held down
        int _holdExtra = -1;
        Keys _scrollKey = Keys.None;                  // an Up/Down held on the keyboard: repeats here, not on the OS repeat
        long _scrollFrom, _scrollAt;
        string _rememberTab, _rememberCategory, _rememberId, _rememberSearch;   // where the menu was when it last closed
        string[] _lastTabs;                                   // the tab strip as drawn last, to keep the open tab by name
        Room _picked;
        string _passwordNote;   // why the password box opened again, shown on it
        long _keyboardSince;

        /// <summary>Whether the Bodyguards tab shows at all (not in someone else's game); CoopScript sets it.</summary>
        public static Func<bool> BodyguardTabShown;

        public ServerBrowser(string listServer, Func<Room, bool> isOwn, Func<bool> canHost, Func<string> hostPassword,
                             Keys closeKey, Func<string> updateLabel, Action update)
        {
            _updateLabel = updateLabel;
            _update = update;
            _closeKey = closeKey;
            _listServer = listServer ?? "";
            _isOwn = isOwn;
            _canHost = canHost;
            _hostPassword = hostPassword;
            _open = this;
        }

        public bool IsOpen => _mode != Mode.Closed;
        public bool Typing => _mode == Mode.Password || _mode == Mode.Search;

        /// <summary>Opens the menu on a tab (the bodyguard key): the menu appears there, on its first row.</summary>
        public void OpenOn(string tab)
        {
            if (!IsOpen) Toggle();
            if (!IsOpen) return;
            var tabs = TabsNow();
            int at = Array.IndexOf(tabs, tab);
            if (at < 0) return;
            _tab = at;
            _selected = FirstIn(tab);
        }

        /// <summary>The menu on screen, for features that open it (there is one per running mod).</summary>
        static ServerBrowser _open;

        public static void OpenOnTab(string tab) => _open?.OpenOn(tab);

        public void Toggle()
        {
            if (IsOpen) { Close(); return; }
            _mode = Mode.List;
            _filter = "";
            _tab = 0;
            SidePanel.Play(SidePanel.Sound.Open);
            Refresh();
            OpenWhereItWas();
        }

        /// <summary>Puts the cursor back where the menu last closed, while that tab, page and row are still there.</summary>
        void OpenWhereItWas()
        {
            if (_rememberTab != null)
            {
                int at = Array.IndexOf(TabsNow(), _rememberTab);
                if (at >= 0) _tab = at;
            }
            _category = _rememberCategory;
            _settingsSearch = _rememberSearch;
            var rooms = _rooms;
            if (rooms == null) return;
            var rows = RowsIn(TabNow);
            var ids = rows.Select(i => RoomId(Extras, rooms[i])).ToList();
            int k = MenuModel.Reselect(ids, _rememberId);
            _selected = k >= 0 && k < rows.Count ? rows[k] : FirstIn(TabNow);
        }

        /// <summary>Forgets where the menu was: a new session starts on Session.</summary>
        public void ForgetPosition()
        {
            _rememberTab = _rememberCategory = _rememberId = _rememberSearch = null;
        }

        /// <summary>Where the menu was when it closed, kept for the next open in this session.</summary>
        void RememberPosition()
        {
            var rooms = _rooms;
            _rememberTab = _tab >= 0 && _tab < TabsNow().Length ? TabNow : null;
            _rememberCategory = _category;
            _rememberSearch = _settingsSearch;
            _rememberId = rooms != null && _selected >= 0 && _selected < rooms.Count ? RoomId(Extras, rooms[_selected]) : null;
        }

        void Close()
        {
            if (_mode == Mode.Password || _mode == Mode.Search) MISC.CANCEL_ONSCREEN_KEYBOARD();
            if (_mode == Mode.List) RememberPosition();
            _hold.Cancel();
            _scrollKey = Keys.None;
            _mode = Mode.Closed;
            _category = null;
            _settingsSearch = null;
            _searchSettings = false;
        }

        static string SafeLabel(Func<string> get, string what, ref int errors)
        {
            try { return get(); }
            catch (Exception e) { errors++; CoopScript.Log($"menu row ({what}): {e.GetType().Name}: {e.Message}"); return null; }
        }

        void Refresh()
        {
            // The menu rows (decided here, on the game's thread) show at once; servers once found.
            var actions = SessionRows();
            int errors = 0;
            actions.AddRange(ExtraRows(ref errors));
            actions.AddRange(CategoryRows());
            _rooms = actions;
            _message = "Searching for games...";
            _selected = FirstIn(TabNow);
            CoopScript.Log($"menu: opened ({actions.Count} rows, {errors} error(s), filter '{_filter}')");
            new Thread(() =>
            {
                var rooms = new List<Room>();
                string note = null;
                try { rooms.AddRange(RoomList.QueryLan(ServerLink.DefaultPort)); } catch (Exception e) { CoopScript.Log("browser LAN: " + e.Message); }
                if (_listServer.Length > 0)
                {
                    try { rooms.AddRange(RoomList.FetchOnline(_listServer).Where(r => r != null)); }
                    catch (Exception e) { note = "Online list unavailable: " + e.Message; CoopScript.Log("browser online: " + e.Message); }
                }
                else note = "Online list is off (ListServer= in RDR2Coop.ini).";
                rooms = rooms.Where(r => !_isOwn(r)).ToList();
                _message = note ?? (rooms.Count == 0 ? "No games found. R looks again." : null);
                _rooms = actions.Concat(rooms).ToList();
            }) { IsBackground = true, Name = "RDR2Coop.Browser" }.Start();
        }

        /// <summary>The Session tab's own rows: the update, and hosting here.</summary>
        List<Room> SessionRows()
        {
            var rows = new List<Room>();
            int errors = 0;
            if (SafeLabel(_updateLabel, "update", ref errors) != null) rows.Add(new Room { Name = "Update", Version = Protocol.Version, Max = 4, Update = true });
            try { if (_canHost()) rows.Add(new Room { Name = "Host your own game here", Version = Protocol.Version, Max = 4, HostHere = true }); }
            catch (Exception e) { errors++; CoopScript.Log($"menu row (host): {e.GetType().Name}: {e.Message}"); }
            return rows;
        }

        /// <summary>Every feature row whose label isn't null now, grouped by tab in the tab strip's order.</summary>
        List<Room> ExtraRows(ref int errors)
        {
            var rows = new List<Room>();
            foreach (var tab in MenuModel.AllTabs)
                for (int i = 0; i < Extras.Count; i++)
                {
                    if (SectionOf(Extras[i].Section) != tab) continue;
                    string label = SafeLabel(Extras[i].Label, $"extra {i}", ref errors);
                    if (label != null) rows.Add(new Room { Name = label, Version = Protocol.Version, Max = 4, Extra = i });
                }
            return rows;
        }

        /// <summary>The Settings tab's pages, as rows: Enter opens one, Back comes out.</summary>
        static List<Room> CategoryRows()
        {
            var rows = new List<Room>();
            foreach (var c in SettingsCatalog.Categories) rows.Add(new Room { Name = c, Category = c, Version = Protocol.Version, Max = 4 });
            return rows;
        }

        /// <summary>A row's id while the menu is open: its extra's, or a room's address. What remembering the cursor
        /// compares.</summary>
        internal static string RoomId(List<MenuExtra> extras, Room r) =>
            r.Category != null ? "page:" + r.Category
            : r.Extra >= 0 && r.Extra < extras.Count ? extras[r.Extra].Id(r.Extra)
            : r.Update ? "update" : r.HostHere ? "host" : "room:" + r.Address + ":" + r.Port;

        // Every feature row's label now, once after a setting changes: the same setting can sit on another tab
        // (friendly fire is in Settings and on Session), whose row kept the text copied when the menu opened.
        // Not read while drawing: the contest row also records what it said, so a stale one can't quit a contest.
        // Every feature row's label and presence again, once after a switch flips: a setting can sit on two tabs
        // (friendly fire is in Settings and on Session), and a row whose feature went away must go with it. The rows
        // are rebuilt, not edited in place, so a row that appears while the menu is open (a bodyguard hired) shows too.
        void RefreshLabels()
        {
            var rooms = _rooms;
            if (rooms == null) return;
            string keepId = _selected >= 0 && _selected < rooms.Count ? RoomId(Extras, rooms[_selected]) : null;
            int errors = 0;
            var rebuilt = SessionRows();
            rebuilt.AddRange(ExtraRows(ref errors));
            rebuilt.AddRange(CategoryRows());
            rebuilt.AddRange(rooms.Where(r => r.Extra < 0 && !r.Update && !r.HostHere && r.Category == null));   // servers found, still listed
            _rooms = rebuilt;
            int at = keepId == null ? -1 : rebuilt.FindIndex(r => RoomId(Extras, r) == keepId);
            _selected = at >= 0 && SectionOf(rebuilt[at]) == TabNow ? at : FirstIn(TabNow);
        }

        /// <summary>A row's feature came or went (a partner left, we disconnected): the open list is rebuilt now, not
        /// on the next open, so a row that no longer applies can't be run.</summary>
        public void RefreshOpen()
        {
            if (IsOpen && _mode == Mode.List) RefreshLabels();
        }

        /// <summary>One line above the list for a few seconds: why a greyed row did nothing.</summary>
        void Note(string text)
        {
            _note = text;
            _noteUntil = Environment.TickCount + 3000;
        }

        // True when the key was for the browser (the game shouldn't act on it).
        public bool OnKey(Keys key)
        {
            if (_mode != Mode.List) return _mode == Mode.Password || _mode == Mode.Search;
            var rooms = Shown();
            switch (key)
            {
                case Keys.Up: if (!ScrollKeyHeld(Keys.Up)) Step(-1); SidePanel.Play(SidePanel.Sound.Up); SidePanel.RowMoved(); return true;
                case Keys.Down: if (!ScrollKeyHeld(Keys.Down)) Step(1); SidePanel.Play(SidePanel.Sound.Down); SidePanel.RowMoved(); return true;
                case Keys.Left: case Keys.Q: SwitchTab(-1); SidePanel.Play(SidePanel.Sound.TabLeft); return true;
                case Keys.Right: case Keys.E: case Keys.Tab: SwitchTab(1); SidePanel.Play(SidePanel.Sound.TabRight); return true;
                case Keys.R: Refresh(); return true;
                case Keys.F:
                    // F is the Games tab's key (find a game) and the Settings tab's (find a setting); the other tabs say
                    // nothing about it in the footer, so F there does nothing instead of jumping to the Games tab.
                    _searchSettings = TabNow == MenuModel.Settings;
                    if (!_searchSettings && TabNow != Games) return true;
                    _mode = Mode.Search;
                    _keyboardSince = Environment.TickCount;
                    // The settings search starts from what's already typed, so it can be narrowed; a game search starts empty.
                    MISC.DISPLAY_ONSCREEN_KEYBOARD(KeyboardText, "", "", _searchSettings ? _settingsSearch ?? "" : "", "", "", "", SearchChars + 1);   // + 1 like ScriptHookRDR2DotNet's GetUserInput
                    return true;
                case Keys.Escape:
                    if (TabNow == MenuModel.Settings && (_category != null || _settingsSearch != null)) { BackToPages(); SidePanel.Play(SidePanel.Sound.Back); return true; }
                    SidePanel.Play(SidePanel.Sound.Back); Close(); return true;
                case Keys.Back:
                    if (TabNow == MenuModel.Settings && (_category != null || _settingsSearch != null)) { BackToPages(); SidePanel.Play(SidePanel.Sound.Back); return true; }
                    return true;
                case Keys.Enter:
                    SidePanel.Play(SidePanel.Sound.Select);
                    if (rooms == null || _selected < 0 || _selected >= rooms.Count || SectionOf(rooms[_selected]) != TabNow) return true;
                    var room = rooms[_selected];
                    if (room.Category != null) { _category = room.Category; SidePanel.PageChanged(1); _selected = FirstIn(TabNow); return true; }   // a Settings page opens in place
                    if (room.Extra >= 0 && room.Extra < Extras.Count)
                    {
                        var extra = Extras[room.Extra];
                        string why = null;
                        try { why = extra.Blocked?.Invoke(); } catch (Exception e) { CoopScript.Log("menu blocked: " + e.Message); }
                        var what = MenuModel.Activate(extra.Kind, why != null, extra.Hold);
                        if (what == Activation.Blocked) { SidePanel.Play(SidePanel.Sound.Back); Note(why); return true; }
                        if (what == Activation.HoldStart)
                        {
                            _holdExtra = room.Extra;
                            _hold.Begin(extra.Id(room.Extra), Environment.TickCount);
                            return true;
                        }
                        if (!MenuModel.KeepsOpen(what, false)) Close();
                        RunAction(extra.Act, $"extra {room.Extra}");
                        if (what == Activation.Flip)
                        {
                            bool on = false;
                            try { on = extra.IsOn != null && extra.IsOn(); } catch (Exception) { }
                            SidePanel.Flipped();
                            SidePanel.Play(on ? SidePanel.Sound.Select : SidePanel.Sound.Back);   // the game's own menu sounds, one per direction
                            RefreshLabels();
                        }
                        return true;
                    }
                    if (room.Update) { RunAction(_update, "update"); return true; }
                    if (!room.HostHere && room.Version != Protocol.Version) { _message = $"'{room.Name}' runs another co-op version (protocol {room.Version}, yours {Protocol.Version})."; return true; }
                    if (!room.HostHere && room.Players >= room.Max) { _message = $"'{room.Name}' is full."; return true; }
                    _picked = room;
                    _passwordNote = null;
                    _mode = Mode.Password;
                    _keyboardSince = Environment.TickCount;
                    // Empty, never prefilled: a hidden prefilled password got typed in a second time.
                    MISC.DISPLAY_ONSCREEN_KEYBOARD(KeyboardPassword, "", "", "", "", "", "", 64);
                    return true;
            }
            return false;
        }

        // Every tick while open. A room to join (and its password) once picked, else null.
        public Room Tick(string fallbackPassword, out string password)
        {
            password = null;
            if (_mode == Mode.List)
            {
                PAD.DISABLE_ALL_CONTROL_ACTIONS(0);
                TickHold();
                TickScroll();
                Draw();
                return null;
            }
            if (_mode == Mode.Search) { TickSearch(); return null; }
            if (_mode != Mode.Password) return null;
            // The game's keyboard only shows built-in text as its title: ours goes above it.
            DrawLines(new List<(string, Color)>
            {
                _picked.HostHere ? ("Password for your game", Color.FromArgb(255, 200, 40, 40))
                                 : ($"Room password for '{_picked.Name}'", Color.FromArgb(255, 200, 40, 40)),
                (_picked.HostHere ? (string.IsNullOrEmpty(_hostPassword()) ? "Type one (tell your friends), then Enter (Esc goes back)"
                                                                           : "Enter keeps your saved one, or type a new one (Esc goes back)")
                                  : _passwordNote ?? "Type it, then Enter to join (Esc goes back to the list)", Color.White),
            });
            int status = MISC.UPDATE_ONSCREEN_KEYBOARD();
            if (status == 1)
            {
                password = MISC.GET_ONSCREEN_KEYBOARD_RESULT() ?? "";
                if (!_picked.HostHere && IsAddressAgain(password, _picked))
                {
                    // The address typed a second time: the box asks for the room's password, not where the room is.
                    _passwordNote = "That was the address again: now type the room's PASSWORD (ask the host), then Enter";
                    password = null;
                    _keyboardSince = Environment.TickCount;
                    MISC.DISPLAY_ONSCREEN_KEYBOARD(KeyboardPassword, "", "", "", "", "", "", 64);
                    return null;
                }
                _mode = Mode.Closed;
                return _picked;
            }
            if (status == 2) { _mode = Mode.List; return null; }   // cancelled
            if (status == 3 && Environment.TickCount - _keyboardSince > 1000)
            {
                // The game's keyboard didn't open: use the password from the settings file.
                CoopScript.Log("browser: on-screen keyboard unavailable, using the ini password");
                password = fallbackPassword;
                _mode = Mode.Closed;
                return _picked;
            }
            return null;
        }

        internal static bool IsAddressAgain(string typed, Room picked) =>
            JoinAddress.TrySplit(typed, picked.Port, out string h, out _) && string.Equals(h, picked.Address, StringComparison.OrdinalIgnoreCase);

        // The search keyboard: what's typed becomes the filter (empty shows everything again).
        void TickSearch()
        {
            if (_searchSettings) { TickSettingsSearch(); return; }
            DrawLines(new List<(string, Color)>
            {
                ("Find a game by name, or join by address", Color.FromArgb(255, 200, 40, 40)),
                ("Type part of its name, or the address the host gave you (like name.ply.gg:12345 or 100.x.y.z), then Enter (Esc goes back)", Color.White),
            });
            int status = MISC.UPDATE_ONSCREEN_KEYBOARD();
            if (status == 1)
            {
                string typed = RoomList.CleanSearch(MISC.GET_ONSCREEN_KEYBOARD_RESULT(), SearchChars);
                if (JoinAddress.IsBareNumber(typed))
                {
                    // Players typed "27460", "1111" or a Playit port alone, and it was called as an address for minutes.
                    CoopScript.Log("browser: typed only a number: " + typed);
                    CoopScript.Say(JoinAddress.BareNumberNote(typed));
                    typed = "";
                }
                if (JoinAddress.LooksLikeAddress(typed) && JoinAddress.TrySplit(typed, ServerLink.DefaultPort, out string host, out int port))
                {
                    // An address (Playit, Tailscale, port forwarding): straight to its password, no list needed.
                    _picked = new Room { Name = JoinAddress.Format(host, port), Address = host, Port = port, Version = Protocol.Version, Max = 99 };
                    CoopScript.Log("browser: joining by address " + _picked.Name);
                    _passwordNote = null;
                    _mode = Mode.Password;
                    _keyboardSince = Environment.TickCount;
                    MISC.DISPLAY_ONSCREEN_KEYBOARD(KeyboardPassword, "", "", "", "", "", "", 64);
                    return;
                }
                _filter = typed;
                var tabsFound = TabsNow();
                _tab = Math.Max(0, Array.IndexOf(tabsFound, Games));   // a search is for games
                _selected = FirstIn(TabNow);
                _mode = Mode.List;
            }
            else if (status == 2) _mode = Mode.List;   // cancelled: the filter stays as it was
            else if (status == 3 && Environment.TickCount - _keyboardSince > 1000) { _message = "The game's keyboard didn't open."; _mode = Mode.List; }
        }

        List<Room> Shown() => RoomList.Filter(_rooms ?? new List<Room>(), _filter);

        // The Settings tab's own search keyboard: what's typed becomes the search page ("Search: law").
        void TickSettingsSearch()
        {
            DrawLines(new List<(string, Color)>
            {
                ("Find a setting", Color.FromArgb(255, 200, 40, 40)),
                ("Type part of its name or what it does, then Enter (Esc goes back)", Color.White),
            });
            int status = MISC.UPDATE_ONSCREEN_KEYBOARD();
            if (status == 1)
            {
                string typed = SettingsTab.Clean(MISC.GET_ONSCREEN_KEYBOARD_RESULT(), SearchChars);
                if (typed.Length == 0) { _settingsSearch = null; _mode = Mode.List; _searchSettings = false; BackToPages(); return; }   // nothing typed: back to the pages
                _settingsSearch = typed;
                _category = null;
                SidePanel.PageChanged(1);
                _selected = FirstIn(TabNow);
                _mode = Mode.List;
                _searchSettings = false;
            }
            else if (status == 2) { _mode = Mode.List; _searchSettings = false; }   // cancelled: the page or search stays as it was
            else if (status == 3 && Environment.TickCount - _keyboardSince > 1000) { Note("The game's keyboard didn't open."); _mode = Mode.List; _searchSettings = false; }
        }

        // The menu's tabs, left to right; each row sits in the one SectionOf names. Which of them show is decided by
        // src/Net/MenuModel.cs from what each holds (27 Oct: no "Play together" tab: the mod's own mini-games are gone
        // from the menu; the partner actions that still say PlayTogether are listed under Session).
        /// <summary>Whether the Cheats and Debug tabs show at all (the host, or solo); CheatsTab sets it.</summary>
        public static Func<bool> CheatTabShown;

        string[] TabsNow()
        {
            int found = 0;
            var rooms = _rooms;
            if (rooms != null) foreach (var r in rooms) if (MenuModel.ServerRoom(r)) found++;
            bool games = MenuModel.GamesShown(_listServer.Length > 0, found, _filter);
            bool bodyguards = BodyguardTabShown != null && BodyguardTabShown();
            bool cheats = CheatTabShown?.Invoke() != false;
            return MenuModel.VisibleTabs(games, bodyguards, cheats);
        }

        /// <summary>The tab on screen now; clamped, because a tab can go away under the cursor.</summary>
        string TabNow { get { var t = TabsNow(); return t[_tab < t.Length ? _tab : 0]; } }

        static string SectionOf(string section) => section == null || section == MenuExtra.PlayTogether ? Session : section;

        static string SectionOf(Room r) => r.Update || r.HostHere ? Session
            : r.Category != null ? MenuModel.Settings
            : r.Extra >= 0 && r.Extra < Extras.Count ? SectionOf(Extras[r.Extra].Section) : Games;

        /// <summary>The Settings page a row belongs on: a page row is its own, an extra's is what it registered with.</summary>
        string CategoryOf(Room r) => r.Category ?? (r.Extra >= 0 && r.Extra < Extras.Count ? Extras[r.Extra].Category : null);

        // rooms: the list the caller draws from (the server search swaps _rooms from its own thread: a list read again
        // here could be shorter, and drawing it threw "index out of range", a tester's game 30 Oct).
        List<int> RowsIn(string tab, List<Room> rooms = null)
        {
            rooms = rooms ?? Shown();
            var rows = new List<int>();
            for (int i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                if (SectionOf(r) != tab) continue;
                // The Settings tab is a list of pages until you open one; then it is that page's rows, or a search's.
                if (tab == MenuModel.Settings && !RowOnSettings(r)) continue;
                rows.Add(i);
            }
            return rows;
        }

        int FirstIn(string tab) { var rows = RowsIn(tab); return rows.Count > 0 ? rows[0] : -1; }

        /// <summary>Whether a Settings row shows now: a page row in the list of pages, a setting on its page, or
        /// every setting that matches the search.</summary>
        bool RowOnSettings(Room r)
        {
            string page = CategoryOf(r);
            if (_settingsSearch == null) return MenuModel.RowOnPage(page, r.Category != null, _category);
            if (r.Extra < 0 || r.Extra >= Extras.Count) return false;
            string label = null, help = null;
            try { label = Extras[r.Extra].Label?.Invoke(); help = Extras[r.Extra].Help?.Invoke(); }
            catch (Exception e) { CoopScript.Log("menu search: " + e.Message); }
            return MenuModel.RowOnSearch(page, r.Category != null, MenuModel.SettingMatches(_settingsSearch, label, help, page));
        }

        void Step(int by)
        {
            var rows = RowsIn(TabNow);
            if (rows.Count == 0) { _selected = -1; return; }
            int at = rows.IndexOf(_selected);
            _selected = rows[at < 0 ? 0 : (at + by + rows.Count) % rows.Count];
        }

        /// <summary>A keyboard Up/Down press: the first one steps, the rest are the OS repeating and are ignored, so
        /// the menu's own faster repeat takes over from TickScroll.</summary>
        bool ScrollKeyHeld(Keys key)
        {
            if (_scrollKey == key) return true;
            _scrollKey = key;
            _scrollFrom = Environment.TickCount;
            _scrollAt = _scrollFrom + PadMap.RepeatDelayMs;
            return false;
        }

        /// <summary>A held keyboard Up/Down scrolling by itself, faster after 1.5 s. Called every tick while open.</summary>
        void TickScroll()
        {
            if (_scrollKey == Keys.None) return;
            bool down = keyDown(Keys.Down), up = keyDown(Keys.Up);
            if (!down && !up) { _scrollKey = Keys.None; return; }
            long now = Environment.TickCount;
            if (now < _scrollAt) return;
            var rows = RowsIn(TabNow);
            if (rows.Count == 0) return;
            int at = rows.IndexOf(_selected);
            int next = at < 0 ? 0 : (at + (down ? 1 : -1) + rows.Count) % rows.Count;
            _selected = rows[next];
            int step = MenuModel.RepeatEveryMs(now - _scrollFrom);
            _scrollAt += step;
            if (at >= 0 && (at == 0 && !down || at == rows.Count - 1 && down) && rows.Count > 1) _scrollAt += step;   // wrapping waits a beat
        }

        /// <summary>Whether the hold row's Enter (or the pad's A) is down now.</summary>
        bool HoldKeyDown() => keyDown(Keys.Enter) || PadInput.Down(eInputType.FrontendAccept);

        // The physical key state (Windows), not our event stream: a key-up can be missed while the game owns input,
        // and a missed one left the list scrolling by itself.
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int vk);

        bool keyDown(Keys key)
        {
            try { return (GetAsyncKeyState((int)key) & 0x8000) != 0; }
            catch (Exception) { return false; }
        }

        /// <summary>The hold filling while its key stays down; runs the row once it is full.</summary>
        void TickHold()
        {
            if (_hold.RowId == null) return;
            if (_hold.Done(_hold.RowId, HoldKeyDown(), Environment.TickCount))
            {
                int i = _holdExtra;
                _hold.Cancel();
                Close();
                if (i >= 0 && i < Extras.Count) RunAction(Extras[i].Act, $"extra {i}");
            }
        }

        void SwitchTab(int by)
        {
            var tabs = TabsNow();
            _tab = (_tab + by + tabs.Length) % tabs.Length;
            _category = null;
            _settingsSearch = null;
            _searchSettings = false;
            SidePanel.PageChanged(by);
            _selected = FirstIn(tabs[_tab]);
        }

        /// <summary>Out of a Settings page or a search, with the cursor on the page you came from.</summary>
        void BackToPages()
        {
            string was = _category;
            _category = null;
            _settingsSearch = null;
            SidePanel.PageChanged(-1);
            var rooms = _rooms;
            _selected = -1;
            if (rooms != null)
                for (int i = 0; i < rooms.Count; i++)
                    if (rooms[i].Category == was) { _selected = i; break; }
            if (_selected < 0) _selected = FirstIn(MenuModel.Settings);
        }

        // The list is drawn by src/Mod/SidePanel.cs: a 400 px panel against the left edge, in the game's own
        // materials (its ink brush, header plaque, selection box and arrows, title and body fonts).


        static void RunAction(Action act, string what)
        {
            try { act?.Invoke(); }
            catch (Exception e) { CoopScript.Log($"menu action ({what}): {e.GetType().Name}: {e.Message}"); }
        }

        void Draw()
        {
            try { DrawList(); }
            catch (Exception e) { CoopScript.LogError($"menu draw: {e.GetType().Name}: {e.Message}"); Close(); }
        }

        void DrawList()
        {
            var rooms = Shown();
            SidePanel.Begin();
            try
            {
                SidePanel.Header("Co-op");
                string line = null;
                try { line = Status?.Invoke(); } catch (Exception e) { CoopScript.Log("menu status: " + e.Message); }
                SidePanel.Status(line);
                var tabs = TabsNow();
                if (_lastTabs != null && _lastTabs.Length != tabs.Length) _tab = MenuModel.TabAfterChange(_lastTabs, _tab, tabs);
                _lastTabs = tabs;
                if (_tab >= tabs.Length) _tab = 0;
                SidePanel.Tabs(tabs, _tab, tabs[_tab] == MenuModel.Settings
                    ? _settingsSearch != null ? "Settings: Search: " + _settingsSearch : _category != null ? "Settings: " + _category : null
                    : null);

                var rows = RowsIn(tabs[_tab], rooms);
                if (_note != null && Environment.TickCount > _noteUntil) _note = null;
                if (_note != null) SidePanel.Note(_note);
                if (tabs[_tab] == Games)
                {
                    if (_filter.Length > 0) SidePanel.Note($"Showing names with \"{_filter}\". Press {PadInput.Label("F", "X")} to change it.");
                    if (_message != null) SidePanel.Note(_message);
                }
                if (tabs[_tab] == MenuModel.Settings)
                {
                    if (_settingsSearch != null) SidePanel.Note($"Showing settings with \"{_settingsSearch}\". Press {PadInput.Label("F", "X")} to change it.");
                    else if (_category == null) SidePanel.Note($"Press {PadInput.Label("F", "X")} to search every setting.");
                    if (rows.Count == 0 && _settingsSearch != null) SidePanel.Note($"Nothing matches \"{_settingsSearch}\".");
                }
                if (rows.Count == 0 && _filter.Length == 0 && _message == null && _settingsSearch == null)
                    SidePanel.Note(tabs[_tab] == Session ? "Nothing to do here right now." : "Nothing here yet.");

                int at = Math.Max(0, rows.IndexOf(_selected));
                var (first, last) = SidePanel.BeginList(at, rows.Count);
                for (int k = first; k < last; k++)
                {
                    var r = rooms[rows[k]];
                    bool chosen = rows[k] == _selected;
                    var (name, value) = Label(r);
                    bool? tick = Tick(r);
                    SidePanel.Row(name, value, chosen ? SidePanel.RowState.Chosen : State(r), tick);
                }

                // What the chosen row does: the chosen row is always in the window, so it is in the list above it.
                if (_selected >= 0 && _selected < rooms.Count && SectionOf(rooms[_selected]) == tabs[_tab])
                {
                    var (title, body) = Details(rooms[_selected]);
                    SidePanel.Details(title, body);
                }

                var keys = new List<(string what, string key)> { ("Select", PadInput.Label("ENTER", "A")) };
                if (tabs[_tab] == Games) { keys.Add(("Find a game", PadInput.Label("F", "X"))); keys.Add(("Look again", PadInput.Label("R", "Y"))); }
                if (tabs[_tab] == MenuModel.Settings) keys.Add(("Find a setting", PadInput.Label("F", "X")));
                keys.Add(("Close", PadInput.Label(_closeKey.ToString(), "B")));
                SidePanel.Footer(keys, BuildInfo.Version + " - RDR2 Redux");
            }
            finally { SidePanel.End(); }
        }

        // A row's name and its value: servers read "name" and "players/max"; every feature row is just its name, a
        // switch's value being its tick box.
        (string name, string value) Label(Room r)
        {
            if (r.Update) return ("Update", null);
            if (r.HostHere) return ("Host your own game here", null);
            if (r.Category != null) return (r.Category + " ...", null);
            string name = r.Name ?? "";
            if (r.Extra >= 0 && r.Extra < Extras.Count)
            {
                // A switch is just its name and its tick box; a text row still reads "label: value" with the value on
                // the right, the way it was written when the menu opened.
                if (Extras[r.Extra].Kind == RowKind.Switch) return (name, null);
                var (label, value) = MenuLayout.Split(name);
                return (label, value);
            }
            return (name, $"{r.Players}/{r.Max}");
        }

        /// <summary>A switch's tick box, on any tab: null for every other row.</summary>
        static bool? Tick(Room r)
        {
            if (r.Extra < 0 || r.Extra >= Extras.Count) return null;
            var extra = Extras[r.Extra];
            if (extra.Kind != RowKind.Switch || extra.IsOn == null) return null;
            try { return extra.IsOn(); }
            catch (Exception e) { CoopScript.Log("menu switch: " + e.Message); return null; }
        }

        static bool Blocked(Room r, out string why)
        {
            why = null;
            if (r.Extra < 0 || r.Extra >= Extras.Count) return false;
            try { why = Extras[r.Extra].Blocked?.Invoke(); } catch (Exception e) { CoopScript.Log("menu blocked: " + e.Message); }
            return why != null;
        }

        static SidePanel.RowState State(Room r)
        {
            if (r.Update) return SidePanel.RowState.Alert;
            if (r.Extra >= 0)
            {
                string why = null;
                return Blocked(r, out why) ? SidePanel.RowState.Off : SidePanel.RowState.Normal;
            }
            if (r.HostHere) return SidePanel.RowState.Normal;
            return r.Version != Protocol.Version || r.Players >= r.Max ? SidePanel.RowState.Off : SidePanel.RowState.Normal;
        }

        // The chosen row's title and what it does.
        // A row's name as a heading: before any ": state" or "(note)". SidePanel.Details cuts it to the panel.
        static string Short(string name)
        {
            name = name ?? "";
            int cut = name.IndexOfAny(new[] { ':', '(' });
            return (cut > 0 ? name.Substring(0, cut) : name).Trim();
        }

        (string title, string body) Details(Room r)
        {
            if (r.Update) return ("Update", "Downloads the new version (only ones signed by the mod), keeps your settings, and loads it for you.");
            if (r.HostHere) return ("Host here", "Start your own co-op game on this PC: your story, your world. Friends join you from their co-op menu (give them the password).");
            if (r.Category != null) return (r.Category, SettingsCatalog.Summary(r.Category));
            if (r.Extra >= 0 && r.Extra < Extras.Count)
            {
                string help = null;
                try { help = Extras[r.Extra].Help?.Invoke(); } catch (Exception e) { CoopScript.Log("menu help: " + e.Message); }
                string why = null;
                Blocked(r, out why);
                string body = why != null ? why + "\n" + (help ?? "") : (help ?? r.Name);
                if (Extras[r.Extra].Hold) body += " Hold " + PadInput.Label("Enter", "A") + " for a second.";
                if (_settingsSearch != null && CategoryOf(r) != null) body += "\nIt's on the " + CategoryOf(r) + " page.";
                return (Short(r.Name), body);
            }
            string where = r.Lan ? "on your home network" : "online";
            string can = r.Version != Protocol.Version ? $"It runs another co-op version (protocol {r.Version}, yours {Protocol.Version}): you can't join it."
                       : r.Players >= r.Max ? "It's full right now."
                       : PadInput.Label("Enter joins it (you'll be asked for the room's password).", "A joins it (you'll be asked for the room's password).");
            string name = r.Name ?? "";
            return (name, $"{r.Players} of {r.Max} players, {where}.\n{can}");
        }

        // The password and search screens: the same panel, a title and a line or two above the game's keyboard.
        void DrawLines(List<(string text, Color color)> lines)
        {
            SidePanel.Begin();
            try
            {
                SidePanel.Header("Co-op");
                if (lines.Count > 0) SidePanel.Status(lines[0].text);
                for (int i = 1; i < lines.Count; i++) SidePanel.Note(lines[i].text);
            }
            finally { SidePanel.End(); }
        }
    }
}
