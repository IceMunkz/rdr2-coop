// The co-op menu (the status key twice, F10 F10, by default), in the game's pause-menu style, three tabs:
// Players: who's here and how they are, then the things people use together (invite a friend, the host's
//          "friends join your missions" switch, emote, ping, give money, watch a partner, the host's poker table);
// Join:    join with a code (the community installer's address:port/password), host your own game again, and
//          co-op games found on this network (and the online list, where it's on);
// More:    the rarely used rest (keys, updates where a build has them, support).
// Picked with the arrow keys, Q/E switch tabs; Enter on a game asks for its password with the game's own
// keyboard. Searching runs on a background thread; drawing and the keyboard run from the game's tick. F narrows
// the list to names containing what you type. Features add their own rows (0.9.0): ServerBrowser.Extras, one
// MenuExtra each, registered in CoopScript.Start; a row whose label comes back null is hidden for now (e.g.
// "Take a seat at the poker table" when there is none), and one with no action only explains (Enter does nothing).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using RDR2.Native;
using RDR2.UI;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    // A row a feature adds to the co-op menu: its label now (null = not shown) and what Enter does (the menu closes first).
    sealed class MenuExtra
    {
        public const string PlayTogether = CoopMenu.Players, More = CoopMenu.More, Join = CoopMenu.Join, Settings = CoopMenu.Settings;
        public readonly Func<string> Label;
        public readonly Action Act;          // null: an explanation only, Enter does nothing
        public readonly string Section;   // the tab it's listed under
        public readonly Func<string> Help;  // what it does, for the menu's details panel (null: the label says it)
        public readonly bool Top;   // listed first in its tab (Players: above the mission switch)
        public readonly bool KeepOpen;      // Enter acts and the menu stays open, the row's label redrawn (an on/off setting; from upstream 0.9.0-beta.8.13)
        public bool Header { get; private set; }   // a group's heading (Settings): drawn, never picked
        public Func<bool> Urgent;           // drawn in the alert colour while true (Help: what fits right now)
        public MenuExtra(Func<string> label, Action act, string section = PlayTogether, Func<string> help = null, bool top = false, bool keepOpen = false)
        { Label = label; Act = act; Section = section; Help = help; Top = top; KeepOpen = keepOpen; }

        /// <summary>A heading over a group of rows in a tab.</summary>
        public static MenuExtra Heading(string text, string section) => new MenuExtra(() => text, null, section) { Header = true };
        /// <summary>A heading whose text can change, or go (null) with nothing under it.</summary>
        public static MenuExtra Heading(Func<string> text, string section) => new MenuExtra(text, null, section) { Header = true };
    }

    sealed class ServerBrowser
    {
        public static readonly List<MenuExtra> Extras = new List<MenuExtra>();
        public static Func<string> Status;   // one line under the title: hosting, in whose game, or connecting
        public static Func<IList<PlayerCard>> People;   // the Players tab's top: one card per player (src/Net/PlayerCard.cs)

        enum Mode { Closed, List, Password, Search, Code }
        const int KeyboardPassword = 2;   // KTEXTTYPE_PASSWORD
        const int KeyboardText = 0;       // KTEXTTYPE_DEFAULT
        const int SearchChars = 30, CodeChars = 80;

        readonly string _listServer;          // empty: online list off
        readonly Func<Room, bool> _isOwn;     // our own built-in server, left out
        readonly Func<bool> _canHost;         // not running our own server: offer to
        readonly Func<string> _hostPassword;  // our own room's password, offered again
        readonly Func<string> _partyLabel;    // the mission party row's text, null when we don't host
        readonly Func<string> _updateLabel;   // the update row's text, null when there is none
        readonly Action _update;
        readonly Action _toggleParty;
        readonly Keys _closeKey;
        Mode _mode;
        volatile List<Room> _rooms;
        volatile string _message;
        int _selected;
        int _tab;   // index into Tabs
        string _filter = "";
        Room _picked;
        string _codePassword;   // a join code's password, for the room it named
        Room _pasted;           // a room from the copied join code, joined on the next tick
        long _keyboardSince;

        public ServerBrowser(string listServer, Func<Room, bool> isOwn, Func<bool> canHost, Func<string> hostPassword,
                             Func<string> partyLabel, Action toggleParty, Keys closeKey, Func<string> updateLabel, Action update)
        {
            _partyLabel = partyLabel;
            _updateLabel = updateLabel;
            _update = update;
            _toggleParty = toggleParty;
            _closeKey = closeKey;
            _listServer = listServer ?? "";
            _isOwn = isOwn;
            _canHost = canHost;
            _hostPassword = hostPassword;
        }

        public bool IsOpen => _mode != Mode.Closed;

        public void Toggle()
        {
            if (IsOpen) { Close(); return; }
            _mode = Mode.List;
            _filter = "";
            _tab = 0;
            Refresh();
        }

        void Close()
        {
            if (_mode == Mode.Password || _mode == Mode.Search || _mode == Mode.Code) MISC.CANCEL_ONSCREEN_KEYBOARD();
            _mode = Mode.Closed;
        }

        static string SafeLabel(Func<string> get, string what, ref int errors)
        {
            try { return get(); }
            catch (Exception e) { errors++; CoopScript.Log($"menu row ({what}): {e.GetType().Name}: {e.Message}"); return null; }
        }

        void Refresh()
        {
            // The menu rows (decided here, on the game's thread) show at once; servers once found.
            var actions = new List<Room>();
            int errors = 0;
            foreach (var section in CoopMenu.Tabs)   // grouped by tab, in the order registered (the Top ones, then the party switch, then the rest)
                foreach (bool top in new[] { true, false })
                {
                    if (section == CoopMenu.Players && !top && SafeLabel(_partyLabel, "party", ref errors) != null)
                        actions.Add(new Room { Name = "Friends join your missions", Version = Protocol.Version, Max = 4, Party = true });
                    for (int i = 0; i < Extras.Count; i++)
                    {
                        if (TabOfExtra(i) != section || Extras[i].Top != top) continue;
                        string label = SafeLabel(Extras[i].Label, $"extra {i}", ref errors);
                        if (label != null) actions.Add(new Room { Name = label, Version = Protocol.Version, Max = 4, Extra = i });
                    }
                }
            actions.Add(new Room { Name = "Join with the copied code", Version = Protocol.Version, Max = 4, ByCode = true, Paste = true });
            actions.Add(new Room { Name = "Join with a code", Version = Protocol.Version, Max = 4, ByCode = true });
            try { if (_canHost()) actions.Add(new Room { Name = "Host your own game here", Version = Protocol.Version, Max = 4, HostHere = true }); }
            catch (Exception e) { errors++; CoopScript.Log($"menu row (host): {e.GetType().Name}: {e.Message}"); }
            if (SafeLabel(_updateLabel, "update", ref errors) != null) actions.Add(new Room { Name = "Update", Version = Protocol.Version, Max = 4, Update = true });
            _rooms = actions;
            _message = "Looking for games on your network...";
            _selected = FirstIn(_tab);
            CoopScript.Log($"menu: opened ({actions.Count} rows, {errors} error(s), filter '{_filter}')");
            new Thread(() =>
            {
                var rooms = new List<Room>();
                string note = null;
                try { rooms.AddRange(RoomList.QueryLan(ServerLink.DefaultPort)); } catch (Exception e) { CoopScript.Log("browser LAN: " + e.Message); }
                if (_listServer.Length > 0)
                {
                    try { rooms.AddRange(RoomList.FetchOnline(_listServer).Where(r => r != null)); }
                    catch (Exception e) { note = "The online list didn't answer. Join with a code still works."; CoopScript.Log("browser online: " + e.Message); }
                }
                rooms = rooms.Where(r => !_isOwn(r)).ToList();
                _message = note ?? (rooms.Count > 0 ? null
                    : _listServer.Length > 0 ? "No other games found. R looks again."
                    : "No games on your home network. For a friend's game over the internet, use Join with a code.");
                _rooms = actions.Concat(rooms).ToList();
            }) { IsBackground = true, Name = "RDR2Coop.Browser" }.Start();
        }

        // True when the key was for the browser (the game shouldn't act on it).
        public bool OnKey(Keys key)
        {
            if (_mode != Mode.List) return _mode == Mode.Password || _mode == Mode.Search || _mode == Mode.Code;
            var rooms = Shown();
            switch (key)
            {
                case Keys.Up: Step(-1); return true;
                case Keys.Down: Step(1); return true;
                case Keys.Left: case Keys.Q: SwitchTab(-1); return true;
                case Keys.Right: case Keys.E: case Keys.Tab: SwitchTab(1); return true;
                case Keys.R: Refresh(); return true;
                case Keys.F:
                    if (Tabs[_tab] != CoopMenu.Join) return true;
                    _mode = Mode.Search;
                    _keyboardSince = Environment.TickCount;
                    MISC.DISPLAY_ONSCREEN_KEYBOARD(KeyboardText, "", "", "", "", "", "", SearchChars + 1);   // + 1 like ScriptHookRDR2DotNet's GetUserInput
                    return true;
                case Keys.Escape: Close(); return true;
                case Keys.Enter:
                    if (rooms == null || _selected < 0 || _selected >= rooms.Count || SectionOf(rooms[_selected]) != Tabs[_tab]) return true;
                    var room = rooms[_selected];
                    if (room.Party) { Close(); RunAction(_toggleParty, "party"); return true; }
                    if (room.Extra >= 0)
                    {
                        if (room.Extra >= Extras.Count || Extras[room.Extra].Act == null) return true;   // an explanation only
                        if (Extras[room.Extra].KeepOpen)   // an on/off setting: flipped, the menu stays, the row says its new state
                        {
                            var x = Extras[room.Extra];
                            RunAction(x.Act, $"extra {room.Extra}");
                            int unused = 0;
                            room.Name = SafeLabel(x.Label, $"extra {room.Extra}", ref unused) ?? room.Name;
                            return true;
                        }
                        Close(); RunAction(Extras[room.Extra].Act, $"extra {room.Extra}"); return true;
                    }
                    if (room.Update) { RunAction(_update, "update"); return true; }
                    if (room.ByCode && room.Paste)
                    {
                        // The code from the clipboard: nothing to type (the game's keyboard won't type ':' for some players).
                        string clip = null;
                        try { clip = Ui.PasteText(); } catch (Exception e) { CoopScript.Log("browser: the clipboard: " + e.Message); }
                        if (!JoinCode.FindIn(clip, ServerLink.DefaultPort, out string pa, out int pp, out _codePassword))
                        {
                            _message = string.IsNullOrWhiteSpace(clip)
                                ? "Nothing copied. Copy the whole join code from the chat (Ctrl+C), come back and pick this again."
                                : "What's copied isn't a join code. Copy the whole code, like 100.101.102.103:27460/password, and pick this again.";
                            CoopScript.Log("browser: no join code on the clipboard");
                            return true;
                        }
                        CoopScript.Log("browser: joining by the copied code");   // never the code: it holds the password
                        _pasted = new Room { Name = pa, Address = pa, Port = pp, Version = Protocol.Version, Max = 4 };
                        return true;
                    }
                    if (room.ByCode)
                    {
                        _mode = Mode.Code;
                        _keyboardSince = Environment.TickCount;
                        MISC.DISPLAY_ONSCREEN_KEYBOARD(KeyboardText, "", "", "", "", "", "", CodeChars + 1);
                        return true;
                    }
                    if (!room.HostHere && room.Version != Protocol.Version) { _message = $"'{room.Name}' runs another version of the mod: you can't join it."; return true; }
                    if (!room.HostHere && room.Players >= room.Max) { _message = $"'{room.Name}' is full."; return true; }
                    _picked = room;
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
            if (_pasted != null)
            {
                var r = _pasted;
                _pasted = null;
                _mode = Mode.Closed;
                password = _codePassword;
                return r;
            }
            if (_mode == Mode.List)
            {
                PAD.DISABLE_ALL_CONTROL_ACTIONS(0);
                Draw();
                return null;
            }
            if (_mode == Mode.Search) { TickSearch(); return null; }
            if (_mode == Mode.Code) return TickCode(out password);
            if (_mode != Mode.Password) return null;
            // The game's keyboard only shows built-in text as its title: ours goes above it.
            DrawLines(new List<string>
            {
                _picked.HostHere ? "Password for your game" : $"Password for '{_picked.Name}'",
                _picked.HostHere ? (string.IsNullOrEmpty(_hostPassword()) ? "Type one (your friends need it), then Enter. Esc goes back."
                                                                           : "Enter keeps your saved one, or type a new one. Esc goes back.")
                                 : "Type it, then Enter to join. Esc goes back to the list.",
            });
            int status = MISC.UPDATE_ONSCREEN_KEYBOARD();
            if (status == 1)
            {
                password = MISC.GET_ONSCREEN_KEYBOARD_RESULT() ?? "";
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

        // The join code keyboard: address:port/password, the way the installer gives it to the host.
        Room TickCode(out string password)
        {
            password = null;
            DrawLines(new List<string>
            {
                "Join with a code",
                "Type the code your friend sent you, then Enter. Esc goes back.",
                "It looks like 100.101.102.103:27460/password (letters and numbers exactly as sent).",
                "Can't type : or / ? Use spaces: 100.101.102.103 27460 password. Or copy the code and pick Join with the copied code.",
            });
            int status = MISC.UPDATE_ONSCREEN_KEYBOARD();
            if (status == 1)
            {
                _mode = Mode.List;
                string typed = MISC.GET_ONSCREEN_KEYBOARD_RESULT() ?? "";
                if (!JoinCode.TryParse(typed, ServerLink.DefaultPort, out string address, out int port, out _codePassword) || _codePassword.Length == 0)
                {
                    _message = "That isn't a whole join code: it needs the address and the password, like 100.101.102.103:27460/password " +
                               "(spaces work too: 100.101.102.103 27460 password). Or copy it and pick Join with the copied code.";
                    CoopScript.Log("browser: a join code that didn't read");
                    return null;
                }
                CoopScript.Log("browser: joining by code");
                _mode = Mode.Closed;
                password = _codePassword;
                return new Room { Name = address, Address = address, Port = port, Version = Protocol.Version, Max = 4 };
            }
            if (status == 2) _mode = Mode.List;
            else if (status == 3 && Environment.TickCount - _keyboardSince > 1000) { _message = "The game's keyboard didn't open. Put the code's parts in RDR2Coop.ini instead (Server, Port, Password)."; _mode = Mode.List; }
            return null;
        }

        // The search keyboard: what's typed becomes the filter (empty shows everything again).
        void TickSearch()
        {
            DrawLines(new List<string>
            {
                "Find a game by name",
                "Type part of its name, then Enter (empty shows all; Esc goes back)",
            });
            int status = MISC.UPDATE_ONSCREEN_KEYBOARD();
            if (status == 1)
            {
                _filter = RoomList.CleanSearch(MISC.GET_ONSCREEN_KEYBOARD_RESULT(), SearchChars);
                _tab = Array.IndexOf(Tabs, CoopMenu.Join);   // a search is for games
                _selected = FirstIn(_tab);
                _mode = Mode.List;
            }
            else if (status == 2) _mode = Mode.List;   // cancelled: the filter stays as it was
            else if (status == 3 && Environment.TickCount - _keyboardSince > 1000) { _message = "The game's keyboard didn't open."; _mode = Mode.List; }
        }

        // The filter is for games found; the menu's own rows always show.
        List<Room> Shown()
        {
            var all = _rooms ?? new List<Room>();
            if (_filter.Length == 0) return all;
            var found = RoomList.Filter(all.Where(IsServer).ToList(), _filter);
            return all.Where(r => !IsServer(r)).Concat(found).ToList();
        }

        static bool IsServer(Room r) => r.Extra < 0 && !r.Update && !r.Party && !r.HostHere && !r.ByCode;

        static bool IsHeading(Room r) => r.Extra >= 0 && r.Extra < Extras.Count && Extras[r.Extra].Header;

        static readonly string[] Tabs = CoopMenu.Tabs;

        static string TabOfExtra(int i) => CoopMenu.TabOf(CoopMenu.Row.Extra, Extras[i].Section);

        static string SectionOf(Room r) =>
            r.Party ? CoopMenu.TabOf(CoopMenu.Row.Party) : r.HostHere ? CoopMenu.TabOf(CoopMenu.Row.HostHere)
            : r.ByCode ? CoopMenu.TabOf(CoopMenu.Row.ByCode) : r.Update ? CoopMenu.TabOf(CoopMenu.Row.Update)
            : r.Extra >= 0 ? (r.Extra < Extras.Count ? TabOfExtra(r.Extra) : CoopMenu.More)
            : CoopMenu.TabOf(CoopMenu.Row.Server);

        // rooms: the list the caller draws from (the server search swaps _rooms from its own thread: a list read again
        // here could be shorter, and drawing it threw "index out of range", a tester's game 30 Oct).
        List<int> RowsIn(int tab, List<Room> rooms = null)
        {
            rooms = rooms ?? Shown();
            var rows = new List<int>();
            for (int i = 0; i < rooms.Count; i++) if (SectionOf(rooms[i]) == Tabs[tab]) rows.Add(i);
            return rows;
        }

        // The first row that can be picked (not a heading), or -1.
        int FirstIn(int tab)
        {
            var rooms = Shown();
            var rows = RowsIn(tab, rooms);
            int k = MenuView.Step(rows.Select(i => !IsHeading(rooms[i])).ToList(), -1, 1);
            return k < 0 ? -1 : rows[k];
        }

        void Step(int by)
        {
            var rooms = Shown();
            var rows = RowsIn(_tab, rooms);
            int k = MenuView.Step(rows.Select(i => !IsHeading(rooms[i])).ToList(), rows.IndexOf(_selected), by);
            _selected = k < 0 ? -1 : rows[k];
        }

        void SwitchTab(int by)
        {
            _tab = (_tab + by + Tabs.Length) % Tabs.Length;
            _selected = FirstIn(_tab);
        }

        // Layout on the 1280x720 grid, in the game's own pause-menu style: a framed panel on the pause menu's ink brush,
        // the title on an ink-roller stroke, the game's title and body fonts, tabs along the top with Q and E caps, the
        // list on the left (a scroll bar when it runs long; settings show their value on the right), what the chosen row
        // does on the right, and the keys along the bottom. Text widths are estimates (src/Net/TextFit.cs): rows and
        // details are cut and wrapped by pixel width, not by letter count.
        const float X0 = 110f, Y0 = 56f, W = 1060f, H = 608f, Pad = 30f, RowH = 30f, ListW = 560f, PersonH = 42f;
        const float DetailX = X0 + Pad + ListW + 34f, DetailW = X0 + W - Pad - DetailX, RowScale = 0.34f, BodyScale = 0.32f;
        static readonly Color Cream = Theme.Cream, Text = Theme.Text, Dim = Theme.Dim, Faint = Theme.Faint, Red = Theme.Red,
                              Chosen = Theme.Chosen, RuleC = Theme.Rule, Alert = Theme.Alert;

        // The frame every screen of the menu uses: the panel on its ink, the title, the status line.
        void Frame(float height, bool status)
        {
            Ui.InkPanel(X0, Y0, W, height);
            Ui.Stroke(X0 + Pad - 14f, Y0 + 12f, 300f, 52f);   // the ink-roller stroke the game puts behind its menu titles
            Ui.TextAt("RDR2 Co-op", X0 + Pad, Y0 + 14f, 0.80f, Cream, Ui.TitleFont);
            if (!status) return;
            string line = null;
            try { line = Status?.Invoke(); } catch (Exception e) { CoopScript.Log("menu status: " + e.Message); }
            if (line != null) Ui.TextAt(Ui.Fit(line, W - 2 * Pad - 380f, 0.30f), X0 + Pad, Y0 + 64f, 0.30f, Dim, Ui.BodyFont);
        }

        static void RunAction(Action act, string what)
        {
            try { act?.Invoke(); }
            catch (Exception e) { CoopScript.Log($"menu action ({what}): {e.GetType().Name}: {e.Message}"); }
        }

        void Draw()
        {
            Ui.Centered(true);
            try { DrawList(); }
            catch (Exception e) { CoopScript.Log($"menu draw: {e.GetType().Name}: {e.Message}"); Close(); }
            finally { Ui.Centered(false); }
        }

        void DrawList()
        {
            var rooms = Shown();
            Frame(H, true);

            // The tab strip, as the game's own menus have it: top right, Q and E caps either side, the open tab bright
            // with a red line under it.
            float ty = Y0 + 24f, gap = 26f, total = 0f;
            foreach (var t in Tabs) total += Ui.Width(t, 0.40f, Ui.TitleFont) + gap;
            float tx = X0 + W - Pad - total - Ui.CapWidth("Q") - Ui.CapWidth("E") - 14f;
            tx += Ui.Cap("Q", tx, ty + 4f) + 14f;
            for (int t = 0; t < Tabs.Length; t++)
            {
                bool on = t == _tab;
                float w = Ui.Width(Tabs[t], 0.40f, Ui.TitleFont);
                Ui.TextAt(Tabs[t], tx, ty, 0.40f, on ? Cream : Dim, Ui.TitleFont);
                if (on) Ui.Box(tx, ty + 31f, w, 3f, Red);
                tx += w + gap;
            }
            Ui.Cap("E", tx - gap + 14f, ty + 4f);
            float top = Y0 + 96f;
            Ui.Box(X0 + Pad, top, W - 2 * Pad, 1f, RuleC);
            float fy = Y0 + H - 46f;   // the footer's line

            // The Players tab starts with who's here: a card per player (src/Net/PlayerCard.cs).
            float ly = top + 20f;
            if (Tabs[_tab] == CoopMenu.Players)
            {
                IList<PlayerCard> people = null;
                try { people = People?.Invoke(); } catch (Exception e) { CoopScript.Log("menu people: " + e.Message); }
                if (people != null && people.Count > 0)
                {
                    Ui.TextAt("WHO'S HERE", X0 + Pad + 14f, ly - 2f, 0.26f, Faint, Ui.TitleFont);
                    ly += 22f;
                    foreach (var p in people.Take(4)) { Person(p, X0 + Pad + 14f, ly, ListW - 28f); ly += PersonH; }
                    ly += 2f;
                    Ui.Box(X0 + Pad, ly, ListW, 1f, RuleC);
                    ly += 16f;
                }
            }

            // The list.
            var rows = RowsIn(_tab, rooms);
            var notes = new List<string>();
            if (Tabs[_tab] == CoopMenu.Join)
            {
                if (_filter.Length > 0) notes.Add($"Showing games named \"{_filter}\". F changes it.");
                if (_message != null) notes.AddRange(Ui.WrapW(_message, ListW - 28f, 0.30f));
            }
            if (rows.Count == 0 && notes.Count == 0) notes.Add("Nothing here right now.");
            float listTop = ly;
            int maxRows = Math.Max(3, (int)((fy - 20f - ly - notes.Count * 26f) / RowH));
            var view = MenuView.Window(rows.Count, rows.IndexOf(_selected), maxRows);
            for (int k = view.First; k < view.Last; k++) { Row(rooms[rows[k]], rows[k] == _selected, ly); ly += RowH; }
            if (view.Scrolls)   // a thin scroll bar right of the list: where the window is in the whole
            {
                float trackH = view.Shown * RowH - 6f, trackX = X0 + Pad + ListW + 6f;
                Ui.Box(trackX, listTop - 4f, 3f, trackH, Theme.BarBack);
                Ui.Box(trackX, listTop - 4f + trackH * view.ThumbStart, 3f, Math.Max(10f, trackH * view.ThumbSize), Red);
            }
            ly += 6f;
            foreach (var n in notes) { Ui.TextAt(n, X0 + Pad + 14f, ly, 0.30f, Dim, Ui.BodyFont); ly += 26f; }

            // What the chosen row does, beside the list.
            float dy = top + 20f;
            Ui.Box(DetailX - 18f, top + 12f, 1f, H - (top - Y0) - 80f, RuleC);
            if (_selected >= 0 && _selected < rooms.Count && SectionOf(rooms[_selected]) == Tabs[_tab])
            {
                var (title, body) = Details(rooms[_selected]);
                var titleLines = Ui.WrapW(title, DetailW, 0.48f, Ui.TitleFont).Take(2).ToList();
                foreach (var tl in titleLines) { Ui.TextAt(tl, DetailX, dy - 4f, 0.48f, Cream, Ui.TitleFont); dy += 34f; }
                Ui.Box(DetailX, dy + 2f, 40f, 2f, Red);
                float by = dy + 16f;
                foreach (var line in DetailLines(body))
                {
                    if (by > fy - 34f) { Ui.TextAt("...", DetailX, by - 8f, BodyScale, Dim, Ui.BodyFont); break; }
                    if (line.Length > 0) Ui.TextAt(line, DetailX, by, BodyScale, DetailColor(line), Ui.BodyFont);
                    by += line.Length > 0 ? 23f : 10f;   // an empty line is a small gap between paragraphs
                }
            }

            // The keys, bottom right, label then cap(s), as in the game's menus; the version bottom left.
            Ui.Box(X0 + Pad, fy - 14f, W - 2 * Pad, 1f, RuleC);
            Ui.TextAt(BuildInfo.Version, X0 + Pad, fy + 2f, 0.28f, Faint, Ui.BodyFont);
            var keys = new List<(string what, string[] caps)> { ("Tabs", new[] { "Q", "E" }), ("Select", new[] { "ENTER" }) };
            if (Tabs[_tab] == CoopMenu.Join) { keys.Add(("Find", new[] { "F" })); keys.Add(("Look again", new[] { "R" })); }
            keys.Add(("Close", new[] { KeyName(_closeKey) }));
            float fx = X0 + W - Pad;
            for (int i = keys.Count - 1; i >= 0; i--)
            {
                for (int c = keys[i].caps.Length - 1; c >= 0; c--) { fx -= Ui.CapWidth(keys[i].caps[c]); Ui.Cap(keys[i].caps[c], fx, fy); fx -= 4f; }
                fx -= 4f + Ui.Width(keys[i].what, 0.30f);
                Ui.TextAt(keys[i].what, fx, fy + 1f, 0.30f, Dim, Ui.BodyFont);
                fx -= 24f;
            }
        }

        // The details panel's lines: wrapped to its width; a blank line between paragraphs.
        static List<string> DetailLines(string body)
        {
            var lines = new List<string>();
            foreach (var para in (body ?? "").Replace("\r", "").Split('\n'))
            {
                if (para.Trim().Length == 0) { lines.Add(""); continue; }
                lines.AddRange(Ui.WrapW(para, DetailW, BodyScale));
            }
            return lines;
        }

        // A line saying what a setting is now, or where it lives in the file, is quieter than the explanation.
        static Color DetailColor(string line) => SettingsRows.IsFootnote(line) ? Dim : Text;

        // A key as players know it ("Return" is Enter).
        static string KeyName(Keys k) => KeyBook.Show(k.ToString()).ToUpperInvariant();

        // One player's card in the Players tab: a health bar, the name with HOST / YOU, what's up with them on the right
        // (orange when they're down or lost), and under the name how they travel, where, and their signal.
        static void Person(PlayerCard p, float x, float y, float w)
        {
            bool alert = p.Worst == CardTone.Alert;
            if (p.Health >= 0f) Ui.Bar(x, y + 10f, 40f, 5f, p.Health, p.StateTone == CardTone.Alert ? Alert : Theme.Health, Theme.BarBack);
            else Ui.Box(x, y + 12f, 40f, 1f, Faint);
            float nx = x + 52f;
            string state = p.State.Length > 0 ? p.State : p.Health >= 0f ? PlayerCard.Percent(p.Health) : "";
            float stateW = Ui.Width(state, 0.30f);
            string name = Ui.Fit(p.Name, w - 52f - stateW - 70f, 0.34f);
            Ui.TextAt(name, nx, y, 0.34f, alert ? Alert : Cream, Ui.BodyFont);
            if (p.Tag.Length > 0) Ui.TextAt(p.Tag.ToUpperInvariant(), nx + Ui.Width(name, 0.34f) + 10f, y + 5f, 0.22f, p.Tag.Contains("host") ? Red : Dim, Ui.TitleFont);
            if (state.Length > 0) Ui.TextRight(state, x + w, y + 1f, 0.30f, PartyList.ToneColor(p.StateTone == CardTone.Normal ? CardTone.Quiet : p.StateTone));
            string under = p.Hint != null ? p.Hint + (p.Where.Length > 0 ? "  -  " + p.Where : "") : p.Details();
            Ui.TextAt(Ui.Fit(under, w - 52f, 0.27f), nx, y + 21f, 0.27f, p.Hint != null ? Alert : p.SignalTone == CardTone.Alert ? Alert : Dim, Ui.BodyFont);
        }

        // The chosen row's title and what it does.
        // A row's name as a heading: before any ": state" or "(note)".
        static string Short(string name)
        {
            name = name ?? "";
            int cut = name.IndexOfAny(new[] { ':', '(' });
            return (cut > 0 ? name.Substring(0, cut) : name).Trim();
        }

        (string title, string body) Details(Room r)
        {
            if (r.Update) return ("Update", "Downloads the new version (only ones signed by the mod) and keeps your settings. Press Insert afterwards to load it.");
            if (r.Party) return ("Friends join your missions", CoopMenu.PartyHelp);
            if (r.ByCode && r.Paste) return ("Join with the copied code", "Copy the join code your friend sent you (select it in the chat, Ctrl+C), " +
                                                     "come back to the game and pick this: nothing to type.\n\nThe code can sit inside a longer message. You leave the game you're in now.");
            if (r.ByCode) return ("Join with a code", "Type the join code your friend sent you (from their setup, or their co-op menu / Invite a friend). " +
                                                     "It looks like 100.101.102.103:27460/password; if the game's keyboard won't type : or /, " +
                                                     "use spaces: 100.101.102.103 27460 password.\n\nYou leave the game you're in now.");
            if (r.HostHere) return ("Host your own game", "Start your own co-op game on this PC: your story, your world. Friends join you with your join code (Players / Invite a friend).");
            if (r.Extra >= 0 && r.Extra < Extras.Count)
            {
                string help = null;
                try { help = Extras[r.Extra].Help?.Invoke(); } catch (Exception e) { CoopScript.Log("menu help: " + e.Message); }
                return (Short(r.Name), help ?? r.Name);
            }
            string where = r.Lan ? "on your home network" : "online";
            string can = r.Version != Protocol.Version ? "It runs another version of the mod: you can't join it."
                       : r.Players >= r.Max ? "It's full right now."
                       : "Enter joins it (you'll be asked for its password).";
            return (r.Name ?? "", $"{r.Players} of {r.Max} players, {where}.\n\n{can}");
        }

        void Row(Room r, bool chosen, float y)
        {
            float x = X0 + Pad, right = X0 + Pad + ListW - 12f;
            if (IsHeading(r))   // a group heading (Settings): small capitals over a rule, not a row to pick
            {
                Ui.TextAt((r.Name ?? "").ToUpperInvariant(), x + 14f, y + 6f, 0.26f, Faint, Ui.TitleFont);
                Ui.Box(x + 14f, y + 25f, ListW - 28f, 1f, RuleC);
                return;
            }
            bool off = IsServer(r) && (r.Version != Protocol.Version || r.Players >= r.Max);
            bool info = r.Extra >= 0 && r.Extra < Extras.Count && Extras[r.Extra].Act == null && Extras[r.Extra].Section != CoopMenu.Help;   // help topics read as rows
            bool urgent = false;
            if (r.Extra >= 0 && r.Extra < Extras.Count && Extras[r.Extra].Urgent != null)
                try { urgent = Extras[r.Extra].Urgent(); } catch (Exception e) { CoopScript.Log("menu row urgent: " + e.Message); }
            if (chosen) { Ui.Box(x, y - 4f, ListW, RowH - 2f, Chosen); Ui.Box(x, y - 4f, 3f, RowH - 2f, Red); }
            var c = off ? Faint : urgent ? Alert : chosen ? Cream : info ? Dim : Text;
            x += 14f;
            int unused = 0;
            string name = r.Name ?? "";
            float room = right - x;
            if (r.Update) Ui.TextAt(Ui.Fit(SafeLabel(_updateLabel, "update", ref unused) ?? "Updated: press Insert to load it", room, RowScale), x, y, RowScale, chosen ? Cream : Red, Ui.BodyFont);
            else if (r.Party) Ui.TextAt(Ui.Fit(SafeLabel(_partyLabel, "party", ref unused) ?? "Friends join your missions (host only)", room, RowScale), x, y, RowScale, c, Ui.BodyFont);
            else if (IsServer(r))
            {
                string status = r.Version != Protocol.Version ? "other version" : r.Players >= r.Max ? "full" : r.Lan ? "home" : "online";
                Ui.TextAt(Ui.Fit(name, room - 170f, RowScale), x, y, RowScale, c, Ui.BodyFont);
                Ui.TextRight($"{r.Players}/{r.Max}", right - 96f, y, 0.32f, c);
                Ui.TextRight(status, right, y + 1f, 0.30f, off ? Faint : Dim);
            }
            else if (Tabs[_tab] == CoopMenu.Settings && SettingsRows.SplitValue(name, out string label, out string value))
            {
                // A setting: its name on the left, its value on the right (On bright, Off quiet).
                float vw = Ui.Width(value, 0.32f);
                Ui.TextAt(Ui.Fit(label, room - vw - 24f, RowScale), x, y, RowScale, c, Ui.BodyFont);
                Ui.TextRight(value, right, y + 1f, 0.32f, SettingsRows.ValueIsOff(value) ? (chosen ? Dim : Faint) : chosen ? Cream : Theme.Parchment);
            }
            else Ui.TextAt(Ui.Fit(name, room, RowScale), x, y, RowScale, c, Ui.BodyFont);
        }

        // The password, code and search screens: the same frame, a title and a line or two.
        void DrawLines(List<string> lines)
        {
            Ui.Centered(true);
            try
            {
                var wrapped = new List<(string text, bool title)>();
                for (int i = 0; i < lines.Count; i++)
                    if (i == 0) wrapped.Add((lines[i], true));
                    else foreach (var l in Ui.WrapW(lines[i], W - 2 * Pad, 0.32f)) wrapped.Add((l, false));
                float h = 120f + wrapped.Count * 30f;
                Frame(h, false);
                for (int i = 0; i < wrapped.Count; i++)
                    Ui.TextAt(wrapped[i].text, X0 + Pad, Y0 + 70f + i * 32f, wrapped[i].title ? 0.44f : 0.32f, wrapped[i].title ? Cream : Text, wrapped[i].title ? Ui.TitleFont : Ui.BodyFont);
            }
            finally { Ui.Centered(false); }
        }
    }
}
