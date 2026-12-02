// Every "Co-op: ..." line goes through here (the rules: Net/CoopText.cs, SayQueue). They used to go straight onto
// the game's objective line, where each one replaced the last and the mission's own objective, and the ones said
// every few seconds (a countdown, "you're down", "X is in a cutscene") pushed everything else off. Now they show
// in one box of our own, top centre in the co-op menu's colours: the news line, and above it a kept line (a
// question or countdown its feature keeps setting). Nothing shows over the pause menu, the co-op menu or a
// faded screen (the lines wait), and over a story cutscene only kept and urgent lines do.
// [Visuals] Messages=Subtitles puts them back on the game's line (repeats still dropped).
// Where the box sits on the 1280x720 grid: top centre, y 10 (58 while the spectate line is up at 6-48), at
// most 5 lines (~130 px), in the middle 16:9 of a wider screen like the menu. The party list (top right,
// from y 50) and the menu and pick-lists (top left, from y 40) stay clear of it at its usual widths.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class Notify
    {
        static readonly SayQueue Queue = new SayQueue();
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static long Now => Clock.ElapsedMilliseconds;

        const float Top = 10f, SpectateTop = 58f, PadX = 16f, PadY = 7f, LineH = 24f, Scale = 0.34f, MaxW = 760f, CharW = 7.9f;
        const int WrapAt = 84, MaxNewsLines = 3, MaxPromptLines = 2;
        static readonly Color Ink = Color.FromArgb(222, 10, 9, 8), Band = Color.FromArgb(235, 40, 37, 33),
                              Red = Color.FromArgb(255, 176, 26, 24), Cream = Color.FromArgb(255, 237, 233, 223),
                              Parchment = Color.FromArgb(255, 232, 214, 170);

        /// <summary>A line of news: shown once, for long enough to read, after anything more important.
        /// clear: a kept line (Keep's key) that this one ends, e.g. "down" when you get up.</summary>
        public static void Say(string text, SayLevel level = SayLevel.Normal, string clear = null)
        {
            if (clear != null) Queue.Drop(clear);
            if (string.IsNullOrWhiteSpace(text) || TableGames.Hold(text)) return;   // at a card table it waits (the last one shows after)
            bool fresh = Queue.Add(text, level, Now);
            if (fresh && !Visuals.OwnMessages) RDR2.UI.Screen.DisplaySubtitle(Strip(text));
        }

        /// <summary>A line its feature keeps up by calling this again every few seconds (a countdown, a question):
        /// it goes ttlMs after the last call, or at Drop / a Say with clear.</summary>
        public static void Keep(string key, string text, SayLevel level = SayLevel.Important, int ttlMs = 5000)
        {
            Queue.Keep(key, text, level, Now, ttlMs);
            // On the game's line it has to be printed again to stay up: every 2.5 s, as the features used to.
            if (Visuals.OwnMessages || string.IsNullOrWhiteSpace(text) || Now - (_printed.TryGetValue(key, out long at) ? at : long.MinValue / 2) < 2500) return;
            _printed[key] = Now;
            RDR2.UI.Screen.DisplaySubtitle(Strip(text));
        }
        static string Strip(string s) => s.Replace("<", "").Replace(">", "");   // names come from strangers: no font markup (colour codes stay, as before)
        static readonly Dictionary<string, long> _printed = new Dictionary<string, long>();

        public static void Drop(string key) => Queue.Drop(key);

        // Every frame, from the script's tick. menuOpen: the co-op menu (lines wait under it).
        public static void Tick(bool menuOpen)
        {
            SayLevel floor = HUD.IS_PAUSE_MENU_ACTIVE() || CAM.IS_SCREEN_FADED_OUT() || menuOpen || PickList.IsOpen || Chat.Typing ? SayLevel.Never
                           : MissionProbe.InMissionScene || Cutscenes.Playing ? SayLevel.Important
                           : SayLevel.Chatter;
            Queue.Tick(Now, floor);
            if (!Visuals.OwnMessages || floor == SayLevel.Never) return;
            string prompt = Queue.Prompt(floor), news = Queue.Current(floor, out float alpha);
            if (prompt == null && news == null) return;
            Ui.Centered(true);
            try { Draw(prompt, news, alpha); }
            catch (Exception e) { CoopScript.Log("message box: " + e.Message); }
            finally { Ui.Centered(false); }
        }

        static void Draw(string prompt, string news, float alpha)
        {
            var top = prompt == null ? new List<string>() : Ui.Wrap(CoopText.Plain(prompt), WrapAt).Take(MaxPromptLines).ToList();
            var low = news == null ? new List<string>() : Ui.Wrap(CoopText.Plain(news), WrapAt).Take(MaxNewsLines).ToList();
            float a = prompt != null ? 1f : alpha;   // a kept line holds the box up; the news fades in and out
            int n = top.Count + low.Count;
            float w = Math.Min(MaxW, 2 * PadX + 8f + CharW * top.Concat(low).Max(l => l.Length));
            float h = 2 * PadY + n * LineH, x = 640f - w / 2f, y = Spectator.OnScreen ? SpectateTop : Top;
            Ui.Box(x, y, w, h, Fade(Ink, a));
            if (top.Count > 0) Ui.Box(x, y, w, PadY + top.Count * LineH + (low.Count > 0 ? 0f : PadY), Band);   // the question stands out
            Ui.Box(x, y, 3f, h, Fade(Red, a));
            float ty = y + PadY - 1f;
            foreach (var l in top) { Ui.TextAt(l, x + PadX, ty, Scale, Parchment, Ui.BodyFont); ty += LineH; }
            foreach (var l in low) { Ui.TextAt(l, x + PadX, ty, Scale, Fade(Cream, alpha), Ui.BodyFont); ty += LineH; }
        }

        static Color Fade(Color c, float a) => Color.FromArgb((int)(c.A * Math.Max(0f, Math.Min(1f, a))), c.R, c.G, c.B);
    }
}
