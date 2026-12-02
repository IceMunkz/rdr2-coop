// Group pause ([Gameplay] GroupPause): when one player pauses (the pause menu, the map, alt-tab), every partner's
// game holds still until they're back. This is the bookkeeping, pure so it can be tested: who is paused, whether
// our game should hold, when to stop waiting. The game side (freezing, the overlay) is src/Mod/GroupPause.cs.
//
// Wire: NoticeKind.GroupPause to everyone, text "pause", "resume" or "loading" (first word counts; older builds
// ignore the kind). A pause is said again every 2 s while it lasts, so a lost notice or a game that died without a
// resume can't hold anyone for long. While the pausing game's tick is stopped (the pause menu stops it), its
// receiver thread says it (ServerLink.StallNotice). A partner on a build without group pause still counts as paused
// when their positions stop for 3 s outside a cutscene, a fade or a death (what their pause menu looks like here).
using System;
using System.Collections.Generic;
using System.Linq;

namespace RDR2Coop.Net
{
    public enum PauseNote : byte
    {
        Paused,      // a partner paused: we hold
        Back,        // they're back (or their pause ran out quietly)
        TimedOut,    // paused longer than the limit: we play on without them
        Left,        // they left the session while paused
        PlayOn,      // we chose not to wait (the co-op menu)
        HoldEnded,   // our own "pause everyone" ran out (id 0)
    }

    public sealed class PauseBook
    {
        public const string Pause = "pause", Resume = "resume", Loading = "loading";
        public const int AgainMs = 2000;        // a pause is said again this often while it lasts
        public const int ExpireMs = 6000;       // a pause not said again for this long is over (three repeats lost: the game is gone)
        public const int SilentMs = 3000;       // positions stopped this long (no cutscene, fade or death): paused
        public const int ResumeAgainMs = 1000;  // the resume is said once more after this (UDP can lose both copies, or pass the last pause)
        public const int DefaultLimitMs = 5 * 60000;

        // How long anyone can hold the others: after this they play on (a pause menu left open, a player gone to bed).
        public int LimitMs = DefaultLimitMs;

        public struct Partner
        {
            public byte Id;
            public long HeardMs;   // their last position's arrival, -1: none yet
            public bool Quiet;     // their last state was a cutscene, a fade or a death: silence there is a load, not a pause
            public Partner(byte id, long heardMs, bool quiet) { Id = id; HeardMs = heardMs; Quiet = quiet; }
        }

        sealed class Entry
        {
            public long SaidMs = -1;    // their last "pause" or "loading"
            public bool Loading;        // that was a loading screen: not a pause, and their silence isn't one either
            public long Since = -1;     // this pause began (-1: not paused)
            public bool Waived;         // paused, but we don't wait any more (the limit, or we chose to play on)
        }

        readonly Dictionary<byte, Entry> _who = new Dictionary<byte, Entry>();
        readonly List<(byte id, PauseNote note)> _notes = new List<(byte, PauseNote)>();
        bool _ownPaused;
        long _ownSaidMs, _resumeAgainMs = -1, _holdSince;

        // Our own "pause everyone" (the co-op menu): we hold too, and the others wait for us.
        public bool Holding { get; private set; }
        public void StartHold(long now) { if (!Holding) { Holding = true; _holdSince = now; } }
        public void StopHold() { Holding = false; }

        // A partner's notice.
        public void OnNotice(byte from, string text, long now)
        {
            string word = (text ?? "").Trim().Split(' ', '\n')[0].ToLowerInvariant();
            if (word != Pause && word != Resume && word != Loading) return;   // a later build's word: not ours to guess
            if (!_who.TryGetValue(from, out var e)) _who[from] = e = new Entry();
            if (word == Resume) { e.SaidMs = -1; e.Loading = false; return; }
            e.SaidMs = now;
            e.Loading = word == Loading;
        }

        // Every tick, with everyone else in the session now (a partner missing from it has left).
        public void Tick(IEnumerable<Partner> partners, long now)
        {
            var here = new HashSet<byte>();
            foreach (var p in partners)
            {
                here.Add(p.Id);
                if (!_who.TryGetValue(p.Id, out var e)) _who[p.Id] = e = new Entry();
                bool said = e.SaidMs >= 0 && now - e.SaidMs <= ExpireMs;
                bool paused = said && !e.Loading
                              || !(said && e.Loading) && !p.Quiet && p.HeardMs >= 0 && now - p.HeardMs > SilentMs;
                if (paused && e.Since < 0) { e.Since = now; e.Waived = false; _notes.Add((p.Id, PauseNote.Paused)); }
                else if (!paused && e.Since >= 0)
                {
                    _notes.Add((p.Id, PauseNote.Back));
                    e.Since = -1;
                    e.Waived = false;
                }
                if (paused && !e.Waived && now - e.Since > LimitMs) { e.Waived = true; _notes.Add((p.Id, PauseNote.TimedOut)); }
            }
            foreach (var id in _who.Keys.Where(id => !here.Contains(id)).ToList())
            {
                var e = _who[id];
                if (e.Since >= 0 && !e.Waived) _notes.Add((id, PauseNote.Left));
                _who.Remove(id);
            }
        }

        // What to tell the others this tick (null: nothing). pausedHere: our pause menu is up while we still tick.
        // stallEnded: our tick was stopped and the receiver said "pause" meanwhile (ServerLink.TakeStallSaid).
        public string OwnTick(bool pausedHere, bool stallEnded, long now)
        {
            if (Holding && now - _holdSince > LimitMs) { Holding = false; _notes.Add((0, PauseNote.HoldEnded)); }
            if (pausedHere || Holding)
            {
                if (_ownPaused && !stallEnded && now - _ownSaidMs < AgainMs) return null;
                _ownPaused = true;
                _ownSaidMs = now;
                _resumeAgainMs = -1;
                return Pause;
            }
            if (_ownPaused || stallEnded)
            {
                _ownPaused = false;
                _resumeAgainMs = now + ResumeAgainMs;
                return Resume;
            }
            if (_resumeAgainMs >= 0 && now >= _resumeAgainMs) { _resumeAgainMs = -1; return Resume; }
            return null;
        }

        // Partners we wait for now (paused, and not given up on), longest first.
        public List<byte> Pausers => _who.Where(kv => kv.Value.Since >= 0 && !kv.Value.Waived)
                                         .OrderBy(kv => kv.Value.Since).ThenBy(kv => kv.Key).Select(kv => kv.Key).ToList();

        // Our game holds still: someone we wait for is paused, or we paused everyone ourselves.
        public bool Frozen => Holding || _who.Values.Any(e => e.Since >= 0 && !e.Waived);

        // This partner is paused and we wait for them (their silence isn't "away": nobody plays meanwhile).
        public bool Holds(byte id) => _who.TryGetValue(id, out var e) && e.Since >= 0 && !e.Waived;

        // Until play goes on by itself (the soonest limit among the pauses we wait for, our own hold included).
        public long LeftMs(long now)
        {
            long left = long.MaxValue;
            foreach (var e in _who.Values) if (e.Since >= 0 && !e.Waived) left = Math.Min(left, LimitMs - (now - e.Since));
            if (Holding) left = Math.Min(left, LimitMs - (now - _holdSince));
            return left == long.MaxValue ? 0 : Math.Max(0, left);
        }

        // We don't wait for the pauses on now (a later pause by the same player counts again).
        public void PlayOn()
        {
            foreach (var kv in _who)
                if (kv.Value.Since >= 0 && !kv.Value.Waived) { kv.Value.Waived = true; _notes.Add((kv.Key, PauseNote.PlayOn)); }
        }

        public List<(byte id, PauseNote note)> TakeNotes()
        {
            var list = new List<(byte, PauseNote)>(_notes);
            _notes.Clear();
            return list;
        }

        // The session ended: nobody is paused, and we hold nobody.
        public void Clear()
        {
            _who.Clear();
            _notes.Clear();
            Holding = false;
            _ownPaused = false;
            _resumeAgainMs = -1;
        }
    }
}
