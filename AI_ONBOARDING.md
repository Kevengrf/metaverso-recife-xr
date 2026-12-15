# Guia de Contexto para Assistentes de IA (`AI_ONBOARDING.md`) — Metaverso Recife 1:1 XR

> **Leia este arquivo por completo antes de alterar qualquer código C#, Python, cena `.unity` ou JSON neste repositório.**
> Ele consolida todo o histórico técnico, parâmetros imutáveis, decisões arquiteturais e regras de qualidade construídas até a **Fase Alpha** do projeto.

---

## 1. Missão e Natureza do Projeto
O **Recife Marco Zero VR** (`RecifeVR_Unity`) é um **Gêmeo Digital Interativo 1:1** (`1 unidade Unity = 1 metro real`) da **Ilha do Recife (Bairro do Recife Antigo / Km 0)**, construído em **Unity 6 (`6000.6.8f1`)** para rodar simultaneamente em:
1. **Desktop (macOS / Windows / Linux):** 1ª Pessoa, 3ª Pessoa, Modo Carro e Modo Drone/Deus (`V`, `F`, `ESC`, `K`, `G`, `C`).
2. **Meta Quest 3S (Android ARM64 + IL2CPP + OpenXR `com.unity.xr.meta-openxr`):** app ID `com.comunidadeiv.recifevr`.

---

## 2. Verdade Geodésica & Sistema de Coordenadas (INVIOLÁVEL)
- **Origem absoluta `(0, 0, 0)` no Unity:** Centro da Rosa dos Ventos de Cícero Dias no **Marco Zero** (`ORIGIN_LAT = -8.0631502`, `ORIGIN_LON = -34.8711387`).
- **Projeção local plana (`tools/fetch_recife_open_data.py`):**
  - `+X` = Leste (oceano / Molhe de Brennand / Cais do Sertão).
  - `-X` = Oeste (Av. Rio Branco / Porto Digital / Pontes para Santo Antônio).
  - `+Z` = Norte (Rua do Bom Jesus / Praça do Arsenal / Praça Tiradentes / Moinho Recife / Prefeitura 925).
  - `-Z` = Sul (Av. Marquês de Olinda / Rua da Moeda / Paço Alfândega / Mirante do Paço / Armazém 14).
  - `Y = 0` = cota média da pavimentação seca; nível d'água do estuário definido pelo `RecifeWaterSystem`.
- **Nunca chute coordenadas:** Sempre consulte [`RecifeVR_Unity/Assets/Recife3D/city_database_unity.json`](RecifeVR_Unity/Assets/Recife3D/city_database_unity.json) (edifícios `osm_id`, `poly_flat_xz`, `height_main_m`, `ux`, `uz` e segmentos viários `streets`) ou [`RecifeVR_Unity/Assets/Recife3D/recife_open_data_gis.json`](RecifeVR_Unity/Assets/Recife3D/recife_open_data_gis.json) antes de posicionar qualquer edifício, poste ou monumento.

---

## 3. Arquitetura Procedural da Cena (`RecifeVRSceneSetup.cs`)
A cena `RecifeVR_Unity/Assets/Scenes/RecifeMarcoZeroVR.unity` é **gerada de forma determinística** pelo construtor de Editor [`RecifeVRSceneSetup.BuildCompleteRecifeCity()`](RecifeVR_Unity/Assets/Editor/RecifeVRSceneSetup.cs):

### Ordem das Camadas na Hierarquia
1. `01_Ilha_MarcoZero_Solo_E_Molhe` — terreno base, pedra portuguesa da Av. Rio Branco, calçadões e streetscapes dedicados (`06B_` a `06H_`), Praça Tiradentes, Gramado & Quadra Poliesportiva, Letreiro `RECIFE` e vegetação.
2. `02_Malha_Viaria_*_Logradouros_E_Pontes` — 225 ruas/avenidas e 4 pontes (`Maurício de Nassau`, `Buarque de Macedo`, `12 de Setembro`, `Limoeiro`).
3. `03_Edificios_Ilha_Do_Recife_*` — **463 edifícios** georreferenciados (`RecifeBuildingMetadata`) com dispatch prioritário para marcos 1:1 antes do fallback genérico `TryBuildBomJesusCustomBuilding` / extrusão simples:
   - Marco Zero & Alfredo Lisboa: **Caixa Cultural (`371959997`)**, **ACP**, **Wedge Santander/Marquês 58**, **Sul América**, **Shopping Paço Alfândega + Madre de Deus**, **Armazéns do Porto / Itaipava 14 (`846728727`, `51816249`...)**, **Mirante do Paço (`51829359`)**, **Cais do Sertão (`619552657`, `619552658`)**, **Moinho Recife & Moendo na Laje (`371961590`, `371961573`...)**.
   - Praça do Arsenal & Eixos Históricos: **Torre Malakoff + Muro do Pátio (`371961535`)**, **Paço do Frevo**, **Rua do Bom Jesus** (incl. Sinagoga Kahal Zur Israel & Embaixada dos Bonecos), **Rua da Guia**, **Av. Marquês de Olinda**, **Av. Rio Branco + Banco do Brasil** (boulevard em piso intertravado "tijolinhos", ondas de pedra portuguesa suaves apenas na calçada de esquina a esquina diante do Banco do Brasil, árvores **Coração-de-Negro** de copa enorme, bares **Frêge / Bodega de Véio / Armazém Rio Branco** com mesas/cadeiras de madeira e guarda-sol quadrado, e **espaço/pátio lateral fechado com muro e portão**, sem a antiga `Travessa do Apolo` aberta), **Av. Barbosa Lima / Rua dos Amores (Rua da Sorte)** (portal de entrada, sombrinhas de frevo suspensas e murais coloridos), **Rua da Moeda** (mantendo bares noturnos, cadeiras, mesas, copas enormes, bolinhas de concreto e **Estátua de Chico Science** intactos!).
   - Eixo Cais do Apolo / Tiradentes: **EMPREL (`371964305`)**, **CESAR (`371964318`, `371961581`, `371961559`)**, **TRF5 (`70.6m`)**, **Prefeitura do Recife (`925`, `60m`)**, **BRT Via Livre (`695755253`, `695755245`)**, **Quartéis com Telhado Cerâmico (`371964323`, `371961544`)**.
4. `04_Dados_Abertos_PCR_Postes_Semaforos_Arvores` — `739` postes públicos, `31` semáforos CTTU, `50` paraciclos, `10` estações Bike PE e árvores georreferenciadas.
5. `RecifeWaterSystem` + `RecifeTrafficSystem` + `RecifeCityLifeSystem` + `RecifeCttuLiveCameras` + `RecifeNightLightingController` + `RecifeSunSkyController` + `RecifeVRPlayerController` + `RecifeGtaSaHudAndMenu`.
6. `09_Loop_Gameplay_Recife` — `RecifeGameModeManager` (Modos `MISTÉRIO` 10:00 + `0:45`/prédio e `CAOS` Tempo Livre), `RecifeCitizenSystem` (Barras Duplas `Vida` + `Bom Cidadão` com regra crítica `< 25%`), `RecifeMangroveEcology` (pools de lixo, escorregão nas calçadas, caranguejos-uçá no mangue e vulnerabilidade da Capivara `0,82 m`) e `RecifeBuildingRevitalizer` (6 prédios ociosos georreferenciados com casca overlay dinâmica sem quebrar o `StaticBatching` `UInt32`, integrados ao GPS Dijkstra e câmeras CTTU).

---

## 4. Regras Inegociáveis (Aprendidas ao Longo do Projeto)

### A. Performance & Startup (Quest 3S + macOS)
1. **Sempre manter o bake estático no final de `BuildCompleteRecifeCity()`:** `OptimizeCitySceneForFastStartupAndFPS()` combina sub-malhas estáticas por material via `CombineMeshes(..., false)` com **`IndexFormat.UInt32`** (evita limite de 65k vértices!) e ativa `StaticBatching`.
2. **Nunca combinar objetos dinâmicos/interativos (`IsProtectedFromMeshBake`):** preserve intactos nós com `Collider`, `Light`, `Animator`, `RecifeRuaDaMoedaSchedule`, `RecifeBomJesusFeiraSchedule`, `Estatua_Chico_Science`, água, veículos e NPCs.
3. **Sem varredura pesada em `Awake()`:** `RecifeNightLightingController.Awake()` já recebe `rioBrancoLitMaterials` preenchido pelo Setup e **não** varre todos os `MeshRenderer` da cena quando a lista já foi populada.

### B. Escala Real dos Personagens & Combate/Veículos/Fauna
1. **Humano = `1,75 m`.**
2. **Capivaras (`Carpincho_LowPoly_Playable.fbx` e `Capivara_Playable_082m.fbx`) = `0,82 m` em pé e `0,54 m` em 4 patas (`△`/`Y`/`G`).** NUNCA esticar a capivara para tamanho humano.
3. **Tralalero Tralala (`Assets/Recife3D/Tralalero/Tralalero.fbx`, URP PBR) = `1,15 m`:** selecionado via tecla `K` ou Menu (`PlayerSkin.Tralalero_Tralala`); caminha, nada, atira com pistola (a pé e *drive-by*), pilota visivelmente sobre Moto 160cc / Bike PE / Patinete em `ApplyTwoWheelerRiderPoseLate()`, e realiza **Ataque de Mordida** (`TriggerTralaleroBite()`) via `R1`/`RT` (`RB`/`R2`), `R` ou clique do mouse.
4. **Roubo de Veículos estilo GTA (`[F]` ou `△`/`Y`):** `UpdateNearbyHijackPrompt()` / `TryHijackOrToggleVehicle()` usa distância **XZ horizontal `<= 7,5 m`** sobre `RecifeCityLifeSystem` (Bikes PE / Patinetes — incluídos estacionados em Marco Zero) e `RecifeTrafficSystem` (Motos / Carros / Ônibus — preservando motos e veículos estacionados ativos em todos os horários). O atalho de Letterbox foi movido para **`L`**.
5. **Pistola 3D (`RecifeCapybaraPistol`):** O jogador sempre inicia **desarmado (`isPistolEquipped = false`)** e ativa/guarda a pistola pelo Menu de Pausa (`ESC` -> `PISTOLA 3D`). Funciona com Humano, Capivaras e Tralalero (a pé e em veículos de duas rodas).
6. **Tubarões & Peixes no Rio (`RecifeWaterSystem.cs`):** `Assets/Recife3D/Sharks/Shark_Prefab.prefab` (otimizado de `Shark.blend` via Blender para ~15k verts + rig `Swim`/`Bite`/`Jump`) instancia 3 tubarões autônomos com mordida + salto para fora d'água e 28 peixinhos coloridos soltos no estuário e Capibaribe.
7. **Renderização URP PBR:** Materiais gerados via `RecifeShaderHelper` (`Universal Render Pipeline/Lit` com *Smoothness*, *Metallic* e *Normal Map*). Ao rodar Unity Editor no macOS com SSD restrito, mantenha `>= 6 GiB` livres para evitar erro `CS2012` em `Library/Bee/`.

### C. Iluminação Noturna & Estética
1. **À noite, apenas o céu escurece (`#030612` estrelado):** não escureça os prédios históricos com fog escuro ou luz ambiente zerada; mantenha a visibilidade colorida dos casarões com as janelas acesas (`17h40–03h00`) e os postes ligados (`17h40–05h00`).
2. **Feirinha & Bares:** Feirinha da Rua do Bom Jesus ativa apenas aos domingos (`dayOfWeekIndex == 0`); Bares Noturnos da Rua da Moeda ativos das `17h00` às `03h00`.

### D. Alinhamento de Shaders, Calçadas, Vias e Trânsito (`1:1` Sem Z-Fighting)
1. **Hierarquia Vertical Imutável (`Y` em metros):**
   - Solo base da ilha (`Chao_Solido_Ilha`): topo `Y = 0.00m`
   - Pistas carroçáveis de asfalto: `Y = 0.042m`
   - Pistas carroçáveis em paralelepípedo: `Y = 0.070m`
   - Vias pedonais de pedra (`Bom Jesus`, `Guia`, `Moeda`): `Y = 0.105m`
   - Esplanada Marco Zero & Av. Rio Branco: `Y = 0.120m`–`0.132m` (Rosa dos Ventos em `Y = 0.145m`)
   - Calçadas elevadas (`Calcada_*`): `Y = 0.140m`–`0.145m` (nunca cruzar calçadas por dentro do círculo do Marco Zero!)
2. **UV Planar Mundial Contínuo:** Ruas de pedra e calçadas utilizam UV planar em coordenadas mundiais (`mainTextureScale = Vector2.one` / `1.4f` nos materiais de calçada com `BuildExtrudedBuildingMesh`, e nunca escalas altas tipo `28x64` para evitar moiré/cintilação).
3. **Rotação Left-Handed em Unity (`Quaternion.Euler(0, +θ, 0)`):** No eixo Y do Unity, valores **positivos** giram `+X` na direção `-Z` (sentido horário visto de cima). Quarteirões entre EMPREL (`371964305`), CESAR Bione (`371961581`), Praça Tiradentes e o Quartel do Gramado (`371964323`) usam ângulos positivos **`+10.2°` a `+13.0°`**.
4. **Ônibus Grande Recife & Paradas RUMO (`RecifeGrandeRecifeBusAPI.cs`) + Trânsito Dinâmico por Horário:** Coordenadas oficiais UTM 25S extraídas de `virtual.granderecife.pe.gov.br/rumo/json_mapa_paradas` e `/rumo/json_modal_paradas`; painel em tempo real acessível via **Menu -> `ONIBUS GRANDE RECIFE`** ou tecla **`[O]`** (`[R]` atualiza ao vivo da API RUMO); fluxo viário do **Cais do Apolo / Alfredo Lisboa** segue exatamente os vértices de pista do `city_database_unity.json` com densidade/velocidade dinâmica por horário (pico `06:30–09:00` e `16:30–19:30` = 100% + congestionamento `0.76x`; comercial `09:00–16:30` = 72%; noturno = 42%; madrugada `00:00–05:30` = 20% com táxis e **Linha 515 Bacurau**). Orla Oeste do `islandShorelinePoly` e muretas devem permanecer **sempre a Oeste dos prédios beira-rio** para nunca vazar água sob os edifícios.
5. **Sensores CTTU Watch Dogs Opcionais (`RecifeCttuLiveCameras.cs`):** Ícones 3D/HUD, raio ciano e blips `CAM` no radar iniciam **ocultos (`cttuSensorsVisible = false`)** e são ativados apenas quando o usuário habilita no Menu (`CAMERAS CTTU`).
6. **Minimapa & Mapa Interativo GTA V + GPS (`RecifeGtaSaHudAndMenu.cs`):** Minimapa retangular com zoom dinâmico no canto inferior esquerdo e tela completa de Mapa no Menu (`[M]`): zoom por scroll/`+-`, arraste do mapa, legenda clicável à direita, marcação de waypoint por clique e cálculo de **rota roxa via Dijkstra** no grafo real `Assets/Resources/RecifeRoadGraph.json` sobre o mapa `Assets/Resources/RecifeGTAV_Map.png`.

---

## 5. Esteira Padrão para Qualquer Nova Feature (Skill Workflow)
1. **Planejar em JSON:** Identifique os `osm_id` e logradouros exatos em `city_database_unity.json`.
2. **Codificar no Builder & Runtime:** Crie/edite o builder em `RecifeVRSceneSetup.cs`, garanta `meta.*`, `MeshCollider`, `rioBrancoLitMaterials` e `OptimizeCitySceneForFastStartupAndFPS()`. Se for área com spawn/radar/luz, atualize também `RecifeGtaSaHudAndMenu.cs` e `RecifeNightLightingController.cs`.
3. **Reconstruir + Renderizar em Batchmode (`UNITY_EXIT=0`):**
   ```bash
   pkill -x Unity || true; sleep 2
   /Applications/Unity/Hub/Editor/6000.6.8f1/Unity.app/Contents/MacOS/Unity \
     -batchmode -quit -projectPath "RecifeVR_Unity" \
     -executeMethod RecifeVRSceneSetup.BuildCompleteRecifeCity \
     -logFile "RecifeVR_Unity/build_scene.log"
   ```
4. **Inspecionar Visualmente:** Confira os `unity_render_*.png` gerados em `Renders_Preview/` antes de commitar ou gerar APK.
5. **Compilar APK Quest 3S:** `RecifeVR.Editor.RecifeVRBuildScript.BuildAndroidAPK` -> `Builds/Android/RecifeMarcoZeroVR.apk`.
6. **Skills Locais:** Instale as skills de [`skills/`](skills/INSTALL_SKILLS.md) no seu editor/IA para carregar automaticamente estas regras por domínio.
