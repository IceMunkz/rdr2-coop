// The game is between scenes: a story cutscene, a mission scene, a screen fade or a loading screen. Nothing of ours
// may set the time scale then (a partner's pause, shared slow motion): a host's game hung and closed on the fade from
// hunting1's last cutscene to the ride back to camp while both were active (a tester's logs, 4 Dec, Erekle2909's
// fork 0.9.0-beta.25). Set once a tick, before SlowMo.
using RDR2.Native;

namespace RDR2Coop.Mod
{
    static class SceneQuiet
    {
        /// <summary>True while a story scene, fade or loading screen is on (see the file's comment).</summary>
        public static bool Now { get; private set; }
        static bool _logged;

        public static void Update()
        {
            bool now = MissionProbe.InMissionScene || Cutscenes.Active
                || DLC.GET_IS_LOADING_SCREEN_ACTIVE()
                || CAM.IS_SCREEN_FADED_OUT() || CAM.IS_SCREEN_FADING_OUT() || CAM.IS_SCREEN_FADING_IN();
            if (now && !Now && !_logged) { _logged = true; CoopScript.Log("time scale: left alone during story scenes, fades and loading (pause and slow motion wait)"); }
            Now = now;
        }
    }
}
