using System;
using UnityEngine;

namespace Hexpeak
{
    [Serializable] public class PeakPlace { public string name; public string kind; public int pop, c, r, ele; public float lat, lon; }
    [Serializable] public class PeakHut { public string name; public string kind; public int c, r, ele; public float lat, lon; }
    [Serializable] public class PeakPeak { public string name; public int c, r, ele, dem; public float lat, lon; }
    [Serializable] public class PeakStop { public int i; public string name; }

    [Serializable]
    public class PeakMap
    {
        public int cols, rows, zoom, elevMin, elevMax, wall, glacierExtra, goalEle;
        public float mPerUnit, lonMin, lonMax, latMin, latMax, worldW, worldH, coef;
        public int[] e;       // metres per hex (mean of the elevation tiles; named summits at their surveyed height)
        public int[] k;       // bit 0 glacier (real outline), bit 1 forest, bit 2 lake
        public int[] rv;      // river links, bit d = direction d
        public int[] route;   // a checked route from the start village over the huts to the summit (hex indices)
        public PeakPlace[] places; public PeakHut[] huts; public PeakPeak[] peaks; public PeakStop[] stops;
        public string goal;
    }

    /// Flat-top hexes, size 1 (= 100 m), odd columns shifted north. Directions: 0 N, 1 NE, 2 SE, 3 S, 4 SW, 5 NW.
    public static class PeakGrid
    {
        public const float Sq3 = 1.7320508f;
        static readonly int[,] Even = { { 0, 1 }, { 1, 0 }, { 1, -1 }, { 0, -1 }, { -1, -1 }, { -1, 0 } };
        static readonly int[,] Odd = { { 0, 1 }, { 1, 1 }, { 1, 0 }, { 0, -1 }, { -1, 0 }, { -1, 1 } };
        public static void Neighbor(int c, int r, int d, out int nc, out int nr) { var t = (c & 1) == 1 ? Odd : Even; nc = c + t[d, 0]; nr = r + t[d, 1]; }
        public static Vector2 Center(int c, int r) { return new Vector2(1f + 1.5f * c, Sq3 * 0.5f + Sq3 * (r + 0.5f * (c & 1))); }
        public static void WorldToHex(float x, float z, out int c, out int r)
        {
            int c0 = Mathf.RoundToInt((x - 1f) / 1.5f); float best = float.MaxValue; c = c0; r = 0;
            for (int cc = c0 - 1; cc <= c0 + 1; cc++)
            {
                int r0 = Mathf.RoundToInt((z - Sq3 * 0.5f) / Sq3 - 0.5f * (cc & 1));
                for (int rr = r0 - 1; rr <= r0 + 1; rr++)
                {
                    Vector2 p = Center(cc, rr); float d = (p.x - x) * (p.x - x) + (p.y - z) * (p.y - z);
                    if (d < best) { best = d; c = cc; r = rr; }
                }
            }
        }
        public static int Distance(int c1, int r1, int c2, int r2)
        {
            int z1 = r1 - (c1 - (c1 & 1)) / 2, z2 = r2 - (c2 - (c2 & 1)) / 2; int dx = c2 - c1, dz = z2 - z1, dy = -dx - dz;
            return Mathf.Max(Mathf.Abs(dx), Mathf.Max(Mathf.Abs(dy), Mathf.Abs(dz)));
        }
        public static Vector2 Dir(int d) { float a = (90f - 60f * d) * Mathf.Deg2Rad; return new Vector2(Mathf.Cos(a), Mathf.Sin(a)); }
        public static float Hash(int n)
        {
            unchecked { uint x = (uint)n * 747796405u + 2891336453u; x = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u; x = (x >> 22) ^ x; return (x & 0xFFFFFF) / 16777216f; }
        }

        static Color C(int r, int g, int b) { return new Color(r / 255f, g / 255f, b / 255f, 1f); }
        static readonly float[] Stops = { 1500, 2000, 2400, 2750, 3200, 3800 };
        static readonly Color[] Cols = { C(112, 170, 82), C(128, 172, 86), C(150, 162, 96), C(142, 130, 110), C(130, 126, 126), C(146, 146, 152) };
        public static readonly Color Rock = C(118, 110, 104), Forest = C(50, 96, 56), Tree = C(34, 78, 44), Lake = C(66, 140, 204), River = C(74, 156, 226);
        public static readonly Color Snow = C(244, 247, 251), IceLow = C(190, 220, 240), IceHigh = C(238, 245, 252), IceSide = C(198, 222, 240), Ground = C(40, 46, 56);

        static Color Ramp(float v)
        {
            if (v <= Stops[0]) return Cols[0];
            for (int i = 1; i < Stops.Length; i++) if (v <= Stops[i]) return Color.Lerp(Cols[i - 1], Cols[i], (v - Stops[i - 1]) / (Stops[i] - Stops[i - 1]));
            return Cols[Cols.Length - 1];
        }

        /// Top colour from real data: glacier outline, forest, lake, altitude, and how steep the hex is (max drop to a neighbour, metres).
        public static Color Top(int e, int kind, int slope, int seed)
        {
            float j = 1f + (Hash(seed) - 0.5f) * 0.09f; Color c;
            if ((kind & 4) != 0) { c = Lake; j = 1f + (Hash(seed) - 0.5f) * 0.03f; }
            else if ((kind & 1) != 0) { c = Color.Lerp(IceLow, IceHigh, Mathf.InverseLerp(2700f, 3500f, e)); j = 1f + (Hash(seed) - 0.5f) * 0.04f; }
            else
            {
                c = (kind & 2) != 0 ? Forest : Ramp(e);
                float steep = Mathf.InverseLerp(150f, 330f, slope);
                if (e > 1900 && (kind & 2) == 0) c = Color.Lerp(c, Rock, steep * 0.85f);
                float snow = Mathf.InverseLerp(3350f, 3800f, e) * (1f - 0.45f * steep);
                c = Color.Lerp(c, Snow, snow);
            }
            return new Color(Mathf.Clamp01(c.r * j), Mathf.Clamp01(c.g * j), Mathf.Clamp01(c.b * j), 1f);
        }

        public static Color Side(Color top, int e, int kind)
        {
            if ((kind & 1) != 0) return IceSide;
            if ((kind & 4) != 0) return top;
            Color rock = Color.Lerp(Rock, new Color(0.50f, 0.50f, 0.54f), Mathf.InverseLerp(2600f, 4000f, e));
            return Color.Lerp(top, rock, (kind & 2) != 0 ? 0.45f : 0.72f);
        }

        public static string KindName(int e, int kind)
        {
            if ((kind & 1) != 0) return "Glacier";
            if ((kind & 4) != 0) return "Lake";
            if ((kind & 2) != 0) return "Forest";
            if (e >= 3800) return "Snow";
            if (e >= 2700) return "Rock";
            return "Meadow";
        }
    }
}
