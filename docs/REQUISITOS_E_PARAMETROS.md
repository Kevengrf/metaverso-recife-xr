# Documento de Requisitos e Parâmetros — Metaverso Recife 1:1 XR (Fase Alpha)

**Versão:** `Alpha 1.0.0` (`bundleVersion: 1.0.0`, `AndroidBundleVersionCode: 1`)  
**Engine:** Unity 6 (`6000.6.8f1`)  
**Application ID (Android / Quest):** `com.comunidadeiv.recifevr`

---

## 1. Objetivos da Fase Alpha
Entregar um ambiente navegável fiel à geografia, arquitetura e dinâmica urbana da Ilha do Recife em **escala real 1:1**, validado em build Desktop e **APK Android ARM64 para Meta Quest 3S**, com documentação técnica autossustentável para integração de novos desenvolvedores e seus agentes de IA.

---

## 2. Requisitos Funcionais (RF)

| ID | Módulo / Funcionalidade | Critério Implementado na Fase Alpha | Script(s) Principal(is) |
| :--- | :--- | :--- | :--- |
| **RF-01** | **Cidade Procedural 1:1** | Geração completa de `463` edifícios (IPTU/OSM/LiDAR), `225` ruas/pontes e `739` postes/`31` semáforos/`50` paraciclos/`10` estações Bike PE. | `RecifeVRSceneSetup.cs` |
| **RF-02** | **Marcos e Bairros Históricos** | Modelagem 1:1 de Marco Zero + Letreiro `RECIFE`, Brennand, Av. Rio Branco + BB, Av. Marquês de Olinda, Rua do Bom Jesus, Rua da Guia, Rua da Moeda, Paço Alfândega, Cais do Apolo (TRF5, TRT-6, Prefeitura 925, BRTs), Av. Alfredo Lisboa (Cais do Sertão, Mirante do Paço, Armazéns, Moinho & Moendo na Laje), Praça Tiradentes, EMPREL, CESAR, Gramado/Quadra e Torre Malakoff com muro. | `RecifeVRSceneSetup.cs`, `RecifeBuildingMetadata.cs` |
| **RF-03** | **Locomoção, Veículos & Roubo GTA** | Suporte a **1ª Pessoa**, **3ª Pessoa**, **Carro**, **Moto 160cc**, **Bike PE**, **Patinete Elétrico** (`V`), **Modo Deus/Voo**, roubo de veículos de NPCs/estacionados com **`F` / `Y` / `△`** (`7,5 m` XZ), Minimapa/GPS GTA V (`M`) e teleporte entre `17` pontos. | `RecifeVRPlayerController.cs`, `RecifeGtaSaHudAndMenu.cs` |
| **RF-04** | **Avatares Multi-Escala & Tralalero** | Humano (`1,75 m`), 2 Capivaras animadas (`0,82 m` pé / `0,54 m` 4 patas, 8 clipes) e **Tralalero Tralala (`1,15 m` PBR)** com caminhada, pilotagem visível de moto/bike/patinete e **mordida (`R1`/`RT`/`R`)**. | `RecifeVRPlayerController.cs`, `Recife3D/Capivara/*`, `Recife3D/Tralalero/*` |
| **RF-05** | **Pistola 3D Opcional** | Spawn **desarmado por padrão** (`isPistolEquipped = false`); toggle no Menu de Pausa; compatível com Humano, Capivaras e Tralalero (a pé e *drive-by* em moto/bike/patinete). | `RecifeCapybaraPistol.cs` |
| **RF-06** | **Trânsito Real CTTU & Física** | Fluxo fiel de mão única/dupla nas 4 pontes e vias, faixas de ônibus, bloqueio em calçadões, colisões com derrapagem/tombamento de bikes/motos e pedestres reativos. | `RecifeTrafficSystem.cs`, `RecifeVehicle.cs`, `RecifeCityLifeSystem.cs` |
| **RF-07** | **Câmeras CTTU / Serttel Ao Vivo** | 5 câmeras georreferenciadas com marcadores 3D ciano na rua, blips `CAM` no radar, hack por mira+tiro (*ctOS*) e painel (`C`). | `RecifeCttuLiveCameras.cs`, `RecifeGtaSaHudAndMenu.cs` |
| **RF-08** | **Água, Tubarões, Peixes e Barcos** | Malha URP PBR do Rio Capibaribe, escadaria no Marco Zero, **3 Tubarões 3D** (`Swim`/`Bite`/`Jump` para fora d'água), **28 peixinhos coloridos soltos**, natação física e 10 barquinhos + catamarã. | `RecifeWaterSystem.cs`, `RecifeWaterAnimation.cs`, `RecifeBoatFloating.cs`, `Recife3D/Sharks/*` |
| **RF-09** | **Ciclo 24h & Agendas Urbanas** | Presets solares/noturnos, céu noturno estrelado `#030612` mantendo arquitetura visível, janelas e postes temporizados, Feirinha do Bom Jesus (domingo) e Bares Noturnos da Moeda (`17h–03h`). | `RecifeSunSkyController.cs`, `RecifeNightLightingController.cs`, `RecifeRuaDaMoedaSchedule.cs`, `RecifeBomJesusFeiraSchedule.cs` |
| **RF-10** | **Ferramentas In-Game de Edição/Importação** | Modo criativo, gizmo de rotação e importador runtime de `.obj`. | `RecifeCreativeEditor.cs`, `RecifeRotationGizmo.cs`, `RecifeRuntimeObjImporter.cs` |
| **RF-11** | **Modos de Jogo (`MISTÉRIO` / `CAOS`)** | Menu inicial e de pausa com modo `MISTÉRIO` (`10:00`, `+0:45`/prédio revitalizado, GPS automático e tela de Resultado) e modo `CAOS` (tempo livre com ecossistema completo). | `RecifeGameModeManager.cs`, `RecifeGtaSaHudAndMenu.cs` |
| **RF-12** | **Barras Duplas (Vida + Bom Cidadão)** | HUD Desktop 16:9 e VR com Vida e Bom Cidadão; queda imediata de ~50% na Vida e dreno contínuo sempre que Bom Cidadão `< 25%`. | `RecifeCitizenSystem.cs`, `RecifeGtaSaHudAndMenu.cs` |
| **RF-13** | **Ecossistema do Mangue & Caranguejos-Uçá** | Pedestres descartam lixo (pool de `180`), coleta `[E]`/`[X]`/`[B]`/Grip, escorregão em calçada suja, `24` caranguejos-uçá sensíveis à poluição do mangue e dreno da Capivara (`0.82 m`) em poluição alta. | `RecifeMangroveEcology.cs`, `RecifeCityLifeSystem.cs`, `RecifeWaterSystem.cs` |
| **RF-14** | **Revitalização de 6 Prédios Ociosos & Ônibus** | 6 imóveis ociosos (`371960118`, `371960095`, `371960141`, `371959983`, `371790942`, `371961632`) com limpeza frontal, 4 escolhas de uso, cores vivas + janelas noturnas, quadra protegida, rota GPS Dijkstra e pintura Grande Recife / MobiBrasil / Consórcio Recife / Prefeitura nos ônibus. | `RecifeBuildingRevitalizer.cs`, `RecifeTrafficSystem.cs` |

---

## 3. Requisitos Não-Funcionais (RNF)

| ID | Categoria | Meta / Padrão Obrigatório |
| :--- | :--- | :--- |
| **RNF-01** | **Fidelidade Métrica** | `1 unidade Unity = 1,00 metro real`, centrado em `(-8.0631502, -34.8711387)`. |
| **RNF-02** | **Empacotamento Android / Quest** | `IL2CPP`, `ARM64`, `AndroidMinSdkVersion >= 29`, OpenXR `1.18.0` + Meta OpenXR `2.6.1`, XR Interaction Toolkit `3.6.1`. |
| **RNF-03** | **Startup & Draw Calls** | Obrigatória execução de `OptimizeCitySceneForFastStartupAndFPS()` no build da cena (merge estático por material com `IndexFormat.UInt32` e `StaticBatching`), preservando objetos dinâmicos e evitando varreduras `FindObjects` pesadas em `Awake()`. |
| **RNF-04** | **Determinismo Procedural** | `RecifeVRSceneSetup.BuildCompleteRecifeCity` deve terminar com código de saída `0` (`UNITY_EXIT=0`) sem exceções ou erros `CS` e gerar renders de verificação automatizados em `Renders_Preview/`. |
| **RNF-05** | **Preservação de Contribuições Manuais** | Elementos editados manualmente (ex.: estátua de Chico Science, bolinhas, árvores, mesas e cadeiras da Rua da Moeda em `BuildRuaDaMoedaBars`) não devem ser sobrescritos ao evoluir fachadas vizinhas. |

---

## 4. Tabela de Parâmetros Mestres do Projeto

### 4.1 Parâmetros Geodésicos & Cena
| Parâmetro | Valor Oficial | Onde é Definido |
| :--- | :--- | :--- |
| Origem `(0, 0, 0)` | Lat `-8.0631502`, Lon `-34.8711387` (Rosa dos Ventos) | `tools/fetch_recife_open_data.py`, `RecifeVRSceneSetup.cs` |
| Caixa Geográfica da Ilha | Lat `[-8.0715, -8.0525]`, Lon `[-34.8795, -34.8645]` | `tools/fetch_recife_open_data.py` |
| Base de Edifícios & Ruas | `463` edifícios / `225` logradouros (`475 KB` JSON) | `RecifeVR_Unity/Assets/Recife3D/city_database_unity.json` |
| Base Dados Abertos PCR | `739` postes, `31` semáforos, `50` paraciclos, `10` estações | `RecifeVR_Unity/Assets/Recife3D/recife_open_data_gis.json` |
| Letreiro `RECIFE` (Marco Zero) | Posição `(20.5, 0.08, 15.5)`, rotação `68°` | `RecifeVRSceneSetup.cs` |

### 4.2 Parâmetros de Personagens & Jogabilidade
| Parâmetro | Valor Oficial | Onde é Definido |
| :--- | :--- | :--- |
| Altura Humano | `1.75 m` | `RecifeVRPlayerController.cs` |
| Altura Capivara (Bípede / Quadrúpede) | `0.82 m` (pé) / `0.54 m` (4 patas) | `Carpincho_LowPoly_Playable.fbx`, `Capivara_Playable_082m.fbx` |
| Altura Tralalero Tralala | `1.15 m` (URP PBR, mordida `R1`/`RT`) | `Recife3D/Tralalero/Tralalero.fbx`, `RecifeVRPlayerController.cs` |
| Raio de Roubo de Veículo (`[F]`/`Y`) | `7.5 m` (distância horizontal XZ) | `RecifeVRPlayerController.cs` |
| Fauna Marinha | `3` Tubarões (`Swim`/`Bite`/`Jump`) + `28` Peixinhos | `RecifeWaterSystem.cs`, `Recife3D/Sharks/Shark.fbx` |
| Ossos / Animações Capivara | `21 ossos`, `8 clipes` (`Idle`, `Walk`, `Run`, `Jump`, `Quad_*`, `Swim`) | `Modelos_3D/*`, `Recife3D/Capivara/*.controller` |
| Velocidade Máx. Quadrúpede | `9.4 m/s` | `RecifeVRPlayerController.cs` |
| Estado Inicial da Pistola | Desarmado (`isPistolEquipped = false`) | `RecifeCapybaraPistol.cs` |

### 4.3 Parâmetros de Iluminação, Agenda & Otimização
| Parâmetro | Valor Oficial | Onde é Definido |
| :--- | :--- | :--- |
| Cor do Céu Noturno | `#030612` (com iluminação preservada nas fachadas) | `RecifeSunSkyController.cs`, `RecifeNightLightingController.cs` |
| Luzes Fixas Permanentes (Marcos) | `33` PointLights com sombras desabilitadas (`LightShadows.None`) | `RecifeNightLightingController.cs` |
| Janelas Iluminadas / Postes | Janelas `17:40–03:00` · Postes `17:40–05:00` | `RecifeNightLightingController.cs` |
| Feirinha Bom Jesus | Ativa aos domingos (`dayOfWeekIndex == 0`) | `RecifeBomJesusFeiraSchedule.cs` |
| Bares Rua da Moeda | Ativos `17:00–03:00` | `RecifeRuaDaMoedaSchedule.cs` |
| Prefixo de Streetscapes Otimizados | `06B_` até `06H_`, `06_Rua_Da_Moeda`, `Vegetacao_` | `OptimizeCitySceneForFastStartupAndFPS()` |
| Formato de Índice Pós-Combine | `UnityEngine.Rendering.IndexFormat.UInt32` | `CombineVisualSubmeshesUnderParent()` |

### 4.4 Configuração de Build Android / Meta Quest 3S
| Parâmetro | Valor | Arquivo |
| :--- | :--- | :--- |
| Unity Editor | `6000.6.8f1` (`237b6593792b`) | `ProjectSettings/ProjectVersion.txt` |
| Package / Bundle ID | `com.comunidadeiv.recifevr` | `ProjectSettings/ProjectSettings.asset` |
| Método de Build Batchmode | `RecifeVR.Editor.RecifeVRBuildScript.BuildAndroidAPK` | `Assets/Editor/RecifeVRBuildScript.cs` |
| Caminho do APK Gerado | `RecifeVR_Unity/Builds/Android/RecifeMarcoZeroVR.apk` | `Assets/Editor/RecifeVRBuildScript.cs` |
| Scripting Backend & Arquitetura | `IL2CPP` (`1`) · `ARM64` · `MinSdkVersion 29` | `ProjectSettings/ProjectSettings.asset`, `RecifeVRBuildScript.cs` |
