// Slow motion in co-op ([Gameplay] SlowMotion=Off|Own|Shared; the rules and why: src/Net/SlowMoRules.cs).
// Once a frame: our game's speed against real time is measured (the playback clock of partners' stand-ins
// follows it), our own slow motion is told to partners (Shared), and theirs is applied here, capped.
// Off is the old NoSlowMotion (beta 8.5): the script time scale held at 1, the weapon wheel's slow-down off.
// Its "slow motion still seen" line came mostly from hitches (a long frame, whose game step the game caps)
// and from Dead Eye, whose slow-down is the game's own code, not a script time scale anyone sets "after us";
// it is now said only for slow motion lasting a few frames, with what it was.
// Only this class sets the time scale for slow motion. GroupPause (or anything else that owns the time scale
// for a while) sets StandBack meanwhile; Requested says what we would ask for, to combine with its own.
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class SlowMo
    {
        public static SlowMoMode Mode = SlowMoMode.Shared;
        public static bool StandBack { get; set; }   // another feature owns the time scale for now (GroupPause): we set nothing
        public static float Requested { get; private set; } = 1f;   // the time scale we want this frame (1: none)
        public static float LocalRatio { get; private set; } = 1f;  // our game's speed against real time, last frame
        public static float PlaybackRate { get; private set; } = 1f; // how fast partners' movement plays back here
        public static bool JustEnded { get; private set; }          // our slow motion (or a partner's we followed) ended this frame

        static readonly SlowMoDetector _detector = new SlowMoDetector();
        static readonly SlowMoSender _sender = new SlowMoSender();
        static readonly SharedSlowMo _shared = new SharedSlowMo();
        static bool _said, _holding, _wasSlow;
        static long _applyEndMs = long.MinValue / 2;
        static long _loadedMs;   // the mod started, or a loading screen was up, then (SlowMoRules.Settling)
        static bool _started;
        static int _logged;
        const int MaxLogged = 6;

        // Every frame, connected or not (link may be null or not connected: nothing is sent then).
        public static void Tick(ServerLink link, long now)
        {
            JustEnded = false;
            if (Mode != SlowMoMode.Shared && _holding)   // switched away from Shared (F10 > Settings) while following a partner's
            {
                _holding = false;
                _applyEndMs = now;
                _shared.Clear();
                if (!StandBack) MISC.SET_TIME_SCALE(1f);
            }
            if (!_said)
            {
                _said = true;
                CoopScript.Log(Mode == SlowMoMode.Off ? "slow motion: off, the weapon wheel and scripts run at normal speed ([Gameplay] SlowMotion=Off)"
                    : Mode == SlowMoMode.Own ? "slow motion: the game's own, in our game only; partners' stand-ins slow with it and catch up after ([Gameplay] SlowMotion=Own)"
                    : "slow motion: shared, Dead Eye and kill cams slow partners nearby too, 3 s at most, half speed at the slowest ([Gameplay] SlowMotion=Shared)");
            }
            bool loading = DLC.GET_IS_LOADING_SCREEN_ACTIVE();
            if (loading || !_started) { _started = true; _loadedMs = now; }
            bool quiet = Cutscenes.Playing || MissionProbe.InMissionScene || HUD.IS_PAUSE_MENU_ACTIVE() || loading;
            bool settling = SlowMoRules.Settling(now, _loadedMs);   // the first 15 s after loading (Erekle2909's fork)
            float ratio = SlowMoRules.Ratio(MISC.GET_FRAME_TIME(), MISC.GET_SYSTEM_TIME_STEP());
            bool deadEye = PLAYER._IS_SPECIAL_ABILITY_ACTIVE(PLAYER.PLAYER_ID());
            // While we follow a partner's slow motion our own frames run slow by our own hand: not ours to report.
            bool applying = _holding || now - _applyEndMs < 300;
            // Slow motion is what the clock says, never the Dead Eye flag alone (were that flag ever wrong, partners
            // would be slowed for nothing); the flag only tells our Dead Eye apart from a partner's we follow.
            bool changed = _detector.Feed(quiet || settling || (applying && !deadEye) ? 1f : ratio);
            bool ownSlow = _detector.Slow && !quiet;
            // Partners' stand-ins slow only with real slow motion (or a partner's we follow), not with the x0.80-0.92
            // that ordinary play measures (the two clocks differ slightly).
            LocalRatio = quiet || !(_detector.Slow || _holding) ? 1f : ratio;

            if (Mode == SlowMoMode.Off) TickOff(quiet, deadEye, changed);
            else if (Mode == SlowMoMode.Shared) TickShared(link, quiet, ownSlow, now);
            else Requested = 1f;

            bool slowNow = ownSlow || _holding;
            if (_wasSlow && !slowNow) JustEnded = true;
            _wasSlow = slowNow;
            PlaybackRate = SlowMoRules.PlaybackRate(Mode, LocalRatio, Mode == SlowMoMode.Shared && _sender.On, _holding ? Requested : 1f);
        }

        static void TickOff(bool quiet, bool deadEye, bool changed)
        {
            Requested = 1f;
            if (quiet || StandBack) return;
            HUD._DISABLE_REDUCED_MENU_TIME_SCALE();
            MISC.SET_TIME_SCALE(1f);
            if (changed && _detector.Slow && _logged < MaxLogged)
            {
                _logged++;
                CoopScript.Log(deadEye ? $"slow motion still seen: Dead Eye (x{_detector.Scale:0.00}); its slow-down is the game's own and the time scale can't undo it"
                                       : $"slow motion still seen: the game runs at x{_detector.Scale:0.00} for a few frames (a kill cam or a mission's own slow motion)");
            }
        }

        static void TickShared(ServerLink link, bool quiet, bool ownSlow, long now)
        {
            bool connected = link != null && link.State == RDR2Coop.Net.LinkState.Connected && link.Roster.Count > 1;
            if (connected && !quiet) HUD._DISABLE_REDUCED_MENU_TIME_SCALE();   // the weapon wheel holds nobody up (alone: the game's own)
            string text = connected ? _sender.Next(ownSlow && !quiet, _detector.Slow ? _detector.Scale : 0.35f, now) : null;
            if (text != null) link.SendNotice(Protocol.Broadcast, NoticeKind.SlowMo, text);

            float want = connected && !quiet ? _shared.ScaleAt(now) : 1f;
            Requested = want;
            if (StandBack) return;
            if (want < 1f)
            {
                MISC.SET_TIME_SCALE(want);   // every frame: scripts that set their own scale win only for a frame
                _holding = true;
            }
            else if (_holding)
            {
                _holding = false;
                _applyEndMs = now;
                MISC.SET_TIME_SCALE(1f);   // once: our own slow motion after this is the game's, left alone
                CoopScript.Log("slow motion: a partner's slow motion is over here");
            }
        }

        // A partner's slow motion (Shared only; others ignore it). near: they are within SlowMoRules.ShareRange.
        public static void OnNotice(byte from, string text, bool near, string name, long now)
        {
            if (Mode != SlowMoMode.Shared || !SlowMoRules.TryParse(text, out bool on, out float scale)) return;
            if (_shared.OnNotice(from, on, scale, near, now))
                CoopScript.Log($"slow motion: {name}'s (x{scale:0.00}) slows us too, at x{System.Math.Max(scale, SlowMoRules.ShareFloor):0.00} for {SlowMoRules.ShareMaxMs / 1000} s at most");
        }

        public static void Forget(byte id) => _shared.Forget(id);

        // Session over or the mod stopping: never leave the game slowed.
        public static void Clear()
        {
            _shared.Clear();
            _detector.Reset();
            if (_holding) { _holding = false; MISC.SET_TIME_SCALE(1f); }
            Requested = 1f;
            PlaybackRate = 1f;
        }
    }
}
