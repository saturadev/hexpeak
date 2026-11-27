#if UNITY_EDITOR && SATURA_SPACE
using System.Collections;
using SaturaSpace;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Hexpeak
{
    /// While a Satura Space capture camera films the game, gives it the game's post-processing and the HUD.
    public class HexpeakCaptureBridge : MonoBehaviour
    {
        Camera vcam; bool had;
        void LateUpdate()
        {
            if (vcam != null) return;
            if (had) { had = false; if (HexpeakGame.I != null) HexpeakGame.I.SetUiCamera(null); }
            foreach (var c in Resources.FindObjectsOfTypeAll<Camera>())
            {
                if (c == null || !c.name.StartsWith("_SaturaVideoCamera_")) continue;
                vcam = c; had = true;
                var cd = c.GetUniversalAdditionalCameraData();
                cd.renderPostProcessing = true; cd.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing; cd.antialiasingQuality = AntialiasingQuality.High; cd.renderShadows = true;
                if (HexpeakGame.I != null) HexpeakGame.I.SetUiCamera(c);
                break;
            }
        }
    }

    /// Test and filming handles for Hexpeak (editor only, Satura Space).
    public static class Peak
    {
        static HexpeakGame G { get { return HexpeakGame.I; } }

        [SaturaHandle("Adds the capture bridge so placed video cameras get post-processing and the HUD")]
        public static string Bridge() { if (G.GetComponent<HexpeakCaptureBridge>() == null) G.gameObject.AddComponent<HexpeakCaptureBridge>(); return "bridge on"; }

        [SaturaHandle("Game state")]
        public static string State()
        {
            var g = G; if (g == null) return "no game";
            return "phase=" + g.phase + " building=" + g.Building + " hex=" + g.climberC + "," + g.climberR + " elev=" + g.Elev(g.ClimberIdx) + " stamina=" + g.stamina + " routeIdx=" + g.routeIdx + "/" + (g.map.route.Length - 1) +
                   " steps=" + g.steps + " busy=" + g.busy + " world=" + g.Top(g.ClimberIdx) + " screen=" + Screen.width + "x" + Screen.height + " portrait=" + g.IsPortrait;
        }

        [SaturaHandle("The checked route: stops with their route index, elevation and world position")]
        public static string Route()
        {
            var g = G; string s = "steps=" + (g.map.route.Length - 1) + " coef=" + g.map.coef + " wall=" + g.map.wall + " | ";
            foreach (var st in g.map.stops) { int i = g.map.route[st.i]; s += st.i + ":" + st.name + " " + g.Elev(i) + "m " + g.Top(i) + " | "; }
            return s;
        }

        [SaturaHandle("Skips the build animation and starts the climb")]
        public static void SkipIntro() { G.SkipIntro(); }
        [SaturaHandle("Restarts the climb from the start village")]
        public static string Restart() { G.autoPlay = false; G.SkipIntro(); return State(); }
        [SaturaHandle("Back to the flat heightmap image, waiting for RunBuild")]
        public static void PrepareBuild() { G.autoPlay = false; G.PrepareBuild(); }
        [SaturaHandle("Plays the build animation over the given seconds and waits for it")]
        public static IEnumerator RunBuild(float seconds) { G.RunBuild(seconds); while (G.Building) yield return null; yield return "built"; }
        [SaturaHandle("Waits game seconds")]
        public static IEnumerator Wait(float seconds) { yield return new WaitForSeconds(seconds); yield return "ok"; }

        [SaturaHandle("Moves the climber one hex: 0 N, 1 NE, 2 SE, 3 S, 4 SW, 5 NW. Waits for the step.")]
        public static IEnumerator Move(int dir) { string r = G.TryMove(dir); yield return null; while (G.busy) yield return null; yield return r + " | " + State(); }

        [SaturaHandle("The bot climbs n steps along the checked route with a pause between steps")]
        public static IEnumerator Bot(int steps, float pause)
        {
            string log = "";
            for (int k = 0; k < steps; k++)
            {
                if (G.phase != HexpeakGame.Phase.Play) break;
                log += G.BotStep() + "; "; yield return null;
                while (G.busy) yield return null;
                if (pause > 0f) yield return new WaitForSeconds(pause);
            }
            yield return log + State();
        }

        [SaturaHandle("Puts the climber on the route at an index with the stamina a straight climb from the last rest would leave")]
        public static string Goto(int routeIndex)
        {
            var g = G; if (g.phase != HexpeakGame.Phase.Play) g.SkipIntro();
            int stam = HexpeakGame.MaxStamina, cp = g.map.route[0];
            for (int k = 1; k <= routeIndex; k++)
            {
                stam -= g.StepCost(g.map.route[k - 1], g.map.route[k], out _);
                if (g.ShelterAt(g.map.route[k]) != null) { stam = HexpeakGame.MaxStamina; cp = g.map.route[k]; }
            }
            g.routeIdx = routeIndex; g.checkpoint = cp; g.steps = routeIndex; g.PlaceClimber(g.map.route[routeIndex], stam);
            return State();
        }

        [SaturaHandle("Shows or hides the HUD and the step rings")]
        public static void Hud(bool on) { G.SetHud(on, true); }
        [SaturaHandle("Shows or hides map labels; max is how many may show at once")]
        public static void Labels(bool on, int max) { G.labelsOn = on; G.maxLabels = max; }
        [SaturaHandle("Climber model scale")]
        public static void ClimberSize(float s) { G.climberScale = s; G.PlaceClimber(G.ClimberIdx, G.stamina); }
        [SaturaHandle("Game camera: distance, pitch, yaw, slow orbit in degrees per second")]
        public static void GameCam(float dist, float pitch, float yaw, float drift) { G.SetCine(false); G.SetGameCam(dist, pitch, yaw); G.camDrift = drift; }
        [SaturaHandle("Yaw from the climber toward the goal summit")]
        public static float GoalYaw() { Vector3 a = G.Top(G.ClimberIdx), b = G.Top(G.goalIdx); return Mathf.Atan2(b.x - a.x, b.z - a.z) * Mathf.Rad2Deg; }
        [SaturaHandle("Cinematic camera at a fixed pose")]
        public static void CineStill(Vector3 pos, Vector3 look, float fov) { G.cinePos = pos; G.cineLook = look; G.cineFov = fov; G.SetCine(true); }
        [SaturaHandle("Cinematic camera move from one pose to another over seconds; waits for it")]
        public static IEnumerator Cine(Vector3 p0, Vector3 l0, Vector3 p1, Vector3 l1, float seconds, float fov)
        {
            var it = G.CineMove(p0, l0, p1, l1, seconds, fov);
            while (it.MoveNext()) yield return null;
            yield return "done";
        }
        [SaturaHandle("Leaves the cinematic camera")]
        public static void CineOff() { G.SetCine(false); }
        [SaturaHandle("Shadow distance and distance-fog range")]
        public static void Atmosphere(float shadowDistance, float fogStart, float fogEnd) { G.SetAtmosphere(shadowDistance, fogStart, fogEnd); }
        [SaturaHandle("Sun pitch, yaw and intensity")]
        public static void Sun(float pitch, float yaw, float intensity) { G.SetSun(pitch, yaw, intensity); }
        [SaturaHandle("Ground height in world units at a world x,z")]
        public static float HeightAt(float x, float z) { return G.HeightAt(x, z); }
    }
}
#endif
