// The crosshair marker for hits on the owner's NPCs (0.9.0-beta.20, [Visuals] HitFeedback; the rules are
// src/Net/HitFeel.cs): four short strokes round the middle of the screen, white for a hit, red and a sound for a
// kill. Only on a follower's screen: in our own area the game shows our hits itself.
using System.Drawing;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class HitMarker
    {
        public static bool On = true;
        static readonly HitMarkerState _state = new HitMarkerState();
        static readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        static long _soundMs = -10000;

        public static void Hit() { if (On) _state.Hit(_clock.ElapsedMilliseconds); }

        public static void Kill()
        {
            if (!On) return;
            long now = _clock.ElapsedMilliseconds;
            _state.Kill(now);
            if (now - _soundMs > 250)   // several at once (a shotgun, dynamite): one sound
            {
                _soundMs = now;
                AUDIO.PLAY_SOUND_FRONTEND("SELECT", "HUD_SHOP_SOUNDSET", true, 0);
            }
        }

        public static void Draw()
        {
            if (!On) return;
            float a = _state.Alpha(_clock.ElapsedMilliseconds, out bool kill);
            if (a <= 0f || HUD.IS_PAUSE_MENU_ACTIVE()) return;
            int alpha = (int)(230 * a);
            var c = kill ? Color.FromArgb(alpha, 215, 40, 30) : Color.FromArgb(alpha, 245, 245, 245);
            float gap = kill ? 9f : 7f, len = kill ? 9f : 7f, w = 2f;
            // On the 1280x720 grid, round the middle (640, 360): left, right, above, below.
            Ui.Box(640f - gap - len, 360f - w / 2f, len, w, c);
            Ui.Box(640f + gap, 360f - w / 2f, len, w, c);
            Ui.Box(640f - w / 2f, 360f - gap - len, w, len, c);
            Ui.Box(640f - w / 2f, 360f + gap, w, len, c);
        }
    }
}
