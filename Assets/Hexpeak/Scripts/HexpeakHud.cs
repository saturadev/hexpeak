using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Hexpeak
{
    public partial class HexpeakGame
    {
        Canvas hudCanvas, labelCanvas; CanvasGroup hudGroup; bool hudOn; float hudAlpha;
        public bool labelsOn;
        Material labelMat; Sprite roundSprite;
        RectTransform panelRt, hintRt, toastRt, bannerRt, barFill; CanvasGroup toastGroup, bannerGroup, playGroup;
        TextMeshProUGUI goalText, altText, toGoText, stamText, nextText, nextLabel, toastText, hintText, introText, bannerA, bannerB, bannerC;
        Image barFillImg; float toastUntil, altShown, stamShown = 100f, flashT, bannerT = -1f;
        bool portrait, layoutDone;
        public bool IsPortrait { get { return portrait; } }
        class MapLabel { public RectTransform rt; public GameObject go; public Vector3 world; public float prio; public int row; }
        readonly List<MapLabel> mapLabels = new List<MapLabel>();
        readonly TextMeshProUGUI[] costLabels = new TextMeshProUGUI[6]; readonly Vector3[] costWorld = new Vector3[6]; readonly bool[] costOn = new bool[6];
        class Floater { public TextMeshProUGUI text; public Vector3 world; public float t, life; }
        readonly List<Floater> floaters = new List<Floater>();
        readonly List<Vector2> shownPts = new List<Vector2>();
        static string N0(int v) { return v.ToString("N0", CultureInfo.InvariantCulture); }

        Canvas MakeCanvas(string name, int order)
        {
            var go = new GameObject(name);
            var c = go.AddComponent<Canvas>(); c.renderMode = RenderMode.ScreenSpaceOverlay; c.sortingOrder = order;
            var s = go.AddComponent<CanvasScaler>(); s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; s.referenceResolution = new Vector2(1920f, 1080f); s.matchWidthOrHeight = 1f;
            go.AddComponent<GraphicRaycaster>();
            return c;
        }

        TextMeshProUGUI MakeText(Transform parent, string name, float size, Color col, TextAlignmentOptions align, bool outlined)
        {
            var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            t.fontSize = size; t.color = col; t.alignment = align; t.raycastTarget = false; t.richText = true;
            t.textWrappingMode = TextWrappingModes.NoWrap; t.overflowMode = TextOverflowModes.Overflow;
            if (outlined && labelMat != null) t.fontSharedMaterial = labelMat;
            return t;
        }

        static void Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = anchor; rt.pivot = pivot; rt.anchoredPosition = pos; rt.sizeDelta = size;
        }

        Sprite RoundSprite()
        {
            if (roundSprite != null) return roundSprite;
            const int S = 64, R = 20;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Max(R - x - 0.5f, x + 0.5f - (S - R))), dy = Mathf.Max(0f, Mathf.Max(R - y - 0.5f, y + 0.5f - (S - R)));
                    float a = Mathf.Clamp01(R - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    px[y * S + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            t.SetPixels32(px); t.Apply();
            roundSprite = Sprite.Create(t, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(R, R, R, R));
            return roundSprite;
        }

        Image MakePanel(Transform parent, string name, Color col)
        {
            var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>(); img.sprite = RoundSprite(); img.type = Image.Type.Sliced; img.color = col; img.pixelsPerUnitMultiplier = 1.6f;
            return img;
        }


        void AddLabel(string text, int idx, float up, float size, float prio, Color col)
        {
            var t = MakeText(labelCanvas.transform, "Label", size, col, TextAlignmentOptions.Bottom, true);
            t.text = text; t.lineSpacing = -24f;
            Place(t.rectTransform, Vector2.zero, new Vector2(0.5f, 0f), Vector2.zero, new Vector2(320f, 60f));
            t.gameObject.SetActive(false);
            mapLabels.Add(new MapLabel { rt = t.rectTransform, go = t.gameObject, world = Top(idx) + Vector3.up * up, prio = prio, row = idx / cols });
        }

        void BuildHud()
        {
            var font = TMP_Settings.defaultFontAsset;
            if (font != null)
            {
                labelMat = new Material(font.material) { name = "PeakLabel" };
                labelMat.EnableKeyword(ShaderUtilities.Keyword_Outline);
                labelMat.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.26f); labelMat.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0.03f, 0.06f, 0.10f, 1f)); labelMat.SetFloat(ShaderUtilities.ID_FaceDilate, 0.14f);
            }
            if (FindAnyObjectByType<EventSystem>() == null) new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

            labelCanvas = MakeCanvas("Label Canvas", 0);
            var routeStops = new HashSet<int>(); if (map.stops != null) foreach (var s in map.stops) if (s.i < map.route.Length) routeStops.Add(map.route[s.i]);
            foreach (var p in map.peaks)
            {
                int idx = Idx(p.c, p.r); bool goal = idx == goalIdx;
                if (!goal && PeakGrid.Distance(p.c, p.r, goalIdx % cols, goalIdx / cols) <= 3) continue;   // shoulders of the goal peak would crowd its label
                AddLabel("<b>" + p.name + "</b>\n<size=74%><color=#CFE6FF>" + N0(p.ele) + " m</color></size>", idx, goal ? 2.6f : 1.6f, goal ? 27f : 18f, goal ? 100000f : p.ele, Color.white);
            }
            foreach (var p in map.places)
            {
                int idx = Idx(p.c, p.r); bool big = p.kind != "hamlet";
                float prio = idx == startIdx ? 90000f : routeStops.Contains(idx) ? 60000f : big ? 5000f + p.pop : 2000f;
                AddLabel(big ? "<b>" + p.name + "</b>\n<size=70%><color=#CFE6FF>" + N0(p.ele) + " m</color></size>" : p.name, idx, big ? 2.4f : 2.5f, p.kind == "town" ? 25f : big ? 20f : 16f, prio, Color.white);
            }
            foreach (var h in map.huts)
            {
                int idx = Idx(h.c, h.r);
                AddLabel(h.name + "\n<size=74%><color=#FFD98A>hut  ·  " + N0(h.ele) + " m</color></size>", idx, 2.0f, 17f, routeStops.Contains(idx) ? 80000f : 3000f + h.ele * 0.1f, new Color(1f, 0.96f, 0.86f));
            }
            mapLabels.Sort((a, b) => b.prio.CompareTo(a.prio));
            for (int d = 0; d < 6; d++)
            {
                costLabels[d] = MakeText(labelCanvas.transform, "Cost " + d, 24f, Color.white, TextAlignmentOptions.Center, true); costLabels[d].fontStyle = FontStyles.Bold;
                Place(costLabels[d].rectTransform, Vector2.zero, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(60f, 40f)); costLabels[d].gameObject.SetActive(false);
            }

            hudCanvas = MakeCanvas("HUD Canvas", 10);
            hudGroup = hudCanvas.gameObject.AddComponent<CanvasGroup>(); hudGroup.alpha = 0f;
            var panel = MakePanel(hudCanvas.transform, "Panel", new Color(0.04f, 0.07f, 0.12f, 1f)); panelRt = panel.rectTransform;
            Vector2 tl = new Vector2(0f, 1f);
            var title = MakeText(panel.transform, "Title", 21f, Color.white, TextAlignmentOptions.TopLeft, false); title.text = "HEXPEAK"; title.fontStyle = FontStyles.Bold; title.characterSpacing = 12f;
            Place(title.rectTransform, tl, tl, new Vector2(22f, -12f), new Vector2(220f, 28f));
            var sub = MakeText(panel.transform, "Sub", 13f, new Color(0.60f, 0.76f, 0.90f), TextAlignmentOptions.TopRight, false); sub.text = "Zermatt  ·  real elevation data";
            Place(sub.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-22f, -17f), new Vector2(260f, 20f));
            goalText = MakeText(panel.transform, "Goal", 19f, Color.white, TextAlignmentOptions.TopLeft, false);
            goalText.text = "<color=#FFD45A><b>GOAL</b></color>   Reach the " + map.goal + " summit   <b>" + N0(map.goalEle) + " m</b>";
            Place(goalText.rectTransform, tl, tl, new Vector2(22f, -44f), new Vector2(520f, 26f));

            var play = new GameObject("Play", typeof(RectTransform)); play.transform.SetParent(panel.transform, false); playGroup = play.AddComponent<CanvasGroup>();
            var prt = (RectTransform)play.transform; prt.anchorMin = Vector2.zero; prt.anchorMax = Vector2.one; prt.offsetMin = prt.offsetMax = Vector2.zero;
            Color dim = new Color(0.60f, 0.72f, 0.84f);
            var la = MakeText(play.transform, "AltLabel", 12f, dim, TextAlignmentOptions.TopLeft, false); la.text = "ALTITUDE"; la.characterSpacing = 8f;
            Place(la.rectTransform, tl, tl, new Vector2(22f, -78f), new Vector2(200f, 16f));
            altText = MakeText(play.transform, "Altitude", 50f, Color.white, TextAlignmentOptions.TopLeft, false); altText.fontStyle = FontStyles.Bold;
            Place(altText.rectTransform, tl, tl, new Vector2(20f, -90f), new Vector2(280f, 58f));
            toGoText = MakeText(play.transform, "ToGo", 14f, dim, TextAlignmentOptions.TopLeft, false);
            Place(toGoText.rectTransform, tl, tl, new Vector2(22f, -150f), new Vector2(270f, 20f));
            var ls = MakeText(play.transform, "StamLabel", 12f, dim, TextAlignmentOptions.TopLeft, false); ls.text = "STAMINA"; ls.characterSpacing = 8f;
            Place(ls.rectTransform, tl, tl, new Vector2(300f, -78f), new Vector2(120f, 16f));
            stamText = MakeText(play.transform, "Stam", 17f, Color.white, TextAlignmentOptions.TopRight, false); stamText.fontStyle = FontStyles.Bold;
            Place(stamText.rectTransform, tl, new Vector2(1f, 1f), new Vector2(538f, -74f), new Vector2(120f, 22f));
            var bg = MakePanel(play.transform, "BarBg", new Color(1f, 1f, 1f, 0.16f)); Place(bg.rectTransform, tl, tl, new Vector2(300f, -98f), new Vector2(238f, 22f)); bg.pixelsPerUnitMultiplier = 3.2f;
            barFillImg = MakePanel(bg.transform, "BarFill", new Color(0.43f, 0.86f, 0.47f)); barFill = barFillImg.rectTransform; barFillImg.pixelsPerUnitMultiplier = 3.2f;
            Place(barFill, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(238f, 22f));
            nextLabel = MakeText(play.transform, "NextLabel", 12f, dim, TextAlignmentOptions.TopLeft, false); nextLabel.text = "NEXT HUT"; nextLabel.characterSpacing = 8f;
            Place(nextLabel.rectTransform, tl, tl, new Vector2(300f, -130f), new Vector2(200f, 16f));
            nextText = MakeText(play.transform, "Next", 16f, Color.white, TextAlignmentOptions.TopLeft, false); nextText.overflowMode = TextOverflowModes.Ellipsis;
            Place(nextText.rectTransform, tl, tl, new Vector2(300f, -147f), new Vector2(244f, 22f));
            introText = MakeText(panel.transform, "Intro", 19f, Color.white, TextAlignmentOptions.TopLeft, false);
            Place(introText.rectTransform, tl, tl, new Vector2(22f, -96f), new Vector2(520f, 60f));

            hintText = MakeText(hudCanvas.transform, "Hint", 16f, new Color(1f, 1f, 1f, 0.94f), TextAlignmentOptions.Bottom, true); hintRt = hintText.rectTransform;
            var toastGo = new GameObject("Toast", typeof(RectTransform)); toastGo.transform.SetParent(hudCanvas.transform, false);
            toastGroup = toastGo.AddComponent<CanvasGroup>(); toastGroup.alpha = 0f; toastRt = (RectTransform)toastGo.transform;
            toastText = MakeText(toastGo.transform, "Text", 22f, Color.white, TextAlignmentOptions.Top, true); toastText.textWrappingMode = TextWrappingModes.Normal;
            toastText.rectTransform.anchorMin = Vector2.zero; toastText.rectTransform.anchorMax = Vector2.one; toastText.rectTransform.offsetMin = toastText.rectTransform.offsetMax = Vector2.zero;

            var bannerGo = new GameObject("Banner", typeof(RectTransform)); bannerGo.transform.SetParent(hudCanvas.transform, false);
            bannerGroup = bannerGo.AddComponent<CanvasGroup>(); bannerGroup.alpha = 0f; bannerRt = (RectTransform)bannerGo.transform;
            Vector2 mid = new Vector2(0.5f, 0.5f);
            bannerA = MakeText(bannerGo.transform, "A", 104f, new Color(1f, 0.84f, 0.28f), TextAlignmentOptions.Center, true); bannerA.fontStyle = FontStyles.Bold; bannerA.characterSpacing = 6f;
            Place(bannerA.rectTransform, mid, mid, new Vector2(0f, 70f), new Vector2(600f, 120f));
            bannerB = MakeText(bannerGo.transform, "B", 76f, Color.white, TextAlignmentOptions.Center, true); bannerB.fontStyle = FontStyles.Bold;
            Place(bannerB.rectTransform, mid, mid, new Vector2(0f, -22f), new Vector2(600f, 90f));
            bannerC = MakeText(bannerGo.transform, "C", 22f, new Color(0.86f, 0.93f, 1f), TextAlignmentOptions.Center, true);
            Place(bannerC.rectTransform, mid, mid, new Vector2(0f, -84f), new Vector2(600f, 30f));
            ApplyLayout(Screen.height > Screen.width);
        }

        void ApplyLayout(bool tall)
        {
            portrait = tall; layoutDone = true;
            foreach (var cv in new[] { hudCanvas, labelCanvas })
            {
                var s = cv.GetComponent<CanvasScaler>();
                if (tall) { s.referenceResolution = new Vector2(600f, 1067f); s.matchWidthOrHeight = 0f; } else { s.referenceResolution = new Vector2(1920f, 1080f); s.matchWidthOrHeight = 1f; }
            }
            Vector2 mid = new Vector2(0.5f, 0.5f);
            if (tall)
            {
                Place(panelRt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -40f), new Vector2(560f, 182f)); panelRt.localScale = Vector3.one;
                Place(toastRt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -234f), new Vector2(560f, 64f));
                Place(hintRt, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 46f), new Vector2(560f, 30f)); hintText.alignment = TextAlignmentOptions.Bottom;
                Place(bannerRt, mid, mid, new Vector2(0f, 110f), new Vector2(600f, 300f)); bannerRt.localScale = Vector3.one * bannerScale;
            }
            else
            {
                Place(panelRt, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -28f), new Vector2(560f, 182f)); panelRt.localScale = Vector3.one * 1.28f;
                Place(toastRt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(180f, -44f), new Vector2(900f, 44f));
                Place(hintRt, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(32f, 26f), new Vector2(700f, 30f)); hintText.alignment = TextAlignmentOptions.BottomLeft;
                Place(bannerRt, mid, mid, new Vector2(0f, 130f), new Vector2(900f, 300f)); bannerRt.localScale = Vector3.one * 1.35f * bannerScale;
            }
            toastText.fontSize = tall ? 22f : 27f;
            if (phase == Phase.Won && againShown) ShowAgainHint(); else ResetHint();
            RefreshHud();
        }
        float bannerScale = 1f;

        bool OverPanel(Vector2 screen) { return hudOn && panelRt != null && RectTransformUtility.RectangleContainsScreenPoint(panelRt, screen, hudCanvas.worldCamera); }
        void ShowAgainHint() { hintText.text = "<b>Tap to climb again</b>"; }
        void ResetHint() { hintText.text = "Tap a hex next to you to climb   ·   the number is its stamina cost"; }

        void SetIntroHud(bool intro)
        {
            if (playGroup == null) return;
            playGroup.alpha = intro ? 0f : 1f; introText.gameObject.SetActive(intro); hintRt.gameObject.SetActive(!intro); toastRt.gameObject.SetActive(!intro);
        }
        void UpdateBuildHud(float progress)
        {
            if (introText == null) return;
            introText.text = "Raising " + N0(n) + " hexes from real elevation tiles\n<size=150%><b><color=#FFD45A>" + Mathf.RoundToInt(Mathf.Clamp01(progress) * 100f) + "%</color></b></size>";
        }

        public void SetHud(bool on, bool instant)
        {
            hudOn = on;
            if (instant && hudGroup != null) { hudAlpha = on ? 1f : 0f; hudGroup.alpha = hudAlpha; }
            if (!on) { HideCostLabels(); for (int k = 0; k < 6; k++) ringPool[k].gameObject.SetActive(false); }
            else if (phase == Phase.Play && !busy && climber != null && climber.gameObject.activeSelf) RefreshRings();
        }
        public void Toast(string msg, float seconds) { if (toastText == null) return; toastText.text = msg; toastUntil = Time.time + seconds; }
        void ShowBanner(string a, string b, string c) { bannerA.text = a; bannerB.text = b; bannerC.text = c; bannerT = 0f; }
        void HideBanner() { bannerT = -1f; if (bannerGroup != null) bannerGroup.alpha = 0f; }
        void FlashStamina() { flashT = 1f; }

        public void FloatText(Vector3 world, string msg, Color col, float life = 1.15f, float size = 30f)
        {
            if (labelCanvas == null) return;
            foreach (var old in floaters) old.life = Mathf.Min(old.life, old.t + 0.25f);
            var t = MakeText(labelCanvas.transform, "Float", size, col, TextAlignmentOptions.Center, true); t.text = msg; t.fontStyle = FontStyles.Bold;
            Place(t.rectTransform, Vector2.zero, new Vector2(0.5f, 0.5f), new Vector2(-9999f, -9999f), new Vector2(400f, 50f));
            floaters.Add(new Floater { text = t, world = world, life = life });
        }
        void SetCostLabel(int d, Vector3 world, string text, Color col)
        {
            costOn[d] = text != null; costWorld[d] = world;
            if (text != null) { costLabels[d].text = text; costLabels[d].color = col; } else costLabels[d].gameObject.SetActive(false);
        }
        void HideCostLabels() { for (int d = 0; d < 6; d++) { costOn[d] = false; if (costLabels[d] != null) costLabels[d].gameObject.SetActive(false); } }

        int AltitudeNow()
        {
            int i = ClimberIdx; if (i == goalIdx) return map.goalEle;
            var sh = ShelterAt(i); return sh != null && sh.hut ? sh.ele : elev[i];
        }

        public void RefreshHud()
        {
            if (altText == null || phase == Phase.Intro) return;
            int alt = AltitudeNow();
            toGoText.text = phase == Phase.Won ? "You are on the summit" : N0(Mathf.Max(0, map.goalEle - alt)) + " m to the summit  ·  " + PeakGrid.KindName(elev[ClimberIdx], kind[ClimberIdx]).ToLowerInvariant();
            PeakStop next = null;
            if (map.stops != null) foreach (var s in map.stops) if (s.i > routeIdx) { next = s; break; }
            if (phase == Phase.Won || next == null) { nextLabel.text = "SUMMIT"; nextText.text = map.goal + "  ·  " + N0(map.goalEle) + " m"; }
            else
            {
                int ni = map.route[next.i]; bool last = ni == goalIdx; var sh = ShelterAt(ni);
                float km = PeakGrid.Distance(climberC, climberR, ni % cols, ni / cols) * 0.173f;
                nextLabel.text = last ? "NEXT: THE SUMMIT" : sh != null && sh.hut ? "NEXT HUT" : "NEXT REST";
                nextText.text = next.name + "  ·  " + N0(last ? map.goalEle : sh != null ? sh.ele : elev[ni]) + " m  ·  " + km.ToString("0.0", CultureInfo.InvariantCulture) + " km";
            }
        }

        void UpdateHud()
        {
            if (hudGroup == null) return;
            bool tall = Screen.height > Screen.width;
            if (!layoutDone || tall != portrait) ApplyLayout(tall);
            float dt = Time.deltaTime;
            hudAlpha = Mathf.MoveTowards(hudAlpha, hudOn ? 1f : 0f, dt * 2.5f); hudGroup.alpha = hudAlpha;
            toastGroup.alpha = Mathf.MoveTowards(toastGroup.alpha, Time.time < toastUntil ? 1f : 0f, dt * 4f);
            if (phase != Phase.Intro)
            {
                int alt = AltitudeNow();
                altShown = Mathf.Abs(altShown - alt) < 1.5f ? alt : Mathf.Lerp(altShown, alt, 1f - Mathf.Exp(-dt * 7f));
                altText.text = N0(Mathf.RoundToInt(altShown)) + "<size=52%> m</size>";
                stamShown = Mathf.MoveTowards(stamShown, stamina, dt * (stamina > stamShown ? 140f : 45f));
                stamText.text = Mathf.RoundToInt(stamShown).ToString();
                barFill.sizeDelta = new Vector2(Mathf.Max(8f, 238f * stamShown / MaxStamina), 22f);
                Color bc = stamShown > 50f ? new Color(0.43f, 0.86f, 0.47f) : stamShown > 25f ? new Color(1f, 0.80f, 0.25f) : new Color(1f, 0.36f, 0.30f);
                if (stamShown <= 25f) bc = Color.Lerp(bc, Color.white, 0.25f + 0.25f * Mathf.Sin(Time.time * 9f));
                flashT = Mathf.Max(0f, flashT - dt * 1.2f); barFillImg.color = Color.Lerp(bc, Color.white, flashT * 0.8f);
            }
            if (bannerT >= 0f)
            {
                bannerT += dt; bannerGroup.alpha = Mathf.Clamp01(bannerT * 4f);
                float u = Mathf.Clamp01(bannerT / 0.45f) - 1f; bannerScale = 1f + 2.7f * u * u * u + 1.7f * u * u;
                bannerRt.localScale = Vector3.one * (portrait ? 1f : 1.35f) * Mathf.Max(0.05f, bannerScale);
            }
        }

        Vector2 ToCanvas(Vector3 sp) { float sf = labelCanvas.scaleFactor; return new Vector2(sp.x / sf, sp.y / sf); }
        public int maxLabels = 14;

        void UpdateLabels()
        {
            if (labelCanvas == null || cam == null) return;
            float sf = Mathf.Max(0.01f, labelCanvas.scaleFactor); float canvasH = Screen.height / sf, canvasW = Screen.width / sf;
            Vector3 cp = cam.transform.position; shownPts.Clear();
            foreach (var l in mapLabels)
            {
                bool on = labelsOn && shownPts.Count < maxLabels && rowT[l.row] >= 1f;
                if (on)
                {
                    Vector3 sp = cam.WorldToScreenPoint(l.world);
                    on = sp.z > 0f && sp.x > 50f && sp.x < Screen.width - 50f && sp.y > 30f && sp.y < Screen.height - 30f;
                    if (on)
                    {
                        Vector2 p = ToCanvas(sp);
                        if (hudOn && p.y > canvasH - (portrait ? 236f : 60f) && (portrait || p.x < 780f)) on = false;
                        if (on && hudOn && !portrait && p.x < 760f && p.y > canvasH - 290f) on = false;
                        if (on && hudOn && p.y < 90f) on = false;
                        if (on && p.y > canvasH - 64f) on = false;      // never cut a label at the top edge
                        if (on) foreach (var q in shownPts) if (Mathf.Abs(q.x - p.x) < 170f && Mathf.Abs(q.y - p.y) < 50f) { on = false; break; }
                        if (on && !Clear(cp, l.world)) on = false;
                        if (on) { shownPts.Add(p); l.rt.anchoredPosition = p; }
                    }
                }
                if (l.go.activeSelf != on) l.go.SetActive(on);
            }
            for (int d = 0; d < 6; d++)
            {
                bool on = costOn[d] && hudOn && !cine;
                if (on) { Vector3 sp = cam.WorldToScreenPoint(costWorld[d]); on = sp.z > 0f; if (on) costLabels[d].rectTransform.anchoredPosition = ToCanvas(sp); }
                if (costLabels[d].gameObject.activeSelf != on) costLabels[d].gameObject.SetActive(on);
            }
            for (int k = floaters.Count - 1; k >= 0; k--)
            {
                var f = floaters[k]; f.t += Time.deltaTime;
                if (f.t >= f.life) { Destroy(f.text.gameObject); floaters.RemoveAt(k); continue; }
                float u = f.t / f.life; Vector3 sp = cam.WorldToScreenPoint(f.world);
                f.text.rectTransform.anchoredPosition = ToCanvas(sp) + new Vector2(0f, 60f * (1f - (1f - u) * (1f - u)));
                f.text.alpha = sp.z > 0f ? Mathf.Clamp01((1f - u) * 2.5f) : 0f;
            }
        }
    }
}
