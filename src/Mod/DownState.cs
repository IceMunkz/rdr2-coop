// Going down instead of dying while partners are in the session (the author, 26 Oct: the death screen counts as a
// cutscene and the game's respawn looked like an automatic revive; "suppress that until all party members are
// dead"). Host and guests alike: low health puts us on the ground (safe, unable to act) until a partner revives us
// (holding the revive key next to us) or no enemy near has fought for 10 s, then we get up (next to the area's owner
// when we were in their area). If the game kills us anyway (a one-shot kill, a fall, fire), its respawn and death
// camera are held back and we're brought back where we fell, down. That hold stays on while anyone else is in the
// session, whatever state they're in: a partner who is down, far, knocked over or in a cutscene still counts (2 Dec:
// it went off whenever the guest was down, and the host's next hit killed them for real and failed the mission).
// The game's own death happens only when every player has been down for a few seconds, or nobody revives us in
// 3 min (a story mission fails, the game respawns us); the rules are in Net/Revive.cs. The bleed-out pauses while the
// area's owner is in a cutscene or loading, and a down player whose controls something else hands back (the mission
// party showing us after a cutscene) is put down again. While down the screen says who can help and how long is left.
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class DownState
    {
        const float DownAt = 0.15f;       // of max health
        const int ClearScreenMs = 30000;  // after bringing us back from the game's death: its respawn screen is lifted for this long
        const int KillTryMs = 3000;       // letting a death through: health 0 again each tick until the game has us dead

        public bool IsDown { get; private set; }
        /// <summary>Our own player is down (MirrorWorld: brawling copies leave us alone meanwhile; Erekle2909).</summary>
        public static bool MeDown => _current != null && _current.IsDown;
        static DownState _current;
        public DownState() { _current = this; }
        public string ReviveKey = "F7";   // for the "they hold F7 next to you" line
        readonly DownClock _clock = new DownClock();
        long _calmSince = -1, _lastRagdoll, _deadSince = -1, _clearScreenUntil = -1, _letThroughAt = -1;
        long _now;   // the last tick's clock: GoDown also comes from a hit between ticks
        bool _wasDead, _returnAfterDeath, _held, _guarding, _clearLogged, _letGo, _letThrough, _waitLogged;
        int _handBacks;   // this time down: how often something handed our controls back (a mission script does it every frame)
        static readonly uint[] KeepWhileDown = { 0xA987235F, 0xD2047988, 0xD82E0BD2, 0x4A903C11 };   // INPUT_LOOK_LR, INPUT_LOOK_UD, INPUT_FRONTEND_PAUSE(_ALTERNATE)

        static Ped Me => Game.Player.Character;
        static int Health => ENTITY.GET_ENTITY_HEALTH(Me.Handle);
        static int MaxHealth => System.Math.Max(1, Me.MaxHealth);

        // Time our game stood still (a group pause, our own pause menu): the bleed-out waits that long too.
        public void Postpone(long ms) { if (IsDown) _clock.Postpone(ms); }

        // Would this hit (from the area owner's NPCs) finish us? Then go down instead.
        public bool WouldFinish(int damage) => !IsDown && !_letThrough && Health - damage <= MaxHealth * DownAt;

        public void GoDown(string why)
        {
            if (IsDown) return;
            IsDown = true;
            _clock.Start(_now);
            _handBacks = 0;
            var me = Me;
            ENTITY.SET_ENTITY_HEALTH(me.Handle, System.Math.Max(1, (int)(MaxHealth * 0.1f)), 0);
            ENTITY.SET_ENTITY_INVINCIBLE(me.Handle, true);
            PLAYER.SET_PLAYER_CONTROL(Game.Player.Handle, false, 0, false);
            PED.SET_PED_TO_RAGDOLL(me.Handle, 2000, 2000, 0, false, false, null);
            CoopScript.Log("down: " + why);
            Stats.Add("downs");
        }

        public void GetUp(Vector3? at, string why)
        {
            if (!IsDown) return;
            IsDown = false;
            if (_handBacks > 1) CoopScript.Log($"down: our controls were handed back {_handBacks} times while down (a mission script sets them every frame): the inputs were blocked instead");
            _handBacks = 0;
            _clock.Stop();
            var me = Me;
            if (at.HasValue)
            {
                STREAMING.REQUEST_COLLISION_AT_COORD(at.Value);
                ENTITY.SET_ENTITY_COORDS(me.Handle, at.Value, false, false, false, false);
            }
            ENTITY.SET_ENTITY_INVINCIBLE(me.Handle, false);
            ENTITY.SET_ENTITY_HEALTH(me.Handle, MaxHealth / 2, 0);
            PLAYER.SET_PLAYER_CONTROL(Game.Player.Handle, true, 0, false);
            TASK.CLEAR_PED_TASKS(me.Handle, false, false);
            Notify.Say("Co-op: " + why, SayLevel.Important, clear: "down");
            CoopScript.Log("up: " + why);
        }

        // Our own mission cut to a cutscene while we're down (ReviveRules.UpForOwnScene): up, quietly. No move, no
        // CLEAR_PED_TASKS and no control handed back as GetUp does: the scene has the player and gives control back
        // itself when it ends (handing it back mid-scene could let the player walk off during it).
        void UpForScene()
        {
            IsDown = false;
            if (_handBacks > 1) CoopScript.Log($"down: our controls were handed back {_handBacks} times while down (a mission script sets them every frame): the inputs were blocked instead");
            _handBacks = 0;
            _clock.Stop();
            var me = Me;
            ENTITY.SET_ENTITY_INVINCIBLE(me.Handle, false);
            if (Health < MaxHealth / 2) ENTITY.SET_ENTITY_HEALTH(me.Handle, MaxHealth / 2, 0);
            Notify.Drop("down");
            CoopScript.Log($"up: our mission cut to a cutscene ({MissionProbe.SceneLabel ?? "?"}) while we were down: up, the scene keeps the player");
        }

        // The session is over or the mod stops: up if down, and the game's respawn back to normal (left held, a death
        // after a disconnect waited for a revive that could never come).
        public void Clear(string why)
        {
            GetUp(null, why);
            Guard(false, why);
            _letGo = _letThrough = _wasDead = _returnAfterDeath = false;
            _deadSince = _clearScreenUntil = _letThroughAt = _calmSince = -1;
        }

        // following: we are in someone else's area. ownerPos: where its owner is (null when it's us).
        // combat: an enemy near us fought just now. hold: the owner is in a cutscene or loading, so quiet doesn't
        // mean the fight's over and nobody can come to us. partners: everyone else in the session.
        // waitForHost: we're in the host's mission party and the host is down or dead in their story mission
        // (MissionParty.HoldOwnDeath): our own death waits for their restart even when everyone's down, since it would
        // only run our own game's death and respawn away from them. upWithHost: that restart is done and we're with them.
        // partyBringsBack: a guest with the host in story co-op: after the game's respawn MissionParty takes us back to the
        // host behind its black screen (StoryTravel.AfterRespawn), so our own move beside the owner (no fade) stays off.
        public void Tick(bool following, Vector3? ownerPos, bool combat, bool hold, string ownerName, IList<Partner> partners, long now,
                         bool waitForHost = false, bool upWithHost = false, bool partyBringsBack = false)
        {
            _now = now;
            // Our own story mission failed with us alive (its fail camera runs: an ally died, we left them...): the game's
            // mission-failed screen and retry go ahead, never held back or lifted by us, and we're not left down under it
            // (from Erekle2909's fork; a death of ours is still brought back below as before).
            if (MissionProbe.StoryMission && !Me.IsDead && CAM.IS_DEATH_FAIL_CAMERA_RUNNING())
            {
                Guard(false, "our story mission failed");
                _clearScreenUntil = -1;
                if (IsDown) GetUp(null, "mission failed");
                return;
            }
            if (ReviveRules.UpForOwnScene(IsDown, following, MissionProbe.StoryMission, MissionProbe.InMissionScene)) { UpForScene(); return; }
            var me = Me;
            int count = partners.Count;
            bool holdDeath = ReviveRules.HoldDeath(count, _letThrough);
            // Brought back from a death (_letGo): down we're invincible, and the death the game held back stayed pending
            // while held (Esc, the map and the minimap stayed dead: 30 Oct), so the hold waits until we're up.
            Guard(holdDeath && !_letGo, count == 0 ? "nobody else in the session" : _letThrough ? "this death goes ahead" : "brought back down: invincible until up");

            if (me.IsDead)
            {
                if (_deadSince < 0) _deadSince = now;
                if (holdDeath && now - _deadSince < ReviveRules.BringBackForMs) { BringBack(me, now); return; }
                if (holdDeath) LetThrough($"couldn't bring us back from the game's death in {ReviveRules.BringBackForMs / 1000} s: its respawn goes ahead", now);
                if (IsDown) { IsDown = false; _clock.Stop(); }   // dead now, not down: after the respawn we're up
                _wasDead = true;
                return;
            }
            _deadSince = -1;
            if (_wasDead) { _wasDead = false; _letThrough = false; _returnAfterDeath = StoryTravel.DownStateReturns(following, partyBringsBack); _calmSince = -1; }
            if (partyBringsBack) _returnAfterDeath = false;   // with the host now (a later tick): the party moves us, never this
            if (_letThrough)
            {
                // Let through but not dead yet: health 0 again (never back down, nor stuck between the two).
                if (now - _letThroughAt < KillTryMs) { ENTITY.SET_ENTITY_INVINCIBLE(me.Handle, false); ENTITY.SET_ENTITY_HEALTH(me.Handle, 0, 0); return; }
                _letThrough = false;
                CoopScript.Log("down: the game didn't kill us when let through: alive, so the hold is back");
            }
            if (now < _clearScreenUntil) ClearDeathScreen();
            if (_letGo && !IsDown) _letGo = false;   // up again: the hold back (the next death waits for a revive again)

            if (!IsDown)
            {
                if (count > 0 && Health <= MaxHealth * DownAt) GoDown("low health");
                else if (_returnAfterDeath && ownerPos.HasValue)
                {
                    if (combat || Held(hold, ownerName)) _calmSince = -1;
                    else if (_calmSince < 0) _calmSince = now;
                    else if (now - _calmSince > DownClock.CalmMs)
                    {
                        _returnAfterDeath = false;
                        ENTITY.SET_ENTITY_COORDS(me.Handle, Beside(ownerPos.Value), false, false, false, false);
                        Notify.Say($"Co-op: back with {ownerName}");
                    }
                }
                return;
            }

            if (upWithHost && count > 0) { GetUp(null, $"back on your feet with {ownerName}"); return; }   // MissionParty already put us next to them
            bool allOthersDown = PartyDown.AllDown(partners.Select(p => p.Down));
            if (waitForHost && allOthersDown && !_waitLogged) { _waitLogged = true; CoopScript.Log($"down: every partner is down, but {ownerName}'s mission restarts: we wait for it instead of dying"); }
            if (!waitForHost) _waitLogged = false;
            if (waitForHost) allOthersDown = false;   // as if someone could still get us up: the restart will
            bool held = Held(hold, ownerName);
            switch (_clock.Tick(now, count, allOthersDown, combat, held))
            {
                case DownStep.Alone: GetUp(null, "your partners have left"); return;
                case DownStep.CalmUp:
                    // Near the owner we get up where we lie: moving us beside them dropped us from a height first
                    // (Erekle2909's tester, 3 Dec: "falls from the sky for a moment" after each get-up in a brawl).
                    bool far = ownerPos.HasValue && me.Position.DistanceTo(ownerPos.Value) > FarFromOwnerM;
                    GetUp(far ? Beside(ownerPos.Value) : (Vector3?)null, "the fight's over - back on your feet"); return;
                case DownStep.EveryoneDown:
                    LetThrough(count == 1 ? $"{partners[0].Name} is down too: the game's own death goes ahead" : "every partner is down too: the game's own death goes ahead", now);
                    Notify.Say("Co-op: everyone's down", SayLevel.Important, clear: "down");
                    return;
                case DownStep.BleedOut:
                    LetThrough($"no revive in {DownClock.BleedOutMs / 1000} s: the game's own death goes ahead", now);
                    Notify.Say("Co-op: you bled out", SayLevel.Important, clear: "down");
                    return;
            }

            // Kept limp: a ragdoll that ran out stood us up for a moment before the next one knocked us over again, a
            // get-up-fall-over loop every few seconds (3 Dec test). While limp, the timer is reset each tick instead.
            if (PED.IS_PED_RAGDOLL(me.Handle)) PED.RESET_PED_RAGDOLL_TIMER(me.Handle);
            else if (now - _lastRagdoll > 500)
            {
                _lastRagdoll = now;
                PED.SET_PED_TO_RAGDOLL(me.Handle, 4000, 4000, 0, false, false, null);
            }
            // Something handed our controls back (the mission party after a cutscene): still down. Some mission scripts
            // (mudtown1, rcm_down1) hand them back every frame: taking them away each frame fought the script and wrote
            // a log line a frame (13 000 lines on 10 installs, 3 Dec logs). After the first time the script keeps its
            // control and our inputs are blocked each frame instead (looking around and the pause menu still work).
            if (PLAYER.IS_PLAYER_CONTROL_ON(Game.Player.Handle))
            {
                if (_handBacks++ == 0)
                {
                    PLAYER.SET_PLAYER_CONTROL(Game.Player.Handle, false, 0, false);
                    CoopScript.Log("down: controls were handed back while down (a cutscene ending or a mission script): taken again");
                }
                ENTITY.SET_ENTITY_INVINCIBLE(me.Handle, true);
                PAD.DISABLE_ALL_CONTROL_ACTIONS(0);
                foreach (uint input in KeepWhileDown) PAD.ENABLE_CONTROL_ACTION(0, input, false);
            }
            Draw(partners, held ? ownerName : null, now);
        }

        // The game's own death goes ahead (bled out, everyone down, or it couldn't be undone): not down any more, the
        // hold off until we're alive again (switched back on while dead it held the respawn forever: 31 Oct).
        void LetThrough(string why, long now)
        {
            _letThrough = true;
            _letThroughAt = now;
            Guard(false, "this death goes ahead");
            var me = Me;
            if (IsDown) { IsDown = false; _clock.Stop(); }
            ENTITY.SET_ENTITY_INVINCIBLE(me.Handle, false);
            PLAYER.SET_PLAYER_CONTROL(Game.Player.Handle, true, 0, false);
            if (!me.IsDead) ENTITY.SET_ENTITY_HEALTH(me.Handle, 0, 0);
            CoopScript.Log("down: " + why);
        }

        // While anyone else is in the session, the game's respawn after a death waits and its death camera stays off.
        void Guard(bool on, string whyOff)
        {
            if (on) CAM._SET_START_CINEMATIC_DEATH_CAM(false);
            if (on == _guarding) return;
            _guarding = on;
            MISC.PAUSE_DEATH_ARREST_RESTART(on);
            CoopScript.Log(on ? "down: the game's respawn after a death is held back while a partner is in the session"
                              : $"down: the game's respawn after a death is back to normal ({whyOff})");
        }

        // The game killed us although a partner could still revive us: back where we fell, down.
        void BringBack(Ped me, long now)
        {
            uint cause = PED.GET_PED_CAUSE_OF_DEATH(me.Handle);
            PED.RESURRECT_PED(me.Handle);
            if (me.IsDead) return;   // not yet: tried again next tick (BringBackForMs)
            if (CAM.IS_SCREEN_FADED_OUT() || CAM.IS_SCREEN_FADING_OUT()) CAM.DO_SCREEN_FADE_IN(500);
            GRAPHICS.ANIMPOSTFX_STOP_ALL();   // the death screen's colour effect
            _clearScreenUntil = now + ClearScreenMs; _clearLogged = false;
            _letGo = true;   // the hold waits until we're up (see Tick)
            _deadSince = -1;
            IsDown = false;
            GoDown($"the game killed us (cause {cause:X8}): brought back where we fell instead");
        }

        // The game's death sequence keeps going after we're brought back: it faded to its black respawn screen with
        // the spinning revolver and stayed there, revived or not, and partners saw "in a cutscene" and couldn't revive
        // (a tester's host, 28 Oct). We're alive: no respawn screen.
        void ClearDeathScreen()
        {
            bool loading = DLC.GET_IS_LOADING_SCREEN_ACTIVE(), spinner = HUD.BUSYSPINNER_IS_ON();
            if (!loading && !spinner && !CAM.IS_SCREEN_FADED_OUT() && !CAM.IS_SCREEN_FADING_OUT()) return;
            if (loading) SCRIPTS.SHUTDOWN_LOADING_SCREEN();
            if (spinner) HUD.BUSYSPINNER_OFF();
            CAM.DO_SCREEN_FADE_IN(500);
            if (!_clearLogged) { _clearLogged = true; CoopScript.Log($"down: the game's respawn screen came up after it brought us back (loading screen {loading}, spinner {spinner}): lifted"); }
        }

        // Whether the get-up and bleed-out timers are paused, logged when that changes.
        bool Held(bool hold, string ownerName)
        {
            if (hold != _held) CoopScript.Log(hold ? $"down: timers paused: {ownerName} is in a cutscene or loading" : "down: timers running again: the cutscene or loading is over");
            _held = hold;
            return hold;
        }

        static readonly Color Title = Color.FromArgb(240, 230, 80, 60), Body = Color.FromArgb(230, 240, 230, 210);

        // Every frame while down, above the game's subtitles (a story mission's lines stay readable): who can help, and
        // how long is left. Replaces the old subtitle every 4 s, which hid the mission's own.
        void Draw(IList<Partner> partners, string heldBy, long now)
        {
            if (MissionProbe.InMissionScene || Cutscenes.Playing) return;
            var lines = ReviveRules.DownLines(partners, _clock.BleedSecondsLeft(now), _clock.EveryoneDownSecondsLeft(now), heldBy, ReviveKey);
            Centred("You're down", 0.70f, 0.6f, Title);
            for (int i = 0; i < lines.Count; i++) Centred(lines[i], 0.745f + i * 0.03f, 0.38f, Body);
        }

        static void Centred(string text, float y, float scale, Color c) => Ui.Text(text, 0.5f - text.Length * 0.00875f * scale, y, scale, c);

        // Clear floor beside them (Mod/Landing.cs), else a couple of metres off as before.
        const float FarFromOwnerM = 25f;   // further than this from the owner on getting up: moved beside them

        static Vector3 Beside(Vector3 p) =>
            LandingSpot.Near(p, 0f, 0, PLAYER.PLAYER_PED_ID()) is Vector3 at ? at + new Vector3(0f, 0f, 0.5f) : p + new Vector3(2f, 2f, 0f);
    }
}
