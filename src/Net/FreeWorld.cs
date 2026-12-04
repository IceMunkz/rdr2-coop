// Free world (test mode, docs/free-world-design.md): a server-run room with no host. Every player plays their own
// save; the server keeps the world's clock (and, from phase 2, its record of who owns what). A free-world server
// refuses builds without the free-world feature bit in their Hello, so only free-world rooms keep older builds out;
// story co-op rooms see the same packets as before. Pure: the wire for packet type 17 and the clock. The server's
// side runs in Relay.cs and, as its Python twin, in server/relay.py.
using System;
using System.IO;

namespace RDR2Coop.Net
{
    public static class FreeWorld
    {
        public const byte FeatureFreeWorld = 1;          // Hello: this build can play a free world
        public const byte Features = FeatureFreeWorld;   // what this build sends
        public const byte ModeFreeWorld = 1;             // Welcome: the room is a free world

        // A Reject's reason is cut at 32 bytes (Relay.ShortString): older builds show it as "disconnected (refused: ...)".
        public const string Refusal = "free world: needs a newer mod";

        /// <summary>Does a free-world server let this Hello in? Its features byte must say it can play one.</summary>
        public static bool Admits(byte features) => (features & FeatureFreeWorld) != 0;
    }

    // FreeWorld packet kinds (the body's first byte). Server -> game below 20, game -> server from 20.
    public enum FwKind : byte
    {
        Clock = 1,      // u32 game seconds of the day
    }

    // The time of day the server keeps: from a start (the world file, else 09:00) at the game's own rate,
    // 2 real seconds a game minute (30 game seconds a real second).
    public static class WorldClock
    {
        public const int DaySeconds = 86400;
        public const int GameSecondsPerRealSecond = 30;
        public const int DefaultStart = 9 * 3600;
        public const int SendEveryS = 10;

        /// <summary>The game time of day, in seconds, `elapsed` real seconds after `start`.</summary>
        public static int At(int start, double elapsed)
        {
            long s = (long)start + (long)Math.Floor(Math.Max(0, elapsed) * GameSecondsPerRealSecond);
            return (int)(((s % DaySeconds) + DaySeconds) % DaySeconds);
        }

        /// <summary>"HH:MM" (or "HH:MM:SS") to seconds of the day; -1 when it isn't a time.</summary>
        public static int Parse(string text)
        {
            var f = (text ?? "").Trim().Split(':');
            if (f.Length < 2 || f.Length > 3) return -1;
            if (!int.TryParse(f[0], out int h) || !int.TryParse(f[1], out int m) || h < 0 || h > 23 || m < 0 || m > 59) return -1;
            int sec = 0;
            if (f.Length == 3 && (!int.TryParse(f[2], out sec) || sec < 0 || sec > 59)) return -1;
            return h * 3600 + m * 60 + sec;
        }

        public static string Format(int seconds) => $"{seconds / 3600:00}:{seconds / 60 % 60:00}";
    }

    // The FreeWorld packet's body, both ways. Every Read returns false (and leaves the outputs empty) for a body
    // that isn't well formed.
    public static class FreeWorldWire
    {
        public static FwKind KindOf(byte[] body) => body != null && body.Length > 0 ? (FwKind)body[0] : 0;

        public static byte[] Clock(int seconds)
        {
            var b = new byte[5];
            b[0] = (byte)FwKind.Clock;
            BitConverter.GetBytes((uint)seconds).CopyTo(b, 1);
            return b;
        }

        public static bool ReadClock(byte[] body, out int seconds)
        {
            seconds = 0;
            if (body == null || body.Length != 5 || body[0] != (byte)FwKind.Clock) return false;
            uint s = BitConverter.ToUInt32(body, 1);
            if (s >= WorldClock.DaySeconds) return false;
            seconds = (int)s;
            return true;
        }
    }
}
