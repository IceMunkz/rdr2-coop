// The host's mission card for guests ([Gameplay] MissionCard; the notice and the rules: src/Net/MissionCard.cs; the
// idea of a guest showing the host's card from zzyrrup's fork). Host: once a second while a story mission (or a story
// rcm_* one) runs and someone else is here, the mission's name label from the story mission table and the objective
// line from the game's objective log, sent when they change and every 5 s; "end" when the mission is over.
// Guest with the host: when the host's mission starts, its title, and at each new objective the objective line, once
// the screen is clear (no cutscene, no fade, no pause menu). Shown the way the game shows its own (the mission name
// card, _UI_FEED_POST_MISSION_NAME, and the objective line, _UI_FEED_POST_OBJECTIVE, called as the 1491.50 mission
// scripts call them); MissionCard=Box, or a card the game won't post, puts them in our message box instead.
using System;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class MissionCards
    {
        public enum Style { Off, Game, Box }
        public static Style Show = Style.Game;

        const int ReadEveryMs = 1000, TitleMs = 15000, ObjectiveMs = 7500, AfterTitleMs = 3500, BoxMs = 9000;
        const string BoxKey = "missioncard";

        // Host
        readonly CardSource _source = new CardSource();
        long _readMs = long.MinValue / 2, _sentMs;
        string _sent = "", _labelFor, _label, _title = "";

        // Guest
        readonly CardWatch _watch = new CardWatch();
        long _titleAtMs = long.MinValue / 2;

        /// <summary>Host side, every tick. mission: the story (or story rcm_*) mission running here, null for none.</summary>
        public void HostTick(ServerLink link, string mission, long now)
        {
            if (now - _readMs < ReadEveryMs) return;
            _readMs = now;
            if (Show == Style.Off) mission = null;
            if (mission != _labelFor) { _labelFor = mission; ReadTitle(mission); }
            // Followed alone too: a guest who joins mid-mission gets the line that's up, not one from before it started.
            var card = _source.Next(mission, _label, _title, mission != null ? Objective() : "");
            if (link.Roster.Count < 2) { _sent = ""; return; }   // nobody to tell
            string text = card == null ? (_sent.Length > 0 && _sent != "end" ? "end" : "") : card.Write();
            if (text.Length == 0 || text == "end" && _sent == "end") return;
            if (text == _sent && now - _sentMs < MissionCard.ResendMs) return;
            if (text != _sent) CoopScript.Log("mission card for the guests: " + text.Replace('\n', '|'));
            link.SendNotice(Protocol.Broadcast, NoticeKind.MissionCard, text);
            if (text == "end") link.SendNotice(Protocol.Broadcast, NoticeKind.MissionCard, text);   // the last word, twice
            _sent = text; _sentMs = now;
        }

        // The mission's title label (story missions; the rcm_* scripts have none in the table) and its text here.
        void ReadTitle(string mission)
        {
            _label = mission == null ? null : MissionProbe.MissionLabel(mission);
            _title = _label != null ? LabelText(_label) : "";
            if (mission != null) CoopScript.Log($"mission card: {mission} label {_label ?? "-"}, title '{_title}'");
        }

        // The objective line the game shows now (the objective log's cached line: what the mission last printed).
        static string Objective()
        {
            try { return MissionCard.Clean(UILOG._UILOG_GET_CACHED_OBJECTIVE()); }
            catch (Exception e) { CoopScript.Log("mission card: objective line: " + e.Message); return ""; }
        }

        static string LabelText(string label)
        {
            try { return HUD.DOES_TEXT_LABEL_EXIST(label) ? MissionCard.Clean(HUD.GET_FILENAME_FOR_AUDIO_CONVERSATION(label)) : ""; }
            catch (Exception) { return ""; }
        }

        public void OnNotice(byte from, string text, ServerLink link, long now)
        {
            if (from != link.HostId || link.IAmHost) return;
            var card = MissionCard.Read(text);
            if (card == null) return;
            _watch.Heard(card, now);
        }

        /// <summary>Guest side, every tick. withHost: we go with the host into their missions; hostState: the host's
        /// latest state (null: none yet).</summary>
        public void GuestTick(bool withHost, PlayerState? hostState, string hostName, long now)
        {
            if (Show == Style.Off || !withHost) { if (_watch.TitleDue || _watch.ObjectiveDue || _watch.Card != null) _watch.Reset(); return; }
            if (!_watch.TitleDue && !_watch.ObjectiveDue) return;
            // Not over a cutscene, the host's fade (our own black cover then) or a menu: it waits until the screen is clear.
            if (Cutscenes.Playing || MissionProbe.InMissionScene || CAM.IS_SCREEN_FADED_OUT() || CAM.IS_SCREEN_FADING_OUT() || HUD.IS_PAUSE_MENU_ACTIVE()) return;
            if (hostState.HasValue && (hostState.Value.Flags & (StateFlags.InCutscene | StateFlags.ScreenFaded)) != 0) return;
            var card = _watch.Card;
            string host = MissionCard.Clean(hostName);
            if (_watch.TitleDue)
            {
                _watch.TitleShown();
                string title = card.Label != null ? LabelText(card.Label) : "";
                if (title.Length == 0) title = card.Title;
                if (title.Length == 0 && card.Label == null) { CoopScript.Log($"mission card: {card.Mission} has no title to show"); return; }
                bool game = Show == Style.Game && card.Label != null && HUD.DOES_TEXT_LABEL_EXIST(card.Label) && PostTitle(card.Label);
                if (!game)
                {
                    string line = $"Co-op: {host}'s mission: {(title.Length > 0 ? title : card.Mission)}" + (card.Objective.Length > 0 ? " - " + card.Objective : "");
                    Notify.Keep(BoxKey, line, SayLevel.Important, BoxMs);
                    _watch.ObjectiveShown();   // it's on the same line
                }
                _titleAtMs = now;
                CoopScript.Log($"mission card: {host}'s mission {card.Mission} '{title}' shown " + (game ? "as the game's card" : "in our message box"));
                return;
            }
            if (now - _titleAtMs < AfterTitleMs) return;   // the objective after the title, as the game does it
            _watch.ObjectiveShown();
            if (card.Objective.Length == 0) return;
            bool posted = Show == Style.Game && PostObjective(card.Objective);
            if (!posted) Notify.Keep(BoxKey, $"Co-op: {host}'s objective: {card.Objective}", SayLevel.Important, BoxMs);
            CoopScript.Log($"mission card: {host}'s objective '{card.Objective}' shown " + (posted ? "as the game's objective line" : "in our message box"));
        }

        // The game's mission name card, as the mission scripts post it (func_924/func_1471 in saloon1, 1491.50): a duration
        // block of 4 slots (15 s, then 0s) and a data block whose second slot points at the title's text label.
        static unsafe bool PostTitle(string label)
        {
            try
            {
                byte* text = stackalloc byte[16];
                for (int i = 0; i < 16; i++) text[i] = i < label.Length ? (byte)label[i] : (byte)0;   // LabelOk: 15 at most, ASCII
                ulong* timing = stackalloc ulong[4];
                timing[0] = TitleMs; timing[1] = 0; timing[2] = 0; timing[3] = 0;
                ulong* data = stackalloc ulong[2];
                data[0] = 0; data[1] = (ulong)text;
                return UIFEED._UI_FEED_POST_MISSION_NAME(timing, data, true) != 0;
            }
            catch (Exception e) { CoopScript.Log("mission card: title card: " + e.Message); return false; }
        }

        // The game's objective line, as the mission scripts post theirs (func_988/func_1536): the text as a literal string
        // (VAR_STRING 10 "LITERAL_STRING"), 7.5 s.
        static unsafe bool PostObjective(string objective)
        {
            try
            {
                ulong text = Function.Call<ulong>(0xFA925AC00EB830B9, 10, new InputArgument[] { "LITERAL_STRING", objective });   // VAR_STRING
                if (text == 0) return false;
                ulong* timing = stackalloc ulong[4];
                timing[0] = ObjectiveMs; timing[1] = 0; timing[2] = 0; timing[3] = 1;
                ulong* data = stackalloc ulong[2];
                data[0] = 0; data[1] = text;
                return UIFEED._UI_FEED_POST_OBJECTIVE(timing, data, true) != 0;
            }
            catch (Exception e) { CoopScript.Log("mission card: objective line: " + e.Message); return false; }
        }

        /// <summary>The session is over or the mod stops: nothing waits, and a new session's host sends its card again.</summary>
        public void Clear()
        {
            _watch.Reset();
            Notify.Drop(BoxKey);
            _sent = ""; _labelFor = null; _label = null; _title = "";
        }
    }
}
