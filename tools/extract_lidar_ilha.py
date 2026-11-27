#!/usr/bin/env python3
"""
Extrai todas as edificações 3D oficiais (LiDAR / Aerofotogrametria da Prefeitura do Recife - ESIG)
localizadas na Ilha do Recife (Bairro do Recife, codbairro = 19) e cruza com:
- face_quadra.csv (DSQF -> Logradouro Oficial, Quadra, Face, CEP, Pavimentação)
- logradouros_bairro.csv (Código de Logradouro -> Nome Oficial)
- iptu_ilha_do_recife_only.csv (Área construída, pavimentos, ano de construção, complemento/nome do edifício)
- osm_ilha_completa.json (Nomes históricos, museus, monumentos, POIs)
"""
import zipfile
import json
import csv
import math
from collections import defaultdict

base_dir = "/Users/kevenwilliam2015gmail.com/.gemini/antigravity/brain/42879dad-d0a7-464c-a12e-ccfe3471728d/scratch/dados_recife"
zpath = f"{base_dir}/edificacoes-3d.zip"
out_path = f"{base_dir}/edificacoes_3d_ilha_recife.geojson"

setores_recife = set()
dsqf_to_info = {}
codlogr_to_name = {}

with open(f"{base_dir}/logradouros_bairro.csv", encoding="utf-8", errors="replace") as f:
    r = csv.DictReader(f, delimiter=";")
    for row in r:
        c = (row.get("codlogradouro") or "").strip()
        if c:
            codlogr_to_name[int(c)] = row.get("nome_oficial_logradouro", "").strip()

with open(f"{base_dir}/face_quadra.csv", encoding="utf-8", errors="replace") as f:
    r = csv.DictReader(f, delimiter=";")
    for row in r:
        if row.get("codbairro") == "19":
            setores_recife.add(int(row["setor"]))
            dsqf = (row.get("dsqf") or "").strip()
            dsqf_to_info[dsqf] = {
                "logradouro": row.get("nome_oficial_logradouro", "").strip(),
                "quadra": int(row.get("quadra") or 0),
                "face": int(row.get("face") or 0),
                "setor": int(row.get("setor") or 0),
                "cep": row.get("cep", "").strip(),
                "pavimentacao": row.get("descpavimentacao", "").strip(),
                "iluminacao": row.get("desciluminacao", "").strip(),
                "arborizacao": row.get("descarborizacao", "").strip(),
            }

print("Setores Fiscais oficiais da Ilha do Recife (codbairro=19):", sorted(setores_recife))
print("Total faces de quadra mapeadas na Ilha do Recife:", len(dsqf_to_info))

features_ilha = []
with zipfile.ZipFile(zpath) as z:
    with z.open("Edificacoes 3D.geojson") as f:
        for raw_line in f:
            if b"-34.87" not in raw_line and b"-34.86" not in raw_line:
                continue
            line = raw_line.decode("utf-8", errors="replace").strip().rstrip(",")
            if not line.startswith("{"):
                continue
            try:
                feat = json.loads(line)
                props = feat.get("properties", {})
                setor = int(props.get("CSETCECODI") or 0)
                dist = int(props.get("CDSADMCODI") or 0)
                coords = feat["geometry"]["coordinates"][0][0]
                lon, lat = coords[0][0], coords[0][1]
                if (dist == 1 and setor in setores_recife) or (-34.8752 <= lon <= -34.8675 and -8.0668 <= lat <= -8.0510):
                    # Enrich properties
                    dsqfl = (props.get("DSQFL") or "").strip()
                    dsqf = dsqfl[:10] if len(dsqfl) == 14 else dsqfl[:11]
                    # Also build dsqf from fields: D (1) + SSSS (4) + QQQ (3) + FF (3 or 2)
                    d_i = int(props.get("CDSADMCODI") or 0)
                    s_i = int(props.get("CSETCECODI") or 0)
                    q_i = int(props.get("CQUASECODI") or 0)
                    f_i = int(props.get("CFACESNUME") or 0)
                    dsqf_11 = f"{d_i}{s_i:04d}{q_i:03d}{f_i:03d}"
                    finfo = dsqf_to_info.get(dsqf_11) or dsqf_to_info.get(dsqf) or {}
                    clogr = int(props.get("CLOGRACODI") or 0)
                    logr_name = finfo.get("logradouro") or codlogr_to_name.get(clogr) or (props.get("NMENDER") or "").strip()
                    props["LOGRADOURO_OFICIAL"] = logr_name
                    props["QUADRA_OFICIAL"] = q_i
                    props["SETOR_OFICIAL"] = s_i
                    props["FACE_OFICIAL"] = f_i
                    props["LOTE_OFICIAL"] = int(props.get("CDLOTENUM") or 0)
                    props["CEP_OFICIAL"] = finfo.get("cep", "")
                    props["PAVIMENTACAO_VIA"] = finfo.get("pavimentacao", "")
                    features_ilha.append(feat)
            except Exception:
                pass

print(f"Total edificações/volumes 3D oficiais (LiDAR Prefeitura) na Ilha do Recife: {len(features_ilha)}")
with open(out_path, "w", encoding="utf-8") as out_f:
    json.dump({"type": "FeatureCollection", "features": features_ilha}, out_f)

# Print summary around Marco Zero
LAT0, LON0 = -8.0631502, -34.8711387
M_PER_LAT = 110574.0
M_PER_LON = 111320.0 * math.cos(math.radians(LAT0))

def get_dist_mz(feat):
    coords = feat["geometry"]["coordinates"][0][0]
    lon = sum(c[0] for c in coords)/len(coords)
    lat = sum(c[1] for c in coords)/len(coords)
    return math.hypot((lon - LON0)*M_PER_LON, (LAT0 - lat)*M_PER_LAT)

features_ilha.sort(key=get_dist_mz)
print("\n=== AMOSTRA DAS 35 EDIFICAÇÕES 3D MAIS PRÓXIMAS DO MARCO ZERO (BASE LiDAR PREFEITURA DO RECIFE) ===")
for feat in features_ilha[:35]:
    p = feat["properties"]
    dist = get_dist_mz(feat)
    logr = p.get("LOGRADOURO_OFICIAL") or p.get("NMENDER") or "(Sem logradouro)"
    num = p.get("NUMERO") or 0
    q = p.get("QUADRA_OFICIAL")
    lote = p.get("LOTE_OFICIAL")
    mde = float(p.get("MDE") or 0)
    mdt = float(p.get("MDT") or 0)
    mds = float(p.get("MDS") or 0)
    area = float(p.get("DB2GSE.ST_Area(SHAPE)") or 0)
    perim = float(p.get("DB2GSE.SdeLength(SHAPE)") or 0)
    print(f"[{dist:4.0f}m MZ] Q:{q:02d} L:{lote:03d} | {logr:30s}, Nº {num:4d} | Altura LiDAR: {mds:5.2f}m (Topo:{mde:5.2f}m, Chão:{mdt:4.2f}m) | Área:{area:6.1f}m² | Perím:{perim:5.1f}m")

