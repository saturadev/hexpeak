using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Hexpeak
{
    /// Hexpeak: climb the Matterhorn on a hex model of the real Zermatt valley (elevation tiles + OpenStreetMap).
    public partial class HexpeakGame : MonoBehaviour
    {
        public static HexpeakGame I;
        public enum Phase { Intro, Play, Won }
        public const float Vex = 1.4f;          // vertical exaggeration (1 unit = 100 m on the ground)
        public const int MaxStamina = 100;

        bool lowEnd = false;
        public bool autoIntro = true;
        public float introHold = 1.0f, introRise = 5.5f;

        public PeakMap map;
        public Phase phase = Phase.Intro;
        public int cols, rows, n;
        public int climberC, climberR, stamina = MaxStamina, checkpoint, routeIdx, goalIdx, startIdx, steps;
        public bool busy;

        public class Shelter { public string name; public int idx, ele; public bool hut; public Transform flag; }
        public readonly List<Shelter> shelters = new List<Shelter>();
        int[] elev, kind, rv, shelterAt, slope;
        float[] height; float maxH;
        Color[] topCol, sideCol, greyCol;
        Texture2D tex; Color32[] pix; bool texDirty = true;
        Transform[] rowTf; float[] rowT;
        Material landMat, iceMat, planeMat, imageMat;
        GameObject imageQuad, plane;
        Transform climber, climberRing, summitFlag;
        Light sun; Camera cam;
        bool building; float buildT, buildDur = 5f;
        readonly List<Transform> ringPool = new List<Transform>(); readonly List<Material> ringMats = new List<Material>();
        UniversalRenderPipelineAsset urp; float oldShadowDist, oldDepthBias, oldNormalBias; int oldCascades;

        // camera
        public bool cine; public Vector3 cinePos, cineLook; public float cineFov = 45f;
        public float camDist = 24f, camPitch = 30f, camYaw, camDrift, gameFov = 45f;
        float pitchNow = 40f; Vector3 camFocus; float overviewBlend = 1f, overviewTarget = 1f;

        public int Idx(int c, int r) { return r * cols + c; }
        public bool In(int c, int r) { return c >= 0 && c < cols && r >= 0 && r < rows; }
        public int Elev(int i) { return elev[i]; }
        public int Kind(int i) { return kind[i]; }
        public Vector3 Top(int i) { Vector2 p = PeakGrid.Center(i % cols, i / cols); return new Vector3(p.x, height[i], p.y); }
        public Vector3 Top(int c, int r) { return Top(Idx(c, r)); }
        public int ClimberIdx { get { return Idx(climberC, climberR); } }
        public Camera GameCamera { get { return cam; } }
        public float HeightAt(float x, float z) { PeakGrid.WorldToHex(x, z, out int c, out int r); return In(c, r) ? height[Idx(c, r)] : 0f; }
        public float H(int e) { return 0.8f + (e - map.elevMin) / map.mPerUnit * Vex; }

        void Awake()
        {
            I = this;
            var ta = Resources.Load<TextAsset>("Hexpeak/map");
            if (ta == null) { Debug.LogError("Hexpeak: map data missing (Resources/Hexpeak/map.json)"); enabled = false; return; }
            map = JsonUtility.FromJson<PeakMap>(ta.text);
            cols = map.cols; rows = map.rows; n = cols * rows; elev = map.e; kind = map.k; rv = map.rv;
#if UNITY_WEBGL && !UNITY_EDITOR
            // in a browser: full quality on a desktop, the lighter settings on a phone
            lowEnd = Application.isMobilePlatform;
            if (!lowEnd) { var q = QualitySettings.names; for (int k = 0; k < q.Length; k++) if (q[k] == "PC") QualitySettings.SetQualityLevel(k, true); }
#endif
            SetupData(); SetupRendering(); BuildMap(); BuildPlaces(); BuildClimber(); BuildHud();
            PrepareBuild();
            if (autoIntro) StartCoroutine(IntroRoutine()); else SkipIntro();
        }

        void OnDestroy()
        {
            if (urp != null) { urp.shadowDistance = oldShadowDist; urp.shadowCascadeCount = oldCascades; urp.shadowDepthBias = oldDepthBias; urp.shadowNormalBias = oldNormalBias; }
            if (I == this) I = null;
        }

        void SetupData()
        {
            height = new float[n]; topCol = new Color[n]; sideCol = new Color[n]; greyCol = new Color[n]; shelterAt = new int[n]; slope = new int[n];
            for (int i = 0; i < n; i++)
            {
                int c = i % cols, r = i / cols; shelterAt[i] = -1; height[i] = H(elev[i]); maxH = Mathf.Max(maxH, height[i]);
                int drop = 0;
                for (int d = 0; d < 6; d++) { PeakGrid.Neighbor(c, r, d, out int nc, out int nr); if (In(nc, nr)) drop = Mathf.Max(drop, Mathf.Abs(elev[i] - elev[Idx(nc, nr)])); }
                slope[i] = drop;
            }
            foreach (var p in map.places)
            {   // villages stand in clearings: no forest on their hexes
                float rad = PlaceRadius(p) + 1.2f; Vector2 cp = PeakGrid.Center(p.c, p.r); int span = Mathf.CeilToInt(rad / 1.5f) + 1;
                for (int rr = p.r - span; rr <= p.r + span; rr++)
                    for (int cc = p.c - span; cc <= p.c + span; cc++)
                        if (In(cc, rr) && (PeakGrid.Center(cc, rr) - cp).magnitude <= rad) kind[Idx(cc, rr)] &= ~2;
            }
            for (int i = 0; i < n; i++)
            {
                topCol[i] = PeakGrid.Top(elev[i], kind[i], slope[i], i); sideCol[i] = PeakGrid.Side(topCol[i], elev[i], kind[i]);
                float g = 0.06f + 0.94f * Mathf.Pow(Mathf.InverseLerp(map.elevMin, map.elevMax, elev[i]), 0.85f); greyCol[i] = new Color(g, g, g, 1f);
            }
            foreach (var p in map.places) AddShelter(p.name, Idx(p.c, p.r), p.ele, false);
            foreach (var h in map.huts) AddShelter(h.name, Idx(h.c, h.r), h.ele, true);
            startIdx = map.route != null && map.route.Length > 0 ? map.route[0] : shelters[0].idx;
            goalIdx = map.route != null && map.route.Length > 0 ? map.route[map.route.Length - 1] : 0;
            tex = new Texture2D(cols, rows * 4, TextureFormat.RGBA32, false, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "PeakColors" };
            pix = new Color32[n * 4];
        }

        int PlaceCount(PeakPlace p) { return p.pop > 0 ? Mathf.Clamp(Mathf.RoundToInt(3f + Mathf.Sqrt(p.pop) / 2.1f), 4, 42) : p.kind == "town" ? 30 : p.kind == "village" ? 12 : 4; }
        float PlaceRadius(PeakPlace p) { return 0.5f + 0.6f * Mathf.Sqrt(PlaceCount(p)); }

        void AddShelter(string name, int idx, int ele, bool hut)
        {
            if (shelterAt[idx] >= 0) { if (hut) { shelters[shelterAt[idx]].hut = true; shelters[shelterAt[idx]].name = name; shelters[shelterAt[idx]].ele = ele; } return; }
            shelterAt[idx] = shelters.Count; shelters.Add(new Shelter { name = name, idx = idx, ele = ele, hut = hut });
        }
        public Shelter ShelterAt(int idx) { return shelterAt[idx] >= 0 ? shelters[shelterAt[idx]] : null; }

        // ------------------------------------------------------------------ rendering setup
        void SetupRendering()
        {
            urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp != null)
            {
                oldShadowDist = urp.shadowDistance; oldCascades = urp.shadowCascadeCount; oldDepthBias = urp.shadowDepthBias; oldNormalBias = urp.shadowNormalBias;
                urp.shadowDistance = lowEnd ? 260f : 420f; urp.shadowCascadeCount = lowEnd ? 2 : 4; urp.shadowDepthBias = 1.6f; urp.shadowNormalBias = 2.2f;
            }
            QualitySettings.shadowDistance = lowEnd ? 260f : 420f;
            var camGo = new GameObject("Game Camera"); camGo.tag = "MainCamera";
            cam = camGo.AddComponent<Camera>(); cam.fieldOfView = gameFov; cam.nearClipPlane = 0.4f; cam.farClipPlane = 5000f; cam.clearFlags = CameraClearFlags.Skybox;
            camGo.AddComponent<AudioListener>();
            var look = new GameObject("Look"); look.transform.SetParent(camGo.transform, false); look.transform.localPosition = new Vector3(0f, 0f, 100f);
            var cd = cam.GetUniversalAdditionalCameraData(); cd.renderPostProcessing = true; cd.antialiasing = lowEnd ? AntialiasingMode.FastApproximateAntialiasing : AntialiasingMode.SubpixelMorphologicalAntiAliasing; cd.antialiasingQuality = AntialiasingQuality.High;

            var sunGo = new GameObject("Sun"); sun = sunGo.AddComponent<Light>(); sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.94f, 0.84f); sun.intensity = 1.7f; sun.shadows = LightShadows.Soft; sun.shadowStrength = 0.78f;
            sunGo.transform.rotation = Quaternion.Euler(34f, 292f, 0f);     // morning sun from the east-south-east
            var sky = Shader.Find("Skybox/Procedural");
            if (sky != null)
            {
                var sm = new Material(sky); sm.SetFloat("_SunSize", 0.03f); sm.SetFloat("_AtmosphereThickness", 0.8f); sm.SetFloat("_Exposure", 1.2f);
                sm.SetColor("_SkyTint", new Color(0.50f, 0.60f, 0.74f)); sm.SetColor("_GroundColor", new Color(0.62f, 0.72f, 0.84f)); RenderSettings.skybox = sm;
            }
            RenderSettings.sun = sun; RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.58f, 0.68f, 0.88f); RenderSettings.ambientEquatorColor = new Color(0.48f, 0.52f, 0.58f); RenderSettings.ambientGroundColor = new Color(0.28f, 0.27f, 0.26f);
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogColor = new Color(0.70f, 0.80f, 0.92f); RenderSettings.fogStartDistance = 260f; RenderSettings.fogEndDistance = 1500f;

            var volGo = new GameObject("Post Volume"); var vol = volGo.AddComponent<Volume>(); vol.isGlobal = true; vol.priority = 10;
            var prof = ScriptableObject.CreateInstance<VolumeProfile>(); vol.profile = prof;
            prof.Add<Tonemapping>(true).mode.Override(TonemappingMode.Neutral);
            var ca = prof.Add<ColorAdjustments>(true); ca.postExposure.Override(0.10f); ca.contrast.Override(12f); ca.saturation.Override(12f);
            var bl = prof.Add<Bloom>(true); bl.intensity.Override(0.25f); bl.threshold.Override(1.05f); bl.scatter.Override(0.6f);
            var vg = prof.Add<Vignette>(true); vg.intensity.Override(0.22f); vg.smoothness.Override(0.5f);

            var lit = Shader.Find("Universal Render Pipeline/Lit"); var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            landMat = new Material(lit) { name = "PeakLand" }; landMat.SetTexture("_BaseMap", tex); landMat.SetColor("_BaseColor", Color.white); landMat.SetFloat("_Smoothness", 0.08f);
            iceMat = new Material(lit) { name = "PeakIce" }; iceMat.SetTexture("_BaseMap", tex); iceMat.SetColor("_BaseColor", Color.white); iceMat.SetFloat("_Smoothness", 0.42f);
            planeMat = new Material(lit) { name = "Ground" }; planeMat.SetFloat("_Smoothness", 0.2f);
            imageMat = new Material(unlit) { name = "HeightmapImage" };
            var hm = Resources.Load<Texture2D>("Hexpeak/heightmap"); if (hm != null) imageMat.SetTexture("_BaseMap", hm);
        }

        Material Lit(Color c, float smooth = 0.15f)
        {
            var m = new Material(landMat.shader); m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", smooth); return m;
        }
        Material Unlit(Color c)
        {
            var m = new Material(imageMat.shader); m.SetColor("_BaseColor", c); return m;
        }

        public static Mesh Builtin(string name) { return Resources.GetBuiltinResource<Mesh>(name); }

        public GameObject Prim(string name, Mesh mesh, Material mat, Transform parent, Vector3 lpos, Vector3 scale, float yaw = 0f, bool shadows = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = lpos; go.transform.localScale = scale; go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
            mr.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return go;
        }


        class MeshBuf
        {
            public List<Vector3> v = new List<Vector3>(); public List<Vector3> nm = new List<Vector3>(); public List<Vector2> uv = new List<Vector2>();
            public List<int>[] tris = { new List<int>(), new List<int>() };
            public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Vector2 u, int sub)
            {
                Vector3 nn = Vector3.Cross(b - a, c - a).normalized;
                if (Vector3.Dot(nn, outward) < 0f) { var t = b; b = c; c = t; nn = -nn; }
                int i = v.Count; v.Add(a); v.Add(b); v.Add(c); nm.Add(nn); nm.Add(nn); nm.Add(nn); uv.Add(u); uv.Add(u); uv.Add(u);
                tris[sub].Add(i); tris[sub].Add(i + 1); tris[sub].Add(i + 2);
            }
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, Vector2 u, int sub)
            {
                Vector3 nn = Vector3.Cross(b - a, c - a).normalized;
                bool flip = Vector3.Dot(nn, outward) < 0f; if (flip) nn = -nn;
                int i = v.Count; v.Add(a); v.Add(b); v.Add(c); v.Add(d);
                for (int k = 0; k < 4; k++) { nm.Add(nn); uv.Add(u); }
                var t = tris[sub];
                if (!flip) { t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3); }
                else { t.Add(i); t.Add(i + 2); t.Add(i + 1); t.Add(i); t.Add(i + 3); t.Add(i + 2); }
            }
            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(v); m.SetNormals(nm); m.SetUVs(0, uv);
                m.subMeshCount = 2; m.SetTriangles(tris[0], 0); m.SetTriangles(tris[1], 1);
                m.RecalculateBounds();
                return m;
            }
        }


        const float TopR = 0.93f, Bevel = 0.07f;

        void BuildMap()
        {
            var root = new GameObject("Map").transform;
            rowTf = new Transform[rows]; rowT = new float[rows];
            var corner = new Vector3[6];
            for (int i = 0; i < 6; i++) { float a = 60f * i * Mathf.Deg2Rad; corner[i] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); }
            float tw = cols, th = rows * 4;
            for (int r = 0; r < rows; r++)
            {
                var mb = new MeshBuf();
                for (int c = 0; c < cols; c++)
                {
                    int i = Idx(c, r); float h = height[i], hb = h - Bevel; int sub = (kind[i] & 1) != 0 || elev[i] >= 3800 ? 1 : 0;
                    Vector2 cp = PeakGrid.Center(c, r); Vector3 o = new Vector3(cp.x, 0f, cp.y);
                    Vector2 u = new Vector2((c + 0.5f) / tw, (r + 0.5f) / th), us = new Vector2((c + 0.5f) / tw, (r + rows + 0.5f) / th);
                    Vector3 up = Vector3.up * h, upb = Vector3.up * hb;
                    for (int k = 1; k < 5; k++) mb.Tri(o + corner[0] * TopR + up, o + corner[k] * TopR + up, o + corner[k + 1] * TopR + up, Vector3.up, u, sub);
                    for (int k = 0; k < 6; k++)
                    {
                        Vector3 a = corner[k], b = corner[(k + 1) % 6]; Vector3 mid = (a + b).normalized;
                        mb.Quad(o + a * TopR + up, o + b * TopR + up, o + b + upb, o + a + upb, mid + Vector3.up, u, sub);
                        mb.Quad(o + a + upb, o + b + upb, o + b, o + a, mid, us, sub);   // sides go to the ground so rows can rise one by one
                    }
                    if ((kind[i] & 2) != 0)
                    {   // forest: two small firs
                        Vector2 ut = new Vector2((c + 0.5f) / tw, (r + rows * 3 + 0.5f) / th);
                        for (int t = 0; t < 3; t++)
                        {
                            float ang = PeakGrid.Hash(i * 7 + t) * 2.0f + t * 2.094f, rad = 0.30f + 0.26f * PeakGrid.Hash(i * 13 + t), sz = 0.50f + 0.28f * PeakGrid.Hash(i * 17 + t);
                            Vector3 b0 = o + new Vector3(Mathf.Cos(ang) * rad, h, Mathf.Sin(ang) * rad); Vector3 apex = b0 + Vector3.up * 0.95f * sz;
                            for (int k = 0; k < 5; k++)
                            {
                                float a0 = k * 1.2566f, a1 = (k + 1) * 1.2566f;
                                Vector3 p0 = b0 + new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * 0.27f * sz, p1 = b0 + new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * 0.27f * sz;
                                mb.Tri(p0, p1, apex, (p0 + p1) * 0.5f - b0 + Vector3.up * 0.2f, ut, 0);
                            }
                        }
                    }
                    if (rv[i] != 0 && (kind[i] & 5) == 0)
                    {
                        Vector2 ru = new Vector2((c + 0.5f) / tw, (r + rows * 2 + 0.5f) / th);
                        float y = h + 0.02f; const float hw = 0.13f; const float inner = TopR * 0.866f, outer = 0.866f;
                        for (int k = 1; k < 5; k++) mb.Tri(o + corner[0] * 0.16f + Vector3.up * y, o + corner[k] * 0.16f + Vector3.up * y, o + corner[k + 1] * 0.16f + Vector3.up * y, Vector3.up, ru, 0);
                        for (int d = 0; d < 6; d++)
                        {
                            if ((rv[i] & (1 << d)) == 0) continue;
                            Vector2 d2 = PeakGrid.Dir(d); Vector3 dir = new Vector3(d2.x, 0f, d2.y), perp = new Vector3(-d2.y, 0f, d2.x) * hw;
                            Vector3 yv = Vector3.up * y, yb = Vector3.up * (hb + 0.02f);
                            mb.Quad(o - perp + yv, o + perp + yv, o + dir * inner + perp + yv, o + dir * inner - perp + yv, Vector3.up, ru, 0);
                            mb.Quad(o + dir * inner - perp + yv, o + dir * inner + perp + yv, o + dir * outer + perp + yb, o + dir * outer - perp + yb, Vector3.up + dir, ru, 0);
                            PeakGrid.Neighbor(c, r, d, out int nc, out int nr);
                            if (In(nc, nr))
                            {
                                float hn = height[Idx(nc, nr)] - Bevel + 0.02f;
                                if (hn < hb) { Vector3 e0 = o + dir * (outer + 0.015f); mb.Quad(e0 - perp + yb, e0 + perp + yb, e0 + perp + Vector3.up * hn, e0 - perp + Vector3.up * hn, dir, ru, 0); }
                            }
                        }
                    }
                }
                var go = new GameObject("Row " + r); go.transform.SetParent(root, false);
                var mesh = mb.ToMesh("Row " + r); mesh.bounds = new Bounds(new Vector3(map.worldW * 0.5f, maxH * 0.5f, PeakGrid.Sq3 * (r + 0.75f)), new Vector3(map.worldW + 4f, maxH + 2f, 5f));
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = new[] { landMat, iceMat };
                rowTf[r] = go.transform; rowT[r] = 1f;
            }
            var quad = Builtin("Quad.fbx");
            plane = Prim("Ground", quad, planeMat, null, new Vector3(map.worldW * 0.5f, 0.02f, map.worldH * 0.5f), new Vector3(9000f, 9000f, 1f), 0f, false);
            plane.transform.rotation = Quaternion.Euler(90f, 0f, 0f); planeMat.SetColor("_BaseColor", PeakGrid.Ground);
            imageQuad = Prim("Heightmap Image", quad, imageMat, null, new Vector3(map.worldW * 0.5f, 0.3f, map.worldH * 0.5f), new Vector3(map.worldW, map.worldH, 1f), 0f, false);
            imageQuad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var ringMesh = RingMesh(0.70f, 0.90f);
            for (int k = 0; k < 7; k++)
            {
                var m = Unlit(Color.white); ringMats.Add(m);
                var g = Prim("Ring " + k, ringMesh, m, root, Vector3.zero, Vector3.one, 0f, false); g.SetActive(false); ringPool.Add(g.transform);
            }
        }

        Mesh RingMesh(float r0, float r1)
        {
            var mb = new MeshBuf();
            for (int k = 0; k < 6; k++)
            {
                float a = 60f * k * Mathf.Deg2Rad, b = 60f * (k + 1) * Mathf.Deg2Rad;
                Vector3 pa = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)), pb = new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b));
                mb.Quad(pa * r0, pb * r0, pb * r1, pa * r1, Vector3.up, Vector2.zero, 0);
            }
            return mb.ToMesh("HexRing");
        }

        Mesh roofMesh;
        Mesh RoofMesh()
        {
            if (roofMesh != null) return roofMesh;
            var mb = new MeshBuf();
            Vector3 a = new Vector3(-0.5f, 0f, -0.5f), b = new Vector3(0.5f, 0f, -0.5f), t0 = new Vector3(0f, 1f, -0.5f);
            Vector3 c = new Vector3(-0.5f, 0f, 0.5f), d = new Vector3(0.5f, 0f, 0.5f), t1 = new Vector3(0f, 1f, 0.5f);
            mb.Tri(a, b, t0, Vector3.back, Vector2.zero, 0); mb.Tri(c, d, t1, Vector3.forward, Vector2.zero, 0);
            mb.Quad(a, t0, t1, c, new Vector3(-1f, 1f, 0f), Vector2.zero, 0); mb.Quad(b, t0, t1, d, new Vector3(1f, 1f, 0f), Vector2.zero, 0);
            roofMesh = mb.ToMesh("Roof"); return roofMesh;
        }


        // ------------------------------------------------------------------ villages and huts at their real spots
        Material wallMat, woodMat, roofMat, stoneMat, flagMat, poleMat, whiteMat;
        void BuildPlaces()
        {
            wallMat = Lit(new Color(0.95f, 0.93f, 0.88f)); woodMat = Lit(new Color(0.46f, 0.30f, 0.18f)); roofMat = Lit(new Color(0.30f, 0.25f, 0.23f));
            stoneMat = Lit(new Color(0.60f, 0.58f, 0.56f)); flagMat = Lit(new Color(0.90f, 0.12f, 0.12f)); poleMat = Lit(new Color(0.22f, 0.20f, 0.18f)); whiteMat = Lit(Color.white);
            int seed = 11;
            foreach (var p in map.places)
            {
                int count = PlaceCount(p);
                float radius = PlaceRadius(p); Vector2 cp = PeakGrid.Center(p.c, p.r); float h0 = height[Idx(p.c, p.r)];
                var root = new GameObject("Place " + p.name).transform; root.SetParent(rowTf[p.r], false);
                for (int k = 0; k < count; k++)
                {
                    seed++;
                    float rr = radius * Mathf.Sqrt((k + 0.3f) / count), th = k * 2.39996f + PeakGrid.Hash(seed) * 0.6f;
                    float x = cp.x + Mathf.Cos(th) * rr, z = cp.y + Mathf.Sin(th) * rr;
                    PeakGrid.WorldToHex(x, z, out int hc, out int hr);
                    if (!In(hc, hr)) continue;
                    int hi = Idx(hc, hr);
                    if ((kind[hi] & 5) != 0 || Mathf.Abs(height[hi] - h0) > 2.5f) continue;
                    Chalet(root, new Vector3(x, height[hi], z), 0.85f + 0.4f * PeakGrid.Hash(seed * 3), Mathf.Floor(PeakGrid.Hash(seed * 5) * 6f) * 30f, false);
                }
                Bake(root);
            }
            foreach (var hsh in map.huts)
            {
                int hi = Idx(hsh.c, hsh.r); Vector2 cp = PeakGrid.Center(hsh.c, hsh.r);
                var root = new GameObject("Hut " + hsh.name).transform; root.SetParent(rowTf[hsh.r], false);
                var t = Chalet(root, new Vector3(cp.x - 0.15f, height[hi], cp.y), 1.25f, 20f, true);
                Prim("Pole", CubeMesh(), poleMat, t, new Vector3(0.45f, 0.8f, 0.1f), new Vector3(0.06f, 1.6f, 0.06f));
                Prim("Flag", CubeMesh(), flagMat, t, new Vector3(0.68f, 1.42f, 0.1f), new Vector3(0.42f, 0.26f, 0.03f));
                Bake(root);
            }
        }

        Mesh cubeMesh;
        /// A unit cube we build ourselves, so it can be merged into bigger meshes in a player build.
        Mesh CubeMesh()
        {
            if (cubeMesh != null) return cubeMesh;
            var mb = new MeshBuf(); const float h = 0.5f;
            Vector3[] n = { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
            foreach (var d in n)
            {
                Vector3 u = Mathf.Abs(d.y) > 0.5f ? Vector3.right : Vector3.up, v = Vector3.Cross(d, u);
                mb.Quad(d * h - u * h - v * h, d * h + u * h - v * h, d * h + u * h + v * h, d * h - u * h + v * h, d, Vector2.zero, 0);
            }
            cubeMesh = mb.ToMesh("Cube"); return cubeMesh;
        }

        /// Merges everything under a root into one mesh per material: a village is a few draw calls, not a hundred.
        void Bake(Transform root)
        {
            var groups = new Dictionary<Material, List<CombineInstance>>();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
            {
                var mat = mf.GetComponent<MeshRenderer>().sharedMaterial;
                if (!groups.TryGetValue(mat, out var list)) groups[mat] = list = new List<CombineInstance>();
                list.Add(new CombineInstance { mesh = mf.sharedMesh, transform = root.worldToLocalMatrix * mf.transform.localToWorldMatrix });
            }
            var old = new List<GameObject>(); foreach (Transform ch in root) old.Add(ch.gameObject);
            foreach (var kv in groups)
            {
                var m = new Mesh { name = "Baked" }; m.CombineMeshes(kv.Value.ToArray(), true, true);
                Prim("Baked", m, kv.Key, root, Vector3.zero, Vector3.one);
            }
            foreach (var go in old) { go.SetActive(false); Destroy(go); }
        }

        Transform Chalet(Transform parent, Vector3 pos, float s, float yaw, bool hut)
        {
            var t = new GameObject(hut ? "Hut" : "Chalet").transform; t.SetParent(parent, false); t.localPosition = pos; t.localRotation = Quaternion.Euler(0f, yaw, 0f);
            float w = 0.42f * s, d = 0.56f * s, h = 0.34f * s;
            var cube = CubeMesh();
            Prim("Base", cube, hut ? stoneMat : wallMat, t, new Vector3(0f, h * 0.25f, 0f), new Vector3(w, h * 0.5f, d));
            Prim("Upper", cube, hut ? stoneMat : woodMat, t, new Vector3(0f, h * 0.75f, 0f), new Vector3(w * 1.05f, h * 0.5f, d * 1.05f));
            Prim("Roof", RoofMesh(), roofMat, t, new Vector3(0f, h, 0f), new Vector3(w * 1.16f, 0.22f * s, d * 1.12f));
            return t;
        }

        void BuildClimber()
        {
            climber = new GameObject("Climber").transform;
            var jacket = Lit(new Color(0.92f, 0.16f, 0.12f), 0.3f); var skin = Lit(new Color(0.98f, 0.80f, 0.66f)); var pants = Lit(new Color(0.16f, 0.18f, 0.24f));
            var pack = Lit(new Color(0.12f, 0.36f, 0.78f)); var helmet = Lit(new Color(1f, 0.78f, 0.10f), 0.4f);
            var cube = Builtin("Cube.fbx"); var sph = Builtin("Sphere.fbx"); var cap = Builtin("Capsule.fbx"); var cyl = Builtin("Cylinder.fbx");
            Prim("Leg L", cube, pants, climber, new Vector3(-0.10f, 0.22f, 0f), new Vector3(0.13f, 0.44f, 0.15f));
            Prim("Leg R", cube, pants, climber, new Vector3(0.10f, 0.22f, 0f), new Vector3(0.13f, 0.44f, 0.15f));
            Prim("Torso", cap, jacket, climber, new Vector3(0f, 0.66f, 0f), new Vector3(0.40f, 0.30f, 0.32f));
            Prim("Arm L", cube, jacket, climber, new Vector3(-0.26f, 0.66f, 0.02f), new Vector3(0.11f, 0.36f, 0.12f));
            Prim("Arm R", cube, jacket, climber, new Vector3(0.26f, 0.70f, 0.08f), new Vector3(0.11f, 0.36f, 0.12f));
            Prim("Head", sph, skin, climber, new Vector3(0f, 1.04f, 0f), new Vector3(0.28f, 0.28f, 0.28f));
            Prim("Helmet", sph, helmet, climber, new Vector3(0f, 1.10f, 0f), new Vector3(0.32f, 0.22f, 0.32f));
            Prim("Backpack", cube, pack, climber, new Vector3(0f, 0.70f, -0.22f), new Vector3(0.30f, 0.42f, 0.20f));
            Prim("Bedroll", cyl, helmet, climber, new Vector3(0f, 0.95f, -0.22f), new Vector3(0.12f, 0.17f, 0.12f)).transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            Prim("Axe", cyl, poleMat, climber, new Vector3(0.34f, 0.50f, 0.14f), new Vector3(0.03f, 0.45f, 0.03f));
            climberRing = ringPool[6]; ringMats[6].SetColor("_BaseColor", new Color(1f, 0.86f, 0.25f));
            climber.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ build animation (flat heightmap -> the massif rises)
        public void PrepareBuild()
        {
            StopAllCoroutines(); building = false; buildT = 0f; phase = Phase.Intro; busy = false;
            for (int r = 0; r < rows; r++) SetRow(r, 0f);
            imageQuad.SetActive(true); planeMat.SetColor("_BaseColor", new Color(0.03f, 0.035f, 0.045f));
            climber.gameObject.SetActive(false); HideRings(); climberRing.gameObject.SetActive(false);
            if (summitFlag != null) Destroy(summitFlag.gameObject);
            ClearConfetti(); SetIntroHud(true); SetHud(true, true); UpdateBuildHud(0f); labelsOn = false;
            overviewBlend = overviewTarget = 1f; texDirty = true;
        }
        public void RunBuild(float seconds) { buildDur = Mathf.Max(0.5f, seconds); buildT = 0f; building = true; }
        public bool Building { get { return building; } }

        IEnumerator IntroRoutine()
        {
            yield return new WaitForSeconds(introHold);
            RunBuild(introRise);
            while (building) yield return null;
            yield return new WaitForSeconds(0.7f);
            if (phase == Phase.Intro) StartPlay();
        }
        public void SkipIntro()
        {
            StopAllCoroutines(); building = false; busy = false;
            for (int r = 0; r < rows; r++) SetRow(r, 1f);
            FinishBuildVisuals(); StartPlay();
        }
        void FinishBuildVisuals() { imageQuad.SetActive(false); planeMat.SetColor("_BaseColor", PeakGrid.Ground); texDirty = true; }
        void SetRow(int r, float t)
        {
            rowT[r] = t; var tf = rowTf[r]; bool on = t > 0f;
            if (tf.gameObject.activeSelf != on) tf.gameObject.SetActive(on);
            float u = t - 1f; float s = t >= 1f ? 1f : Mathf.Max(0.001f, 1f + 1.7f * u * u * u + 0.7f * u * u);
            tf.localScale = new Vector3(1f, s, 1f);
        }
        void UpdateBuild()
        {
            buildT += Time.deltaTime;
            float rowDur = Mathf.Min(1.3f, buildDur * 0.28f);
            for (int r = 0; r < rows; r++) SetRow(r, Mathf.Clamp01((buildT - (rows - 1 - r) / (float)(rows - 1) * (buildDur - rowDur)) / rowDur));
            planeMat.SetColor("_BaseColor", Color.Lerp(new Color(0.03f, 0.035f, 0.045f), PeakGrid.Ground, Mathf.SmoothStep(0f, 1f, buildT / buildDur)));
            texDirty = true; UpdateBuildHud(buildT / buildDur);
            if (buildT >= buildDur) { building = false; FinishBuildVisuals(); }
        }

        // ------------------------------------------------------------------ the climb
        public void StartPlay()
        {
            StopAllCoroutines(); ClearConfetti(); if (summitFlag != null) Destroy(summitFlag.gameObject);
            phase = Phase.Play; busy = false; stamina = MaxStamina; steps = 0; routeIdx = 0; checkpoint = startIdx; winT = 0f; camDrift = 0f; againShown = false;
            PlaceClimber(startIdx, MaxStamina);
            Vector3 g = Top(goalIdx), s = Top(startIdx); camYaw = Mathf.Atan2(g.x - s.x, g.z - s.z) * Mathf.Rad2Deg;
            camDist = 24f; camPitch = 30f; pitchNow = 34f; camFocus = climber.position; overviewTarget = 0f;
            labelsOn = true; SetIntroHud(false); SetHud(true, false); HideBanner(); ResetHint();
            Toast("Climb from hex to hex. Huts and villages restore stamina.", 3.5f);
        }

        public void PlaceClimber(int idx, int stam)
        {
            climberC = idx % cols; climberR = idx / cols; stamina = Mathf.Clamp(stam, 0, MaxStamina);
            climber.gameObject.SetActive(true); climber.position = Top(idx); climber.localScale = Vector3.one * climberScale;
            Vector3 toGoal = Top(goalIdx) - climber.position; toGoal.y = 0f; if (toGoal.sqrMagnitude > 1f) climber.rotation = Quaternion.LookRotation(toGoal);
            SyncRoute(); RefreshRings(); RefreshHud();
        }
        public float climberScale = 1.25f;

        void SyncRoute()
        {
            if (map.route == null) return; int here = ClimberIdx;
            for (int k = routeIdx; k < map.route.Length; k++) if (map.route[k] == here) { routeIdx = k; return; }
            for (int k = 0; k < routeIdx; k++) if (map.route[k] == here) { routeIdx = k; return; }
        }

        /// Stamina for one step, from the real height gain. 0 = blocked (a wall, or a lake).
        public int StepCost(int from, int to, out string why)
        {
            why = null; int d = elev[to] - elev[from];
            if ((kind[to] & 4) != 0) { why = "A lake blocks the way"; return 0; }
            if (Mathf.Abs(d) > map.wall) { why = (d > 0 ? "Wall too steep: +" : "Drop too steep: ") + d + " m"; return 0; }
            int k = d > 20 ? Mathf.RoundToInt(2f + map.coef * d + map.coef / 2400f * d * d) : d < -20 ? 1 : 2;
            if ((kind[to] & 1) != 0) k += map.glacierExtra;
            return k;
        }

        public string TryMove(int d)
        {
            if (phase != Phase.Play || busy) return "busy";
            PeakGrid.Neighbor(climberC, climberR, d, out int nc, out int nr);
            if (!In(nc, nr)) { Toast("Edge of the map", 1.2f); return "blocked: edge"; }
            int from = ClimberIdx, to = Idx(nc, nr); int cost = StepCost(from, to, out string why);
            if (cost == 0) { Toast(why, 1.4f); return "blocked: " + why; }
            StartCoroutine(MoveRoutine(to, cost, elev[to] - elev[from]));
            return "ok -" + cost + " (" + (elev[to] - elev[from]) + " m)";
        }

        IEnumerator MoveRoutine(int to, int cost, int gain)
        {
            busy = true; HideRings();
            Vector3 a = climber.position, b = Top(to); Vector3 flat = b - a; flat.y = 0f;
            if (flat.sqrMagnitude > 0.001f) climber.rotation = Quaternion.LookRotation(flat);
            float dur = 0.26f + Mathf.Clamp(cost, 0, 20) * 0.012f, t = 0f;
            while (t < dur)
            {
                t += Time.deltaTime; float k = Mathf.Clamp01(t / dur), s = Mathf.SmoothStep(0f, 1f, k);
                Vector3 p = Vector3.Lerp(a, b, s); p.y = Mathf.Lerp(a.y, b.y, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k * 1.25f))) + Mathf.Sin(k * Mathf.PI) * 0.45f;
                climber.position = p; yield return null;
            }
            climber.position = b; climberC = to % cols; climberR = to / cols; steps++;
            stamina = Mathf.Max(0, stamina - cost); SyncRoute();
            Color fc = cost <= 3 ? Color.white : cost <= 9 ? new Color(1f, 0.85f, 0.3f) : new Color(1f, 0.5f, 0.3f);
            FloatText(b + Vector3.up * 2.0f, gain > 20 ? "-" + cost + "   +" + gain + " m" : "-" + cost, fc, gain > 20 ? 1.5f : 1.0f);
            RefreshHud();
            var sh = ShelterAt(to);
            if (to == goalIdx) { yield return new WaitForSeconds(0.25f); Win(); yield break; }
            if (sh != null)
            {
                yield return new WaitForSeconds(0.35f);
                stamina = MaxStamina; checkpoint = to; RefreshHud(); FlashStamina();
                Toast((sh.hut ? "" : "Rest at ") + sh.name + "  ·  " + sh.ele.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " m  ·  stamina restored", 2.6f);
                FloatText(b + Vector3.up * 2.4f, "+100", new Color(0.55f, 1f, 0.6f), 1.6f, 40f);
            }
            else if (stamina <= 0)
            {
                Toast("Too tired: back to the last hut", 2.4f);
                yield return new WaitForSeconds(1.1f);
                PlaceClimber(checkpoint, MaxStamina); FlashStamina();
            }
            busy = false; RefreshRings();
        }

        float winT; bool againShown;
        void Win()
        {
            phase = Phase.Won; busy = false; HideRings(); climberRing.gameObject.SetActive(false); labelsOn = false;
            var top = Top(goalIdx);
            summitFlag = new GameObject("Summit Flag").transform; summitFlag.position = top + new Vector3(0.35f, 0f, 0.1f);
            Prim("Pole", Builtin("Cylinder.fbx"), poleMat, summitFlag, new Vector3(0f, 1.1f, 0f), new Vector3(0.06f, 1.1f, 0.06f));
            Prim("Flag", Builtin("Cube.fbx"), flagMat, summitFlag, new Vector3(0.42f, 1.9f, 0f), new Vector3(0.8f, 0.5f, 0.04f));
            Prim("Mark", Builtin("Cube.fbx"), whiteMat, summitFlag, new Vector3(0.42f, 1.9f, 0f), new Vector3(0.5f, 0.12f, 0.06f));
            StartCoroutine(PopIn(summitFlag));
            SpawnConfetti(top + Vector3.up * 1.5f);
            ShowBanner("SUMMIT", map.goalEle.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " m", map.goal + "  ·  " + steps + " steps");
            RefreshHud();
        }

        IEnumerator PopIn(Transform t)
        {
            float k = 0f;
            while (k < 1f && t != null) { k += Time.deltaTime / 0.5f; float u = Mathf.Clamp01(k) - 1f; float s = Mathf.Max(0.01f, 1f + 2.7f * u * u * u + 1.7f * u * u); t.localScale = new Vector3(s, s, s); yield return null; }
            if (t != null) t.localScale = Vector3.one;
        }

        class Bit { public Transform t; public Vector3 v, spin; public float life; }
        readonly List<Bit> confetti = new List<Bit>(); Material[] confettiMats;
        void SpawnConfetti(Vector3 at)
        {
            if (confettiMats == null) confettiMats = new[] { Lit(new Color(1f, 0.82f, 0.2f), 0.5f), Lit(new Color(0.95f, 0.2f, 0.2f), 0.5f), Lit(Color.white, 0.5f), Lit(new Color(0.3f, 0.7f, 1f), 0.5f) };
            for (int k = 0; k < 110; k++)
            {
                var g = Prim("Confetti", Builtin("Cube.fbx"), confettiMats[k % confettiMats.Length], null, at, new Vector3(0.16f, 0.05f, 0.24f), 0f, false);
                Vector3 dir = Random.onUnitSphere; dir.y = Mathf.Abs(dir.y) * 1.4f + 0.5f;
                confetti.Add(new Bit { t = g.transform, v = dir * Random.Range(4f, 11f), spin = Random.onUnitSphere * Random.Range(200f, 700f), life = Random.Range(2.6f, 4.2f) });
            }
        }
        void ClearConfetti() { foreach (var b in confetti) if (b.t != null) Destroy(b.t.gameObject); confetti.Clear(); }
        void UpdateConfetti()
        {
            for (int k = confetti.Count - 1; k >= 0; k--)
            {
                var b = confetti[k]; b.life -= Time.deltaTime;
                if (b.life <= 0f || b.t == null) { if (b.t != null) Destroy(b.t.gameObject); confetti.RemoveAt(k); continue; }
                b.v += Vector3.down * 7f * Time.deltaTime; b.v *= 1f - 0.9f * Time.deltaTime;
                b.t.position += b.v * Time.deltaTime; b.t.Rotate(b.spin * Time.deltaTime);
                if (b.life < 0.5f) b.t.localScale = new Vector3(0.16f, 0.05f, 0.24f) * (b.life / 0.5f);
            }
        }

        void HideRings() { for (int k = 0; k < 6; k++) ringPool[k].gameObject.SetActive(false); HideCostLabels(); }
        void RefreshRings()
        {
            bool show = phase == Phase.Play && !cine && hudOn;
            climberRing.gameObject.SetActive(phase == Phase.Play && climber.gameObject.activeSelf);
            climberRing.position = Top(ClimberIdx) + Vector3.up * 0.03f;
            for (int d = 0; d < 6; d++)
            {
                PeakGrid.Neighbor(climberC, climberR, d, out int nc, out int nr);
                int cost = In(nc, nr) ? StepCost(ClimberIdx, Idx(nc, nr), out _) : 0; bool on = show && cost > 0;
                ringPool[d].gameObject.SetActive(on);
                if (on)
                {
                    ringPool[d].position = Top(nc, nr) + Vector3.up * 0.03f; ringPool[d].localScale = Vector3.one * 0.86f;
                    Color col = cost <= 3 ? Color.white : cost <= 9 ? new Color(1f, 0.85f, 0.3f) : new Color(1f, 0.5f, 0.3f);
                    ringMats[d].SetColor("_BaseColor", col); SetCostLabel(d, Top(nc, nr) + Vector3.up * 0.25f, cost.ToString(), col);
                }
                else SetCostLabel(d, Vector3.zero, null, Color.white);
            }
        }

        /// One step along the checked route (used by the demo bot).
        public string BotStep()
        {
            if (phase != Phase.Play || busy || map.route == null) return "busy";
            SyncRoute();
            if (routeIdx >= map.route.Length - 1) return "end";
            int next = map.route[routeIdx + 1];
            for (int d = 0; d < 6; d++) { PeakGrid.Neighbor(climberC, climberR, d, out int nc, out int nr); if (In(nc, nr) && Idx(nc, nr) == next) return TryMove(d); }
            return "off route";
        }
        public bool autoPlay; float autoWait;

        // ------------------------------------------------------------------ input
        static readonly Key[] DirKeys = { Key.W, Key.E, Key.D, Key.S, Key.A, Key.Q };
        void Update()
        {
            if (building) UpdateBuild();
            if (texDirty) UpdateTexture();
            if ((phase == Phase.Play || phase == Phase.Won) && !cine) HandleInput();
            if (phase == Phase.Won && winT > 2.5f && !againShown) { againShown = true; ShowAgainHint(); }
            if (phase == Phase.Play && autoPlay && !busy) { autoWait -= Time.deltaTime; if (autoWait <= 0f) { BotStep(); autoWait = 0.35f; } }
            if (climberRing != null && climberRing.gameObject.activeSelf) { float s = 1f + 0.05f * Mathf.Sin(Time.time * 5f); climberRing.localScale = new Vector3(s, 1f, s); }
            UpdateConfetti(); UpdateHud();
        }

        bool pressing, dragging; Vector2 pressPos; float pressTime, pinchDist;

        void HandleInput()
        {
            var kb = Keyboard.current; var ms = Mouse.current; var ts = Touchscreen.current;
            if (kb != null)
            {
                if (phase == Phase.Play) for (int d = 0; d < 6; d++) if (kb[DirKeys[d]].wasPressedThisFrame) TryMove(d);
                if (kb.bKey.wasPressedThisFrame) autoPlay = !autoPlay;
                if (kb.rKey.wasPressedThisFrame || (phase == Phase.Won && winT > 2.5f && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame))) { autoPlay = false; StartPlay(); return; }
            }
            if (ms != null)
            {
                float sc = ms.scroll.ReadValue().y;
                if (Mathf.Abs(sc) > 0.01f) camDist = Mathf.Clamp(camDist * (sc > 0 ? 0.88f : 1.14f), 10f, 220f);
                if (ms.rightButton.isPressed) { Vector2 dl = ms.delta.ReadValue(); camYaw += dl.x * 0.25f; camPitch = Mathf.Clamp(camPitch - dl.y * 0.2f, 12f, 80f); }
            }
            // two fingers: pinch to zoom
            if (ts != null)
            {
                int count = 0; Vector2 a = Vector2.zero, b = Vector2.zero;
                foreach (var t in ts.touches) { if (!t.press.isPressed) continue; if (count == 0) a = t.position.ReadValue(); else if (count == 1) b = t.position.ReadValue(); count++; }
                if (count >= 2)
                {
                    float dd = Mathf.Max(1f, (a - b).magnitude);
                    if (pinchDist > 0f) camDist = Mathf.Clamp(camDist * pinchDist / dd, 10f, 220f);
                    pinchDist = dd; pressing = false; return;
                }
                pinchDist = 0f;
            }
            // one pointer (mouse or finger): a short press is a tap on a hex, a drag turns the camera
            var ptr = Pointer.current; if (ptr == null) return;
            Vector2 pos = ptr.position.ReadValue();
            if (ptr.press.wasPressedThisFrame) { pressing = !OverPanel(pos); pressPos = pos; pressTime = Time.unscaledTime; dragging = false; }
            if (pressing && ptr.press.isPressed)
            {
                if (!dragging && (pos - pressPos).magnitude > Mathf.Max(10f, Screen.height * 0.018f)) dragging = true;
                if (dragging && phase != Phase.Won) { Vector2 dl = ptr.delta.ReadValue(); float k = 200f / Mathf.Max(200f, Screen.width); camYaw += dl.x * k; camPitch = Mathf.Clamp(camPitch - dl.y * k * 0.8f, 12f, 80f); }
            }
            if (pressing && ptr.press.wasReleasedThisFrame)
            {
                pressing = false;
                if (!dragging && Time.unscaledTime - pressTime < 0.6f) Tap(pressPos);
            }
        }

        void Tap(Vector2 screen)
        {
            if (phase == Phase.Won) { if (winT > 2.5f) { autoPlay = false; StartPlay(); } return; }
            if (phase != Phase.Play || busy) return;
            if (!PickHex(screen, out int c, out int r)) return;
            int best = -1; float bestDot = 0.55f;
            Vector3 from = Top(ClimberIdx), to = Top(c, r); Vector2 want = new Vector2(to.x - from.x, to.z - from.z);
            for (int d = 0; d < 6; d++)
            {
                PeakGrid.Neighbor(climberC, climberR, d, out int nc, out int nr);
                if (nc == c && nr == r) { TryMove(d); return; }
                if (!In(nc, nr) || StepCost(ClimberIdx, Idx(nc, nr), out _) == 0) continue;
                float dot = Vector2.Dot(want.normalized, PeakGrid.Dir(d));
                if (dot > bestDot) { bestDot = dot; best = d; }
            }
            // a tap a little further away steps toward it
            if (best >= 0 && PeakGrid.Distance(climberC, climberR, c, r) <= 5 && (c != climberC || r != climberR)) TryMove(best);
        }

        public bool PickHex(Vector2 screen, out int c, out int r)
        {
            c = r = 0; Ray ray = cam.ScreenPointToRay(screen);
            for (float t = 0f; t < 900f; t += 0.15f)
            {
                Vector3 p = ray.GetPoint(t);
                if (p.y > maxH + 1f) continue;
                if (p.y < 0f) break;
                PeakGrid.WorldToHex(p.x, p.z, out c, out r);
                if (In(c, r) && p.y <= height[Idx(c, r)]) return true;
            }
            return false;
        }

        void UpdateTexture()
        {
            texDirty = false;
            for (int r = 0; r < rows; r++)
            {
                float bt = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(rowT[r] * 1.5f));
                for (int c = 0; c < cols; c++)
                {
                    int i = r * cols + c; Color top = topCol[i], side = sideCol[i], riv = PeakGrid.River, tree = PeakGrid.Tree;
                    if (bt < 1f) { top = Color.Lerp(greyCol[i], top, bt); side = Color.Lerp(greyCol[i], side, bt); riv = Color.Lerp(greyCol[i], riv, bt); tree = Color.Lerp(greyCol[i], tree, bt); }
                    pix[i] = top; pix[i + n] = side; pix[i + 2 * n] = riv; pix[i + 3 * n] = tree;
                }
            }
            tex.SetPixels32(pix); tex.Apply(false);
        }

        // ------------------------------------------------------------------ camera
        // the view the massif is built in: the whole model on a wide screen, the Zermatt-Matterhorn side on a tall one
        public Vector3 OverviewLook { get { return Screen.height > Screen.width ? new Vector3(62f, 12f, 94f) : new Vector3(map.worldW * 0.5f, maxH * 0.25f, map.worldH * 0.5f); } }
        public Vector3 OverviewPos { get { return Screen.height > Screen.width ? new Vector3(150f, 112f, 204f) : OverviewLook + Quaternion.Euler(40f, 215f, 0f) * new Vector3(0f, 0f, -330f); } }

        bool Clear(Vector3 from, Vector3 to)
        {
            for (int k = 1; k < 20; k++) { Vector3 p = Vector3.Lerp(from, to, k / 20f); if (p.y < HeightAt(p.x, p.z) + 0.6f) return false; }
            return true;
        }

        void LateUpdate()
        {
            if (cam == null) return;
            if (cine) { cam.transform.position = cinePos; cam.transform.rotation = Quaternion.LookRotation(cineLook - cinePos, Vector3.up); cam.fieldOfView = cineFov; }
            else
            {
                float dt = Time.deltaTime;
                overviewBlend = Mathf.MoveTowards(overviewBlend, overviewTarget, dt / 2.0f);
                if (phase == Phase.Won)
                {   // pull back to show the whole massif
                    winT += dt; float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((winT - 0.6f) / 4.5f));
                    camDist = Mathf.Lerp(camDist, Mathf.Lerp(24f, 175f, k), 1f - Mathf.Exp(-dt * 3f)); camPitch = Mathf.Lerp(30f, 26f, k); camYaw += dt * (4f + 10f * k);
                }
                else camYaw += camDrift * dt;
                Vector3 target = climber != null && climber.gameObject.activeSelf ? Top(ClimberIdx) + Vector3.up * 1.0f : OverviewLook;
                camFocus = Vector3.Lerp(camFocus, target, 1f - Mathf.Exp(-dt * 4f));
                // lift the camera until the climber is not hidden behind a wall of columns
                float want = camPitch;
                for (; want < 78f; want += 4f) { Vector3 tp = camFocus + Quaternion.Euler(want, camYaw, 0f) * new Vector3(0f, 0f, -camDist); if (Clear(tp, camFocus)) break; }
                pitchNow = Mathf.Lerp(pitchNow, want, 1f - Mathf.Exp(-dt * 2.5f));
                Vector3 gp = camFocus + Quaternion.Euler(pitchNow, camYaw, 0f) * new Vector3(0f, 0f, -camDist);
                float ob = Mathf.SmoothStep(0f, 1f, overviewBlend);
                Vector3 p = Vector3.Lerp(gp, OverviewPos, ob), l = Vector3.Lerp(camFocus, OverviewLook, ob);
                cam.transform.position = p; cam.transform.rotation = Quaternion.LookRotation(l - p, Vector3.up); cam.fieldOfView = gameFov;
            }
            UpdateLabels();
        }

        public void SetCine(bool on) { cine = on; if (phase == Phase.Play) RefreshRings(); }
        public void SetGameCam(float dist, float pitch, float yaw)
        {
            camDist = dist; camPitch = pitch; pitchNow = pitch; camYaw = yaw; camFocus = Top(ClimberIdx) + Vector3.up; overviewBlend = overviewTarget = 0f;
        }
        public IEnumerator CineMove(Vector3 p0, Vector3 l0, Vector3 p1, Vector3 l1, float seconds, float fov)
        {
            SetCine(true); cineFov = fov; float t = 0f; cinePos = p0; cineLook = l0;
            while (t < seconds) { t += Time.deltaTime; float k = Mathf.Clamp01(t / seconds); cinePos = Vector3.Lerp(p0, p1, k); cineLook = Vector3.Lerp(l0, l1, k); yield return null; }
        }
        public void SetAtmosphere(float shadowDistance, float fogStart, float fogEnd)
        {
            if (urp != null) urp.shadowDistance = shadowDistance; QualitySettings.shadowDistance = shadowDistance;
            RenderSettings.fogStartDistance = fogStart; RenderSettings.fogEndDistance = fogEnd;
        }
        public void SetSun(float pitch, float yaw, float intensity) { sun.transform.rotation = Quaternion.Euler(pitch, yaw, 0f); sun.intensity = intensity; }
        public void SetUiCamera(Camera c)
        {
            foreach (var cv in new[] { hudCanvas, labelCanvas })
            {
                if (cv == null) continue;
                if (c == null) { cv.renderMode = RenderMode.ScreenSpaceOverlay; cv.worldCamera = null; }
                else { cv.renderMode = RenderMode.ScreenSpaceCamera; cv.worldCamera = c; cv.planeDistance = cv == hudCanvas ? 0.45f : 0.47f; }
            }
        }
    }
}
