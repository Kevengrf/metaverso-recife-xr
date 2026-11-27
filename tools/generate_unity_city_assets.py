#!/usr/bin/env python3
"""
Gera o banco de dados 3D unificado para o Unity 6 (`Assets/Recife3D/city_database_unity.json`)
em coordenadas Left-Handed reais 1:1 do Unity:
  +X = Leste (Direita olhando para o Norte — direção Porto / Brennand)
  -X = Oeste (Esquerda olhando para o Norte — direção Av. Rio Branco / Rio Capibaribe)
  +Z = Norte (Frente — direção Caixa Cultural, Rua do Bom Jesus, Praça do Arsenal, Forte do Brum)
  -Z = Sul (Costas — direção Armazéns 12-14, Marquês de Olinda, Madre de Deus, Paço Alfândega)
  +Y = Altura em metros (Escala 1:1 real LiDAR MDS)

Cada um dos 463 edifícios recebe:
- Seus metadados completos (OSM + IPTU 2026 + LiDAR Prefeitura)
- Seu polígono de base exato em metros [x, z]
- Seus sub-volumes LiDAR 3D (cúpulas, torres, escalonamentos de telhado)
- Sua paleta de cores arquitetônica real baseada nas referências do Street View
"""
import json
import math
import hashlib

BASE_SCRATCH = "/Users/kevenwilliam2015gmail.com/.gemini/antigravity/brain/42879dad-d0a7-464c-a12e-ccfe3471728d/scratch"
DADOS_DIR = f"{BASE_SCRATCH}/dados_recife"
PLANTA_JSON = "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/assets/planta_completa_ilha_recife.json"
OUT_UNITY_JSON = "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/RecifeVR_Unity/Assets/Recife3D/city_database_unity.json"

LAT0, LON0 = -8.0631502, -34.8711387
M_PER_LAT = 110574.0
M_PER_LON = 111320.0 * math.cos(math.radians(LAT0))

def to_unity_xz(lat, lon):
    ux = (lon - LON0) * M_PER_LON
    uz = (lat - LAT0) * M_PER_LAT  # +Z = North!
    return round(ux, 2), round(uz, 2)

with open(PLANTA_JSON, encoding="utf-8") as f:
    planta = json.load(f)

with open(f"{DADOS_DIR}/edificacoes_3d_ilha_recife.geojson", encoding="utf-8") as f:
    lidar_features = json.load(f)["features"]

with open(f"{BASE_SCRATCH}/osm_ilha_completa.json", encoding="utf-8") as f:
    osm_elements = json.load(f)["elements"]

osm_nodes = {e["id"]: e for e in osm_elements if e["type"] == "node"}
osm_ways = {e["id"]: e for e in osm_elements if e["type"] == "way"}

def point_in_poly(x, z, poly):
    inside = False
    n = len(poly)
    p1x, p1z = poly[0]
    for i in range(1, n + 1):
        p2x, p2z = poly[i % n]
        if z > min(p1z, p2z):
            if z <= max(p1z, p2z):
                if x <= max(p1x, p2x):
                    if p1z != p2z:
                        xinters = (z - p1z) * (p2x - p1x) / (p2z - p1z) + p1x
                    if p1x == p2x or x <= xinters:
                        inside = not inside
        p1x, p1z = p2x, p2z
    return inside

# Convert LiDAR volumes to Unity XZ (+X East, +Z North)
lidar_vols = []
for feat in lidar_features:
    p = feat["properties"]
    coords = feat["geometry"]["coordinates"][0][0]
    pts_xz = [list(to_unity_xz(c[1], c[0])) for c in coords]
    # Remove duplicate closing point if present
    if len(pts_xz) > 3 and pts_xz[0] == pts_xz[-1]:
        pts_xz = pts_xz[:-1]
    if len(pts_xz) < 3:
        continue
    cx = sum(pt[0] for pt in pts_xz) / len(pts_xz)
    cz = sum(pt[1] for pt in pts_xz) / len(pts_xz)
    lidar_vols.append({
        "objectid": int(p.get("OBJECTID") or 0),
        "quadra": int(p.get("QUADRA_OFICIAL") or 0),
        "lote": int(p.get("LOTE_OFICIAL") or 0),
        "mds_height_m": round(float(p.get("MDS") or 0), 2),
        "mdt_ground_m": round(float(p.get("MDT") or 0), 2),
        "area_m2": round(float(p.get("DB2GSE.ST_Area(SHAPE)") or 0), 1),
        "cx": round(cx, 2),
        "cz": round(cz, 2),
        "poly_xz": pts_xz
    })

# Real-world architectural color palette assignment
COLONIAL_PALETTE = [
    ([0.92, 0.74, 0.36], [0.97, 0.96, 0.92], [0.58, 0.28, 0.18]),  # Ocre Solar
    ([0.85, 0.48, 0.44], [0.97, 0.95, 0.92], [0.55, 0.26, 0.18]),  # Rosa Colonial
    ([0.24, 0.62, 0.52], [0.96, 0.96, 0.94], [0.52, 0.25, 0.16]),  # Verde Esmeralda
    ([0.28, 0.54, 0.78], [0.97, 0.97, 0.95], [0.54, 0.26, 0.18]),  # Azul Ultramar
    ([0.88, 0.56, 0.28], [0.97, 0.95, 0.90], [0.50, 0.24, 0.15]),  # Terracota Coral
    ([0.90, 0.84, 0.70], [0.98, 0.97, 0.94], [0.56, 0.28, 0.18]),  # Creme Eclético
    ([0.76, 0.34, 0.32], [0.96, 0.95, 0.92], [0.48, 0.22, 0.15]),  # Carmim Histórico
    ([0.42, 0.68, 0.46], [0.97, 0.97, 0.94], [0.54, 0.27, 0.18]),  # Verde Imperial
]

def get_building_style_and_colors(b):
    name = (b.get("name") or "").upper()
    street = (b.get("street") or "").upper()
    num = str(b.get("number") or "").strip()
    h = float(b.get("height_max_dome_or_tower_m") or 11.0)

    # Exact matches from Street View photo of Marco Zero & Recife Antigo
    if "CAIXA CULTURAL" in name or ("ALFREDO LISBOA" in street and num == "505"):
        return "Ecletico_Monumental_Cupulas", [0.89, 0.73, 0.42], [0.97, 0.95, 0.90], [0.38, 0.34, 0.30], True
    if "ASSOCIACAO COMERCIAL" in name or ("ALFREDO LISBOA" in street and num == "18"):
        return "Ecletico_Monumental_Cupulas", [0.91, 0.85, 0.73], [0.98, 0.97, 0.94], [0.52, 0.55, 0.58], True
    if "BOM JESUS" in street and num == "152":
        return "Sobrado_Historico_Eclético", [0.86, 0.62, 0.58], [0.96, 0.95, 0.93], [0.55, 0.27, 0.18], False
    if "BOM JESUS" in street and num in ("156", "160"):
        return "Sobrado_Historico_Eclético", [0.84, 0.78, 0.72], [0.96, 0.96, 0.94], [0.54, 0.26, 0.18], False
    if "BOM JESUS" in street and num == "164":
        return "Sobrado_Historico_Eclético", [0.22, 0.58, 0.46], [0.97, 0.97, 0.95], [0.54, 0.26, 0.18], False
    if "BOM JESUS" in street and num == "172":
        return "Modernista_Comercial", [0.92, 0.92, 0.90], [0.75, 0.78, 0.80], [0.65, 0.67, 0.69], False
    if "DESPACHANTES ADUANEIROS" in name or ("ARSENAL" in street and num == "35"):
        return "Modernista_Espigao_Concreto", [0.76, 0.78, 0.80], [0.58, 0.60, 0.63], [0.62, 0.64, 0.66], False
    if "SINAGOGA" in name or ("BOM JESUS" in street and num == "207"):
        return "Colonial_Religioso_Historico", [0.92, 0.76, 0.34], [0.98, 0.97, 0.95], [0.56, 0.26, 0.16], False
    if "PACO DO FREVO" in name or "PAÇO DO FREVO" in name or ("ARSENAL" in street and num == "91"):
        return "Ecletico_Cultural_Tombado", [0.94, 0.91, 0.86], [0.82, 0.24, 0.22], [0.56, 0.27, 0.18], False
    if "TORRE MALAKOFF" in name:
        return "Monumento_Observatorio_Militar", [0.93, 0.84, 0.62], [0.98, 0.97, 0.95], [0.35, 0.48, 0.52], True
    if "ARTESANATO" in name or "ARMAZEM" in name or "ITAIPAVA" in name or "CAIS DO SERTAO" in name:
        return "Armazem_Portuario_Revitalizado", [0.72, 0.44, 0.28], [0.24, 0.26, 0.28], [0.32, 0.35, 0.38], False
    if "BANCO DO BRASIL" in name or ("RIO BRANCO" in street and num == "240"):
        return "Modernista_Institucional_Torre", [0.82, 0.85, 0.88], [0.28, 0.42, 0.58], [0.58, 0.62, 0.65], False
    if "PORTO DIGITAL" in name or "PREFEITURA" in name or "TRIBUNAL" in name or "RECEITA FEDERAL" in name or h >= 28.0:
        return "Modernista_Institucional_Torre", [0.80, 0.82, 0.85], [0.45, 0.52, 0.60], [0.55, 0.58, 0.62], False
    if "IGREJA" in name:
        return "Barroco_Religioso_Monumental", [0.94, 0.90, 0.80], [0.78, 0.68, 0.48], [0.55, 0.26, 0.16], True

    # Deterministic colonial/eclectic color by building ID
    idx = int(hashlib.md5(f"{street}_{num}_{b.get('osm_id')}".encode()).hexdigest()[:8], 16) % len(COLONIAL_PALETTE)
    fac, trim, roof = COLONIAL_PALETTE[idx]
    style = "Ecletico_Comercial" if ("RIO BRANCO" in street or "MARQUES DE OLINDA" in street) else "Sobrado_Colonial_Historico"
    return style, fac, trim, roof, False

unity_buildings = []
for idx, b in enumerate(planta["buildings"]):
    # Convert poly_xz from image coords (cx, cz_south) to Unity coords (cx, uz_north = -cz_south)
    raw_poly = b["poly_xz"]
    # Remove duplicate closing vertex
    if len(raw_poly) > 3 and raw_poly[0] == raw_poly[-1]:
        raw_poly = raw_poly[:-1]
    unity_poly = [[round(p[0], 2), round(-p[1], 2)] for p in raw_poly]
    if len(unity_poly) < 3:
        continue

    ux = round(b["cx_m"], 2)
    uz = round(-b["cz_m"], 2)
    w_m = b["width_m"]
    d_m = b["depth_m"]

    xs = [p[0] for p in unity_poly]
    zs = [p[1] for p in unity_poly]

    # Match LiDAR sub-volumes (especially domes, towers, upper levels) inside this footprint
    sub_vols = []
    for lv in lidar_vols:
        if min(xs)-3 <= lv["cx"] <= max(xs)+3 and min(zs)-3 <= lv["cz"] <= max(zs)+3:
            if point_in_poly(lv["cx"], lv["cz"], unity_poly) or math.hypot(lv["cx"]-ux, lv["cz"]-uz) < max(w_m, d_m)*0.38:
                if lv["mds_height_m"] > b["height_main_m"] + 1.2 and lv["area_m2"] < b["footprint_area_m2"] * 0.65:
                    flat_sv = []
                    for pt in lv["poly_xz"]:
                        flat_sv.extend([pt[0], pt[1]])
                    sub_vols.append({
                        "objectid": lv["objectid"],
                        "height_m": lv["mds_height_m"],
                        "area_m2": lv["area_m2"],
                        "cx": lv["cx"],
                        "cz": lv["cz"],
                        "poly_flat_xz": flat_sv
                    })

    style, fac_col, trim_col, roof_col, has_domes = get_building_style_and_colors(b)

    flat_poly = []
    for pt in unity_poly:
        flat_poly.extend([pt[0], pt[1]])

    unity_buildings.append({
        "index": idx + 1,
        "osm_id": b["osm_id"],
        "name": b["name"] or "",
        "street": b["street"] or "Bairro do Recife",
        "number": str(b["number"] or "s/n"),
        "quadra": int(b["quadra"] or 0),
        "lote": int(b["lote"] or 0),
        "ux": ux,
        "uz": uz,
        "dist_marco_zero_m": b["dist_marco_zero_m"],
        "width_m": w_m,
        "depth_m": d_m,
        "footprint_area_m2": b["footprint_area_m2"],
        "height_main_m": b["height_main_m"],
        "height_max_m": b["height_max_dome_or_tower_m"],
        "estimated_floors": b["estimated_floors"],
        "year_built": b["year_built"] or "1939",
        "iptu_built_area_m2": b["iptu_built_area_m2"],
        "iptu_type": b["iptu_type"] or "Histórico / Comercial",
        "architectural_style": style,
        "facade_color": fac_col,
        "trim_color": trim_col,
        "roof_color": roof_col,
        "has_domes": has_domes,
        "pois_inside": b["pois_inside"],
        "poly_flat_xz": flat_poly,
        "sub_volumes": sub_vols
    })

# Build unified Street objects (grouped by street name so we have clean Street GameObjects)
streets_grouped = {}
for w in osm_ways.values():
    tags = w.get("tags", {})
    if "highway" not in tags:
        continue
    nds = [osm_nodes[nid] for nid in w.get("nodes", []) if nid in osm_nodes]
    if len(nds) < 2:
        continue
    # Check if in Ilha do Recife or its bridges
    if not any((-8.0668 <= n["lat"] <= -8.0510 and -34.8765 <= n["lon"] <= -34.8675) for n in nds):
        continue
    name = tags.get("name") or f"Via_Interna_{w['id']}"
    hw = tags.get("highway", "residential")
    surf = tags.get("surface") or ("asphalt" if hw in ("secondary", "primary", "tertiary") else "paving_stones")
    lanes = int(tags.get("lanes") or (3 if hw == "secondary" else 1))
    width_m = float(tags.get("width") or (15.0 if hw == "secondary" else (18.0 if "Rio Branco" in name else (10.5 if hw == "pedestrian" else 9.0))))

    pts = [list(to_unity_xz(n["lat"], n["lon"])) for n in nds]
    seg_len = sum(math.hypot(pts[i+1][0]-pts[i][0], pts[i+1][1]-pts[i][1]) for i in range(len(pts)-1))
    flat_pts = []
    for pt in pts:
        flat_pts.extend([pt[0], pt[1]])

    if name not in streets_grouped:
        streets_grouped[name] = {
            "name": name,
            "highway_type": hw,
            "surface": surf,
            "lanes": lanes,
            "width_m": width_m,
            "total_length_m": 0.0,
            "segments": []
        }
    streets_grouped[name]["total_length_m"] = round(streets_grouped[name]["total_length_m"] + seg_len, 1)
    streets_grouped[name]["segments"].append({"pts_flat_xz": flat_pts})

unity_streets = sorted(streets_grouped.values(), key=lambda x: (0 if not x["name"].startswith("Via_Interna") else 1, x["name"]))

payload = {
    "origin_marco_zero": {"lat": LAT0, "lon": LON0, "ux": 0.0, "uz": 0.0},
    "total_buildings": len(unity_buildings),
    "total_streets": len(unity_streets),
    "buildings": unity_buildings,
    "streets": unity_streets
}

with open(OUT_UNITY_JSON, "w", encoding="utf-8") as f:
    json.dump(payload, f, ensure_ascii=False)

print(f"Exportado {OUT_UNITY_JSON}:")
print(f"  - {len(unity_buildings)} Edifícios individuais com polígonos 1:1, metadados IPTU/OSM/LiDAR e sub-volumes")
print(f"  - {len(unity_streets)} Logradouros/Vias com segmentos 1:1 para malha viária no Unity")
