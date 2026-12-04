// The party list (0.8.0, [Convenience] PartyList): everyone in the session, one row each: a health bar, their name
// (HOST / YOU after it), and on the right what's up with them (DOWN, paused, in a cutscene, fishing...) or how they
// travel, how far away and which way (src/Net/PlayerCard.cs words it all). A downed or lost partner's row turns
// orange. It shows for a few seconds with the status key (F10) and when someone joins, leaves or goes down;
// [Keys] PartyList= sets a key that keeps it on (and off again). Never over a story cutscene, the pause menu or map,
// or a black screen. It creates nothing in the world: it only draws.
// Where it sits, on the 1280x720 grid: the top right, its box's right edge at x 1264, from y 50 down (a 24 px
// header, 24 px a row: four players end by y 182). The status line sits above it (y 8-46), the scoreboard and
// table panels under it (from y 200), the co-op menu and the enRage list top left, chat lower left.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class PartyList
    {
        const int ShowMs = 6000, RefreshMs = 250;
        const float Right = 1264f, Top = 50f, HeadH = 26f, RowH = 24f, Pad = 12f, BarW = 34f, MinW = 230f, MaxW = 460f;
        const float NameScale = 0.31f, SideScale = 0.27f, TagScale = 0.22f;

        public Keys Key;                  // [Keys] PartyList: keeps it on, or off again
        bool _on;
        long _until, _refreshedMs = -RefreshMs, _healthMs = -RefreshMs;
        byte _health;
        HashSet<string> _down = new HashSet<string>();
        List<PlayerCard> _cards = new List<PlayerCard>();

        // For a few seconds: the status key, someone joining or leaving.
        public void Show(long now) => _until = now + ShowMs;

        public bool OnKey(Keys key)
        {
            if (!Extras.PartyList || Key == Keys.None || key != Key) return false;
            _on = !_on;
            _until = 0;   // off means off now, not after the few seconds
            return true;
        }

        // Our own health for PlayerState.Health (0, "unknown", with the switch off). Read every 250 ms at most.
        public byte Health(int ped, long now)
        {
            if (!Extras.PartyList) return 0;
            if (now - _healthMs >= RefreshMs)
            {
                _healthMs = now;
                _health = PartyLines.HealthByte(ENTITY.GET_ENTITY_HEALTH(ped), PED.GET_PED_MAX_HEALTH(ped));
            }
            return _health;
        }

        /// <summary>Everyone's card (us first), for the co-op menu's Players tab.</summary>
        public IList<PlayerCard> People => _cards;

        // Every tick while connected: the cards are made every 250 ms (also to notice someone going down while it's
        // hidden), drawn every frame while it shows (draw false: the co-op menu is open and lists them itself; the
        // panel sat over the menu's corner).
        public void Tick(Func<IList<PlayerCard>> cards, int max, long now, bool draw = true)
        {
            if (now - _refreshedMs >= RefreshMs)
            {
                _refreshedMs = now;
                try { _cards = (cards() ?? new List<PlayerCard>()).ToList(); }
                catch (Exception e) { CoopScript.Log("party list: " + e.Message); }
                var down = new HashSet<string>(_cards.Where(c => c.StateTone == CardTone.Alert && c.Tag.IndexOf("you", StringComparison.Ordinal) < 0).Select(c => c.Name));
                if (down.Except(_down).Any()) Show(now);   // someone just went down (or lost)
                _down = down;
            }
            if (!Extras.PartyList || !draw) return;
            if (!_on && now >= _until) return;
            if (MissionProbe.InMissionScene || HUD.IS_PAUSE_MENU_ACTIVE() || CAM.IS_SCREEN_FADED_OUT() || CAM.IS_SCREEN_FADING_OUT()) return;
            Draw(max);
        }

        void Draw(int max)
        {
            var cards = _cards;
            string head = cards.Count > 1 ? $"{cards.Count} of {max}" : "nobody else here yet";
            float nameW = 0f, sideW = Ui.Width(head, SideScale);
            foreach (var c in cards)
            {
                nameW = Math.Max(nameW, Ui.Width(c.Name, NameScale) + (c.Tag.Length > 0 ? 8f + Ui.Width(TagOf(c), TagScale, Ui.TitleFont) : 0f));
                sideW = Math.Max(sideW, Ui.Width(Side(c), SideScale));
            }
            float w = Math.Max(MinW, Math.Min(MaxW, Pad + BarW + 10f + nameW + 18f + sideW + Pad));
            float x = Right - w, h = HeadH + cards.Count * RowH + 8f;
            Ui.Box(x, Top, w, h, Theme.Panel);
            Ui.Box(x, Top, 3f, h, Theme.Red);
            Ui.TextAt("CO-OP", x + Pad, Top + 4f, 0.30f, Theme.Cream, Ui.TitleFont);
            Ui.TextRight(head, Right - Pad, Top + 6f, SideScale, Theme.Dim);
            Ui.Box(x + Pad, Top + HeadH - 2f, w - 2 * Pad, 1f, Theme.Rule);
            float y = Top + HeadH + 2f;
            float sideRoom = w - (Pad + BarW + 10f + nameW + 18f + Pad);
            foreach (var c in cards)
            {
                var tone = c.Worst == CardTone.Alert ? Theme.Alert : Theme.Cream;
                if (c.Health >= 0f) Ui.Bar(x + Pad, y + 9f, BarW, 5f, c.Health, c.StateTone == CardTone.Alert ? Theme.Alert : Theme.Health, Theme.BarBack);
                else Ui.Box(x + Pad, y + 11f, BarW, 1f, Theme.Faint);
                float nx = x + Pad + BarW + 10f;
                Ui.TextAt(c.Name, nx, y, NameScale, tone, Ui.BodyFont);
                if (c.Tag.Length > 0) Ui.TextAt(TagOf(c), nx + Ui.Width(c.Name, NameScale) + 8f, y + 4f, TagScale, c.Tag.Contains("host") ? Theme.Red : Theme.Dim, Ui.TitleFont);
                string side = Ui.Fit(Side(c), Math.Max(60f, sideRoom + Math.Max(0f, nameW - Ui.Width(c.Name, NameScale))), SideScale);
                Ui.TextRight(side, Right - Pad, y + 2f, SideScale, ToneColor(c.StateTone == CardTone.Alert || c.SignalTone == CardTone.Alert ? CardTone.Alert : c.StateTone == CardTone.Notice ? CardTone.Notice : CardTone.Quiet));
                y += RowH;
            }
        }

        static string TagOf(PlayerCard c) => c.Tag.ToUpperInvariant();

        // The right-hand words: what's up with them if anything, else how they travel; then where (not for us).
        static string Side(PlayerCard c)
        {
            string what = c.State.Length > 0 ? c.State : c.Travel;
            if (c.SignalTone == CardTone.Alert) what = "signal " + c.Signal;
            return string.Join("  ", new[] { what, c.Where }.Where(p => !string.IsNullOrEmpty(p)));
        }

        public static Color ToneColor(CardTone t) =>
            t == CardTone.Alert ? Theme.Alert : t == CardTone.Notice ? Theme.Notice : t == CardTone.Good ? Theme.Good : t == CardTone.Quiet ? Theme.Dim : Theme.Text;
    }
}
