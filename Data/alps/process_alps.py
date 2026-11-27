"""Hexpeak processing: terrarium tiles + OSM (villages, huts, peaks, glaciers, forest, water) -> hex grid for Unity.
Run:  python -I -X utf8 Data/alps/process_alps.py
"""
import json, math, os, sys, heapq
import numpy as np
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.abspath(__file__))
RAW = os.path.join(ROOT, "raw")
OUT = os.path.join(ROOT, "..", "..", "Assets", "Resources", "Hexpeak")
os.makedirs(OUT, exist_ok=True)
BBOX = dict(lon_min=7.60, lon_max=7.92, lat_min=45.90, lat_max=46.075)
ZOOM = 12
M_PER_UNIT = 100.0          # hex size (centre to corner) = 100 m, so a hex is 200 m across
SQ3 = math.sqrt(3.0)

def tile_xy(lon, lat, z=ZOOM):
    n = 2 ** z; x = (lon + 180.0) / 360.0 * n; r = math.radians(lat)
    return x, (1.0 - math.log(math.tan(r) + 1.0 / math.cos(r)) / math.pi) / 2.0 * n

fx0, fy0 = tile_xy(BBOX["lon_min"], BBOX["lat_max"]); fx1, fy1 = tile_xy(BBOX["lon_max"], BBOX["lat_min"])
tx0, ty0, tx1, ty1 = int(fx0), int(fy0), int(fx1), int(fy1)
mos = np.zeros(((ty1 - ty0 + 1) * 256, (tx1 - tx0 + 1) * 256), dtype=np.float32); ntiles = 0
for ty in range(ty0, ty1 + 1):
    for tx in range(tx0, tx1 + 1):
        im = np.asarray(Image.open(os.path.join(RAW, "tiles", "%d_%d_%d.png" % (ZOOM, tx, ty))).convert("RGB"), dtype=np.float32)
        mos[(ty - ty0) * 256:(ty - ty0 + 1) * 256, (tx - tx0) * 256:(tx - tx0 + 1) * 256] = im[:, :, 0] * 256.0 + im[:, :, 1] + im[:, :, 2] / 256.0 - 32768.0
        ntiles += 1
px0 = int(round((fx0 - tx0) * 256)); px1 = int(round((fx1 - tx0) * 256)); py0 = int(round((fy0 - ty0) * 256)); py1 = int(round((fy1 - ty0) * 256))
elev = mos[py0:py1, px0:px1]; H, W = elev.shape
lat_mid = (BBOX["lat_min"] + BBOX["lat_max"]) / 2
mpp = 40075016.686 * math.cos(math.radians(lat_mid)) / (256 * 2 ** ZOOM)
print("mosaic", mos.shape, "crop", (W, H), "m/px %.1f" % mpp, "min/max", float(elev.min()), float(elev.max()))
def ll2px(lon, lat):
    x, y = tile_xy(lon, lat); return (x - tx0) * 256 - px0, (y - ty0) * 256 - py0

emin_img, emax_img = float(elev.min()), float(elev.max())
g = 0.06 + 0.94 * np.clip((elev - emin_img) / (emax_img - emin_img), 0, 1) ** 0.85
Image.fromarray((g * 255).astype(np.uint8)).resize((W * 2, H * 2), Image.BICUBIC).save(os.path.join(OUT, "heightmap.png"))

# ---- hex grid (flat-top, odd columns shifted north, row 0 = south)
world_w = W * mpp / M_PER_UNIT; ppu = W / world_w
cols = int((world_w - 2.0) / 1.5) + 1
rows = int(H / ppu / SQ3 - 0.5)
def center(c, r): return 1.0 + 1.5 * c, SQ3 * 0.5 + SQ3 * (r + 0.5 * (c & 1))
def w2px(x, z): return x * ppu, H - z * ppu
def px2w(px, py): return px / ppu, (H - py) / ppu
def w2hex(x, z):
    c0 = int(round((x - 1.0) / 1.5)); best = None
    for c in (c0 - 1, c0, c0 + 1):
        r0 = int(round((z - SQ3 * 0.5) / SQ3 - 0.5 * (c & 1)))
        for r in (r0 - 1, r0, r0 + 1):
            cx, cz = center(c, r); d = (cx - x) ** 2 + (cz - z) ** 2
            if best is None or d < best[0]: best = (d, c, r)
    return best[1], best[2]
def ll2hex(lon, lat):
    px, py = ll2px(lon, lat); return w2hex(*px2w(px, py))
EVEN = [(0, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0)]; ODD = [(0, 1), (1, 1), (1, 0), (0, -1), (-1, 0), (-1, 1)]
def nbrs(c, r):
    for d, (dc, dr) in enumerate(ODD if c & 1 else EVEN): yield d, c + dc, r + dr
def inb(c, r): return 0 <= c < cols and 0 <= r < rows

# ---- OSM area masks (real outlines) drawn at heightmap resolution
def rings_from(el):
    outs, ins = [], []
    if el["type"] == "way" and "geometry" in el:
        outs.append([(p["lon"], p["lat"]) for p in el["geometry"]])
    elif el["type"] == "relation":
        segs = {"outer": [], "inner": []}
        for m in el.get("members", []):
            if m.get("type") == "way" and "geometry" in m:
                segs["inner" if m.get("role") == "inner" else "outer"].append([(p["lon"], p["lat"]) for p in m["geometry"] if p])
        for role, dst in (("outer", outs), ("inner", ins)):
            pool = [s for s in segs[role] if len(s) >= 2]
            while pool:
                ring = pool.pop(0); grew = True
                while ring[0] != ring[-1] and grew:
                    grew = False
                    for i, s in enumerate(pool):
                        if s[0] == ring[-1]: ring += s[1:]; pool.pop(i); grew = True; break
                        if s[-1] == ring[-1]: ring += s[-2::-1]; pool.pop(i); grew = True; break
                        if s[-1] == ring[0]: ring = s[:-1] + ring; pool.pop(i); grew = True; break
                        if s[0] == ring[0]: ring = s[:0:-1] + ring; pool.pop(i); grew = True; break
                dst.append(ring)
    return outs, ins
def mask_of(elements):
    im = Image.new("L", (W, H), 0); d = ImageDraw.Draw(im); n = 0
    for el in elements:
        outs, ins = rings_from(el)
        for ring in outs:
            if len(ring) >= 3: d.polygon([ll2px(*p) for p in ring], fill=1); n += 1
        for ring in ins:
            if len(ring) >= 3: d.polygon([ll2px(*p) for p in ring], fill=0)
    return np.asarray(im, dtype=np.float32), n
def load(name):
    p = os.path.join(RAW, name)
    return json.load(open(p, encoding="utf-8"))["elements"] if os.path.exists(p) else []
gl = load("osm_glaciers.json"); land = load("osm_land.json")
tag = lambda e, k: e.get("tags", {}).get(k)
m_gl, n_gl = mask_of(gl)
m_wa, n_wa = mask_of([e for e in land if tag(e, "natural") == "water"])
m_wo, n_wo = mask_of([e for e in land if tag(e, "natural") == "wood" or tag(e, "landuse") == "forest"])
print("polygons: glacier", n_gl, "water", n_wa, "wood", n_wo)

E = np.zeros((rows, cols), dtype=np.int32); K = np.zeros((rows, cols), dtype=np.int32); EMAX = np.zeros((rows, cols), dtype=np.int32)
rad = 0.9 * ppu; yy, xx = np.mgrid[0:H, 0:W]
for r in range(rows):
    for c in range(cols):
        cx, cz = center(c, r); px, py = w2px(cx, cz)
        x0 = max(0, int(px - rad)); x1 = min(W, int(px + rad) + 1); y0 = max(0, int(py - rad)); y1 = min(H, int(py + rad) + 1)
        m = ((xx[y0:y1, x0:x1] - px) ** 2 + (yy[y0:y1, x0:x1] - py) ** 2) <= rad * rad
        if not m.any(): m = np.ones_like(m)
        v = elev[y0:y1, x0:x1][m]
        E[r, c] = int(round(float(v.mean()))); EMAX[r, c] = int(round(float(v.max())))
        k = 0
        if m_gl[y0:y1, x0:x1][m].mean() >= 0.5: k |= 1
        elif m_wa[y0:y1, x0:x1][m].mean() >= 0.5: k |= 4
        elif m_wo[y0:y1, x0:x1][m].mean() >= 0.5: k |= 2
        K[r, c] = k
print("grid", cols, rows, cols * rows, "elev", int(E.min()), int(E.max()), "glacier", int((K & 1 > 0).sum()), "forest", int((K & 2 > 0).sum()), "lake", int((K & 4 > 0).sum()))

# ---- points: villages, huts, peaks
pts = load("osm_points.json")
def num(s):
    try: return float(str(s).replace(",", ".").replace("m", "").strip().split()[0])
    except Exception: return None
places, huts, peaks = [], [], []
for e in pts:
    t = e.get("tags", {}); name = t.get("name")
    lat = e.get("lat", (e.get("center") or {}).get("lat")); lon = e.get("lon", (e.get("center") or {}).get("lon"))
    if not name or lat is None: continue
    c, r = ll2hex(lon, lat)
    if not inb(c, r): continue
    ele = num(t.get("ele"))
    if t.get("place") in ("town", "village", "hamlet"):
        pop = num(t.get("population")); places.append(dict(name=name, kind=t["place"], pop=int(pop) if pop else 0, c=c, r=r, ele=int(E[r, c]), lat=round(lat, 5), lon=round(lon, 5)))
    elif t.get("tourism") in ("alpine_hut", "wilderness_hut"):
        huts.append(dict(name=name, kind=t["tourism"], c=c, r=r, ele=int(round(ele)) if ele else int(E[r, c]), lat=round(lat, 5), lon=round(lon, 5)))
    elif t.get("natural") == "peak" and ele:
        peaks.append(dict(name=name, c=c, r=r, ele=int(round(ele)), dem=int(E[r, c]), lat=round(lat, 5), lon=round(lon, 5)))
# one peak per hex (the highest), peaks sorted by height
peaks.sort(key=lambda p: -p["ele"]); seen = set(); pk = []
for p in peaks:
    if (p["c"], p["r"]) in seen: continue
    seen.add((p["c"], p["r"])); pk.append(p)
peaks = pk
seen = set(); hh = []
for h in huts:
    if (h["c"], h["r"]) in seen: continue
    seen.add((h["c"], h["r"])); hh.append(h)
huts = hh
print("places", len(places), "huts", len(huts), "peaks", len(peaks))
# the summit hex of a named peak stands at its surveyed height (OSM ele) when the hex mean is lower
for p in peaks:
    if p["ele"] > E[p["r"], p["c"]] and p["ele"] - EMAX[p["r"], p["c"]] < 400:
        E[p["r"], p["c"]] = p["ele"]; K[p["r"], p["c"]] &= ~6

# ---- rivers and streams (named), as links between neighbouring hexes
RV = np.zeros((rows, cols), dtype=np.int32); water_names = {}
def link(a, b):
    for d, c2, r2 in nbrs(*a):
        if (c2, r2) == b: RV[a[1], a[0]] |= 1 << d; RV[b[1], b[0]] |= 1 << ((d + 3) % 6); return
def km(a, b):
    la = math.radians((a["lat"] + b["lat"]) / 2); return math.hypot((a["lon"] - b["lon"]) * math.cos(la) * 111.32, (a["lat"] - b["lat"]) * 110.57)
ww = [w for w in load("osm_water.json") if w.get("type") == "way" and "geometry" in w]
for w in ww:
    n = tag(w, "name"); L = sum(km(w["geometry"][i], w["geometry"][i + 1]) for i in range(len(w["geometry"]) - 1))
    water_names.setdefault(n, [0.0, tag(w, "waterway"), []]); water_names[n][0] += L; water_names[n][2].append(w)
kept = {n: v for n, v in water_names.items() if v[1] == "river" or v[0] >= 3.0}
for n, (L, kind, ways) in kept.items():
    for w in ways:
        prev = None; geo = w["geometry"]
        for i in range(len(geo) - 1):
            ax, ay = ll2px(geo[i]["lon"], geo[i]["lat"]); bx, by = ll2px(geo[i + 1]["lon"], geo[i + 1]["lat"])
            steps = max(1, int(math.hypot(bx - ax, by - ay) / (0.2 * ppu)))
            for s in range(steps + 1):
                t = s / steps; h = w2hex(*px2w(ax + (bx - ax) * t, ay + (by - ay) * t))
                if not inb(*h): prev = None; continue
                if h != prev:
                    if prev is not None: link(prev, h)
                    prev = h
RV[(K & 5) > 0] = 0
river_list = sorted(((n, round(v[0], 1), v[1]) for n, v in kept.items()), key=lambda t: -t[1])
print("water", len(kept), "river hexes", int((RV > 0).sum()), river_list[:8])

# ---- the climb: Zermatt -> Hoernlihuette -> Matterhorn summit, checked against the game's rules
def find(lst, *starts):
    for s in starts:
        for x in lst:
            if x["name"].lower().startswith(s.lower()): return x
    return None
zermatt = find(places, "Zermatt"); hoernli = find(huts, "Hörnli", "Hoernli", "Berghaus Matterhorn"); matter = find(peaks, "Matterhorn", "Cervin", "Monte Cervino")
print("zermatt", zermatt, "\nhoernli", hoernli, "\nmatterhorn", matter)
GL_EXTRA = 3
def step_cost(c, r, c2, r2, coef, wall):
    d = int(E[r2, c2]) - int(E[r, c])
    if abs(d) > wall or (K[r2, c2] & 4): return 0
    if d > 20: k = int(round(2 + coef * d + coef / 2400.0 * d * d))
    elif d < -20: k = 1
    else: k = 2
    return k + (GL_EXTRA if K[r2, c2] & 1 else 0)
def bottleneck(src, dst):          # the smallest "highest single step" over all paths
    best = {src: 0}; heap = [(0, src)]
    while heap:
        b, u = heapq.heappop(heap)
        if u == dst: return b
        if b > best.get(u, 1e9): continue
        for d, c2, r2 in nbrs(*u):
            if not inb(c2, r2) or K[r2, c2] & 4: continue
            nb = max(b, abs(int(E[r2, c2]) - int(E[u[1], u[0]])))
            if nb < best.get((c2, r2), 1e9): best[(c2, r2)] = nb; heapq.heappush(heap, (nb, (c2, r2)))
    return None
def dijkstra(src, coef, wall, limit):
    dist = {src: 0}; prev = {}; heap = [(0, src)]
    while heap:
        d0, u = heapq.heappop(heap)
        if d0 > dist.get(u, 1e9): continue
        for d, c2, r2 in nbrs(*u):
            if not inb(c2, r2): continue
            k = step_cost(u[0], u[1], c2, r2, coef, wall)
            if not k or d0 + k > limit: continue
            if d0 + k < dist.get((c2, r2), 1e9): dist[(c2, r2)] = d0 + k; prev[(c2, r2)] = u; heapq.heappush(heap, (d0 + k, (c2, r2)))
    return dist, prev
route, stops, rules = [], [], {}
if zermatt and hoernli and matter:
    zh, hh_, mh = (zermatt["c"], zermatt["r"]), (hoernli["c"], hoernli["r"]), (matter["c"], matter["r"])
    b1, b2 = bottleneck(zh, hh_), bottleneck(hh_, mh)
    wall = int(max(300, math.ceil((max(b1, b2) + 5) / 10.0) * 10))
    print("steepest unavoidable step: to hut", b1, "to summit", b2, "-> wall limit", wall)
    shelters = {}
    for p in places: shelters[(p["c"], p["r"])] = p["name"]
    for h in huts: shelters[(h["c"], h["r"])] = h["name"]
    LIMIT = 96
    for coef in (0.06, 0.055, 0.05, 0.045, 0.04, 0.035, 0.03, 0.025, 0.02):
        legs = {}
        def leg(a):
            if a not in legs: legs[a] = dijkstra(a, coef, wall, LIMIT)
            return legs[a]
        def chain(src, dst):       # cheapest chain of legs through shelters, every leg within one stamina bar
            dist = {src: 0}; prev = {}; heap = [(0, src)]
            while heap:
                d0, u = heapq.heappop(heap)
                if u == dst: break
                if d0 > dist.get(u, 1e9): continue
                dd, _ = leg(u)
                for v in list(shelters.keys()) + [dst]:
                    if v == u or v not in dd: continue
                    if d0 + dd[v] < dist.get(v, 1e9): dist[v] = d0 + dd[v]; prev[v] = u; heapq.heappush(heap, (d0 + dd[v], v))
            if dst not in dist: return None
            seq = [dst]
            while seq[-1] != src: seq.append(prev[seq[-1]])
            return seq[::-1]
        s1 = chain(zh, hh_)
        s2 = [hh_, mh] if (s1 and mh in leg(hh_)[0]) else None      # the summit push is one leg, straight up from the hut
        print("coef", coef, "chain", None if not s1 else [shelters.get(x, "?") for x in s1], None if not s2 else [shelters.get(x, "SUMMIT") for x in s2])
        if s1 and s2:
            seq = s1 + s2[1:]; route = [seq[0]]; stops = [dict(i=0, name=shelters[seq[0]])]; leg_costs = []
            for a, b in zip(seq, seq[1:]):
                dd, pv = leg(a); path = [b]
                while path[-1] != a: path.append(pv[path[-1]])
                route += path[::-1][1:]; leg_costs.append(int(dd[b]))
                stops.append(dict(i=len(route) - 1, name=shelters.get(b, matter["name"])))
            rules = dict(coef=coef, wall=wall, glacierExtra=GL_EXTRA, legCosts=leg_costs)
            print("route steps", len(route) - 1, "leg costs", leg_costs, "stops", [s["name"] for s in stops])
            break

elev_min = int(E.min())
out = dict(cols=cols, rows=rows, zoom=ZOOM, mPerUnit=M_PER_UNIT, elevMin=elev_min, elevMax=int(E.max()),
           lonMin=BBOX["lon_min"], lonMax=BBOX["lon_max"], latMin=BBOX["lat_min"], latMax=BBOX["lat_max"], worldW=round(world_w, 3), worldH=round(H / ppu, 3),
           coef=rules.get("coef", 0.05), wall=rules.get("wall", 400), glacierExtra=GL_EXTRA,
           e=[int(v) for v in E.flatten()], k=[int(v) for v in K.flatten()], rv=[int(v) for v in RV.flatten()],
           places=places, huts=huts, peaks=peaks[:60], route=[c + r * cols for c, r in route], stops=stops,
           goal=(matter or {}).get("name", "Matterhorn"), goalEle=(matter or {}).get("ele", 4478))
json.dump(out, open(os.path.join(OUT, "map.json"), "w", encoding="utf-8"), ensure_ascii=False, separators=(",", ":"))
stats = dict(tiles=ntiles, tile_range=[tx0, tx1, ty0, ty1], mosaic=[int(mos.shape[1]), int(mos.shape[0])], heightmap=[W, H], m_per_px=mpp,
             elev_min=emin_img, elev_max=emax_img, cols=cols, rows=rows, hexes=cols * rows, hex_elev=[int(E.min()), int(E.max())],
             glacier_hexes=int((K & 1 > 0).sum()), forest_hexes=int((K & 2 > 0).sum()), lake_hexes=int((K & 4 > 0).sum()), river_hexes=int((RV > 0).sum()),
             polygons=dict(glacier=n_gl, water=n_wa, wood=n_wo), waters=river_list, places=places, huts=huts, peaks=peaks[:60], rules=rules, stops=stops, route_steps=max(0, len(route) - 1),
             zermatt=zermatt, hoernli=hoernli, matterhorn=matter)
json.dump(stats, open(os.path.join(ROOT, "process_stats.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
prev = np.zeros((rows, cols, 3), dtype=np.uint8)
for r in range(rows):
    for c in range(cols):
        e = E[r, c]; k = K[r, c]; t = (e - elev_min) / max(1, E.max() - elev_min)
        col = (225, 240, 250) if k & 1 else (60, 120, 220) if k & 4 else (40, 100, 50) if k & 2 else (int(110 + 120 * t), int(150 - 20 * t + 90 * t * t), int(90 + 140 * t * t))
        if RV[r, c]: col = (40, 120, 255)
        prev[rows - 1 - r, c] = col
for c, r in route: prev[rows - 1 - r, c] = (255, 0, 0)
for p in places: prev[rows - 1 - p["r"], p["c"]] = (255, 0, 255)
for h in huts: prev[rows - 1 - h["r"], h["c"]] = (255, 160, 0)
Image.fromarray(prev).resize((cols * 6, int(rows * 6 * SQ3 / 1.5)), Image.NEAREST).save(os.path.join(ROOT, "preview.png"))
print("ok")
