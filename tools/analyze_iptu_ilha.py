#!/usr/bin/env python3
import csv
import json

path = "/Users/kevenwilliam2015gmail.com/.gemini/antigravity/brain/42879dad-d0a7-464c-a12e-ccfe3471728d/scratch/dados_recife/iptu_2026_bairro_recife.csv"
out_path = "/Users/kevenwilliam2015gmail.com/.gemini/antigravity/brain/42879dad-d0a7-464c-a12e-ccfe3471728d/scratch/dados_recife/iptu_ilha_do_recife_only.csv"

rows_ilha = []
by_bldg = {}

with open(path, encoding="utf-8", errors="replace") as f:
    r = csv.DictReader(f, delimiter=";")
    fieldnames = r.fieldnames
    for row in r:
        if (row.get("bairro") or "").strip().upper() == "RECIFE":
            rows_ilha.append(row)
            key = (row.get("logradouro", "").strip(), row.get("numero", "").strip())
            pav = int(float((row.get("quantidade de pavimentos") or "0").replace(",", ".") or 0))
            area_ter = float((row.get("AREA TERRENO") or "0").replace(",", ".") or 0)
            area_ocup = float((row.get("área ocupada") or "0").replace(",", ".") or 0)
            area_const = float((row.get("AREA CONSTRUIDA") or "0").replace(",", ".") or 0)
            ano = row.get("ano da construção corrigido", "")
            comp = row.get("complemento", "").strip()
            uso = row.get("tipo de uso do imóvel", "").strip()
            tipo_c = row.get("Tipo de Construção", "").strip()
            tipo_e = row.get("Tipo de Empreendimento", "").strip()
            estrut = row.get("Tipo de Estrutura", "").strip()
            lat = row.get("latitude", "")
            lon = row.get("longitude", "")
            if key not in by_bldg:
                by_bldg[key] = {
                    "logradouro": key[0],
                    "numero": key[1],
                    "max_pav": pav,
                    "area_terreno": area_ter,
                    "area_ocupada": area_ocup,
                    "total_area_construida": 0.0,
                    "unidades": 0,
                    "anos": set(),
                    "complementos": set(),
                    "usos": set(),
                    "tipos_construcao": set(),
                    "tipos_empreendimento": set(),
                    "estruturas": set(),
                    "lat": lat,
                    "lon": lon,
                    "cep": row.get("CEP", "")
                }
            b = by_bldg[key]
            if pav > b["max_pav"]: b["max_pav"] = pav
            if area_ter > b["area_terreno"]: b["area_terreno"] = area_ter
            if area_ocup > b["area_ocupada"]: b["area_ocupada"] = area_ocup
            b["total_area_construida"] += area_const
            b["unidades"] += 1
            if ano and ano != "0": b["anos"].add(ano)
            if comp: b["complementos"].add(comp)
            if uso: b["usos"].add(uso)
            if tipo_c: b["tipos_construcao"].add(tipo_c)
            if tipo_e: b["tipos_empreendimento"].add(tipo_e)
            if estrut: b["estruturas"].add(estrut)

with open(out_path, "w", encoding="utf-8", newline="") as out_f:
    w = csv.DictWriter(out_f, fieldnames=fieldnames, delimiter=";")
    w.writeheader()
    w.writerows(rows_ilha)

print(f"Total unidades imobiliárias no Bairro do Recife (IPTU 2026): {len(rows_ilha)}")
print(f"Total edificações/endereços únicos (Logradouro + Número) na Ilha do Recife: {len(by_bldg)}\n")

for k, b in sorted(by_bldg.items(), key=lambda x: (x[0][0], int(x[0][1]) if x[0][1].isdigit() else 99999)):
    anos_str = "/".join(sorted(b["anos"]))[:12]
    usos_str = "/".join(sorted(b["usos"]))[:22]
    tc_str = "/".join(sorted(b["tipos_construcao"]))[:26]
    comp_sample = "; ".join(sorted(b["complementos"])[:3])[:45]
    logr = b["logradouro"]
    num = b["numero"]
    pav = b["max_pav"]
    ater = b["area_terreno"]
    aocup = b["area_ocupada"]
    aconst = b["total_area_construida"]
    print(f"{logr:32s} | Nº {num:5s} | {pav:2d} pav | Terr:{ater:7.1f}m² | Ocup:{aocup:6.1f}m² | Const:{aconst:8.1f}m² | Ano:{anos_str:9s} | {tc_str:26s} | {comp_sample}")

