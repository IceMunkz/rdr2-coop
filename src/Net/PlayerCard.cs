// What the co-op UI says about each player (the party list top right, the co-op menu's Players tab): their name,
// whether they host, their health, what's up with them (down, dead, in a cutscene, loading, paused, away, fishing...),
// how they travel (on foot, on horseback, driving, riding along, on a train, behind a partner), how far away and which
// way, and how their connection looks from here. Only what this game already hears is used (their state packets, the
// group pause, their activity notices): protocol 14 is unchanged, so there's no true ping; "signal" is how long ago
// their last position arrived and how unevenly they come. Pure: the tests run it.
using System;
using System.Collections.Generic;
using System.Linq;

namespace RDR2Coop.Net
{
    /// <summary>How much a part of a card should stand out.</summary>
    public enum CardTone { Normal, Quiet, Good, Notice, Alert }

    /// <summary>What the game knows about one player, for their card.</summary>
    public sealed class PlayerFacts
    {
        public string Name;
        public bool Host, You;
        public PlayerState? State;     // their latest state; null before any arrived (ours: always set)
        public Vec3 Me;                // where we are (distance and direction)
        public long HeardAgoMs = -1;   // since their last state arrived; -1 unknown (ours)
        public float JitterMs;         // how unevenly their states arrive (Interpolator.JitterMs)
        public bool Paused;            // the group pause holds for them (pause menu, map, alt-tab)
        public string Doing;           // their activity ("is fishing", "is playing poker"), null or "" for none
        public bool OnTrain;           // the vehicle they sit in is a train, here
        public string RidingWith;      // the rider they sit behind, null for none
        public string ReviveKey = "F7";
    }

    public sealed class PlayerCard
    {
        public string Name = "", Tag = "";          // Tag: "host", "you", "you, host" or ""
        public float Health = -1f;                  // 0-1, -1 unknown
        public string State = ""; public CardTone StateTone;
        public string Travel = "";
        public string Where = ""; public CardTone WhereTone;
        public string Signal = ""; public CardTone SignalTone;
        public string Hint;                         // what to do about it (a downed partner: how to revive), or null

        /// <summary>The worst tone on the card: the row's colour in a list.</summary>
        public CardTone Worst => new[] { StateTone, WhereTone, SignalTone }.Max();

        /// <summary>One line, the party list's old style: "Sam (host)   82%   on horseback   240 m NE".</summary>
        public string Line()
        {
            string who = Name + (Tag.Length > 0 ? " (" + Tag + ")" : "");
            string state = State.Length > 0 ? State : Health >= 0f ? Percent(Health) : "";
            return string.Join("   ", new[] { who, state, Travel, Where }.Where(p => !string.IsNullOrEmpty(p)));
        }

        /// <summary>The second line under the name in the co-op menu: how they travel, where, their signal.</summary>
        public string Details() => string.Join("  -  ", new[] { Travel, Where, Signal.Length > 0 ? "signal " + Signal : "" }.Where(p => !string.IsNullOrEmpty(p)));

        public static string Percent(float health) => (int)Math.Round(Math.Max(0f, Math.Min(1f, health)) * 100f) + "%";

        public const int MaxName = 20;
        public const float FarAway = PartyLines.FarAway;
        public const int SlowMs = 1500, LostMs = 5000;   // their last position this long ago: slow, then lost
        public const float UnevenJitterMs = 60f;

        /// <summary>A name from a stranger as the UI shows it: no control characters or game markup, not too long.</summary>
        public static string CleanName(string name)
        {
            string who = new string((name ?? "").Where(c => !char.IsControl(c) && c != '~' && c != '<' && c != '>').Take(MaxName).ToArray()).Trim();
            return who.Length > 0 ? who : "?";
        }

        public static PlayerCard Make(PlayerFacts f)
        {
            var c = new PlayerCard { Name = CleanName(f.Name), Tag = f.You ? (f.Host ? "you, host" : "you") : f.Host ? "host" : "" };
            if (f.State == null)
            {
                c.State = "joining...";
                c.StateTone = CardTone.Quiet;
                return c;
            }
            var s = f.State.Value;
            if (s.Health > 0) c.Health = s.Health / 255f;
            bool explained = (s.Flags & (StateFlags.InCutscene | StateFlags.ScreenFaded)) != 0 || f.Paused;   // a quiet game we know the reason for
            bool lost = !f.You && f.HeardAgoMs > LostMs && !explained;

            // What's up with them: the most important first.
            if (s.Dead) { c.State = "dead"; c.StateTone = CardTone.Alert; }
            else if ((s.Flags & StateFlags.Downed) != 0)
            {
                c.State = f.You ? "you're down" : "DOWN";
                c.StateTone = CardTone.Alert;
                c.Hint = f.You ? "a partner can revive you" : "hold " + (string.IsNullOrEmpty(f.ReviveKey) ? "the revive key" : f.ReviveKey) + " next to them";
            }
            else if (f.Paused) { c.State = "paused"; c.StateTone = CardTone.Notice; }
            else if (!f.You && f.HeardAgoMs > Authority.AwayMs && !explained) { c.State = "away"; c.StateTone = CardTone.Notice; }
            else if ((s.Flags & StateFlags.InCutscene) != 0) { c.State = "in a cutscene"; c.StateTone = CardTone.Quiet; }
            else if ((s.Flags & StateFlags.ScreenFaded) != 0) { c.State = "loading"; c.StateTone = CardTone.Quiet; }
            else if (!string.IsNullOrEmpty(f.Doing)) { c.State = Doing(f.Doing); c.StateTone = CardTone.Quiet; }
            else if ((s.Flags & StateFlags.InMission) != 0) { c.State = "in a mission"; c.StateTone = CardTone.Normal; }

            c.Travel = TravelOf(s, f.OnTrain, f.RidingWith);

            if (!f.You)
            {
                float d = Vec3.Distance(f.Me, s.Position);
                c.Where = (d > FarAway ? "far, " : "") + PartyLines.Distance(d) + " " + PartyLines.Direction(f.Me, s.Position);
                c.WhereTone = d > FarAway ? CardTone.Notice : CardTone.Normal;
                if (f.HeardAgoMs >= 0)
                {
                    if (lost) { c.Signal = "lost " + (f.HeardAgoMs / 1000) + " s"; c.SignalTone = CardTone.Alert; }
                    else if (explained && f.HeardAgoMs > SlowMs) { c.Signal = "quiet"; c.SignalTone = CardTone.Quiet; }
                    else if (f.HeardAgoMs > SlowMs) { c.Signal = "slow"; c.SignalTone = CardTone.Notice; }
                    else if (f.JitterMs >= UnevenJitterMs) { c.Signal = "uneven"; c.SignalTone = CardTone.Notice; }
                    else { c.Signal = "good"; c.SignalTone = CardTone.Good; }
                }
            }
            return c;
        }

        // "is fishing" -> "fishing"; a stranger's text is cleaned and kept short.
        static string Doing(string doing)
        {
            string d = ActivityText.Clean(doing);
            if (d.StartsWith("is ", StringComparison.OrdinalIgnoreCase)) d = d.Substring(3);
            return d.Length > 28 ? d.Substring(0, 28) : d;
        }

        /// <summary>How they get about, from their state.</summary>
        public static string TravelOf(PlayerState s, bool onTrain, string ridingWith)
        {
            if (s.RidingWith != 0) return string.IsNullOrEmpty(ridingWith) ? "riding double" : "behind " + CleanName(ridingWith);
            if (s.VehicleId != 0)
            {
                if (onTrain) return s.Seat == -1 ? "driving a train" : "on a train";
                return s.Seat == -1 || (s.Flags & StateFlags.Driving) != 0 ? "driving" : "riding along";
            }
            if (s.Mounted) return "on horseback";
            if ((s.Pose & PoseFlags.Swimming) != 0) return "swimming";
            return "on foot";
        }

        /// <summary>Cards in the order the UI lists them: us first, then the host, then by name.</summary>
        public static List<PlayerCard> Order(IEnumerable<(PlayerCard card, bool you, bool host)> cards) =>
            cards.OrderBy(x => x.you ? 0 : x.host ? 1 : 2).ThenBy(x => x.card.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.card).ToList();
    }
}
