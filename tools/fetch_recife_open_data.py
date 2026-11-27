#!/usr/bin/env python3
"""
Baixa e consolida os Dados Abertos Oficiais da Prefeitura do Recife (dados.recife.pe.gov.br)
+ elementos complementares do OpenStreetMap (árvores individuais e monumentos/estátuas)
convertendo todas as coordenadas para o sistema local 1:1 do Unity (Origem = Rosa dos Ventos do Marco Zero).
"""
import csv
import io
import json
import math
import os
import urllib.parse
import urllib.request

ORIGIN_LAT = -8.0631502
ORIGIN_LON = -34.8711387
METERS_PER_DEG_LAT = 111320.0
METERS_PER_DEG_LON = 111320.0 * math.cos(math.radians(ORIGIN_LAT))

# Bounding box focado na Ilha do Recife (Bairro do Recife + cabeceiras das pontes + Parque das Esculturas)
MIN_LAT, MAX_LAT = -8.0715, -8.0525
MIN_LON, MAX_LON = -34.8795, -34.8645

OUT_PATH = os.path.join(
    os.path.dirname(os.path.dirname(os.path.abspath(__file__))),
    "RecifeVR_Unity", "Assets", "Recife3D", "recife_open_data_gis.json"
)


def latlon_to_unity(lat: float, lon: float):
    ux = (lon - ORIGIN_LON) * METERS_PER_DEG_LON
    uz = (lat - ORIGIN_LAT) * METERS_PER_DEG_LAT
    return round(ux, 2), round(uz, 2)


def in_island_bbox(lat: float, lon: float) -> bool:
    return MIN_LAT <= lat <= MAX_LAT and MIN_LON <= lon <= MAX_LON


def safe_float(val) -> float:
    try:
        s = str(val).strip().replace(",", ".").rstrip(".")
        return float(s)
    except Exception:
        return 0.0


def fetch_text(url: str, data: bytes = None, timeout: int = 25) -> str:
    req = urllib.request.Request(url, data=data, headers={"User-Agent": "RecifeVR-OpenData/1.0"})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return r.read().decode("utf-8-sig", errors="replace")


def fetch_street_lamps():
    """Postes de Iluminação Pública do Recife (2025) - Bairro do Recife via CKAN Datastore API."""
    print("[1/5] Baixando Postes de Iluminação Pública (2025) - Bairro do Recife...")
    lamps = []
    offset = 0
    limit = 500
    resource_id = "76cb7e65-1362-4ea7-ac04-453d67e41c64"

    while True:
        params = urllib.parse.urlencode({
            "resource_id": resource_id,
            "filters": json.dumps({"bairro": "Recife"}),
            "limit": limit,
            "offset": offset,
        })
        url = f"https://dados.recife.pe.gov.br/api/3/action/datastore_search?{params}"
        ds = json.loads(fetch_text(url))
        records = ds.get("result", {}).get("records", [])
        if not records:
            break

        for rec in records:
            lat = safe_float(rec.get("latitude"))
            lon = safe_float(rec.get("longitude"))
            if not in_island_bbox(lat, lon):
                continue
            ux, uz = latlon_to_unity(lat, lon)
            addr = str(rec.get("endereco") or "").strip()
            lamp_type = str(rec.get("tipo_lampa") or "LED").upper()
            pole_type = str(rec.get("tipo_de_po") or "POSTE COMUM").upper()
            is_rio_branco = ("rio branco" in addr.lower()) or (-295.0 <= ux <= 15.0 and -20.0 <= uz <= 95.0)
            is_led = ("LED" in lamp_type)

            # Deduplicação espacial: postes com 2+ luminárias no mesmo ponto (< 3.5m) viram 1 único poste físico
            too_close = False
            for existing in lamps:
                dx = existing["ux"] - ux
                dz = existing["uz"] - uz
                if dx * dx + dz * dz < 12.25:  # 3.5m
                    too_close = True
                    break
            if too_close:
                continue

            lamps.append({
                "ux": ux,
                "uz": uz,
                "address": addr,
                "pole_type": pole_type,
                "is_led": is_led,
                "is_rio_branco": is_rio_branco,
            })

        offset += len(records)
        if offset >= ds.get("result", {}).get("total", 0):
            break

    print(f"    -> {len(lamps)} postes físicos únicos georreferenciados no Bairro do Recife.")
    return lamps


def fetch_traffic_lights():
    """Semáforos oficiais da CTTU (dados.recife.pe.gov.br)."""
    print("[2/5] Baixando Semáforos Oficiais CTTU...")
    url = "https://dados.recife.pe.gov.br:443/dataset/289c2371-31f4-49ed-9226-059de68d2bae/resource/03995e83-91a3-4719-bedd-488886f103a1/download/semaforos-do-recife.csv"
    txt = fetch_text(url)
    rows = list(csv.DictReader(io.StringIO(txt), delimiter=";"))
    if rows and len(rows[0]) == 1:
        rows = list(csv.DictReader(io.StringIO(txt), delimiter=","))

    lights = []
    for r in rows:
        lat = safe_float(r.get("latitude") or r.get("Latitude"))
        lon = safe_float(r.get("longitude") or r.get("Longitude"))
        if not in_island_bbox(lat, lon):
            continue
        ux, uz = latlon_to_unity(lat, lon)
        loc = f"{r.get('localizacao1', '')} x {r.get('localizacao2', '')}".strip(" x")
        lights.append({"ux": ux, "uz": uz, "location": loc})

    print(f"    -> {len(lights)} semáforos oficiais na Ilha do Recife.")
    return lights


def fetch_bike_racks_and_stations():
    """Paraciclos GeoJSON + Estações Bike PE (dados.recife.pe.gov.br)."""
    print("[3/5] Baixando Paraciclos e Estações Bike PE...")
    racks = []
    try:
        gj = json.loads(fetch_text(
            "https://dados.recife.pe.gov.br:443/dataset/c2b09099-ae9b-4985-8c4b-dc5b14ba6545/resource/836b8e24-67d8-49fc-a62c-85602b501e80/download/paraciclos-implantados-no-recife.geojson"
        ))
        for f in gj.get("features", []):
            coords = f.get("geometry", {}).get("coordinates", [])
            if len(coords) >= 2 and in_island_bbox(coords[1], coords[0]):
                ux, uz = latlon_to_unity(coords[1], coords[0])
                props = f.get("properties", {})
                racks.append({"ux": ux, "uz": uz, "name": str(props.get("local", "Paraciclo"))})
    except Exception as e:
        print(f"    Aviso paraciclos: {e}")

    stations = []
    try:
        txt = fetch_text(
            "https://dados.recife.pe.gov.br:443/dataset/a5729275-e566-4c3d-8535-154db5811817/resource/26014b26-510a-4805-a9ab-55ade61c3715/download/estacoes-de-bikes-bike-pe.csv"
        )
        rows = list(csv.DictReader(io.StringIO(txt), delimiter=";"))
        if rows and len(rows[0]) == 1:
            rows = list(csv.DictReader(io.StringIO(txt), delimiter=","))
        for r in rows:
            lat = safe_float(r.get("latitude") or r.get("Latitude"))
            lon = safe_float(r.get("longitude") or r.get("Longitude"))
            if in_island_bbox(lat, lon):
                ux, uz = latlon_to_unity(lat, lon)
                stations.append({"ux": ux, "uz": uz, "name": str(r.get("nome") or r.get("Nome") or "Estação Bike PE")})
    except Exception as e:
        print(f"    Aviso Bike PE: {e}")

    print(f"    -> {len(racks)} paraciclos e {len(stations)} estações Bike PE.")
    return racks, stations


def fetch_trees_and_monuments():
    """Árvores Tombadas (PCR) + Árvores individuais e Monumentos/Estátuas (OpenStreetMap Overpass)."""
    print("[4/5] Baixando Árvores Tombadas (PCR) + Árvores & Monumentos (OSM Overpass)...")
    trees = []
    monuments = []

    # 1. Árvores Tombadas Oficiais da PCR
    try:
        gj = json.loads(fetch_text(
            "https://dados.recife.pe.gov.br:443/dataset/42bbfbf1-57ad-4121-9087-ac52d0511a3a/resource/1104dfc8-5afb-467c-9135-f83257249c15/download/arvores-tombadas-georreferenciadas.geojson"
        ))
        for f in gj.get("features", []):
            coords = f.get("geometry", {}).get("coordinates", [])
            if len(coords) >= 2 and in_island_bbox(coords[1], coords[0]):
                ux, uz = latlon_to_unity(coords[1], coords[0])
                props = f.get("properties", {})
                trees.append({
                    "ux": ux, "uz": uz,
                    "species": str(props.get("nmpopul") or "Árvore Tombada"),
                    "is_heritage": True,
                })
    except Exception as e:
        print(f"    Aviso árvores tombadas: {e}")

    # 2. OpenStreetMap Overpass: árvores comuns (natural=tree) e estátuas/monumentos/esculturas na Ilha do Recife
    overpass_query = f"""
    [out:json][timeout:25];
    (
      node["natural"="tree"]({MIN_LAT},{MIN_LON},{MAX_LAT},{MAX_LON});
      node["historic"~"monument|memorial"]({MIN_LAT},{MIN_LON},{MAX_LAT},{MAX_LON});
      node["tourism"="artwork"]({MIN_LAT},{MIN_LON},{MAX_LAT},{MAX_LON});
    );
    out body;
    """
    try:
        data = urllib.parse.urlencode({"data": overpass_query}).encode("utf-8")
        res = json.loads(fetch_text("https://overpass-api.de/api/interpreter", data=data, timeout=30))
        for el in res.get("elements", []):
            lat = el.get("lat", 0.0)
            lon = el.get("lon", 0.0)
            tags = el.get("tags", {})
            ux, uz = latlon_to_unity(lat, lon)

            if tags.get("natural") == "tree":
                trees.append({
                    "ux": ux, "uz": uz,
                    "species": str(tags.get("species") or tags.get("name") or "Árvore Urbana"),
                    "is_heritage": False,
                })
            else:
                name = str(tags.get("name") or tags.get("artwork_type") or tags.get("historic") or "Monumento Histórico")
                monuments.append({
                    "ux": ux, "uz": uz,
                    "name": name,
                    "kind": str(tags.get("artwork_type") or tags.get("historic") or "statue"),
                })
    except Exception as e:
        print(f"    Aviso OSM Overpass: {e}")

    print(f"    -> {len(trees)} árvores e {len(monuments)} monumentos/estátuas georreferenciados.")
    return trees, monuments


def main():
    lamps = fetch_street_lamps()
    traffic_lights = fetch_traffic_lights()
    bike_racks, bike_stations = fetch_bike_racks_and_stations()
    trees, monuments = fetch_trees_and_monuments()

    payload = {
        "source": "Dados Abertos da Prefeitura do Recife (dados.recife.pe.gov.br) + OpenStreetMap",
        "origin_lat": ORIGIN_LAT,
        "origin_lon": ORIGIN_LON,
        "street_lamps": lamps,
        "traffic_lights": traffic_lights,
        "bike_racks": bike_racks,
        "bike_stations": bike_stations,
        "trees": trees,
        "monuments": monuments,
    }

    os.makedirs(os.path.dirname(OUT_PATH), exist_ok=True)
    with open(OUT_PATH, "w", encoding="utf-8") as f:
        json.dump(payload, f, ensure_ascii=False, indent=2)

    print(f"\n[5/5] SUCESSO! Consolidado salvo em: {OUT_PATH}")
    print(f"      Postes: {len(lamps)} | Semáforos: {len(traffic_lights)} | Paraciclos: {len(bike_racks)} | BikePE: {len(bike_stations)} | Árvores: {len(trees)} | Monumentos: {len(monuments)}")


if __name__ == "__main__":
    main()
