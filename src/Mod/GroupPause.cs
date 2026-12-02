// Group pause ([Gameplay] GroupPause; the rules are src/Net/PauseBook.cs): while a partner is paused (their pause
// menu, map or alt-tab) our game holds still under a line saying who, and play goes on for everyone when they're back.
// A script can't open another player's pause menu, so "still" is: the time scale at 0 (people, horses, wagons, NPC
// copies, the host's NPCs), the clock stopped, and our controls off except the pause menu's (Esc still opens ours).
// Not over our own story cutscene, a loading screen or a fade (the game times those; held at 0 they could stall),
// nor under our own pause menu (the game is paused anyway). NoSlowMo leaves the time scale to us meanwhile.
// Our own pause: the pause menu stops our tick, so ServerLink's receiver says it (StallNotice, made here each tick);
// the co-op menu's "Pause everyone" holds every game, ours included, without the pause menu.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class GroupPause
    {
        public static bool On = true;          // [Gameplay] GroupPause
        public static int LimitMinutes = 5;    // [Gameplay] GroupPauseMinutes: the longest anyone holds the others
        public static bool Frozen { get; private set; }   // our game is held still right now (NoSlowMo stands back)
        static readonly uint[] PauseControls = { 0xD82E0BD2, 0x4A903C11 };   // INPUT_FRONTEND_PAUSE, INPUT_FRONTEND_PAUSE_ALTERNATE (as Spectate.cs)
        static readonly Color Title = Color.FromArgb(255, 235, 200, 120), Body = Color.FromArgb(255, 235, 225, 200), Dim = Color.FromArgb(220, 200, 190, 170);

        const int ShortMs = 5000;   // a pause shorter than this ends without a subtitle
        readonly PauseBook _book = new PauseBook();
        readonly Dictionary<byte, long> _pausedAt = new Dictionary<byte, long>();
        public string MenuKeys = "F10 twice";   // how the co-op menu opens, for the overlay
        ServerLink _noticeLink;   // the link whose StallNotice holds _stallWord
        string _stallWord;
        long _lastMs = -1, _heldSince;
        bool _runSaid;

        // Every tick, connected or not. partners: everyone else in the session. menuOpen: the co-op menu is up (the
        // overlay would sit on it). Returns how long our game was held this tick (the down timer waits that long).
        public long Tick(ServerLink link, IEnumerable<PauseBook.Partner> partners, bool menuOpen, long now)
        {
            long dt = _lastMs < 0 ? 0 : Math.Max(0, Math.Min(now - _lastMs, 1000));
            _lastMs = now;
            if (!On || link == null || link.State != LinkState.Connected)
            {
                if (link != null) link.StallNotice = null;
                _noticeLink = null;
                Clear();
                return 0;
            }
            _book.LimitMs = LimitMinutes * 60000;

            // If our tick stops after this one, what the receiver says: a loading screen or a fade is a load, anything
            // else (the pause menu, the map, alt-tab) a pause.
            bool loading = DLC.GET_IS_LOADING_SCREEN_ACTIVE() || CAM.IS_SCREEN_FADED_OUT() || CAM.IS_SCREEN_FADING_OUT() || HostWorld.Swapping;
            string word = loading ? PauseBook.Loading : PauseBook.Pause;
            if (word != _stallWord || link != _noticeLink)
            {
                _stallWord = word;
                _noticeLink = link;
                link.StallNotice = Protocol.NoticePacket(new NoticeMsg { Kind = NoticeKind.GroupPause, Text = word }, Protocol.Broadcast);
            }

            bool pauseMenu = HUD.IS_PAUSE_MENU_ACTIVE();
            string say = _book.OwnTick(pauseMenu, link.TakeStallSaid(), now);
            if (say != null)
            {
                link.SendNotice(Protocol.Broadcast, NoticeKind.GroupPause, say);
                if (say == PauseBook.Resume) link.SendNotice(Protocol.Broadcast, NoticeKind.GroupPause, say);   // twice, like hits: a lost resume holds them 6 s
            }
            _book.Tick(partners, now);
            foreach (var (id, note) in _book.TakeNotes()) Tell(link, id, note, now);

            bool frozen = _book.Frozen;
            bool apply = frozen && !loading && !pauseMenu && !Cutscenes.Playing && !MissionProbe.InMissionScene;
            if (apply) Hold(now); else Release();
            if (frozen && !menuOpen && !pauseMenu) Draw(link, now);
            return apply ? dt : 0;
        }

        public void OnNotice(byte from, string text, long now) { if (On) _book.OnNotice(from, text, now); }

        // We wait for this partner: their silence isn't "away" (nobody plays meanwhile, so their area stays theirs).
        public bool Holds(byte id) => On && _book.Holds(id);

        // The co-op menu's row: play on without a paused partner, or pause / resume everyone ourselves.
        public string MenuLabel(ServerLink link)
        {
            if (!On || link == null || link.State != LinkState.Connected || link.Roster.Count < 2) return null;
            var ids = _book.Pausers;
            if (ids.Count > 0) return "Play on (don't wait for " + Names(link, ids) + ")";
            return _book.Holding ? "Resume everyone" : "Pause everyone";
        }

        public void MenuAct(ServerLink link, long now)
        {
            if (MenuLabel(link) == null) return;
            if (_book.Pausers.Count > 0) { _book.PlayOn(); return; }   // told next tick
            if (_book.Holding) { _book.StopHold(); CoopScript.Log("group pause: we resumed everyone (co-op menu)"); }
            else { _book.StartHold(now); CoopScript.Log("group pause: we paused everyone (co-op menu)"); }
        }

        public string MenuHelp => _book.Pausers.Count > 0
            ? "Stop waiting for the paused player: your game runs again. Their next pause holds you again."
            : "Holds every player's game still (yours too) without the pause menu, until you pick Resume everyone.";

        public void Clear()
        {
            Release();
            _book.Clear();
            _pausedAt.Clear();
        }

        void Hold(long now)
        {
            if (!Frozen) { Frozen = true; _heldSince = now; _runSaid = false; CoopScript.Log("group pause: our game holds still (time scale 0, clock stopped, controls off)"); }
            MISC.SET_TIME_SCALE(0f);
            CLOCK._PAUSE_CLOCK_THIS_FRAME(true);
            PAD.DISABLE_ALL_CONTROL_ACTIONS(0);
            foreach (uint c in PauseControls) PAD.ENABLE_CONTROL_ACTION(0, c, false);
            // Something setting the time scale after us (a game script) would leave the world running: the log says so, once.
            float real = MISC.GET_SYSTEM_TIME_STEP(), game = MISC.GET_FRAME_TIME();
            if (!_runSaid && now - _heldSince > 1000 && real > 0.0005f && game / real > 0.2f)
            {
                _runSaid = true;
                CoopScript.Log($"group pause: the game still runs at x{game / real:0.00} while held (something sets the time scale after us)");
            }
        }

        void Release()
        {
            if (!Frozen) return;
            Frozen = false;
            MISC.SET_TIME_SCALE(1f);   // once: NoSlowMo (when on) holds it at 1 from the next tick
            CoopScript.Log("group pause: our game runs again");
        }

        void Draw(ServerLink link, long now)
        {
            var ids = _book.Pausers;
            string left = Clock(_book.LeftMs(now));
            var lines = new List<(string, Color)>();
            if (ids.Count > 0)
            {
                lines.Add((Names(link, ids) + " paused the game", Title));
                lines.Add(("Everyone waits until they're back. Play goes on by itself in " + left + ".", Body));
                lines.Add(("Not waiting? Co-op menu (" + MenuKeys + "): Play on", Dim));
            }
            if (_book.Holding)
            {
                lines.Add(("You paused the game for everyone", Title));
                lines.Add(("Co-op menu (" + MenuKeys + "): Resume everyone. By itself in " + left + ".", Body));
            }
            Ui.Panel(lines.SelectMany(l => Ui.Wrap(l.Item1, 66).Select(w => (w, l.Item2))).ToList(), 600f, 352f, 60f);
        }

        void Tell(ServerLink link, byte id, PauseNote note, long now)
        {
            string who = link.NameOf(id);
            string line;
            switch (note)
            {
                case PauseNote.Paused: _pausedAt[id] = now; CoopScript.Log($"group pause: {who} paused: we hold"); return;   // the overlay says it
                case PauseNote.Back:
                    long took = _pausedAt.TryGetValue(id, out long at) ? now - at : 0;
                    _pausedAt.Remove(id);
                    CoopScript.Log($"group pause: {who} is back after {took / 1000.0:0.0} s");
                    if (took >= ShortMs) CoopScript.Say($"Co-op: {who} is back");   // not after a hitch (an autosave stalls a game a second or two)
                    return;
                case PauseNote.TimedOut: line = $"{who} has been paused for {LimitMinutes} min: play goes on without them"; break;
                case PauseNote.Left: line = $"{who} left while paused: play goes on"; break;
                case PauseNote.PlayOn: line = $"playing on without waiting for {who}"; break;
                default: line = $"your pause for everyone ran out after {LimitMinutes} min: play goes on"; break;
            }
            CoopScript.Log("group pause: " + line);
            CoopScript.Say("Co-op: " + line);
        }

        static string Names(ServerLink link, List<byte> ids)
        {
            var names = ids.Select(link.NameOf).ToList();
            return names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1];
        }

        static string Clock(long ms) => $"{ms / 60000}:{ms / 1000 % 60:00}";
    }
}
