using System;
// Which story mission is running in this game, read from outside: each
// mission is its own game script, so a running thread of one of these names
// means that mission is on. Also checks once that global 35 holds the player's
// ped, as the public decompiled scripts for 1491.50 say, which tells us the
// globals in those scripts line up with the installed game.
using System.Collections.Generic;
using RDR2;
using RDR2.Native;

namespace RDR2Coop.Mod
{
    sealed class MissionProbe
    {
        internal static readonly string[] Names =
        {
            "winter1", "winter2", "winter4", "mudtown1", "mudtown2", "mudtown3", "mudtown3b", "mudtown4", "mudtown5",
            "mary1", "mary3", "saloon1", "utopia1", "utopia2", "sean1", "bounty1", "reverend1", "hunting1", "feud1",
            "grays1", "grays2", "grays3", "braithwaites1", "braithwaites2", "braithwaites3", "trelawny1",
            "mob1", "mob2", "mob3", "mob4", "mob5", "odriscolls1", "odriscolls3", "odriscolls4", "odriscolls5",
            "industry1", "industry3", "saint_denis1", "susan1", "guama1", "guama2", "guama3", "fussar1", "fussar2",
            "smuggler2", "gang1", "gang2", "gang3", "cornwall1", "train_robbery1", "train_robbery2", "train_robbery3",
            "train_robbery4", "native1", "native2", "native3", "native_son1", "native_son2", "native_son3",
            "finale1", "finale2", "finale3", "marston1", "marston2", "marston4", "marston5_1", "marston5_2", "marston5_3",
            "laramie1", "marston6", "marston7", "marston8", "beechers2_2", "abigail2_1", "sadie2", "sadie3", "sadie4",
            "sadie5", "dreamanim",
        };

        // Story and honour missions the game runs as rcm_* scripts, outside the story mission table (Global_1835011): a
        // story mission to us too (guests come along, transitions, companions); the guests' objectives and mission card
        // find them with RunningRcm. The join's own-mission ending (HostWorld) still goes by Names only. From Erekle2909's fork.
        internal static readonly string[] StoryRcmNames =
        {
            "rcm_abigail11", "rcm_abigail31",
            "rcm_beau_and_penelope10", "rcm_beau_and_penelope11", "rcm_beau_and_penelope12", "rcm_beau_and_penelope21",
            "rcm_beechers11", "rcm_beechers12",
            "rcm_braithwaites01",
            "rcm_calderon1", "rcm_calderon2", "rcm_calderon21", "rcm_calderon22",
            "rcm_doctors_opinion1",
            "rcm_down1", "rcm_down3",
            "rcm_dutch11", "rcm_dutch21", "rcm_dutch31",
            "rcm_edith_down21", "rcm_edith_down22",
            "rcm_gang02",
            "rcm_jack2",
            "rcm_mary01", "rcm_marybeth1",
            "rcm_mob01", "rcm_mob02",
            "rcm_monroe11",
            "rcm_mudtown3_1", "rcm_mudtown3_2", "rcm_mudtown3_3",
            "rcm_native1", "rcm_native2",
            "rcm_pearson1",
            "rcm_rains_fall1",
            "rcm_sadie11",
            "rcm_strauss11", "rcm_strauss21", "rcm_strauss31", "rcm_strauss33",
        };
        static uint[] _rcmHashes;
        static string _rcm;
        static long _rcmMs = long.MinValue / 2;

        /// <summary>The story rcm_* mission running in this game (null: none), looked for at most once a second.</summary>
        internal static string RunningRcm(long now)
        {
            if (now - _rcmMs < 1000) return _rcm;
            _rcmMs = now;
            if (_rcmHashes == null) { _rcmHashes = new uint[StoryRcmNames.Length]; for (int i = 0; i < StoryRcmNames.Length; i++) _rcmHashes[i] = MISC.GET_HASH_KEY(StoryRcmNames[i]); }
            string running = null;
            for (int i = 0; i < _rcmHashes.Length && running == null; i++)
                if (SCRIPTS.GET_NUMBER_OF_THREADS_RUNNING_THE_SCRIPT_WITH_THIS_HASH(_rcmHashes[i]) > 0) running = StoryRcmNames[i];
            if (running != _rcm) CoopScript.Log(running != null ? $"story rcm mission running: {running}" : $"story rcm mission ended: {_rcm}");
            _rcm = running;
            return running;
        }

        readonly List<(string name, uint hash)> _missions = new List<(string, uint)>();
        long _lastCheckMs = -1000;
        bool _checkedGlobal;

        public string Running { get; private set; }   // null when no story mission runs
        /// <summary>While no mission runs: the mission whose intro script ("mudtown3_intro") runs: it plays the mission's
        /// opening cutscene (MUD3_INT) before the mission script starts (from Erekle2909's fork). Null otherwise.</summary>
        public string Intro { get; private set; }
        readonly List<(string name, uint hash)> _intros = new List<(string, uint)>();

        /// <summary>The script that plays a story mission's opening cutscene (guama3's is spelled guarma3_intro).</summary>
        internal static string IntroScript(string mission) => mission == "guama3" ? "guarma3_intro" : mission + "_intro";

        // Global indices from the 1491.50 scripts (Global_N.f_k = N + k;
        // Global_N[i /*size*/].f_k = N + 1 + size * i + k). Only used once the
        // self-check says they fit this game.
        const int StoryMissionTable = 1835011, StoryMissionSize = 74;   // [79]: .f_3 script name
        const int StageInfo = 1572864;          // .f_8 mission record, .f_9 checkpoint, .f_10 next stage
        const int SceneHandle = 43800, SceneLabelGlobal = 43802;   // the anim scene story cutscenes play in

        public static bool GlobalsOk { get; private set; }
        public static bool InMissionScene { get; private set; }   // a story cutscene (anim scene) is playing
        public static int Scene { get; private set; }             // ... its anim scene
        public static string SceneLabel { get; private set; }     // ... and label (cutscene@<label>)
        // Testing ([Testing] CutsceneAsStory, Mod/CutsceneTest.cs): a scene the test plays counts as a story cutscene of TestMission.
        internal static int TestScene;
        internal static string TestLabel, TestMission;
        public static bool StoryMission => _storyMission;
        static bool _storyMission;
        /// <summary>The stage engine's checkpoint (-2 before the first read): mission transitions (MissionParty).</summary>
        public static int Checkpoint => _checkpointNow;
        static int _checkpointNow = -2;
        int _lastCheckpoint = -2;
        string _lastScene;
        const int PromptTable = 1945188, PromptSize = 18;   // [n]: .f_3 prompt, .f_4 control, .f_6 point, .f_9 radius, .f_11 ped
        long _lastPromptScan;
        string _lastPrompts = "";

        public MissionProbe()
        {
            foreach (var n in Names) _missions.Add((n, MISC.GET_HASH_KEY(n)));
            foreach (var n in StoryRcmNames) _missions.Add((n, MISC.GET_HASH_KEY(n)));
            foreach (var n in Names) _intros.Add((n, MISC.GET_HASH_KEY(IntroScript(n))));
        }

        // Returns true when the running mission changed.
        public bool Tick(long now)
        {
            if (!_checkedGlobal)
            {
                _checkedGlobal = true;
                int g = GInt(35), me = PLAYER.PLAYER_PED_ID();
                string mud = GlobalText(StoryMissionTable + 1 + StoryMissionSize * 4 + 3, 32);
                GlobalsOk = g == me && mud == "mudtown1";
                CoopScript.Log($"script globals: global 35 = {g}, player ped = {me}, mission table [4] = '{mud}' -> " +
                               (GlobalsOk ? "decompiled 1491.50 globals match this game" : "globals DON'T match (different build?): global reads off"));
#if !NET48
                unsafe
                {
                    // Logged once: does this game leave leftovers in the upper half of a yes/no answer (read from the lower
                    // half since 1 Nov; before, every check said yes in those games)? IS_PED_SWIMMING is false here.
                    ulong* r = RDR2DN.NativeFunc.Invoke(0x9DE327631295B4C2, (ulong)me);
                    if (r != null) CoopScript.Log($"native answers: IS_PED_SWIMMING raw {*r:X16}: upper half " + ((*r >> 32) != 0 ? "NOT clear (leftovers: yes/no answers are read from the lower half)" : "clear"));
                }
#endif
            }
            if (GlobalsOk) ReadStage();
            if (GlobalsOk && _storyMission && now - _lastPromptScan > 2000) { _lastPromptScan = now; ReadPrompts(); }
            if (now - _lastCheckMs < 1000) return false;
            _lastCheckMs = now;

            string running = null;
            foreach (var m in _missions)
                if (SCRIPTS.GET_NUMBER_OF_THREADS_RUNNING_THE_SCRIPT_WITH_THIS_HASH(m.hash) > 0) { running = m.name; break; }
            _storyMission = running != null;
            string intro = null;
            if (running == null)
                foreach (var m in _intros)
                    if (SCRIPTS.GET_NUMBER_OF_THREADS_RUNNING_THE_SCRIPT_WITH_THIS_HASH(m.hash) > 0) { intro = m.name; break; }
            if (intro != Intro && intro != null) CoopScript.Log($"story mission intro running: {IntroScript(intro)}");
            Intro = intro;
            if (running == Running) return false;
            CoopScript.Log(running != null ? $"story mission running: {running}" : $"story mission ended: {Running}");
            Running = running;
            return true;
        }

        // Story cutscenes are anim scenes (not the game's "cutscene" system, so
        // ScriptHookRDR2DotNet's cutscene check misses them); the stage engine keeps its checkpoint in
        // globals. Read-only.
        void ReadStage()
        {
            int scene = TestScene != 0 ? TestScene : GInt(SceneHandle);
            InMissionScene = scene != 0 && ANIMSCENE.DOES_ANIM_SCENE_EXIST(scene) && ANIMSCENE.IS_ANIM_SCENE_RUNNING(scene, false);
            Scene = scene;
            string label = !InMissionScene ? null : TestScene != 0 ? TestLabel : GlobalText(SceneLabelGlobal, 24);
            SceneLabel = label;
            if (label != _lastScene)
            {
                CoopScript.Log(label != null ? $"story cutscene playing: {label}" : $"story cutscene over: {_lastScene}");
                CoopScript.StartTrace();   // missions start and end around cutscenes: trace those moments too
                _lastScene = label;
            }
            int checkpoint = GInt(StageInfo + 9);
            _checkpointNow = checkpoint;
            if (checkpoint != _lastCheckpoint && checkpoint >= -1 && checkpoint < 64)
            {
                CoopScript.Log($"mission stage: record {GInt(StageInfo + 8)}, checkpoint {checkpoint}, next {GInt(StageInfo + 10)}");
                _lastCheckpoint = checkpoint;
            }
        }

        // The mission's interaction prompts (talk, loot, choices...) as the shared prompt table holds them, logged;
        // team votes (TeamVotes.cs) read the same table every tick through ReadPromptSlots.
        void ReadPrompts()
        {
            int count = Math.Min(GInt(PromptTable), 64);
            var parts = new List<string>();
            var key = new System.Text.StringBuilder();
            for (int n = 0; n < count; n++)
            {
                int b = PromptTable + 1 + PromptSize * n;
                int prompt = GInt(b + 3);
                if (prompt == 0 || !HUD._UI_PROMPT_IS_VALID(prompt)) continue;
                var at = GVec(b + 6);
                parts.Add($"#{n} prompt {prompt} active {HUD._UI_PROMPT_IS_ACTIVE(prompt)} control {(uint)GInt(b + 4):X8} " +
                          $"at {at} r {GFloat(b + 9):0.0} ped {GInt(b + 11)}");
                key.Append(n).Append(':').Append(prompt).Append(':').Append(GInt(b + 4)).Append(' ');
            }
            // Logged when the set of prompts changes, not each time one turns active or inactive: that flickered a line
            // every second or two through whole missions (a sixth of the 3 Dec logs, pushing the session's start out
            // of the 1 MB that goes up).
            string line = string.Join("; ", parts), k = key.ToString();
            if (k == _lastPrompts) return;
            _lastPrompts = k;
            CoopScript.Log($"mission prompts ({parts.Count} of {count} slots): {line}");
        }

        /// <summary>One valid prompt in the shared prompt library's table (team votes, src/Mod/TeamVotes.cs).</summary>
        internal struct PromptSlot { public int Slot, Prompt, Owner; public uint Control; public bool Active; }

        // The table's slot n holds .f_3 the prompt, .f_4 its control and .f_16 the script thread that made it (the
        // library's register function in the 1491.50 scripts). Every mission registers its prompts here, choices too.
        internal static void ReadPromptSlots(List<PromptSlot> into)
        {
            into.Clear();
            if (!GlobalsOk) return;
            int count = Math.Min(GInt(PromptTable), 64);
            for (int n = 0; n < count; n++)
            {
                int b = PromptTable + 1 + PromptSize * n, prompt = GInt(b + 3);
                if (prompt == 0 || !HUD._UI_PROMPT_IS_VALID(prompt)) continue;
                into.Add(new PromptSlot { Slot = n, Prompt = prompt, Control = (uint)GInt(b + 4), Owner = GInt(b + 16), Active = HUD._UI_PROMPT_IS_ACTIVE(prompt) });
            }
        }

        /// <summary>The prompt in table slot n now (0: none): a vote's option is gone when this changes.</summary>
        internal static int PromptIn(int n) => GlobalsOk && n >= 0 ? GInt(PromptTable + 1 + PromptSize * n + 3) : 0;

        /// <summary>The story mission's name label (the text label its title card shows, e.g. for saloon1) from the story
        /// mission table: the entry whose .f_3 is the script's name, its .f_8 (func_110 in the 1491.50 mission scripts, which
        /// pass it to SET_MISSION_NAME and _UI_FEED_POST_MISSION_NAME). Null when the globals don't fit or it isn't there.</summary>
        internal static string MissionLabel(string script)
        {
            if (!GlobalsOk || string.IsNullOrEmpty(script)) return null;
            int count = Math.Max(0, Math.Min(GInt(StoryMissionTable), 128));
            for (int i = 0; i < count; i++)
            {
                int b = StoryMissionTable + 1 + StoryMissionSize * i;
                if (!string.Equals(GlobalText(b + 3, 32), script, StringComparison.OrdinalIgnoreCase)) continue;
                string label = GlobalText(b + 8, 16);
                return RDR2Coop.Net.MissionCard.LabelOk(label) ? label : null;
            }
            return null;
        }

        // Globals read through their raw address: ScriptHookRDR2DotNet builds made after
        // its 2.2.0 release (still calling themselves 2.2.0) dropped Global.GetInt/GetFloat/GetVector3.
        internal static unsafe int GInt(int global) { var p = (int*)Game.GetGlobalPtr(global).MemoryAddress; return p == null ? 0 : *p; }
        internal static unsafe float GFloat(int global) { var p = (float*)Game.GetGlobalPtr(global).MemoryAddress; return p == null ? 0f : *p; }
        static unsafe RDR2.Math.Vector3 GVec(int global)
        {
            var p = (float*)Game.GetGlobalPtr(global).MemoryAddress;   // x, y, z each in its own 8-byte slot
            return p == null ? default(RDR2.Math.Vector3) : new RDR2.Math.Vector3(p[0], p[2], p[4]);
        }

        // Text stored inline in globals (8-byte slots), as the scripts keep labels.
        internal static unsafe string GlobalText(int global, int maxBytes)
        {
            byte* p = (byte*)Game.GetGlobalPtr(global).MemoryAddress;
            if (p == null) return null;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < maxBytes && p[i] != 0; i++) sb.Append((char)p[i]);
            return sb.ToString();
        }
    }
}
