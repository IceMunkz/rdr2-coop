// Story cutscenes on guests' screens (0.9.0-beta.8.4, [Gameplay] Cutscenes; the notice: src/Net/Cutscene.cs). Host:
// while a story cutscene plays (MissionProbe), says once a second which one, how far it has got, and which of our NPCs,
// horses, wagons and props play which part (the names come from the mission map, src/Net/MissionMap.cs, asked of the
// running scene). Guest in the mission party: plays the same anim scene in their own game, with the host's stand-in as
// the host's character and their copies in the other parts (parts nobody is given, the scene makes itself), our own
// character hidden; the copies and stand-in are left to the scene meanwhile (Scripted), and the scene's speed follows
// the host's. A slow load is waited for (up to CutsceneRetry.LoadMs, while the host's still plays), and a scene that
// starts late (that, or a guest who arrived mid-way) runs fast under MissionParty's black screen until it's level with
// the host's (CutsceneCatchUp: no native sets a scene's time). A failed one is tried again a few times; MissionParty's
// black screen covers whatever doesn't play.
using System;
using System.Collections.Generic;
using System.Linq;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class Cutscenes
    {
        public static bool On = true;
        /// <summary>Copies and stand-ins a cutscene is playing here: MirrorWorld and Puppet leave them alone.</summary>
        public static readonly HashSet<int> Scripted = new HashSet<int>();
        /// <summary>Non-host part ids left for the scene's native actors: MirrorWorld hides duplicates meanwhile.</summary>
        public static readonly HashSet<ushort> SuppressedMirrorIds = new HashSet<ushort>();
        public static bool Active => _scene != 0;
        public static bool Playing => _scene != 0 && _started;
        /// <summary>Playing here in step with the host's: MissionParty shows it (not while it loads or catches up).</summary>
        public static bool Watching => Playing && !_catchingUp;
        /// <summary>For MissionParty's black screen: what our copy of the host's cutscene is doing (null: nothing).</summary>
        public static string Doing => _scene == 0 ? null : !_started ? "loading it here" : _catchingUp ? "catching up with it" : null;
        public static int Scene => _scene;
        public static bool HostBound { get; private set; }
        /// <summary>Host: everything in the story cutscene playing here (OwnedWorld sends them first).</summary>
        public static readonly HashSet<int> HostParts = new HashSet<int>();

        public static bool IsSceneEntity(int handle) =>
            handle != 0 && (Scripted.Contains(handle)
                || (_scene != 0 && ANIMSCENE.DOES_ANIM_SCENE_EXIST(_scene) && ANIMSCENE.IS_ENTITY_PLAYING_ANIM_SCENE(handle, _scene)));

        static readonly string[] PlayerParts = { "ARTHUR", "Arthur", "player_zero", "player", "JOHN", "John", "player_three" };

        // Host
        long _lastSentMs;
        string _sentLabel, _preparedLabel, _list;
        ulong[] _mem;
        uint _listHash;
        int _listSlot = -1;   // where the mission keeps the playing list (the slot after it: queued phases)
        int _listTries;       // looked for again (once a send) while not found: the scene can be stored a moment after it starts
        const int MaxListTries = 6;
        readonly List<string> _castNames = new List<string>();   // the stage engine's cast registry: the names its scenes use
        readonly ulong[] _phaseBuf = new ulong[53];

        // Guest
        CutsceneMsg _last;
        long _lastAtMs;
        static int _scene;
        static bool _started;
        static string _label;
        long _createdMs, _loadLogMs;
        bool _hidMe;
        int _hidMount;   // our horse, hidden while we watch (it stood in the middle of the shot)
        string _playing;
        readonly HashSet<string> _requested = new HashSet<string>();
        // Every list this scene played here: a scene of three or more phases goes on to the next one each time, never
        // back to one already played (before: only the first change went through). From Erekle2909's fork.
        readonly HashSet<string> _playedLists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long _endedMs = -1;
        float _rate = 1f;
        readonly CutsceneRetry _retry = new CutsceneRetry();
        readonly CutsceneCatchUp _catchUp = new CutsceneCatchUp();
        static bool _catchingUp;
        string _madeWith, _remadeLabel;   // the list our scene was made with; the label we made again with the host's list
        int _remakes;
        const int CastWaitMs = 1500;
        string _ownAborted;
        string _castWaitLabel;   // the label whose cast we're waiting for, since _castWaitSince
        long _castWaitSince;

        static string ActiveLabel(bool hosting, int rosterCount)
        {
            if (!On || !hosting || rosterCount < 2 || !MissionProbe.InMissionScene) return null;
            string label = MissionProbe.SceneLabel;
            return string.IsNullOrEmpty(label) ? null : label;
        }

        IEnumerable<string> PartNames(string mission) =>
            PlayerParts.Concat(_castNames).Concat(MissionMap.Slots(mission)?.SelectMany(s => s.Names) ?? Enumerable.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase);

        static int FindPartHandle(int scene, string n)
        {
            int h = ANIMSCENE._GET_ANIM_SCENE_PED(scene, n, false);
            if (h <= 0) h = ANIMSCENE._GET_ANIM_SCENE_VEHICLE(scene, n, false);
            if (h <= 0) h = ANIMSCENE._GET_ANIM_SCENE_OBJECT(scene, n, false);
            return h;
        }

        /// <summary>Populates HostParts before OwnedWorld scans so cutscene actors are prioritized on tick 0.</summary>
        public void PrepareHostParts(string mission, bool hosting, int rosterCount, OwnedWorld owned)
        {
            HostParts.Clear();
            int scene = MissionProbe.Scene;
            string label = ActiveLabel(hosting, rosterCount);
            if (label == null) { _preparedLabel = null; return; }
            if (label != _preparedLabel)
            {
                _preparedLabel = label;
                _listTries = 0;
                _list = PlaybackList(mission, scene, label) ?? "NormalStart";
                owned?.ForceNext();
            }
            int me = PLAYER.PLAYER_PED_ID();
            foreach (var n in PartNames(mission))
            {
                int h = FindPartHandle(scene, n);
                if (h > 0 && h != me) HostParts.Add(h);
            }
        }

        public void HostTick(ServerLink link, OwnedWorld owned, string mission, bool hosting, long now)
        {
            int scene = MissionProbe.Scene;
            string label = ActiveLabel(hosting, link.Roster.Count);
            if (label == null)
            {
                HostParts.Clear();
                _preparedLabel = null;
                if (_sentLabel != null)
                {
                    string end = new CutsceneMsg { Label = _sentLabel, End = true }.Write();
                    link.SendNotice(Protocol.Broadcast, NoticeKind.Cutscene, end);
                    link.SendNotice(Protocol.Broadcast, NoticeKind.Cutscene, end);
                    _sentLabel = null;
                }
                return;
            }
            if (label == _sentLabel && now - _lastSentMs < CutsceneMsg.SendEveryMs) return;
            _lastSentMs = now;
            if (label != _preparedLabel)
            {
                _preparedLabel = label;
                _listTries = 0;
                _list = PlaybackList(mission, scene, label) ?? "NormalStart";
            }
            else if (_listSlot < 0 && _listTries < MaxListTries && ANIMSCENE._GET_ANIM_SCENE_TIME(scene) < 6f)
            {
                // Not found yet (the stage engine stores the scene a moment after it starts): looked for again while the
                // scene is young; a list found now goes out as List, and guests make their scene again with it.
                _listTries++;
                string found = PlaybackList(mission, scene, label);
                if (found != null && found != _list) { CoopScript.Log($"cutscene: {label}'s playback list found on try {_listTries + 1}: '{found}' (was '{_list}')"); _list = found; }
            }
            var m = new CutsceneMsg { Label = label, List = _list, Time = ANIMSCENE._GET_ANIM_SCENE_TIME(scene) };
            ReadPhases(scene, label, m);
            unsafe
            {
                var pos = new RDR2.Math.Vector3(); var rot = new RDR2.Math.Vector3();
                ANIMSCENE.GET_ANIM_SCENE_ORIGIN(scene, &pos, &rot, 2);
                m.Origin = CoopScript.ToNet(pos); m.Rotation = CoopScript.ToNet(rot);
            }
            int me = PLAYER.PLAYER_PED_ID();
            var unsent = new List<string>();
            HostParts.Clear();
            foreach (var n in PartNames(mission))
            {
                int h = FindPartHandle(scene, n);
                if (h <= 0) continue;
                if (h != me) HostParts.Add(h);
                if (h == me) m.Parts.Add(new KeyValuePair<string, ushort>(n, CutsceneMsg.Host));
                else if (owned.IdOf(h) is ushort id && id != 0) m.Parts.Add(new KeyValuePair<string, ushort>(n, id));
                else unsent.Add($"{n} ({ENTITY.GET_ENTITY_MODEL(h):X8}, not shared)");
            }
            bool first = label != _sentLabel;
            if (first) CoopScript.Log($"cutscene: sending {label} (playback {_list}) to the party ({m.Parts.Count} parts: {string.Join(", ", m.Parts.Select(p => p.Key))}" +
                                      (unsent.Count > 0 ? "; in it but not shared: " + string.Join(", ", unsent) : "") + ")");
            _sentLabel = label;
            string packet = m.Write();
            link.SendNotice(Protocol.Broadcast, NoticeKind.Cutscene, packet);
            if (first) link.SendNotice(Protocol.Broadcast, NoticeKind.Cutscene, packet);
        }

        // The playback list the mission chose ("NormalStart", "MultiStart"): the stage engine keeps its scene as
        // { label (4 slots), handle, second handle, playback list (8 slots) } in the mission's statics (seen in
        // mudtown3 at slot 9546); found by the handle with the label 4 slots before it. A mission's opening cutscene
        // (MUD3_INT) is its intro script's ("mudtown3_intro"), which runs before the mission's own and picks the list
        // ("2-IfMUD2NotComplete", 77 s; "NormalStart" is 5.7 s and guests went black after it): both scripts are looked
        // in (from Erekle2909's fork). Null when not found (other builds, no script memory, not stored yet: HostTick
        // looks again).
        string PlaybackList(string mission, int scene, string label)
        {
            _listSlot = -1;
            _castNames.Clear();
            if (mission == null || !ScriptMemory.Check(ScriptMemory.GameDir())) return null;
            foreach (string script in new[] { mission, MissionProbe.IntroScript(mission) })
            {
                string list = PlaybackListIn(script, scene, label, out bool found);
                if (found) return list;
            }
            if (_listTries == 0) CoopScript.Log($"cutscene: {label}'s playback list not found in {mission}'s or its intro's memory: NormalStart");
            return null;
        }

        string PlaybackListIn(string script, int scene, string label, out bool found)
        {
            found = false;
            uint hash = MISC.GET_HASH_KEY(script);
            if (ScriptMemory.Info(hash, out int size, out int sp) <= 0) return null;
            int count = Math.Min(sp > 0 && sp <= size ? sp : size, 32768);
            if (_mem == null || _mem.Length < count) _mem = new ulong[count];
            for (int at = 0; at < count; at += 16384)
                if (ScriptMemory.Read(hash, at, _mem, at, Math.Min(16384, count - at)) <= 0) return null;
            string dict = "cutscene@" + label;
            for (int i = 4; i + 10 < count; i++)
                if ((uint)_mem[i] == (uint)scene && Text(_mem, i - 4, 4) is string d && (d.Equals(label, StringComparison.OrdinalIgnoreCase) || d.Equals(dict, StringComparison.OrdinalIgnoreCase)))
                {
                    string list = Text(_mem, i + 2, 8);
                    CoopScript.Log($"cutscene: {script} keeps {dict} at slot {i}, playback list '{list}'");
                    _listHash = hash; _listSlot = i + 2; found = true;
                    // The cast registry: 800 slots before the label in a mission's stage block, 440 in an intro's.
                    if (!ReadCast(i - 4 - 800 + 13, count)) ReadCast(i - 4 - 440 + 13, count);
                    return list.Length > 0 && list.All(c => c == '_' || c == '-' || char.IsLetterOrDigit(c)) ? list : null;   // e.g. 2-IfMUD2NotComplete
                }
            return null;
        }

        // The stage engine loads queued playback lists (4 names of 9 slots each, 16 slots after the list slot) and
        // writes the one it sets over the list slot; the scene goes on with the list it was made with (sent as List)
        // and the others go out as Next, for a guest whose list ends first. Only names our own scene has.
        void ReadPhases(int scene, string label, CutsceneMsg m)
        {
            if (_listSlot < 0) return;
            if (ScriptMemory.Read(_listHash, _listSlot - 6, _phaseBuf, 0, _phaseBuf.Length) <= 0) { _listSlot = -1; return; }
            string at = Text(_phaseBuf, 0, 4);
            if (!at.Equals(label, StringComparison.OrdinalIgnoreCase) && !at.Equals("cutscene@" + label, StringComparison.OrdinalIgnoreCase)) { _listSlot = -1; return; }
            string list = Text(_phaseBuf, 6, 8);   // the list slot now: the scene still plays the list it was made with (_list)
            if (list != _list && list.Length > 0 && ANIMSCENE._DOES_ANIM_SCENE_PLAY_LIST_EXIST(scene, list)) m.Next.Add(list);
            m.List = _list;
            for (int k = 0; k < 4; k++)
            {
                string n = Text(_phaseBuf, 6 + 16 + 1 + 9 * k, 8);
                if (n.Length > 0 && n != _list && !m.Next.Contains(n) && ANIMSCENE._DOES_ANIM_SCENE_PLAY_LIST_EXIST(scene, n)) m.Next.Add(n);
            }
        }

        // The stage engine's cast registry, 13 slots into its block (the label is at 800): 65 entries of 12 slots,
        // the entity then its scene name (mudtown3: Arthur, Uncle, WAGON03X, MaryBeth, Horse_01^1, p_door33x...). An
        // intro script's registry can hold another count (8 to 256 read). False when there's none at `at`.
        bool ReadCast(int at, int count)
        {
            _castNames.Clear();
            if (at < 0 || at >= count) return false;
            int entries = (int)Math.Min(_mem[at], 256UL);
            if (entries < 8 || at + 1 + entries * 12 > count) return false;
            for (int k = 0; k < entries; k++)
            {
                string n = Text(_mem, at + 1 + 12 * k + 1, 4);
                if (n.Length > 0 && n.Length <= 48 && n.All(c => c == '_' || c == '^' || char.IsLetterOrDigit(c))) _castNames.Add(n);
            }
            CoopScript.Log($"cutscene: the mission's cast list: {string.Join(", ", _castNames)}");
            return true;
        }

        static string Text(ulong[] mem, int at, int slots)
        {
            var sb = new System.Text.StringBuilder();
            // a short script-memory read leaves the buffer smaller than the layout expects: read what is there (8.7 logs: IndexOutOfRange every tick)
            if (at < 0) return "";
            for (int i = 0; i < slots * 8 && at + i / 8 < mem.Length; i++)
            {
                byte b = (byte)(mem[at + i / 8] >> (8 * (i % 8)));
                if (b == 0) break;
                sb.Append((char)b);
            }
            return sb.ToString();
        }

        /// <summary>Guest: the host's story cutscene is playing (their notices are coming), whether or not it plays here.</summary>
        public bool HostLive(long now) => _last != null && !_last.End && now - _lastAtMs < CutsceneMsg.StaleMs;

        /// <summary>Guest: the team voted to skip the host's cutscene (TeamVotes). Ours ends now and isn't started again;
        /// MissionParty's black screen covers the second or so until the host's own ends.</summary>
        public void SkipHere(string why)
        {
            string label = _label ?? _last?.Label;
            Stop(why);
            if (label != null) _retry.GiveUp(label);
        }

        public void OnNotice(byte from, string text, ServerLink link, long now)
        {
            if (from != link.HostId) return;
            var m = CutsceneMsg.Read(text);
            if (m == null) return;
            _last = m; _lastAtMs = now;
        }

        static int ResolvePart(ushort id, Func<byte, int> standIn, byte host, MirrorWorld mirror)
        {
            int h = id == CutsceneMsg.Host ? standIn(host) : mirror.HandleOf(id);
            if (h == 0 && id != CutsceneMsg.Host) h = mirror.VehicleHandle(id);
            if (h == 0 || !Peds.Exists(h) || ENTITY.IS_ENTITY_DEAD(h)) return 0;
            if (ENTITY.IS_ENTITY_A_VEHICLE(h) && VEHICLE.IS_THIS_MODEL_A_TRAIN(ENTITY.GET_ENTITY_MODEL(h))) return 0;
            return h;
        }

        static void PrepareForScene(int h)
        {
            ENTITY.FREEZE_ENTITY_POSITION(h, false);
            ENTITY.SET_ENTITY_VISIBLE(h, true);
            if (ENTITY.IS_ENTITY_A_PED(h)) TASK.CLEAR_PED_TASKS_IMMEDIATELY(h, false, true);
        }

        /// <summary>Guest side, every tick. member: we're in the host's mission party and close by (one who arrives or
        /// joins while the host's cutscene runs starts it then, mid-way). hostInCutscene: the host's own state says it's
        /// in a cutscene: a scene already playing here outlasts a few late notices (from Erekle2909's fork).</summary>
        public void GuestTick(bool member, MirrorWorld mirror, Func<byte, int> standIn, byte host, long now, bool hostInCutscene = false)
        {
            bool live = _last != null && !_last.End && (now - _lastAtMs < CutsceneMsg.StaleMs
                                                        || (hostInCutscene && _scene != 0 && now - _lastAtMs < CutsceneMsg.StaleMs * 4));
            // Not while our own story is being swapped for the host's: the restore restarts the game's scripts.
            bool want = On && member && live && !HostWorld.Swapping;
            if ((_scene != 0 || _hidMe) && (!want || _label != _last.Label)) Stop(want ? "the host moved on to another cutscene" : !live ? "the host's cutscene is over" : "we're not with the host");
            if (!live) _retry.Reset();   // over: the next one gets its full tries
            if (!want) _castWaitLabel = null;   // the next cutscene waits for its own cast
            if (!want || !_retry.MayTry(_last.Label, now)) return;
            long age = now - _lastAtMs;
            float hostTime = _last.Time + age / 1000f;
            if (_scene == 0)
            {
                var plan = CutsceneCast.Plan(_last.Parts, id => ResolvePart(id, standIn, host, mirror));
                // The host's people in the scene are sent first from its start (HostParts), but their copies take a
                // moment to appear here: made at once, nearly every guest scene had "ARTHUR (of 13)" and let the scene
                // make the gang itself (47 times on 16 installs, 2-3 Dec). Wait up to CastWaitMs for them.
                if (_castWaitLabel != _last.Label) { _castWaitLabel = _last.Label; _castWaitSince = now; }
                if (plan.IncompleteCast && now - _castWaitSince < CastWaitMs) return;
                if (now - _castWaitSince >= 100) CoopScript.Log($"cutscene: waited {now - _castWaitSince} ms for {_last.Label}'s cast here ({(plan.IncompleteCast ? "still incomplete" : "all there")})");
                _label = _last.Label;
                _scene = ANIMSCENE._CREATE_ANIM_SCENE("cutscene@" + _label, 256 | 2048, _last.List, false, true);
                if (_scene == 0 || !ANIMSCENE.DOES_ANIM_SCENE_EXIST(_scene)) { Fail("couldn't make it", now); return; }
                if (_last.Origin.X != 0 || _last.Origin.Y != 0)   // 0 0 0: the scene's own place
                    ANIMSCENE.SET_ANIM_SCENE_ORIGIN(_scene, CoopScript.ToGame(_last.Origin), CoopScript.ToGame(_last.Rotation), 2);
                HostBound = plan.HostBound;
                SuppressedMirrorIds.Clear();
                foreach (ushort id in plan.Suppress) SuppressedMirrorIds.Add(id);
                if (SuppressedMirrorIds.Count > 0) mirror.RemoveSuppressed(SuppressedMirrorIds);
                var given = new List<string>();
                foreach (var b in plan.Bind)
                {
                    PrepareForScene(b.Handle);
                    if (ENTITY.IS_ENTITY_A_VEHICLE(b.Handle)) mirror.ClearStandInFor(b.Id);
                    ANIMSCENE.SET_ANIM_SCENE_ENTITY(_scene, b.Part, b.Handle, 0);
                    Scripted.Add(b.Handle);
                    given.Add(b.Part);
                }
                ANIMSCENE.LOAD_ANIM_SCENE(_scene);
                if (_remadeLabel != _label) { _remadeLabel = _label; _remakes = 0; }
                _madeWith = _last.List;
                _createdMs = _loadLogMs = now; _started = false; _rate = 1f; _playing = _last.List; _requested.Clear(); _playedLists.Clear(); _playedLists.Add(_last.List); _endedMs = -1;
                _catchUp.Reset(); _catchingUp = false;
                string note = plan.IncompleteCast ? "; incomplete non-host cast: scene creates native actors" : "";
                int tries = _retry.Fails(_label);
                CoopScript.Log($"cutscene: playing the host's {_label} here{(tries > 0 ? $" (try {tries + 1})" : "")}, the host at {hostTime:0.0} s, parts given: {(given.Count == 0 ? "none" : string.Join(", ", given))} (of {_last.Parts.Count}){note}");
                return;
            }
            if (!ANIMSCENE.DOES_ANIM_SCENE_EXIST(_scene)) { Fail("it went away", now); return; }
            // The host found its scene's real list after we made ours (an opening cutscene: MUD3_INT's 77 s
            // "2-IfMUD2NotComplete", not the 5.7 s "NormalStart" ours ends at, black after): ours made again with it,
            // a few seconds behind the host's at most (the host looks again only in the scene's first 6 s).
            if (_last.List != _madeWith && !_playedLists.Contains(_last.List) && _remakes < 2)
            {
                _remakes++;
                Stop($"the host's plays '{_last.List}', ours '{_madeWith}': making it again with the host's");
                return;
            }
            // Our own save's story mission (a chapter 1 save runs winter1 all along) starting its own cutscene over the
            // host's: two story scenes at once took the game down (austin, 3 Dec: WNT1_INT_WAGON 3 s into the host's
            // WNT4_MCS_3, the log stops). Ours is stopped while the host's plays here.
            int own = MissionProbe.Scene;
            if (own != 0 && own != _scene && MissionProbe.InMissionScene && ANIMSCENE.DOES_ANIM_SCENE_EXIST(own))
            {
                ANIMSCENE.ABORT_ANIM_SCENE(own, false);
                if (_ownAborted != MissionProbe.SceneLabel) { _ownAborted = MissionProbe.SceneLabel; CoopScript.Log($"cutscene: our own save's {_ownAborted} started while the host's {_label} plays here: ours stopped"); }
            }
            bool suppressedAdded = false;
            foreach (var p in _last.Parts)
            {
                if (p.Value == CutsceneMsg.Host) continue;
                int h = ResolvePart(p.Value, standIn, host, mirror);
                if (h != 0 && Scripted.Contains(h)) continue;
                if (SuppressedMirrorIds.Add(p.Value)) suppressedAdded = true;
            }
            if (suppressedAdded) mirror.RemoveSuppressed(SuppressedMirrorIds);
            if (!_started)
            {
                // A slow load (a guest just put into the host's world streams everything at once: 8.8 gave up after 8 s
                // and left them black for all of ODR1_INT) is waited for while the host's plays on.
                if (!ANIMSCENE.IS_ANIM_SCENE_LOADED(_scene, true, false))
                {
                    if (now - _createdMs > CutsceneRetry.LoadMs) Fail($"it didn't load in {CutsceneRetry.LoadMs / 1000} s", now);
                    else if (now - _loadLogMs > 10000) { _loadLogMs = now; CoopScript.Log($"cutscene: {_label} still loading here after {(now - _createdMs) / 1000} s (the host at {hostTime:0.0} s)"); }
                    return;
                }
                float duration = ANIMSCENE._GET_ANIM_SCENE_DURATION(_scene);
                if (!CutsceneRetry.WorthStarting(hostTime, duration))
                {
                    CoopScript.Log($"cutscene: {_label} loaded here with the host at {hostTime:0.0} s of {duration:0.0}: too near its end to start, black screen till it's over");
                    string label = _label;
                    Stop(null);
                    _retry.GiveUp(label);
                    return;
                }
                int me = PLAYER.PLAYER_PED_ID();
                ENTITY.SET_ENTITY_VISIBLE(me, false);   // the host's stand-in plays the host's part; we watch
                ENTITY.SET_ENTITY_COLLISION(me, false, false);
                _hidMe = true;
                int mount = PED.IS_PED_ON_MOUNT(me) ? PED.GET_MOUNT(me) : (Game.Player.ActiveHorse?.Handle ?? 0);
                if (Peds.Exists(mount) && !Scripted.Contains(mount))
                {
                    ENTITY.SET_ENTITY_VISIBLE(mount, false);
                    ENTITY.SET_ENTITY_COLLISION(mount, false, false);
                    _hidMount = mount;
                }
                ANIMSCENE.START_ANIM_SCENE(_scene);
                _started = true;
                float fast = _catchUp.Step(hostTime, 0f, age, now);   // decided now, so the black screen never lifts for a frame
                if (_catchUp.Active) { _catchingUp = true; ANIMSCENE.FADE_ANIM_SCENE_AUDIO_OUT(_scene, 0.2f); ANIMSCENE.SET_ANIM_SCENE_RATE(_scene, fast); _rate = fast; }
                CoopScript.Log($"cutscene: {_label} started here {now - _createdMs} ms after we made it, the host at {hostTime:0.0} s" +
                               (_catchingUp ? $" of {duration:0.0}: catching up at {fast}x under the black screen" : ""));
                return;
            }
            // Load what the host's mission has queued. The list the scene was made with plays to its end (a mission
            // rewrites its list slot as bookkeeping: MUD3_INT is made with its 77 s "2-IfMUD2NotComplete" and the slot
            // says "NormalStart", 5.7 s, from 1 s on); only when ours ends first do we go on to the host's current one.
            foreach (var n in _last.Next.Concat(new[] { _last.List }))
                if (!_playedLists.Contains(n) && _requested.Add(n)) ANIMSCENE.REQUEST_ANIM_SCENE_PLAY_LIST(_scene, n);
            if (ANIMSCENE.IS_ANIM_SCENE_FINISHED(_scene, false) || ANIMSCENE.HAS_ANIM_SCENE_EXITED(_scene, false))
            {
                string next = _last.Next.Concat(new[] { _last.List }).FirstOrDefault(n => !_playedLists.Contains(n) && ANIMSCENE._IS_ANIM_SCENE_PLAYBACK_LIST_PHASE_LOADED(_scene, n));
                if (next != null)
                {
                    ANIMSCENE.SET_ANIM_SCENE_PLAY_LIST(_scene, next, true);
                    CoopScript.Log($"cutscene: {_label} '{_playing}' over here, on to '{next}' (the host at {hostTime:0.0} s)");
                    _playing = next;
                    _playedLists.Add(next);   // each list once: with none left to go to, the scene ends below
                    _endedMs = -1;
                    return;
                }
                if (_endedMs < 0) _endedMs = now;   // the host's next list may still be on its way
                if (now - _endedMs > 3000)
                    Fail($"it ended at {ANIMSCENE._GET_ANIM_SCENE_TIME(_scene):0.0} s ('{_playing}'), the host's is at {hostTime:0.0} s ('{_last.List}')", now);
                return;
            }
            _endedMs = -1;
            if (now - _lastShownCheckMs >= 1000) { _lastShownCheckMs = now; ShowHiddenActors(); }
            // In step at 1x (CutsceneMsg.Rate: lips and voice); behind (a late start), fast and quiet under the black
            // screen until level. Only on the list the host's scene was made with: other lists' times don't compare.
            float ours = ANIMSCENE._GET_ANIM_SCENE_TIME(_scene);
            float rate = _playing == _last.List ? _catchUp.Step(hostTime, ours, age, now) : CutsceneMsg.Rate(hostTime, ours);
            bool catching = _playing == _last.List && _catchUp.Active;
            if (catching != _catchingUp)
            {
                _catchingUp = catching;
                // The scene's own sound off while it runs fast (a quick fade either way, whether it takes seconds or ms).
                if (catching) ANIMSCENE.FADE_ANIM_SCENE_AUDIO_OUT(_scene, 0.2f);
                else ANIMSCENE.FADE_ANIM_SCENE_AUDIO_IN(_scene, 0.5f);
                CoopScript.Log(catching ? $"cutscene: {_label} here at {ours:0.0} s, the host at {hostTime:0.0} s: catching up at {CutsceneCatchUp.FastRate}x"
                             : _catchUp.GaveUp ? $"cutscene: {_label} didn't catch up in {CutsceneCatchUp.GiveUpMs / 1000} s (here {ours:0.0} s, the host {hostTime:0.0} s): shown at 1x, behind"
                                               : $"cutscene: {_label} caught up (here {ours:0.0} s, the host {hostTime:0.0} s): shown");
            }
            if (Math.Abs(rate - _rate) > 0.05f) { ANIMSCENE.SET_ANIM_SCENE_RATE(_scene, rate); _rate = rate; }
        }

        // Someone acting in our scene but invisible (a gang member the scene took over while our world kept them hidden,
        // e.g. as a double of the host's copy or a guest-cleared person): shown, free and solid while the scene plays.
        // Players reported a gang member missing from a cutscene (Micah, 3 Dec).
        long _lastShownCheckMs;
        readonly HashSet<int> _shownLogged = new HashSet<int>();
        void ShowHiddenActors()
        {
            int me = PLAYER.PLAYER_PED_ID();
            var at = ENTITY.GET_ENTITY_COORDS(me, true, false);
            var scan = EntityScan.Peds(new[] { at }, 120f);
            scan.AddRange(EntityScan.Vehicles(new[] { at }, 120f));
            foreach (int h in scan)
            {
                if (h == me || h == _hidMount || !Peds.Exists(h) || ENTITY.IS_ENTITY_VISIBLE(h)) continue;
                if (!ANIMSCENE.IS_ENTITY_PLAYING_ANIM_SCENE(h, _scene)) continue;
                ENTITY.FREEZE_ENTITY_POSITION(h, false);
                ENTITY.SET_ENTITY_COLLISION(h, true, true);
                ENTITY.RESET_ENTITY_ALPHA(h);
                ENTITY.SET_ENTITY_VISIBLE(h, true);
                if (_shownLogged.Add(h)) CoopScript.Log($"cutscene: {_label}: model {ENTITY.GET_ENTITY_MODEL(h):X8} plays in it but was hidden here: shown");
            }
        }

        void Fail(string why, long now)
        {
            string label = _label;
            Stop(null);
            _retry.Failed(label, now);
            CoopScript.Log($"cutscene: the host's {label} can't play here ({why}): black screen " +
                           (_retry.GaveUp(label) ? $"till it's over ({CutsceneRetry.MaxTries} tries)" : $"for now, trying again in {CutsceneRetry.WaitMs / 1000} s"));
        }

        public void Stop(string why)
        {
            if (why != null && _scene != 0) CoopScript.Log($"cutscene: {_label} stopped here ({why})");
            if (_scene != 0 && ANIMSCENE.DOES_ANIM_SCENE_EXIST(_scene)) { ANIMSCENE.ABORT_ANIM_SCENE(_scene, false); ANIMSCENE._DELETE_ANIM_SCENE(_scene); }
            _scene = 0; _started = false; _label = null; HostBound = false; _catchingUp = false;
            foreach (int h in Scripted)
                if (Peds.Exists(h) && ENTITY.IS_ENTITY_A_PED(h) && !ENTITY.IS_ENTITY_DEAD(h))
                    TASK.CLEAR_PED_TASKS(h, false, false);
            Scripted.Clear();
            _shownLogged.Clear();
            SuppressedMirrorIds.Clear();
            _playedLists.Clear();
            if (_hidMount != 0)
            {
                if (Peds.Exists(_hidMount))
                {
                    ENTITY.SET_ENTITY_COLLISION(_hidMount, true, true);
                    ENTITY.SET_ENTITY_VISIBLE(_hidMount, true);
                }
                _hidMount = 0;
            }
            if (_hidMe)
            {
                int me = PLAYER.PLAYER_PED_ID();
                ENTITY.SET_ENTITY_VISIBLE(me, true);
                ENTITY.SET_ENTITY_COLLISION(me, true, true);
                _hidMe = false;
            }
        }
    }
}
