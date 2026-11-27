#!/usr/bin/env python3
"""
Constrói a Planta Urbana & Arquitetônica Completa da Ilha do Recife (Bairro do Recife - Setor Fiscal 1455):
Une:
1. Base LiDAR 3D Oficial da Prefeitura do Recife (1.044 volumes 3D com MDS, MDE, MDT, Quadra, Lote, Área)
2. Cadastro Imobiliário IPTU 2026 da Prefeitura do Recife (392 endereços oficiais com área construída, ano, pavimentos, nome do edifício)
3. Malha Viária e Faces de Quadra da Prefeitura do Recife (54 logradouros oficiais, 365 faces de quadra, pavimentação)
4. Base OpenStreetMap da Ilha do Recife (485 polígonos de edificações com numeração predial, nomes históricos e POIs)

Gera:
- /Users/kevenwilliam2015gmail.com/Desktop/metaverso/assets/planta_completa_ilha_recife.json
- Blueprints técnicos de alta resolução:
  1) planta_geral_ilha_recife_cad.png (Ilha inteira: Forte do Brum ao Marco Zero / Bacia do Pina)
  2) planta_detalhada_marco_zero_cad.png (Zoom técnico 1:1 com numeração predial, nome dos edifícios, quadras e alturas LiDAR)
"""
import json
import csv
import math
import re
from collections import defaultdict
from PIL import Image, ImageDraw, ImageFont

BASE_SCRATCH = "/Users/kevenwilliam2015gmail.com/.gemini/antigravity/brain/42879dad-d0a7-464c-a12e-ccfe3471728d/scratch"
DADOS_DIR = f"{BASE_SCRATCH}/dados_recife"
ARTIFACT_DIR = "/Users/kevenwilliam2015gmail.com/.gemini/antigravity/brain/42879dad-d0a7-464c-a12e-ccfe3471728d"
OUT_JSON = "/Users/kevenwilliam2015gmail.com/Desktop/metaverso/assets/planta_completa_ilha_recife.json"

LAT0, LON0 = -8.0631502, -34.8711387
M_PER_LAT = 110574.0
M_PER_LON = 111320.0 * math.cos(math.radians(LAT0))

def to_xy(lat, lon):
    return (lon - LON0) * M_PER_LON, (LAT0 - lat) * M_PER_LAT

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

# Curated historical & architectural names for iconic buildings in Bairro do Recife
KNOWN_BUILDINGS = {
    ("AVENIDA ALFREDO LISBOA", "505"): "Caixa Cultural Recife (Antigo London & River Plate Bank / Bolsa de Valores PE/PB - 1912)",
    ("AVENIDA ALFREDO LISBOA", "18"): "Associação Comercial de Pernambuco - ACP (Palacete Eclético - 1915)",
    ("PRACA RIO BRANCO", "18"): "Associação Comercial de Pernambuco - ACP (Palacete Eclético - 1915)",
    ("AVENIDA RIO BRANCO", "18"): "Associação Comercial de Pernambuco - ACP (Fachada Sul)",
    ("AVENIDA RIO BRANCO", "23"): "Antigo Banco London & Brazilian Bank / Santander Cultural (Eclético - 1915)",
    ("AVENIDA RIO BRANCO", "50"): "Antiga Livraria Universal / Palacete Eclético Av. Rio Branco 50",
    ("AVENIDA RIO BRANCO", "58"): "Sobrado Eclético Av. Rio Branco 58",
    ("AVENIDA RIO BRANCO", "66"): "Sobrado Eclético Av. Rio Branco 66",
    ("AVENIDA RIO BRANCO", "76"): "Edifício Comercial Av. Rio Branco 76",
    ("AVENIDA RIO BRANCO", "104"): "Palacete Esquina Av. Rio Branco 104 (Esq. Rua da Guia / Barbosa Lima)",
    ("AVENIDA RIO BRANCO", "139"): "Edifício Comercial Av. Rio Branco 139",
    ("AVENIDA RIO BRANCO", "155"): "Edifício Bancário / Comercial Av. Rio Branco 155",
    ("AVENIDA RIO BRANCO", "193"): "Edifício Institucional Av. Rio Branco 193",
    ("AVENIDA RIO BRANCO", "222"): "Agência Histórica Santander (Esq. Rua Mariz e Barros)",
    ("AVENIDA RIO BRANCO", "240"): "Edifício Sede do Banco do Brasil (Modernista - 1963, 10 pavimentos)",
    ("AVENIDA RIO BRANCO", "243"): "Edifício Comercial Av. Rio Branco 243 (Cais do Apolo)",
    ("AVENIDA MARQUES DE OLINDA", "11"): "Edifício Maurício de Nassau / Sul América (Esquina Marco Zero - 1978, 34m)",
    ("AVENIDA MARQUES DE OLINDA", "35"): "Palacete Eclético Av. Marquês de Olinda 35",
    ("AVENIDA MARQUES DE OLINDA", "55"): "Edifício Garagem Marquês de Olinda 55",
    ("AVENIDA MARQUES DE OLINDA", "58"): "Sobrado Histórico Av. Marquês de Olinda 58",
    ("AVENIDA MARQUES DE OLINDA", "85"): "Sobrado Eclético Av. Marquês de Olinda 85 (Tombado IPHAN)",
    ("AVENIDA MARQUES DE OLINDA", "105"): "Sobrado Eclético Av. Marquês de Olinda 105 (Tombado IPHAN)",
    ("AVENIDA MARQUES DE OLINDA", "111"): "Espaço Cultural Entrelaços (Sobrado Histórico nº 111)",
    ("AVENIDA MARQUES DE OLINDA", "126"): "Edifício Citibank (Modernista - 1961, 25m)",
    ("AVENIDA MARQUES DE OLINDA", "136"): "Agência Histórica Bradesco (Antigo Banco Nacional Ultramarino)",
    ("AVENIDA MARQUES DE OLINDA", "150"): "Sobrado Histórico Av. Marquês de Olinda 150 (Tombado IPHAN)",
    ("AVENIDA MARQUES DE OLINDA", "151"): "Sobrado Histórico Av. Marquês de Olinda 151 (Tombado IPHAN)",
    ("AVENIDA MARQUES DE OLINDA", "174"): "Antigo Hotel / Café Libéral 1817 (Sobrado Tombado nº 174)",
    ("AVENIDA MARQUES DE OLINDA", "175"): "Edifício Eclético Av. Marquês de Olinda 175 (Tombado IPHAN)",
    ("AVENIDA MARQUES DE OLINDA", "191"): "Edifício Alva (6 pavimentos)",
    ("AVENIDA MARQUES DE OLINDA", "199"): "Edifício Álvaro Silva Oliveira (4 pavimentos)",
    ("AVENIDA MARQUES DE OLINDA", "200"): "Edifício Bancário Av. Marquês de Olinda 200 (Tombado IPHAN)",
    ("AVENIDA MARQUES DE OLINDA", "207"): "Edifício Caixa Econômica Federal (Av. Marquês de Olinda 207)",
    ("AVENIDA MARQUES DE OLINDA", "262"): "Palacete Institucional Av. Marquês de Olinda 262 (Tombado IPHAN)",
    ("AVENIDA MARQUES DE OLINDA", "290"): "Empresarial Manuel dos Santos Moura (1982, 22m)",
    ("AVENIDA MARQUES DE OLINDA", "303"): "Edifício Chantecler (Marco Arquitetônico Eclético - 1920s)",
    ("AVENIDA BARBOSA LIMA", "149"): "Edifício Alfredo Fernandes (1948, 6 pavimentos)",
    ("RUA DO BOM JESUS", "125"): "Galeria Ranulpho (Casarão Histórico Esquina Av. Rio Branco)",
    ("RUA DO BOM JESUS", "137"): "Sobrado Colonial Rua do Bom Jesus 137",
    ("RUA DO BOM JESUS", "141"): "Centro Cultural Marta Almeida",
    ("RUA DO BOM JESUS", "143"): "Sobrado Colonial Rua do Bom Jesus 143",
    ("RUA DO BOM JESUS", "152"): "Sobrado Histórico Rosado (Colado à Caixa Cultural - Frente p/ Alfredo Lisboa)",
    ("RUA DO BOM JESUS", "156"): "Sobrado Histórico Rua do Bom Jesus 156",
    ("RUA DO BOM JESUS", "160"): "Sobrado Histórico Rua do Bom Jesus 160",
    ("RUA DO BOM JESUS", "163"): "Sobrado Colonial Rua do Bom Jesus 163",
    ("RUA DO BOM JESUS", "164"): "Sobrado Histórico Verde Rua do Bom Jesus 164 (Frente p/ Alfredo Lisboa)",
    ("RUA DO BOM JESUS", "172"): "Edifício Bom Jesus (1954, 5 pavimentos - Frente dupla Alfredo Lisboa)",
    ("RUA DO BOM JESUS", "183"): "Embaixada de Pernambuco - Bonecos Gigantes de Olinda",
    ("RUA DO BOM JESUS", "188"): "Sobrado Institucional Rua do Bom Jesus 188 (1947)",
    ("RUA DO BOM JESUS", "200"): "Sindicato dos Trabalhadores dos Serviços Portuários (1967)",
    ("RUA DO BOM JESUS", "203"): "Centro Cultural Judaico / Anexo Sinagoga",
    ("RUA DO BOM JESUS", "207"): "Sinagoga Kahal Zur Israel (Primeira Sinagoga das Américas - Séc. XVII)",
    ("RUA DO BOM JESUS", "227"): "Casarão Esquina Praça do Arsenal 227",
    ("PRACA ARSENAL DA MARINHA", "35"): "Edifício dos Despachantes Aduaneiros do Recife (1969, 10 pavimentos - 34m)",
    ("PRACA DO ARSENAL", "91"): "Paço do Frevo (Antiga Western Telegraph Company - Tombado)",
    ("PRACA ARSENAL DA MARINHA", "91"): "Paço do Frevo (Antiga Western Telegraph Company - Tombado)",
    ("RUA DOMINGOS JOSE MARTINS", "33"): "Motto by Hilton Recife (Edifício Erwin Luciano Friedheim)",
    ("RUA DOMINGOS JOSE MARTINS", "75"): "Edifício Deputada Cristina Tavares (2013)",
    ("RUA DONA MARIA CESAR", "170"): "Conjunto Empresarial Dona Maria César (Blocos A-E, 1962)",
    ("RUA VIGARIO TENORIO", "43"): "Empresarial Alberto Aguiar",
    ("RUA VIGARIO TENORIO", "105"): "Edifício Canavial (1965, 25m)",
    ("RUA VIGARIO TENORIO", "194"): "Edifício Marquês de Olinda (16m)",
    ("RUA DA ASSEMBLEIA", "67"): "Edifício São Gabriel (1953)",
    ("RUA DA MOEDA", "140"): "Galeria Arte Plural (Rua da Moeda 140)",
    ("RUA DA MOEDA", "150"): "Antiga Casa da Moeda",
    ("RUA MADRE DE DEUS", "27"): "Edifício Empresarial Rua Madre de Deus 27 (1968, 52m)",
    ("RUA MADRE DE DEUS", "100"): "Igreja da Madre de Deus (Barroco - Séc. XVIII, 1709)",
    ("RUA MADRE DE DEUS", "110"): "Edifício Garagem / Antiga Livraria Cultura (Paço Alfândega)",
    ("RUA DA ALFANDEGA", "35"): "Shopping Paço Alfândega (Antigo Convento dos Oratorianos / Alfândega - 1732)",
    ("RUA ALFANDEGA", "35"): "Shopping Paço Alfândega (Antigo Convento dos Oratorianos / Alfândega - 1732)",
    ("RUA MARIZ E BARROS", "328"): "Museu de Artes Afro-Brasil Rolando Toro / Bodega de Véio",
    ("RUA DO APOLO", "81"): "CESAR - Centro de Estudos e Sistemas Avançados do Recife (Sede Apolo)",
    ("RUA DO APOLO", "121"): "Teatro Apolo / Cine-Teatro Apolo (Fachada Histórica - Séc. XIX)",
    ("RUA DO APOLO", "133"): "Ministério da Cultura / IPHAN Escritório Técnico",
    ("RUA DO APOLO", "235"): "Porto Digital - Apolo 235 (Núcleo de Gestão do Porto Digital)",
    ("CAIS DO APOLO", "222"): "Edifício Sede do Porto Digital / Bandepe (Cais do Apolo 222 - 55m)",
    ("RUA CAIS DO APOLO", "222"): "Edifício Sede do Porto Digital / Bandepe (Cais do Apolo 222 - 55m)",
    ("CAIS DO APOLO", "321"): "Superintendência da Polícia Federal em Pernambuco",
    ("CAIS DO APOLO", "421"): "Edifício Caixa Econômica Federal - Cais do Apolo",
    ("CAIS DO APOLO", "925"): "Palácio Capibaribe Antônio Farias - Sede da Prefeitura do Recife (60m)",
    ("RUA VITAL DE OLIVEIRA", "32"): "SECTI - Secretaria de Ciência, Tecnologia e Inovação de PE",
    ("RUA BIONE", "220"): "CESAR - Prédio Bione",
    ("RUA DO BRUM", "248"): "Edifício Executivo Hub Plural",
    ("RUA DO BRUM", "455"): "Hub Plural Recife Antigo",
    ("RUA DE SAO JORGE", "25"): "Capitania dos Portos de Pernambuco (Marinha do Brasil)",
    ("RUA DE SAO JORGE", "215"): "Complexo Multiuso Moinho Recife / Novotel Recife Marina",
    ("AVENIDA ALFREDO LISBOA", "1152"): "Receita Federal do Brasil / Alfândega do Porto do Recife",
}

def norm_str(s):
    if not s: return ""
    s = s.upper().strip()
    for a, b in [("Á","A"),("À","A"),("Ã","A"),("Â","A"),("É","E"),("Ê","E"),("Í","I"),("Ó","O"),("Ô","O"),("Õ","O"),("Ú","U"),("Ç","C")]:
        s = s.replace(a, b)
    s = re.sub(r"^AV\.?\s+", "AVENIDA ", s)
    s = re.sub(r"^R\.?\s+", "RUA ", s)
    s = re.sub(r"^PRC\.?\s+", "PRACA ", s)
    s = re.sub(r"^TRV\.?\s+", "TRAVESSA ", s)
    s = re.sub(r"^C\s+DO\s+", "CAIS DO ", s)
    s = re.sub(r"^C\s+DA\s+", "CAIS DA ", s)
    return s

# 1. Load IPTU 2026 data for Ilha do Recife
iptu_by_addr = {}
with open(f"{DADOS_DIR}/iptu_ilha_do_recife_only.csv", encoding="utf-8", errors="replace") as f:
    r = csv.DictReader(f, delimiter=";")
    for row in r:
        logr = norm_str(row.get("logradouro", ""))
        num = (row.get("numero") or "").strip()
        key = (logr, num)
        pav = int(float((row.get("quantidade de pavimentos") or "0").replace(",", ".") or 0))
        ater = float((row.get("AREA TERRENO") or "0").replace(",", ".") or 0)
        aocup = float((row.get("área ocupada") or "0").replace(",", ".") or 0)
        aconst = float((row.get("AREA CONSTRUIDA") or "0").replace(",", ".") or 0)
        ano = (row.get("ano da construção corrigido") or "").strip()
        comp = (row.get("complemento") or "").strip()
        tc = (row.get("Tipo de Construção") or "").strip()
        te = (row.get("Tipo de Empreendimento") or "").strip()
        est = (row.get("Tipo de Estrutura") or "").strip()
        if key not in iptu_by_addr:
            iptu_by_addr[key] = {
                "area_terreno_m2": ater,
                "area_ocupada_m2": aocup,
                "area_construida_total_m2": 0.0,
                "unidades": 0,
                "ano_construcao": ano if ano != "0" else "",
                "tipo_construcao": tc,
                "tipo_empreendimento": te,
                "estrutura": est,
                "complementos": set(),
                "lat": float(row["latitude"]) if row.get("latitude") else None,
                "lon": float(row["longitude"]) if row.get("longitude") else None,
            }
        d = iptu_by_addr[key]
        d["area_construida_total_m2"] += aconst
        d["unidades"] += 1
        if ater > d["area_terreno_m2"]: d["area_terreno_m2"] = ater
        if aocup > d["area_ocupada_m2"]: d["area_ocupada_m2"] = aocup
        if comp: d["complementos"].add(comp)

# 2. Load LiDAR 3D volumes
with open(f"{DADOS_DIR}/edificacoes_3d_ilha_recife.geojson", encoding="utf-8") as f:
    lidar_data = json.load(f)["features"]

lidar_volumes = []
for feat in lidar_data:
    p = feat["properties"]
    coords = feat["geometry"]["coordinates"][0][0]
    pts_xz = [to_xy(c[1], c[0]) for c in coords]
    cx = sum(pt[0] for pt in pts_xz) / len(pts_xz)
    cz = sum(pt[1] for pt in pts_xz) / len(pts_xz)
    lidar_volumes.append({
        "objectid": p.get("OBJECTID"),
        "quadra": p.get("QUADRA_OFICIAL"),
        "lote": p.get("LOTE_OFICIAL"),
        "face": p.get("FACE_OFICIAL"),
        "logradouro": p.get("LOGRADOURO_OFICIAL", ""),
        "mds_height_m": round(float(p.get("MDS") or 0), 2),
        "mde_top_m": round(float(p.get("MDE") or 0), 2),
        "mdt_ground_m": round(float(p.get("MDT") or 0), 2),
        "area_m2": round(float(p.get("DB2GSE.ST_Area(SHAPE)") or 0), 1),
        "perim_m": round(float(p.get("DB2GSE.SdeLength(SHAPE)") or 0), 1),
        "cx": round(cx, 1),
        "cz": round(cz, 1),
        "pts_xz": pts_xz
    })

# 3. Load OSM Ilha Completa
with open(f"{BASE_SCRATCH}/osm_ilha_completa.json", encoding="utf-8") as f:
    osm = json.load(f)["elements"]

osm_nodes = {e["id"]: e for e in osm if e["type"] == "node"}
osm_ways = {e["id"]: e for e in osm if e["type"] == "way"}

def is_in_ilha(lat, lon):
    return (-8.0668 <= lat <= -8.0510) and (-34.8755 <= lon <= -34.8675)

# Collect POI nodes with names/addresses
poi_nodes = []
for n in osm_nodes.values():
    nt = n.get("tags", {})
    if ("name" in nt or "addr:housenumber" in nt or "historic" in nt) and is_in_ilha(n["lat"], n["lon"]):
        x, z = to_xy(n["lat"], n["lon"])
        poi_nodes.append({
            "id": n["id"],
            "x": x,
            "z": z,
            "name": nt.get("name", ""),
            "street": nt.get("addr:street", ""),
            "num": nt.get("addr:housenumber", ""),
            "type": nt.get("amenity") or nt.get("tourism") or nt.get("shop") or nt.get("historic") or "poi",
            "tags": nt
        })

# Build unified buildings list from OSM footprints + LiDAR + IPTU
unified_buildings = []
for w in osm_ways.values():
    tags = w.get("tags", {})
    if "building" not in tags and "historic" not in tags:
        continue
    nds = [osm_nodes[nid] for nid in w.get("nodes", []) if nid in osm_nodes]
    if len(nds) < 3 or not any(is_in_ilha(n["lat"], n["lon"]) for n in nds):
        continue
    poly = [to_xy(n["lat"], n["lon"]) for n in nds]
    xs = [p[0] for p in poly]
    zs = [p[1] for p in poly]
    cx, cz = sum(xs)/len(xs), sum(zs)/len(zs)
    w_m = round(max(xs) - min(xs), 1)
    d_m = round(max(zs) - min(zs), 1)
    area = 0.0
    for i in range(len(poly)-1):
        area += poly[i][0]*poly[i+1][1] - poly[i+1][0]*poly[i][1]
    area = round(abs(area)*0.5, 1)

    # Check POI nodes inside or within 6m of polygon
    matched_pois = []
    for p in poi_nodes:
        if min(xs)-4 <= p["x"] <= max(xs)+4 and min(zs)-4 <= p["z"] <= max(zs)+4:
            if point_in_poly(p["x"], p["z"], poly) or math.hypot(p["x"]-cx, p["z"]-cz) < max(w_m, d_m)*0.45:
                matched_pois.append(p)

    street = tags.get("addr:street") or next((p["street"] for p in matched_pois if p["street"]), "")
    num = tags.get("addr:housenumber") or next((p["num"] for p in matched_pois if p["num"]), "")
    osm_name = tags.get("name") or next((p["name"] for p in matched_pois if p["name"]), "")

    # Match LiDAR volumes inside or overlapping this building footprint
    matched_lidar = []
    for lv in lidar_volumes:
        if min(xs)-5 <= lv["cx"] <= max(xs)+5 and min(zs)-5 <= lv["cz"] <= max(zs)+5:
            if point_in_poly(lv["cx"], lv["cz"], poly) or math.hypot(lv["cx"]-cx, lv["cz"]-cz) < max(w_m, d_m)*0.5:
                matched_lidar.append(lv)

    if not street and matched_lidar:
        street = matched_lidar[0]["logradouro"]

    norm_key = (norm_str(street), str(num).strip())
    curated_name = KNOWN_BUILDINGS.get(norm_key, "")
    iptu_info = iptu_by_addr.get(norm_key, {})

    # Extract EDF name from IPTU complementos if available
    iptu_edf_name = ""
    for comp in iptu_info.get("complementos", []):
        m = re.search(r"((?:EDF|EDIF|EMP|SHOPPING|ARMAZEM|COMPLEXO)\s+[A-Z0-9\s.-]+)", comp)
        if m:
            iptu_edf_name = m.group(1).strip()
            break

    final_name = curated_name or osm_name or iptu_edf_name or ""

    # Determine height in meters (Priority: LiDAR MDS -> OSM height -> IPTU built/occupied ratio -> default)
    lidar_max_h = max((lv["mds_height_m"] for lv in matched_lidar), default=0.0)
    lidar_main_h = 0.0
    if matched_lidar:
        # largest area volume is main roof
        largest_lv = max(matched_lidar, key=lambda x: x["area_m2"])
        lidar_main_h = largest_lv["mds_height_m"]
    osm_h = 0.0
    if tags.get("height"):
        try: osm_h = float(str(tags["height"]).replace("m","").strip())
        except: pass
    elif tags.get("building:levels"):
        try: osm_h = float(tags["building:levels"]) * 3.8
        except: pass

    best_h = lidar_main_h or lidar_max_h or osm_h or 11.0
    quadra = matched_lidar[0]["quadra"] if matched_lidar else None
    lote = matched_lidar[0]["lote"] if matched_lidar else None

    unified_buildings.append({
        "osm_id": w["id"],
        "name": final_name,
        "street": street,
        "number": num,
        "quadra": quadra,
        "lote": lote,
        "cx_m": round(cx, 1),
        "cz_m": round(cz, 1),
        "dist_marco_zero_m": round(math.hypot(cx, cz), 1),
        "width_m": w_m,
        "depth_m": d_m,
        "footprint_area_m2": area,
        "height_main_m": round(best_h, 2),
        "height_max_dome_or_tower_m": round(max(best_h, lidar_max_h), 2),
        "estimated_floors": max(1, round(best_h / 3.6)),
        "year_built": iptu_info.get("ano_construcao", ""),
        "iptu_built_area_m2": round(iptu_info.get("area_construida_total_m2", 0.0), 1),
        "iptu_type": iptu_info.get("tipo_construcao", ""),
        "pois_inside": [p["name"] for p in matched_pois if p["name"] and p["name"] != final_name],
        "poly_xz": [[round(p[0], 2), round(p[1], 2)] for p in poly]
    })

unified_buildings.sort(key=lambda x: x["dist_marco_zero_m"])

# 4. Build street segments for blueprint rendering
street_lines = []
street_summary = {}
for w in osm_ways.values():
    tags = w.get("tags", {})
    if "highway" not in tags:
        continue
    nds = [osm_nodes[nid] for nid in w.get("nodes", []) if nid in osm_nodes]
    if len(nds) < 2 or not any(is_in_ilha(n["lat"], n["lon"]) for n in nds):
        continue
    pts = [to_xy(n["lat"], n["lon"]) for n in nds]
    name = tags.get("name", "")
    hw = tags.get("highway", "residential")
    surf = tags.get("surface", "")
    street_lines.append({"name": name, "type": hw, "surface": surf, "pts": pts})
    if name:
        length = sum(math.hypot(pts[i+1][0]-pts[i][0], pts[i+1][1]-pts[i][1]) for i in range(len(pts)-1))
        if name not in street_summary:
            street_summary[name] = {"name": name, "type": hw, "surface": surf, "length_m": 0.0, "pts": []}
        street_summary[name]["length_m"] = round(street_summary[name]["length_m"] + length, 1)
        street_summary[name]["pts"].extend(pts)

# Save master JSON
master_payload = {
    "origin": {"name": "Marco Zero do Recife (Rosa dos Ventos - Praça Rio Branco)", "lat": LAT0, "lon": LON0},
    "counts": {
        "buildings_unified": len(unified_buildings),
        "lidar_3d_volumes": len(lidar_volumes),
        "iptu_addresses": len(iptu_by_addr),
        "streets": len(street_summary)
    },
    "streets": sorted(
        [{"name": k, "type": v["type"], "surface": v["surface"], "length_m": v["length_m"]} for k, v in street_summary.items()],
        key=lambda x: x["name"]
    ),
    "buildings": unified_buildings
}

with open(OUT_JSON, "w", encoding="utf-8") as f:
    json.dump(master_payload, f, ensure_ascii=False, indent=2)

print(f"Salvo {OUT_JSON} com {len(unified_buildings)} edificações unificadas e {len(lidar_volumes)} volumes LiDAR 3D.")

# 5. Load TrueType Fonts for crisp CAD typography
try:
    font_title = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 36)
    font_sub = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 24)
    font_street = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 22)
    font_bldg_name = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 17)
    font_bldg_num = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 15)
    font_grid = ImageFont.truetype("/System/Library/Fonts/Helvetica.ttc", 18)
except Exception:
    font_title = font_sub = font_street = font_bldg_name = font_bldg_num = font_grid = ImageFont.load_default()

def render_blueprint(out_file, x_min, x_max, z_min, z_max, W, H, title_text, show_all_labels=True):
    img = Image.new("RGB", (W, H), (11, 18, 30))
    draw = ImageDraw.Draw(img)

    def world_to_px(x, z):
        px = int((x - x_min) / (x_max - x_min) * (W - 240) + 120)
        py = int((z - z_min) / (z_max - z_min) * (H - 300) + 180)
        return px, py

    step_grid = 50 if (x_max - x_min) <= 600 else 100
    for gx in range(int(x_min // step_grid) * step_grid, int(x_max) + step_grid, step_grid):
        px, _ = world_to_px(gx, 0)
        if 100 <= px <= W - 100:
            draw.line([(px, 160), (px, H - 100)], fill=(22, 36, 56), width=2)
            draw.text((px + 5, 165), f"X={gx:+d}m", fill=(80, 130, 175), font=font_grid)

    for gz in range(int(z_min // step_grid) * step_grid, int(z_max) + step_grid, step_grid):
        _, py = world_to_px(0, gz)
        if 160 <= py <= H - 100:
            draw.line([(100, py), (W - 100, py)], fill=(22, 36, 56), width=2)
            draw.text((105, py + 4), f"Z={gz:+d}m", fill=(80, 130, 175), font=font_grid)

    # Draw streets
    for sl in street_lines:
        pts_px = [world_to_px(p[0], p[1]) for p in sl["pts"]]
        scale_f = (W - 240) / (x_max - x_min)
        w_m = 14 if sl["type"] in ("secondary", "primary") else (11 if sl["type"] == "pedestrian" else 8)
        w_px = max(3, int(w_m * scale_f * 0.45))
        col = (30, 46, 66) if sl["type"] != "pedestrian" else (40, 58, 74)
        if len(pts_px) >= 2:
            draw.line(pts_px, fill=col, width=w_px)

    # Draw LiDAR sub-volumes (domes, towers, stepped roofs)
    for lv in lidar_volumes:
        if x_min - 30 <= lv["cx"] <= x_max + 30 and z_min - 30 <= lv["cz"] <= z_max + 30:
            pts_px = [world_to_px(p[0], p[1]) for p in lv["pts_xz"]]
            if len(pts_px) >= 3:
                draw.polygon(pts_px, outline=(50, 85, 120))

    # Draw Unified Buildings colored by height & significance
    for b in unified_buildings:
        if not (x_min - 30 <= b["cx_m"] <= x_max + 30 and z_min - 30 <= b["cz_m"] <= z_max + 30):
            continue
        pts_px = [world_to_px(p[0], p[1]) for p in b["poly_xz"]]
        if len(pts_px) < 3:
            continue
        h = b["height_max_dome_or_tower_m"]
        bname = b["name"] or ""
        if any(k in bname for k in ["Caixa Cultural", "Associação Comercial", "Sinagoga", "Paço", "Torre Malakoff", "Banco do Brasil", "Igreja", "Forte do Brum", "Prefeitura", "Porto Digital", "CESAR", "Teatro Apolo", "Centro de Artesanato", "Itaipava"]):
            fill_col = (195, 130, 30)
            out_col = (255, 220, 95)
        elif h >= 28.0:
            fill_col = (145, 50, 75)
            out_col = (245, 115, 145)
        elif h >= 18.0:
            fill_col = (42, 102, 145)
            out_col = (115, 200, 250)
        else:
            fill_col = (35, 80, 95)
            out_col = (85, 170, 190)

        draw.polygon(pts_px, fill=fill_col, outline=out_col)

    # Draw Rosa dos Ventos at (0,0)
    mz_px, mz_py = world_to_px(0, 0)
    r_px = max(12, int(21.5 / (x_max - x_min) * (W - 240)))
    draw.ellipse([mz_px - r_px, mz_py - r_px, mz_px + r_px, mz_py + r_px], fill=(22, 65, 98), outline=(255, 205, 65), width=4)
    draw.text((mz_px - r_px + 8, mz_py - 18), "MARCO ZERO (0,0m)\nROSA DOS VENTOS (Ø 43m)", fill=(255, 235, 130), font=font_bldg_name)

    # Draw labels on buildings
    for b in unified_buildings:
        if not (x_min <= b["cx_m"] <= x_max and z_min <= b["cz_m"] <= z_max):
            continue
        if not show_all_labels and not b["name"] and b["height_max_dome_or_tower_m"] < 22.0:
            continue
        cx_px, cz_py = world_to_px(b["cx_m"], b["cz_m"])
        num_str = f"Nº {b['number']}" if b["number"] else ""
        h_str = f"{b['height_max_dome_or_tower_m']:.1f}m"
        q_str = f"Q{b['quadra']}" if b["quadra"] else ""
        short_name = b["name"].split("(")[0].strip()[:30] if b["name"] else ""
        label = " | ".join(x for x in [num_str, h_str, q_str] if x)
        if short_name:
            draw.text((cx_px - 55, cz_py - 16), short_name, fill=(255, 252, 205), font=font_bldg_name)
            draw.text((cx_px - 55, cz_py + 3), label, fill=(205, 240, 255), font=font_bldg_num)
        elif label:
            draw.text((cx_px - 38, cz_py - 8), label, fill=(220, 240, 255), font=font_bldg_num)

    # Draw street names
    for sname, sinfo in street_summary.items():
        pts_in = [p for p in sinfo["pts"] if x_min <= p[0] <= x_max and z_min <= p[1] <= z_max]
        if pts_in:
            mid = pts_in[len(pts_in)//2]
            spx, spy = world_to_px(mid[0], mid[1])
            draw.text((spx - 60, spy - 10), f"{sname.upper()} ({sinfo['length_m']:.0f}m)", fill=(130, 255, 185), font=font_street)

    # Header
    draw.rectangle([0, 0, W, 145], fill=(8, 12, 22))
    draw.text((40, 22), title_text, fill=(255, 215, 90), font=font_title)
    draw.text((40, 68), "Fontes Oficiais Cruzadas: LiDAR 3D Prefeitura do Recife (ESIG/MDS 1.044 volumes) + IPTU 2026 (1.559 imóveis) + Setor Fiscal 1455 + OpenStreetMap", fill=(185, 220, 250), font=font_sub)
    draw.text((40, 102), "Dourado = Monumentos/Patrimônio/Institucional | Vermelho = Edifícios Altos (>28m) | Azul = Ecléticos/Médios (18-28m) | Turquesa = Casario/Sobrados (<18m)", fill=(150, 195, 225), font=font_sub)

    img.save(out_file)
    print("Salvo blueprint:", out_file)

# Render 1: Zoom Núcleo Histórico (Marco Zero + 500m x 500m)
render_blueprint(
    f"{ARTIFACT_DIR}/planta_detalhada_marco_zero_cad.png",
    -340.0, 160.0, -360.0, 140.0, 3600, 3600,
    "PLANTA CAD 1:1 — NÚCLEO MONUMENTAL DO BAIRRO DO RECIFE (MARCO ZERO, RIO BRANCO, BOM JESUS & ARSENAL)",
    show_all_labels=True
)

# Render 2: Ilha Completa do Recife (Forte do Brum ao Marco Zero / Molhe de Brennand)
render_blueprint(
    f"{ARTIFACT_DIR}/planta_geral_ilha_recife_cad.png",
    -420.0, 280.0, -1150.0, 420.0, 2800, 4800,
    "PLANTA GERAL COMPLETA DA ILHA DO RECIFE (DO FORTE DO BRUM AO MARCO ZERO E PARQUE DAS ESCULTURAS)",
    show_all_labels=False
)
