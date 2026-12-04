// The welcome card (the in-game UI overhaul, Dec 2026): the first time you're in a co-op session as a guest, and again
// the first time you host, a card in the middle of the screen says in five lines how story co-op works and shows the
// keys that matter as key caps. Enter, Space or Esc closes it (after 2 s, so a key already held doesn't skip it);
// the game's controls are off while it's up, as with the pick-list. [Visuals] WelcomeSeen remembers which roles have
// seen it, Welcome=No never shows it, and the co-op menu's Help tab shows it again. The words are HelpBook.Welcome's
// (src/Net/HelpBook.cs); this only draws, with the pause menu's ink (Ui.InkPanel) like the co-op menu.
using System;
using System.Collections.Generic;
using System.Drawing;
using RDR2.Native;
using RDR2Coop.Net;
using Keys = System.Windows.Forms.Keys;

namespace RDR2Coop.Mod
{
    static class WelcomeCard
    {
        const int ReadMs = 2000;

        static string _title;
        static List<string> _lines;
        static List<(string key, string what)> _keys;
        static string _helpLine;
        static bool _host, _openWorld, _remember;
        static int _openedAt, _drawnAt;

        public static bool IsOpen => _title != null;

        /// <summary>Set each tick: a cutscene, fade or the pause menu came up while it's open. It waits, not drawn, and
        /// the keys and controls are the game's, till that's over.</summary>
        public static bool Hidden;

        /// <summary>Show the card. remember: closing it marks this role as welcomed in RDR2Coop.ini.</summary>
        public static void Open(KeyBook keys, bool host, string hostName, float leash, bool remember, bool openWorld = false)
        {
            var card = HelpBook.Welcome(keys, host, hostName, leash, openWorld);
            _title = card.title; _lines = card.lines; _keys = card.keys;
            _helpLine = "More any time: co-op menu (" + (keys ?? new KeyBook()).MenuKeys + ") / Help";
            _host = host; _openWorld = openWorld; _remember = remember;
            _openedAt = _drawnAt = Environment.TickCount;
        }

        public static void Close()
        {
            if (!IsOpen) return;
            _title = null;
            if (!_remember) return;
            string seen = HelpBook.WelcomeRead(Visuals.WelcomeSeen, _host, _openWorld);
            Visuals.WelcomeSeen = seen;   // at once, whether or not the file takes it
            SettingsTab.Save("Visuals", "WelcomeSeen", seen);
        }

        static bool Ready => Environment.TickCount - _openedAt >= ReadMs;

        /// <summary>True when the key was ours: every key waits while the card is up.</summary>
        public static bool OnKey(Keys key)
        {
            if (!IsOpen || Environment.TickCount - _drawnAt > 500) return false;   // not on screen (hidden, or no session): the keys are the game's
            if (Ready && (key == Keys.Enter || key == Keys.Space || key == Keys.Escape)) Close();
            return true;
        }

        // In the middle of the 1280x720 grid (kept to the middle 16:9 of a wider screen).
        const float W = 760f, X = (1280f - W) / 2f, Pad = 36f, LineH = 27f, BodyScale = 0.34f;

        public static void Tick()
        {
            if (!IsOpen) return;
            int t = Environment.TickCount;
            if (Hidden) return;
            if (t - _drawnAt > 500) _openedAt = Math.Max(_openedAt, t - ReadMs + 1000);   // back after a while away: a second to read it again
            _drawnAt = t;
            PAD.DISABLE_ALL_CONTROL_ACTIONS(0);
            Ui.Centered(true);
            try { Draw(); }
            catch (Exception e) { CoopScript.Log("welcome card: " + e.Message); _title = null; }
            finally { Ui.Centered(false); }
        }

        static void Draw()
        {
            var body = new List<string>();
            foreach (var l in _lines) body.AddRange(Ui.WrapW(l, W - 2 * Pad - 18f, BodyScale));
            float h = 96f + body.Count * LineH + 26f + 40f + 30f + 54f;
            float y = (720f - h) / 2f;
            Ui.InkPanel(X, y, W, h);
            Ui.Box(X, y, W, 3f, Theme.Red);
            Ui.Stroke(X + Pad - 14f, y + 18f, Math.Min(W - 2 * Pad, Ui.Width(_title, 0.62f, Ui.TitleFont) + 40f), 50f);
            Ui.TextAt(Ui.Fit(_title, W - 2 * Pad, 0.62f, Ui.TitleFont), X + Pad, y + 20f, 0.62f, Theme.Cream, Ui.TitleFont);
            float ly = y + 86f;
            Ui.Box(X + Pad, ly - 10f, W - 2 * Pad, 1f, Theme.Rule);
            foreach (var l in _lines)
            {
                bool first = true;
                foreach (var part in Ui.WrapW(l, W - 2 * Pad - 18f, BodyScale))
                {
                    if (first) Ui.Box(X + Pad, ly + 10f, 6f, 2f, Theme.Red);   // a small red dash before each point
                    Ui.TextAt(part, X + Pad + 18f, ly, BodyScale, Theme.Text, Ui.BodyFont);
                    ly += LineH; first = false;
                }
            }

            // The keys that matter, as caps with what they do, in a row (cut to the panel's width).
            ly += 14f;
            float kx = X + Pad;
            foreach (var k in _keys)
            {
                float w = Ui.CapWidth(k.key) + 8f + Ui.Width(k.what, 0.30f) + 26f;
                if (kx + w > X + W - Pad) break;
                kx += Ui.Cap(k.key, kx, ly) + 8f;
                Ui.TextAt(k.what, kx, ly + 1f, 0.30f, Theme.Dim, Ui.BodyFont);
                kx += Ui.Width(k.what, 0.30f) + 26f;
            }
            ly += 40f;
            Ui.TextAt(Ui.Fit(_helpLine, W - 2 * Pad, 0.28f), X + Pad, ly, 0.28f, Theme.Faint, Ui.BodyFont);

            // The footer: how to close it, once it can be.
            float fy = y + h - 42f;
            Ui.Box(X + Pad, fy - 12f, W - 2 * Pad, 1f, Theme.Rule);
            if (!Ready)
            {
                int left = Math.Max(1, (ReadMs - (Environment.TickCount - _openedAt) + 999) / 1000);
                Ui.TextRight("A moment to read it... " + left, X + W - Pad, fy + 1f, 0.30f, Theme.Faint);
                return;
            }
            float fx = X + W - Pad - Ui.CapWidth("ENTER");
            Ui.Cap("ENTER", fx, fy);
            Ui.TextRight("Got it", fx - 8f, fy + 1f, 0.30f, Theme.Dim);
        }
    }
}
