// The co-op UI's side of the script (the in-game UI overhaul, Dec 2026): what the party list, the co-op menu's Players
// tab and its Help tab, the welcome card and the status line are told about the session. Kept apart from
// CoopScript.cs so the session code and the UI change separately; the words and rules are in src/Net (PlayerCard, KeyBook, HelpBook).
using System.Collections.Generic;
using System.Linq;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;
using LinkState = RDR2Coop.Net.LinkState;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        const int MaxPlayers = 4;   // the server's seats
        const int HelpSlots = 16;   // rows in the Help tab under "Guides and fixes" (HelpBook has fewer topics)

        // The Help tab's topics, taken when the menu opens (its first row's label takes them): what fits now, the rest.
        readonly List<HelpTopic> _helpNow = new List<HelpTopic>(), _helpRest = new List<HelpTopic>();

        // The UI's menu rows and hooks: one call from Start.
        void RegisterHud()
        {
            ServerBrowser.Extras.Add(MenuExtra.Heading(() => { TakeHelp(); return _helpNow.Count > 0 ? "Right now" : null; }, CoopMenu.Help));
            for (int i = 0; i < 5; i++) { int k = i; HelpRow(() => k < _helpNow.Count ? _helpNow[k] : null, true); }
            ServerBrowser.Extras.Add(MenuExtra.Heading(() => "Guides and fixes", CoopMenu.Help));
            for (int i = 0; i < HelpSlots; i++) { int k = i; HelpRow(() => k < _helpRest.Count ? _helpRest[k] : null, false); }
            ServerBrowser.Extras.Add(new MenuExtra(() => Connected ? "Show the welcome card again" : null, () => OpenWelcome(false), CoopMenu.Help,
                () => "Story co-op in five lines and the keys that matter: the card you saw when you first joined or hosted."));
            SettingsTab.ScreenRows.Add(SettingsTab.Choice("Visuals", "StatusLine", "Status line", new[] { "Yes", "Alerts", "No" }, "Yes",
                "A short line top right, above the party list: whose game you're in and how many of you (\"With Arthur - 3 of 4\"), and first, " +
                "in orange, what needs you: a partner down, no word from the host, nearing the 300 m limit. Alerts: only those. No: never. " +
                "It hides in the pause menu, cutscenes and fades. Enter changes it."));
        }

        bool Connected => _link != null && _link.State == LinkState.Connected;

        // ---- every tick, after the party list: the welcome card ----

        const int WelcomeAfterMs = 4000;   // in the session this long (and the screen quiet) before the card shows
        long _connectedSince = -1;

        void HudTick(Ped me, long now)
        {
            if (!Connected) _connectedSince = -1;
            else if (_connectedSince < 0) _connectedSince = now;
            if (!WelcomeCard.IsOpen && Connected && Visuals.Welcome && now - _connectedSince > WelcomeAfterMs
                && HelpBook.WelcomeDue(Visuals.WelcomeSeen, _link.IAmHost, Free) && QuietScreen(me))
                OpenWelcome(true);
            WelcomeCard.Hidden = HUD.IS_PAUSE_MENU_ACTIVE() || CAM.IS_SCREEN_FADED_OUT() || CAM.IS_SCREEN_FADING_OUT() || MissionProbe.InMissionScene
                                 || Cutscenes.Playing || _party.Blacked || _browser.IsOpen || PickList.IsOpen;
            WelcomeCard.Tick();
            StatusLine(me, now);
        }

        // ---- the status line: top right, above the party list (SessionHud: the words) ----

        // At most 240 wide: the message box (top centre, up to 760 wide) ends at x 1020.
        const float StatusRight = 1264f, StatusTop = 14f, StatusH = 28f, StatusMaxW = 240f, StatusScale = 0.28f;

        void StatusLine(Ped me, long now)
        {
            var mode = SessionHud.Mode(Visuals.StatusLine);
            if (mode == StatusMode.No || StatusHidden()) return;
            var parts = SessionHud.Line(SessionNow(me, now), mode);
            if (parts.Count == 0) return;
            const string Gap = "   ";
            float pad = 10f, room = StatusMaxW - 2 * pad, total = 0f;
            var shown = new List<(string text, CardTone tone, float w)>();
            foreach (var p in parts)
            {
                float left = room - total - (shown.Count > 0 ? Ui.Width(Gap, StatusScale) : 0f);
                if (left < 40f) break;
                string t = Ui.Fit(p.text, left, StatusScale);
                float w = Ui.Width(t, StatusScale);
                total += w + (shown.Count > 0 ? Ui.Width(Gap, StatusScale) : 0f);
                shown.Add((t, p.tone, w));
            }
            float boxW = total + 2 * pad + 3f, x = StatusRight - boxW;
            Ui.Centered(true);
            try
            {
                Ui.Box(x, StatusTop, boxW, StatusH, Theme.Panel);
                Ui.Box(x, StatusTop, 3f, StatusH, shown[0].tone == CardTone.Alert ? Theme.Alert : Theme.Red);
                float tx = x + 3f + pad;
                for (int i = 0; i < shown.Count; i++)
                {
                    if (i > 0) tx += Ui.Width(Gap, StatusScale);
                    var c = shown[i].tone == CardTone.Normal ? Theme.Text : PartyList.ToneColor(shown[i].tone);
                    Ui.TextAt(shown[i].text, tx, StatusTop + 5f, StatusScale, c, Ui.BodyFont);
                    tx += shown[i].w;
                }
            }
            finally { Ui.Centered(false); }
        }

        // Not over the game's own moments or ours: the pause menu, a cutscene, a fade, our black screen, a menu, the
        // welcome card, typing a chat line, or the game's HUD switched off (photo mode, cinematic camera).
        bool StatusHidden()
        {
            if (HUD.IS_PAUSE_MENU_ACTIVE() || CAM.IS_SCREEN_FADED_OUT() || CAM.IS_SCREEN_FADING_OUT() || MissionProbe.InMissionScene
                || Cutscenes.Playing || _party.Blacked || _browser.IsOpen || PickList.IsOpen || WelcomeCard.IsOpen || Chat.Typing) return true;
            try { return HUD.IS_HUD_HIDDEN(); } catch { return false; }
        }

        SessionFacts SessionNow(Ped me, long now)
        {
            var f = new SessionFacts { Max = MaxPlayers, Leash = GuestTogether.FarM };
            if (_link == null) return f;
            f.Connected = _link.State == LinkState.Connected;
            f.Connecting = _link.State == LinkState.Connecting;
            f.Reconnecting = _reconnect.Waiting && !f.Connected;
            f.Host = _link.IAmHost;
            f.OpenWorld = Free;
            f.Players = _link.Roster.Count;
            if (!f.Connected) return f;
            if (!f.Host && _link.HostId != 0) f.HostName = _link.NameOf(_link.HostId);
            var at = me != null && me.Exists() ? ToNet(me.Position) : (Vec3?)null;
            foreach (var e in _link.Roster)
            {
                if (e.Id == _link.MyId || !_remotes.TryGetValue(e.Id, out var r) || !r.HasLast) continue;
                if (f.DownPartner == null && (r.Last.Flags & StateFlags.Downed) != 0) f.DownPartner = e.Name;
                long quiet = now - r.HeardMs;
                if (e.Id == _link.HostId)
                {
                    f.HostSilentMs = _groupPause.Holds(e.Id) ? -1 : quiet;   // paused: the pause line says so
                    if (at.HasValue) f.HostDistance = Vec3.Distance(at.Value, r.Last.Position);
                }
                else if ((f.Host || f.OpenWorld) && f.Silent == null && quiet > PlayerCard.LostMs && !_groupPause.Holds(e.Id)) f.Silent = e.Name;
            }
            return f;
        }

        void OpenWelcome(bool remember)
        {
            if (!Connected) return;
            WelcomeCard.Open(KeyBookNow(), _link.IAmHost, _link.IAmHost || _link.HostId == 0 ? null : _link.NameOf(_link.HostId), GuestTogether.FarM, remember, Free);
            Log($"welcome card: shown ({HelpBook.Role(_link.IAmHost, Free)}{(remember ? "" : ", from Help")})");
        }

        // Nothing else on screen or going on: the player is standing about in the world, in control, not in a menu,
        // a cutscene, a fade, a fight they're down in, a mission, a table game, or typing.
        bool QuietScreen(Ped me) =>
            me != null && me.Exists() && !me.IsDead && !_down.IsDown && PLAYER.IS_PLAYER_CONTROL_ON(PLAYER.PLAYER_ID())
            && !HUD.IS_PAUSE_MENU_ACTIVE() && !CAM.IS_SCREEN_FADED_OUT() && !CAM.IS_SCREEN_FADING_OUT()
            && !MissionProbe.InMissionScene && !MissionProbe.StoryMission && !Cutscenes.Playing && !_party.Blacked
            && !_browser.IsOpen && !PickList.IsOpen && !Chat.Typing && !Activities.Busy && ENTITY.GET_ENTITY_SPEED(me.Handle) < 2.5f;

        static void HelpRow(System.Func<HelpTopic> topic, bool urgent) =>
            ServerBrowser.Extras.Add(new MenuExtra(() => topic()?.Title, null, CoopMenu.Help, () => topic()?.Body) { Urgent = () => urgent });

        void TakeHelp()
        {
            _helpNow.Clear(); _helpRest.Clear();
            try
            {
                foreach (var t in HelpBook.Topics(KeyBookNow(), HelpNow(_clock.ElapsedMilliseconds))) (t.Now ? _helpNow : _helpRest).Add(t);
            }
            catch (System.Exception e) { Log("help: " + e.Message); }
        }

        // The keys as set under [Keys] (switched-off ones are None, and KeyBook leaves them out).
        KeyBook KeyBookNow() => new KeyBook
        {
            Status = _statusKey.ToString(),
            Menu = _browserKey.ToString(),
            Chat = Extras.Chat ? _chat.Key.ToString() : null,
            Revive = _revive.Key.ToString(),
            Teleport = _teleportKey.ToString(),
            Reload = "Insert",   // ScriptHookRDR2DotNet's reload key
            Nemeses = null,      // only with the host's enRage: its own line says so
            Ping = _pings.Key.ToString(),
            Emote = _emotes.Key.ToString(),
            Scoreboard = _scoreboard.Key.ToString(),
            PartyList = _partyList.Key.ToString(),
            RideDouble = _ride.Key.ToString(),
        };

        // What's going on, for the Help tab's order.
        HelpContext HelpNow(long now)
        {
            var c = new HelpContext { Leash = GuestTogether.FarM };
            if (_link == null) return c;
            c.Connected = _link.State == LinkState.Connected;
            c.LinkTrouble = _link.State != LinkState.Connected && _link.State != LinkState.Closed;   // connecting or reconnecting
            c.Host = _link.IAmHost;
            c.OpenWorld = Free;
            c.Players = _link.Roster.Count;
            c.MeDown = _down.IsDown;
            c.Blacked = _party.Blacked;
            if (!c.Connected) return c;
            if (!c.Host && _link.HostId != 0) c.HostName = _link.NameOf(_link.HostId);
            var me = Game.Player.Character;
            var at = me != null && me.Exists() ? ToNet(me.Position) : (Vec3?)null;
            foreach (var e in _link.Roster)
            {
                if (e.Id == _link.MyId || !_remotes.TryGetValue(e.Id, out var r) || !r.HasLast) continue;
                if (c.DownPartner == null && (r.Last.Flags & StateFlags.Downed) != 0) c.DownPartner = e.Name;
                if (now - r.HeardMs > PlayerCard.LostMs && (c.Host || c.OpenWorld || e.Id == _link.HostId)) c.LinkTrouble = true;
                if (e.Id == _link.HostId && at.HasValue) c.HostDistance = Vec3.Distance(at.Value, r.Last.Position);
            }
            return c;
        }

        // Everyone's card for the party list and the co-op menu (us first, then the host, then by name).
        IList<PlayerCard> PlayerCards(Ped me, long now)
        {
            if (_link == null || _link.State != LinkState.Connected || me == null || !me.Exists()) return new List<PlayerCard>();
            var at = ToNet(me.Position);
            var cards = new List<(PlayerCard, bool, bool)>();
            foreach (var e in _link.Roster)
            {
                bool you = e.Id == _link.MyId, host = e.Role == PlayerRole.Host;
                var f = new PlayerFacts { Name = e.Name, Host = host, You = you, Me = at, ReviveKey = _revive.Key.ToString() };
                if (you)
                {
                    f.State = MyCardState(me, now, out f.OnTrain);
                    f.Doing = Activities.Mine;
                    f.RidingWith = RideDouble.With != 0 ? _link.NameOf(RideDouble.With) : null;
                }
                else if (_remotes.TryGetValue(e.Id, out var r) && r.HasLast)
                {
                    f.State = r.Last;
                    f.HeardAgoMs = now - r.HeardMs;
                    f.JitterMs = r.Interp.JitterMs;
                    f.Paused = _groupPause.Holds(e.Id);
                    f.Doing = Activities.Of(e.Id);
                    f.RidingWith = r.Last.RidingWith != 0 ? _link.NameOf(r.Last.RidingWith) : null;
                    if (r.Last.VehicleId != 0 && r.Puppet != null && r.Puppet.Exists)
                    {
                        int v = Peds.VehicleOf(r.Puppet.Handle);
                        f.OnTrain = v != 0 && TrainDrive.IsTrain(v);
                    }
                }
                cards.Add((PlayerCard.Make(f), you, host));
            }
            return PlayerCard.Order(cards);
        }

        // Our own state as our card reads it (what we'd send, without the parts a card doesn't use).
        PlayerState MyCardState(Ped me, long now, out bool onTrain)
        {
            onTrain = false;
            var s = new PlayerState { Position = ToNet(me.Position), Health = _partyList.Health(me.Handle, now), RidingWith = RideDouble.With };
            if (me.IsDead) s.Flags |= StateFlags.Dead;
            else if (_down.IsDown) s.Flags |= StateFlags.Downed;
            if (me.IsOnMount) s.Flags |= StateFlags.Mounted;
            if (MissionProbe.StoryMission) s.Flags |= StateFlags.InMission;
            int veh = Peds.VehicleOf(me.Handle);
            if (veh != 0)
            {
                s.VehicleId = 1;   // "in one": the card doesn't need whose
                s.Seat = Peds.SeatOf(veh, me.Handle);
                onTrain = TrainDrive.IsTrain(veh);
            }
            return s;
        }
    }
}
