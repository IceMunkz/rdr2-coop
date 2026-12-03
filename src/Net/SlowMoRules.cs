// Slow motion in co-op ([Gameplay] SlowMotion), the parts that need no game. Three ways:
//   Off     the old NoSlowMotion: our game is held at normal speed (the weapon wheel's slow-down off, the
//           script time scale at 1). Dead Eye's own slow-down is the game's code, not a script's: it can stay.
//   Own     the game's own slow motion, in our game only. Partners' stand-ins slow with it (PlaybackClock)
//           and catch up after; nobody else's game changes.
//   Shared  (the default) Dead Eye, a kill cam or a mission's slow motion in one game slows the partners near
//           them too, so everyone's world stays in step and nobody gets a free few seconds. Short and fair:
//           at most 3 s per go, not slower than half speed for the others, one go per player in 8 s. The
//           weapon wheel doesn't slow anyone (it would hold everyone up while one picks a gun).
// A game slows partners only when both have Shared: it sends NoticeKind.SlowMo ("on <percent>", "off"),
// which only games that have Shared act on (older versions ignore the notice kind).
// What counts as our own slow motion (from Erekle2909's fork, tuned on the 2 Dec players' logs): under x0.7 only
// (ordinary play measures a steady x0.80-0.92: the two clocks differ slightly), not in the first 15 s after the mod
// starts or a loading screen ends (loading frames read about x0.28), and not a frozen game (x0: the map, a pause;
// from upstream 0.9.0-beta.8.9's SlowDetector).
// Upstream (0.9.0-beta.8.9 on) has its own shared slow motion on notice 27, which this build leaves out (27 is our
// Campfire). Its [Gameplay] SharedSlowMotion=No ("only your own game slows") reads as SlowMotion=Own here.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace RDR2Coop.Net
{
    public enum SlowMoMode : byte { Off = 0, Own = 1, Shared = 2 }

    public static class SlowMoRules
    {
        public const float SlowBelow = 0.7f;      // game time / real time under this: slow motion (0.9 until community.4: ordinary play read as slow)
        public const float NormalAbove = 0.78f;   // ... over this, normal again (below the x0.80 that ordinary play measures)
        public const float FrozenBelow = 0.05f;   // a frozen game (the map, a pause) isn't slow motion
        public const int LoadGraceMs = 15000;     // after the mod starts or a loading screen ends: loading frames, not slow motion
        public const float HitchSeconds = 0.1f;   // a real frame longer than this is a hitch: the game caps its own step, which isn't slow motion
        public const int ShareMaxMs = 3000;       // a partner's slow motion slows us this long at most
        public const int ShareCooldownMs = 8000;  // per partner, from the start of one go to the next
        public const float ShareFloor = 0.5f;     // never slower than this for someone else's
        public const float ShareRange = 250f;     // only partners this close slow us
        public const int RefreshMs = 500;         // "on" again this often while it lasts
        public const int ExpireMs = 1500;         // no word for this long: over (a lost "off")

        // SlowMotion=Off|Own|Shared. Without it, the old NoSlowMotion=No or upstream's SharedSlowMotion=No (both: the
        // game's own slow motion, in our game only) mean Own; anything else means the default, Shared
        // (NoSlowMotion=Yes and SharedSlowMotion=Yes were every install's default, not a choice).
        public static SlowMoMode Parse(string value, string legacyNoSlowMotion, string upstreamSharedSlowMotion = null)
        {
            string v = (value ?? "").Trim().ToLowerInvariant();
            if (v.Length == 0)
                return (legacyNoSlowMotion ?? "").Trim().StartsWith("n", StringComparison.OrdinalIgnoreCase)
                    || (upstreamSharedSlowMotion ?? "").Trim().StartsWith("n", StringComparison.OrdinalIgnoreCase) ? SlowMoMode.Own : SlowMoMode.Shared;
            if (v.StartsWith("off") || v.StartsWith("no") || v.StartsWith("normal")) return SlowMoMode.Off;
            if (v.StartsWith("own") || v.StartsWith("local") || v.StartsWith("game")) return SlowMoMode.Own;
            return SlowMoMode.Shared;
        }

        // Our game's speed against real time from one frame's steps (GET_FRAME_TIME, GET_SYSTEM_TIME_STEP);
        // 1 when it can't tell (no step, or a hitch, where the game caps its own step) or the game is frozen.
        public static float Ratio(float gameStep, float realStep)
        {
            if (realStep < 0.0005f || realStep > HitchSeconds || gameStep < 0f) return 1f;
            float r = gameStep / realStep;
            return r < FrozenBelow ? 1f : Math.Min(1f, r);
        }

        // Still settling after the mod started or a loading screen ended (at loadedMs): our own slow motion isn't looked for.
        public static bool Settling(long now, long loadedMs) => now - loadedMs < LoadGraceMs;

        public static string Format(bool on, float scale) =>
            on ? "on " + ((int)Math.Round(Math.Max(0f, Math.Min(1f, scale)) * 100f)).ToString(CultureInfo.InvariantCulture) : "off";

        public static bool TryParse(string text, out bool on, out float scale)
        {
            on = false;
            scale = 1f;
            var parts = (text ?? "").Trim().Split(' ');
            if (parts[0] == "off") return true;
            if (parts[0] != "on" || parts.Length < 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pct)) return false;
            on = true;
            scale = Math.Max(0f, Math.Min(1f, pct / 100f));
            return true;
        }

        // How fast partners' movement plays back here (PlaybackClock): as fast as our world runs against theirs.
        // localRatio: our game's speed; sharingOurs: our own slow motion slows the partners too (they run at
        // max(ours, floor)); partnerScale: the partner's slow motion we follow (1: none), which slows them as well.
        public static float PlaybackRate(SlowMoMode mode, float localRatio, bool sharingOurs, float partnerScale)
        {
            float local = Math.Max(0.05f, Math.Min(1f, localRatio));
            float theirs = 1f;
            if (mode == SlowMoMode.Shared)
            {
                if (partnerScale < 1f) theirs = Math.Max(0.05f, partnerScale);
                else if (sharingOurs) theirs = Math.Max(local, ShareFloor);
            }
            return Math.Min(1f, local / theirs);
        }
    }

    // Our own slow motion, frame by frame, with a little hysteresis: a few frames slow before it counts, a few
    // normal before it's over (single slow frames are hitches and loading, not slow motion).
    public sealed class SlowMoDetector
    {
        public const int FramesToStart = 4, FramesToEnd = 4;
        int _slowFrames, _normalFrames;

        public bool Slow { get; private set; }
        public float Scale { get; private set; } = 1f;   // its speed while slow (smoothed)

        // Returns true when Slow changed.
        public bool Feed(float ratio)
        {
            if (ratio < SlowMoRules.SlowBelow) { _slowFrames++; _normalFrames = 0; }
            else if (ratio >= SlowMoRules.NormalAbove) { _normalFrames++; _slowFrames = 0; }
            if (Slow) Scale += (ratio - Scale) * 0.2f;
            if (!Slow && _slowFrames >= FramesToStart) { Slow = true; Scale = ratio; return true; }
            if (Slow && _normalFrames >= FramesToEnd) { Slow = false; Scale = 1f; return true; }
            return false;
        }

        public void Reset() { Slow = false; Scale = 1f; _slowFrames = _normalFrames = 0; }
    }

    // What we tell partners about our own slow motion (Shared): "on" when it starts and again every RefreshMs,
    // "off" once when it ends. Null: nothing to send now.
    public sealed class SlowMoSender
    {
        bool _on;
        long _sentMs;

        public string Next(bool slow, float scale, long now)
        {
            if (slow)
            {
                if (_on && now - _sentMs < SlowMoRules.RefreshMs) return null;
                _on = true;
                _sentMs = now;
                return SlowMoRules.Format(true, scale);
            }
            if (!_on) return null;
            _on = false;
            return SlowMoRules.Format(false, 1f);
        }

        public bool On => _on;
    }

    // The partners' slow motion we follow (Shared), each capped and rationed (SlowMoRules).
    public sealed class SharedSlowMo
    {
        struct Go { public long StartMs, LastMs; public float Scale; }
        readonly Dictionary<byte, Go> _active = new Dictionary<byte, Go>();
        readonly Dictionary<byte, long> _lastStart = new Dictionary<byte, long>();

        // A partner's notice. near: they are within ShareRange. Returns true when it starts a go (for the log).
        public bool OnNotice(byte from, bool on, float scale, bool near, long now)
        {
            if (!on || !near) { _active.Remove(from); return false; }
            float s = Math.Max(SlowMoRules.ShareFloor, Math.Min(1f, scale));
            if (_active.TryGetValue(from, out var go))
            {
                go.LastMs = now;
                go.Scale = s;
                _active[from] = go;
                return false;
            }
            if (_lastStart.TryGetValue(from, out long last) && now - last < SlowMoRules.ShareCooldownMs) return false;
            _lastStart[from] = now;
            _active[from] = new Go { StartMs = now, LastMs = now, Scale = s };
            return true;
        }

        // The speed their slow motion asks of our game now (1: none). Gos past their time or gone quiet end here.
        public float ScaleAt(long now)
        {
            float scale = 1f;
            List<byte> over = null;
            foreach (var kv in _active)
            {
                if (now - kv.Value.StartMs > SlowMoRules.ShareMaxMs || now - kv.Value.LastMs > SlowMoRules.ExpireMs)
                {
                    (over = over ?? new List<byte>()).Add(kv.Key);
                    continue;
                }
                scale = Math.Min(scale, kv.Value.Scale);
            }
            if (over != null) foreach (byte id in over) _active.Remove(id);
            return scale;
        }

        public void Forget(byte id) { _active.Remove(id); _lastStart.Remove(id); }
        public void Clear() { _active.Clear(); _lastStart.Clear(); }
    }
}
