"""Makes the dots of the Mac app's globe: rows of evenly spaced points on land.
Usage: python3 tools/make-land.py land-50m.json   (from https://cdn.jsdelivr.net/npm/world-atlas@2.0.2/land-50m.json)"""
import json, math, pathlib, struct, sys

STEP = 1.3  # degrees between dots
topo = json.load(open(sys.argv[1]))
(sx, sy), (tx, ty) = topo["transform"]["scale"], topo["transform"]["translate"]
arcs = []
for arc in topo["arcs"]:
    x = y = 0
    points = []
    for dx, dy in arc:
        x, y = x + dx, y + dy
        points.append((x * sx + tx, y * sy + ty))
    arcs.append(points)

edges = []
def polygons(g):
    if g["type"] == "GeometryCollection":
        for part in g["geometries"]: yield from polygons(part)
    elif g["type"] == "Polygon": yield g["arcs"]
    else: yield from g["arcs"]
for polygon in polygons(topo["objects"]["land"]):
    for ring in polygon:
        points = [p for i in ring for p in (arcs[i] if i >= 0 else arcs[~i][::-1])]
        edges += zip(points, points[1:])

out = bytearray()
for row in range(int(180 / STEP)):
    lat = -90 + STEP * (row + .5)
    crossings = sorted(x1 + (lat - y1) * (x2 - x1) / (y2 - y1) for (x1, y1), (x2, y2) in edges if (y1 > lat) != (y2 > lat))
    count = max(1, round(360 * math.cos(math.radians(lat)) / STEP))
    for i in range(count):
        lon = -180 + 360 * (i + .5) / count
        if sum(c < lon for c in crossings) % 2: out += struct.pack("<hh", round(lat * 10), round(lon * 10))
path = pathlib.Path(__file__).parent.parent / "src/V2Go.App/Assets/land.bin"
path.write_bytes(out)
print(len(out) // 4, "dots")
