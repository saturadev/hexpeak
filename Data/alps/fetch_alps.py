"""Hexpeak data fetch: Zermatt / Matterhorn / Monte Rosa. Free open data, no keys.
Run:  python -I -X utf8 Data/alps/fetch_alps.py
"""
import json, math, os, time, urllib.request, urllib.parse

ROOT = os.path.dirname(os.path.abspath(__file__))
RAW = os.path.join(ROOT, "raw"); TILES = os.path.join(RAW, "tiles")
os.makedirs(TILES, exist_ok=True)
BBOX = dict(lon_min=7.60, lon_max=7.92, lat_min=45.90, lat_max=46.075)
ZOOM = 12
TILE_URL = "https://s3.amazonaws.com/elevation-tiles-prod/terrarium/{z}/{x}/{y}.png"
OVERPASS = ["https://overpass-api.de/api/interpreter", "https://overpass.kumi.systems/api/interpreter", "https://overpass.private.coffee/api/interpreter"]
UA = {"User-Agent": "hexpeak-data-fetch/1.0"}
B = "%s,%s,%s,%s" % (BBOX["lat_min"], BBOX["lon_min"], BBOX["lat_max"], BBOX["lon_max"])

Q = {
 "osm_points.json": '[out:json][timeout:60];(node["place"~"^(town|village|hamlet)$"](%s);nwr["tourism"~"^(alpine_hut|wilderness_hut)$"](%s);node["natural"="peak"]["name"](%s););out center;' % (B, B, B),
 "osm_glaciers.json": '[out:json][timeout:120];(way["natural"="glacier"](%s);relation["natural"="glacier"](%s););out geom;' % (B, B),
 "osm_land.json": '[out:json][timeout:120];(way["natural"="water"](%s);relation["natural"="water"](%s);way["natural"="wood"](%s);relation["natural"="wood"](%s);way["landuse"="forest"](%s);relation["landuse"="forest"](%s););out geom;' % (B, B, B, B, B, B),
 "osm_water.json": '[out:json][timeout:60];way["waterway"~"^(river|stream)$"]["name"](%s);out geom;' % B,
}

def tile_xy(lon, lat, z):
    n = 2 ** z; x = (lon + 180.0) / 360.0 * n; r = math.radians(lat)
    return x, (1.0 - math.log(math.tan(r) + 1.0 / math.cos(r)) / math.pi) / 2.0 * n

def get(url, data=None, timeout=120):
    with urllib.request.urlopen(urllib.request.Request(url, data=data, headers=UA), timeout=timeout) as r: return r.read()

info = dict(bbox=BBOX, zoom=ZOOM, tile_url=TILE_URL, queries=Q, results={})
x0, y0 = tile_xy(BBOX["lon_min"], BBOX["lat_max"], ZOOM); x1, y1 = tile_xy(BBOX["lon_max"], BBOX["lat_min"], ZOOM)
n = 0
for y in range(int(y0), int(y1) + 1):
    for x in range(int(x0), int(x1) + 1):
        p = os.path.join(TILES, "%d_%d_%d.png" % (ZOOM, x, y))
        if not os.path.exists(p) or os.path.getsize(p) < 100: open(p, "wb").write(get(TILE_URL.format(z=ZOOM, x=x, y=y)))
        n += 1
info["tiles"] = dict(count=n, x=[int(x0), int(x1)], y=[int(y0), int(y1)])
print("tiles", n, flush=True)
for name, q in Q.items():
    p = os.path.join(RAW, name)
    if os.path.exists(p) and os.path.getsize(p) > 200: info["results"][name] = "cached"; print(name, "cached", flush=True); continue
    done = None
    for attempt in range(3):
        for ep in OVERPASS:
            try:
                b = get(ep, data=urllib.parse.urlencode({"data": q}).encode(), timeout=100)
                j = json.loads(b)
                if "elements" in j and (len(j["elements"]) > 0 or "remark" not in j):
                    open(p, "wb").write(b); done = dict(endpoint=ep, elements=len(j["elements"])); break
            except Exception as e:
                print("  fail", name, ep, str(e)[:80], flush=True)
        if done: break
        time.sleep(5)
    info["results"][name] = done or "FAILED"
    print(name, done, flush=True)
json.dump(info, open(os.path.join(RAW, "fetch_info.json"), "w"), indent=1)
print("fetch done", flush=True)
