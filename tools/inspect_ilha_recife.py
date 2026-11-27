#!/usr/bin/env python3
"""
Inspeciona e cataloga toda a planta urbana da Ilha do Recife (Bairro do Recife):
- Todas as ruas, avenidas, travessas, praças, pontes e cais com dimensões (comprimento, tipo, pavimento, faixas)
- Todos os edifícios catalogados (nome, endereço, numeração, gabarito/andares, altura, área, largura x profundidade, coordenadas em metros a partir do Marco Zero)
- Todos os pontos de interesse / comércios / órgãos públicos / monumentos
"""
import json
import math
from collections import defaultdict

with open("/Users/kevenwilliam2015gmail.com/.gemini/antigravity/brain/42879dad-d0a7-464c-a12e-ccfe3471728d/scratch/osm_ilha_completa.json") as f:
    data = json.load(f)

elements = data.get("elements", [])
nodes = {e["id"]: e for e in elements if e["type"] == "node"}
ways = {e["id"]: e for e in elements if e["type"] == "way"}
relations = [e for e in elements if e["type"] == "relation"]

LAT0, LON0 = -8.0631502, -34.8711387
M_PER_LAT = 110574.0
M_PER_LON = 111320.0 * math.cos(math.radians(LAT0))

def to_xy(lat, lon):
    return (lon - LON0) * M_PER_LON, (LAT0 - lat) * M_PER_LAT

# Filter approximately to Ilha do Recife (lon > -34.8758 or bridges connected to it)
def is_in_ilha(lat, lon):
    # South of -8.0665 is Brasília Teimosa / Santo Antônio; West of river Capibaribe is Santo Antônio / São José
    if lat < -8.0668 or lat > -8.0510:
        return False
    # River Capibaribe boundary roughly from (-8.0650, -34.8740) to (-8.0550, -34.8745)
    if lon < -34.8755:
        return False
    return True

# 1. Ruas
street_map = {}
for w in ways.values():
    tags = w.get("tags", {})
    if "highway" in tags and "name" in tags:
        nds = [nodes[nid] for nid in w.get("nodes", []) if nid in nodes]
        if not nds or not any(is_in_ilha(n["lat"], n["lon"]) for n in nds):
            continue
        name = tags["name"]
        hw = tags["highway"]
        length = 0.0
        xs, zs = [], []
        for i in range(len(nds)-1):
            x1, z1 = to_xy(nds[i]["lat"], nds[i]["lon"])
            x2, z2 = to_xy(nds[i+1]["lat"], nds[i+1]["lon"])
            length += math.hypot(x2-x1, z2-z1)
            xs.extend([x1, x2])
            zs.extend([z1, z2])
        if name not in street_map:
            street_map[name] = {
                "type": hw,
                "length_m": 0.0,
                "segments": 0,
                "lanes": tags.get("lanes"),
                "surface": tags.get("surface"),
                "width": tags.get("width"),
                "xs": [],
                "zs": []
            }
        street_map[name]["length_m"] += length
        street_map[name]["segments"] += 1
        street_map[name]["xs"].extend(xs)
        street_map[name]["zs"].extend(zs)
        if tags.get("surface") and not street_map[name]["surface"]:
            street_map[name]["surface"] = tags.get("surface")
        if tags.get("lanes") and not street_map[name]["lanes"]:
            street_map[name]["lanes"] = tags.get("lanes")

print(f"=== LOGRADOUROS DA ILHA DO RECIFE ({len(street_map)} ruas/avenidas/pontes) ===")
for name, info in sorted(street_map.items()):
    cx = sum(info["xs"])/len(info["xs"]) if info["xs"] else 0
    cz = sum(info["zs"])/len(info["zs"]) if info["zs"] else 0
    dist_mz = math.hypot(cx, cz)
    print(f"- {name:42s} | Extensão: {info['length_m']:6.1f}m | Tipo: {info['type']:13s} | Piso: {str(info['surface']):12s} | Faixas: {str(info['lanes']):3s} | Dist. Marco Zero: {dist_mz:5.0f}m")

# 2. Edifícios com nome, endereço ou atributos
print("\n=== EDIFÍCIOS E CONSTRUÇÕES IDENTIFICADAS NA ILHA DO RECIFE ===")
bldg_list = []
for w in ways.values():
    tags = w.get("tags", {})
    if "building" not in tags and "historic" not in tags and "tourism" not in tags and "amenity" not in tags:
        continue
    nds = [nodes[nid] for nid in w.get("nodes", []) if nid in nodes]
    if len(nds) < 3 or not any(is_in_ilha(n["lat"], n["lon"]) for n in nds):
        continue
    pts = [to_xy(n["lat"], n["lon"]) for n in nds]
    xs = [p[0] for p in pts]
    zs = [p[1] for p in pts]
    cx = sum(xs)/len(xs)
    cz = sum(zs)/len(zs)
    w_m = max(xs) - min(xs)
    d_m = max(zs) - min(zs)
    # Polygon area via shoelace
    area = 0.0
    for i in range(len(pts)-1):
        area += pts[i][0]*pts[i+1][1] - pts[i+1][0]*pts[i][1]
    area = abs(area) * 0.5
    
    # Check if any node inside or on this way has a name or address
    node_names = []
    node_housenumbers = []
    node_streets = []
    for nid in w.get("nodes", []):
        nt = nodes.get(nid, {}).get("tags", {})
        if "name" in nt: node_names.append(nt["name"])
        if "addr:housenumber" in nt: node_housenumbers.append(nt["addr:housenumber"])
        if "addr:street" in nt: node_streets.append(nt["addr:street"])

    name = tags.get("name") or tags.get("Alt_name") or tags.get("old_name") or (node_names[0] if node_names else None)
    street = tags.get("addr:street") or (node_streets[0] if node_streets else None)
    num = tags.get("addr:housenumber") or (node_housenumbers[0] if node_housenumbers else None)
    levels = tags.get("building:levels")
    height = tags.get("height")
    btype = tags.get("building", tags.get("amenity", tags.get("tourism", tags.get("historic", "yes"))))
    
    bldg_list.append({
        "id": w["id"],
        "name": name,
        "street": street,
        "num": num,
        "levels": levels,
        "height": height,
        "type": btype,
        "cx": cx,
        "cz": cz,
        "dist": math.hypot(cx, cz),
        "w_m": w_m,
        "d_m": d_m,
        "area_m2": area,
        "tags": tags
    })

print(f"Total de polígonos de edificações/locais na Ilha do Recife: {len(bldg_list)}")
named_bldgs = [b for b in bldg_list if b["name"] or b["num"] or b["street"]]
print(f"Edificações com Nome e/ou Numeração explícita no OSM: {len(named_bldgs)}\n")

for b in sorted(named_bldgs, key=lambda x: x["dist"]):
    addr = f"{b['street'] or ''}, {b['num'] or 's/n'}".strip(", ")
    lvl = f"{b['levels']} andares" if b['levels'] else (f"{b['height']}m" if b['height'] else "s/gabarito")
    print(f"[{b['dist']:5.0f}m do MZ] ({b['cx']:+6.0f}m, {b['cz']:+6.0f}m) | {str(b['name'] or '(Sem nome)'):45s} | End: {addr:35s} | Dim: {b['w_m']:4.0f}x{b['d_m']:4.0f}m ({b['area_m2']:6.0f}m²) | {lvl}")

# 3. Also check standalone POI nodes with names/addresses in Ilha do Recife
print("\n=== PONTOS / ENDEREÇOS / COMÉRCIOS / MONUMENTOS (NODES) NA ILHA DO RECIFE ===")
poi_nodes = []
for n in nodes.values():
    nt = n.get("tags", {})
    if ("name" in nt or "addr:housenumber" in nt or "historic" in nt) and is_in_ilha(n["lat"], n["lon"]):
        cx, cz = to_xy(n["lat"], n["lon"])
        poi_nodes.append({
            "id": n["id"],
            "name": nt.get("name", ""),
            "street": nt.get("addr:street", ""),
            "num": nt.get("addr:housenumber", ""),
            "type": nt.get("amenity") or nt.get("tourism") or nt.get("shop") or nt.get("office") or nt.get("historic") or "local",
            "cx": cx,
            "cz": cz,
            "dist": math.hypot(cx, cz),
            "tags": nt
        })

for p in sorted(poi_nodes, key=lambda x: x["dist"])[:120]:
    addr = f"{p['street']}, {p['num']}".strip(", ")
    print(f"[{p['dist']:5.0f}m do MZ] ({p['cx']:+6.0f}m, {p['cz']:+6.0f}m) | {p['name']:42s} | Tipo: {str(p['type']):16s} | End: {addr}")

