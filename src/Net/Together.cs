// Playing the host's story together (community build; the user, 2 Dec: "the party system is confusing", they "just want
// to play the host's story together"). Replaces the mission party's invite/accept, the host's on/off switch and the
// 30 s "going to the host - N stays 5 minutes" question. A guest in the session is with the host, nothing to join:
//  - free roam: go where you like; only a guest close to the host is taken along through the host's fades (fast
//    travel, sleeping) and cutscenes, as before;
//  - the host's story mission: a guest far away gets a short countdown ("going to <host>'s mission in 10 s - press
//    N to stay here") and is put next to the host behind a black screen;
//  - one way to play apart, a co-op menu row: "Go off on my own" / "Rejoin <host>". N on the countdown does the same.
//    A guest on their own is reminded when the host starts a mission, and is with the host again by themselves once
//    they ride back to them;
//  - nothing a host can switch off and forget: [Gameplay] KeepTogether=No in the ini is the only off switch.
// Free roam is each player's own (the user, 4 Dec: "outside of mission we should be able to openworld happily, play the
// game as normal"): the host's fades there (sleeping, a shop, camp, fast travel) never black out or freeze a guest, and
// a guest only shares a free-roam cutscene standing right with the host (Together.Covers). When the host fast travels
// away from a guest who was with them, the guest is asked whether to go along (TravelOffer: Y within 20 s).
// Wire (protocol 14, no change): the old Invite/Accept/Decline/End still go out so older builds behave as before; the
// guest's choice goes to the host as NoticeKind.Together "own"/"with" (older hosts ignore it). Pure: tested.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    /// <summary>The countdown before a far guest is taken to the host's mission. N stays (the guest goes off on their
    /// own), Y goes now, silence goes when it runs out.</summary>
    public sealed class ComeAlong
    {
        public const int AskMs = 10_000;

        long _askedAt = -1;

        public bool Asking => _askedAt >= 0;

        /// <summary>Seconds left, for the line on screen.</summary>
        public int SecondsLeft(long now) => (int)((AskMs - (now - _askedAt) + 999) / 1000);

        /// <summary>Each tick: true when it's time to go. Not wanted: the countdown is dropped.</summary>
        public bool Tick(bool wanted, long now)
        {
            if (!wanted) { _askedAt = -1; return false; }
            if (_askedAt < 0) { _askedAt = now; return false; }
            if (now - _askedAt < AskMs) return false;
            _askedAt = -1;
            return true;
        }

        /// <summary>N: stay here. True when there was a countdown to answer.</summary>
        public bool Stay()
        {
            if (!Asking) return false;
            _askedAt = -1;
            return true;
        }

        /// <summary>Y: go now. True when there was a countdown to answer.</summary>
        public bool GoNow() => Asking;

        public void Reset() => _askedAt = -1;
    }

    /// <summary>A guest's side: with the host (the default) or on their own, and whether the host's game brings
    /// guests along at all (an End from it: the old party switch, or KeepTogether=No there).</summary>
    public sealed class GuestTogether
    {
        public const float FarM = Authority.LeaveRadius;   // past this the guest's own game runs their area
        public const float AwayM = 150f;   // on your own and this far off once...
        public const float BackM = 30f;    // ...then this close again: you're back with the host
        public const int MissionWindowMs = 30000;   // a failed mission ends and starts again within this: still "in a mission"

        byte _host;
        bool _wentAway, _greeted;
        // The last host we were with, and whether we'd gone off on our own: the same host back after a dropped link
        // (or a new player id from their server) keeps that choice and isn't greeted again.
        string _hostName, _lastName;
        bool _lastSolo;

        public bool Solo { get; private set; }
        /// <summary>The host's game doesn't bring guests along.</summary>
        public bool HostAlone { get; private set; }
        /// <summary>Kept with the host: brought to their missions, covered for their cutscenes and loads.</summary>
        public bool With => _host != 0 && !Solo && !HostAlone;

        /// <summary>Every tick with the current host (0: none) and their name. A new host starts everyone with them
        /// again; the same host back after a drop keeps "on my own" and the greeting already said.</summary>
        public bool SetHost(byte host, string name = null)
        {
            if (host == _host) return false;
            if (_host != 0) { _lastName = _hostName; _lastSolo = Solo; }
            bool same = host != 0 && !string.IsNullOrEmpty(name) && name == _lastName;
            _host = host; _hostName = host == 0 ? null : name;
            Solo = same && _lastSolo; HostAlone = false; _wentAway = false; _greeted = same;
            return true;
        }

        public void GoSolo() { Solo = true; _wentAway = false; }
        public void Rejoin() { Solo = false; _wentAway = false; }

        /// <summary>The host's game brings guests along (Invite) or not (End). True when that changed.</summary>
        public bool SetHostAlone(bool alone)
        {
            if (alone == HostAlone) return false;
            HostAlone = alone;
            return true;
        }

        /// <summary>The one-off "you're with the host" line: once per host.</summary>
        public bool Greet()
        {
            if (_greeted || !With) return false;
            _greeted = true;
            return true;
        }

        /// <summary>On your own, every tick: true once you've been AwayM off since going solo and are back within BackM
        /// of the host (not while the host's screen is black: being moved there isn't riding back).</summary>
        public bool CameBack(float distance, bool hostHidden)
        {
            if (!Solo || HostAlone) return false;
            if (distance > AwayM) _wentAway = true;
            if (!_wentAway || hostHidden || distance > BackM) return false;
            Rejoin();
            return true;
        }

        /// <summary>The co-op menu row (null: none).</summary>
        public string MenuLabel(string host) => _host == 0 || HostAlone ? null : Solo ? "Rejoin " + host : "Go off on my own";

        public string MenuHelp(string host) => Solo
            ? $"Go back to {host}: you're put next to them and come along into their missions again."
            : $"Play away from {host} for a while: their missions and cutscenes won't pull you in. You stay in their story. Pick Rejoin {host} to go back.";

        /// <summary>For the status line (F10).</summary>
        public string Status(string host) => _host == 0 ? "" : HostAlone ? $"{host} plays without bringing guests along"
                                           : Solo ? $"on your own (menu: Rejoin {host})" : $"with {host}";
    }

    public static class Together
    {
        /// <summary>A far guest, not already behind the black screen, is asked to come along only for the host's story
        /// mission. In free roam they go where they like.</summary>
        public static bool AskToComeAlong(bool with, bool far, bool covered, bool hostInMission) => with && far && !covered && hostInMission;

        /// <summary>A far guest the host's fades and cutscenes leave alone: free roam (fast travel, sleeping, a shop).</summary>
        public static bool LeaveAlone(bool far, bool covered, bool hostInMission) => far && !covered && !hostInMission;

        /// <summary>What of the host's makes our screen go black with theirs (a guest with them, not down). In their story
        /// mission: their cutscenes and their fades. In free roam: only a cutscene, and only standing right with them;
        /// their sleep, shop, camp or fast-travel fades are theirs alone.</summary>
        public static bool Covers(bool cutscene, bool faded, bool hostInMission, float distance) =>
            hostInMission ? cutscene || faded : cutscene && distance <= SceneWithM;
        public const float SceneWithM = 50f;

        /// <summary>The host has been silent this long while we're covered for them: the black screen lifts (a host
        /// game that froze or closed in a cutscene never ends it). Longer than any loading screen.</summary>
        public const int SilentMs = 120000;
        public static bool HostGone(long silentMs) => silentMs > SilentMs;

        // NoticeKind.Together, guest -> host.
        public const string Own = "own", With = "with";

        /// <summary>The notice's choice: true on their own, false with the host, null for anything else (newer words).</summary>
        public static bool? ReadSolo(string text) => text == Own ? true : text == With ? false : (bool?)null;

        /// <summary>Host side: who's with us. Everyone else in the session but the ones who said they're on their own:
        /// no accept to lose on the way.</summary>
        public static List<byte> Guests(IEnumerable<byte> session, byte host, ICollection<byte> solo)
        {
            var l = new List<byte>();
            foreach (byte id in session) if (id != host && id != 0 && !solo.Contains(id) && !l.Contains(id)) l.Add(id);
            return l;
        }
    }

    /// <summary>Free roam: the host fast travelled (or was moved) away from a guest who was with them. Their fade no longer
    /// takes the guest along, so the guest is asked instead: "Y: go to them", for OfferMs. Seen from the guest's side
    /// alone, as the host's position jumping: far, faster than any ride or train, from near us.</summary>
    public sealed class TravelOffer
    {
        public const float JumpM = 150f;       // the host moved at least this far...
        public const float JumpSpeed = 100f;   // ...faster than this (m/s): fast travel, a respawn or a move, not a ride or a train
        public const float WithM = GuestTogether.FarM;   // we were this close to where they were: travelling together
        public const int OfferMs = 20000;

        Vec3 _last;
        bool _has;
        long _lastAt, _openedAt = -1;

        /// <summary>Metres from us to the host at the last tick.</summary>
        public float Distance { get; private set; }

        public bool Open(long now) => _openedAt >= 0 && now - _openedAt < OfferMs;

        /// <summary>Each tick with the host's position and ours. hostInMission: no offer (the mission countdown brings
        /// a guest along there). True when an offer opened this tick.</summary>
        public bool Tick(Vec3 host, Vec3 me, bool hostInMission, long now)
        {
            bool opened = false;
            Distance = Vec3.Distance(me, host);
            if (!_has) { _last = host; _lastAt = now; _has = true; return false; }
            float jump = Vec3.Distance(_last, host);
            if (jump > 0.01f)   // a new position of theirs (one arrives a few times a second, not every tick)
            {
                float dt = System.Math.Max(0.05f, (now - _lastAt) / 1000f);
                if (!hostInMission && jump >= JumpM && jump / dt >= JumpSpeed && Vec3.Distance(me, _last) <= WithM) { _openedAt = now; opened = true; }
                _last = host; _lastAt = now;
            }
            if (hostInMission || Distance <= StoryPull.NextToM) _openedAt = -1;   // the countdown's job, or we're with them already
            return opened;
        }

        /// <summary>Y: true when there was an offer to take (it's gone then).</summary>
        public bool Take(long now)
        {
            if (!Open(now)) return false;
            _openedAt = -1;
            return true;
        }

        public void Reset() => _openedAt = -1;

        /// <summary>Another host, or none: their old position means nothing.</summary>
        public void Forget() { _has = false; _openedAt = -1; }
    }
}
