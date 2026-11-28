---
name: recife-vr-arquitetura-gis
description: Padrões geodésicos 1:1, consulta aos bancos OSM/IPTU/Dados Abertos e construção procedural de edifícios e streetscapes em RecifeVRSceneSetup.cs.
---

# Skill: Arquitetura Urbana 1:1 & GIS — Metaverso Recife

Use esta skill sempre que for criar, reposicionar ou detalhar **edifícios, praças, muros, pontes, quadras ou mobiliário urbano** na Ilha do Recife.

## 1. Regras Geodésicas Obrigatórias
- **Escala:** `1 unidade Unity = 1 metro real`.
- **Origem `(0, 0, 0)`:** Centro da Rosa dos Ventos no Marco Zero (`Lat -8.0631502`, `Lon -34.8711387`).
- **Eixos:** `+X` = Leste, `-X` = Oeste, `+Z` = Norte, `-Z` = Sul.
- **Fonte da Verdade:** Nunca invente coordenadas nem medidas! Consulte antes:
  - `RecifeVR_Unity/Assets/Recife3D/city_database_unity.json` (`osm_id`, `ux`, `uz`, `width_m`, `depth_m`, `height_main_m`, `poly_flat_xz`, `streets[].segments`)
  - `RecifeVR_Unity/Assets/Recife3D/recife_open_data_gis.json` (postes, semáforos, paraciclos, estações Bike PE, árvores)

## 2. Como Adicionar/Refazer um Edifício em `RecifeVRSceneSetup.cs`
1. **Despacho Prioritário:** No loop de edifícios de `BuildCompleteRecifeCity()`, adicione `if (b.osm_id == ...)` **antes** de `TryBuildBomJesusCustomBuilding` e termine com `builtBuildings++; continue;` para evitar duplicidade de malha ou erro de `case` duplicado no `switch`.
2. **Metadados & Colisão:** Sempre preencha `RecifeBuildingMetadata meta` (`buildingName`, `streetName`, `houseNumber`, `estimatedFloors`, `heightMainMeters`, `architecturalStyle`) e anexe `MeshCollider` ou `BoxCollider` fiel (com vão livre em portais atravessáveis como Torre Malakoff).
3. **Fachadas com Relevo Real:** Utilize `IsPointInsideLocalPoly(...)` para orientar a normal `outN` corretamente para fora do polígono antes de posicionar janelas, brises, cobogós ou letreiros.
4. **Iluminação Noturna Automática:** Registre materiais de vidro/letreiro que devem acender à noite em `rioBrancoLitMaterials` com `_EmissionMap = Texture2D.whiteTexture`, `_EmissionColor = Color.black` e `DisableKeyword("_EMISSION")`.

## 3. Como Adicionar Streetscapes (Praças, Quadras, Calçadões)
- Use um prefixo sequencial `06X_` (atual `06H_`) sob `terrainGroup.transform` para manter a hierarquia organizada.
- **Inclua o novo prefixo** na lista `OptimizeCitySceneForFastStartupAndFPS()` (ex.: `|| nm.StartsWith("06H_")`) para garantir static batching no Quest 3S.
- **Proteção contra sobrescrita:** Nunca destrua nem sobreponha props manuais existentes (ex.: `BuildRuaDaMoedaBars` com Chico Science, bolinhas, cadeiras e mesas).
