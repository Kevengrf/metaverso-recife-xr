# Metaverso Recife 1:1 XR — Bairro do Recife (Marco Zero) em Unity 6 & WebXR

Gêmeo Digital Interativo em **Escala Humana Real (`1:1`, `1 unidade = 1 metro`)** da **Ilha do Recife (Recife Antigo / Marco Zero)**, construído para **Meta Quest 3S (OpenXR)** e **PC/Mac (1ª e 3ª Pessoa)** no **Unity 6 (`6000.6.8f1`)**, acompanhado de pipeline procedural em **Blender 5.3 + Python** e visualização **WebXR / 360°**.

![Marco Zero e Água do Rio Capibaribe](Renders_Preview/unity_render_27_rio_agua_textura_e_barquinhos.png)

---

## Principais Funcionalidades e Sistemas

### 1. Gêmeo Digital 1:1 do Bairro do Recife (`RecifeVR_Unity`)
- **463 Edifícios Georreferenciados (`IPTU 2026 + LiDAR PCR + OpenStreetMap`):** alturas, testadas, lotes, quadras e metadados reais inspecionáveis em cena (`RecifeBuildingMetadata`), além de monumentos e conjuntos urbanos modelados sob medida em escala `1:1`:
  - **Praça do Marco Zero:** **Rosa dos Ventos de Cícero Dias (`43 m`)**, Letreiro **`RECIFE`**, **Caixa Cultural (`1912`)**, **Associação Comercial (ACP)**, **Wedge Santander / Marquês 58** e **Sul América**.
  - **Torre de Cristal (`32,3 m`) e Parque das Esculturas de Francisco Brennand** sobre o molhe de arrecifes.
  - **Av. Alfredo Lisboa & Orla Portuária:** **Mirante do Paço** (brutalismo + tensoestrutura), **Itaipava Catorze (Armazém 14)**, **Armazéns do Porto (`7`, `11`, `12`, `13`)**, **Centro de Artesanato**, **Museu Cais do Sertão** (concreto ocre + cobogós brancos 3D contrastados), **Receita Federal** e **Moinho Recife Business & Life + Moendo na Laje** (silos cilíndricos históricos + retrofit + pergulado rooftop).
  - **Eixos Históricos:** **Av. Rio Branco** + **Banco do Brasil / Ponto BB**, **Av. Marquês de Olinda** (palacetes bancários IPHAN), **Rua do Bom Jesus** (Embaixada dos Bonecos Gigantes, Sinagoga Kahal Zur Israel e Feirinha de domingo), **Rua da Guia**, **Rua da Moeda** (**Estátua de Chico Science**, bolinhas, bares noturnos) e **Shopping Paço Alfândega + Igreja Madre de Deus**.
  - **Praça do Arsenal, Tiradentes & Polo Tecnológico:** **Torre Malakoff (`1855`) + Muro do Pátio**, **Paço do Frevo**, **Campo de Futebol Gramado & Quadra Poliesportiva Azul** (pavilhões com telhado cerâmico em L), **Praça Tiradentes**, **EMPREL (Rua do Brum, 123)**, **CESAR & CESAR School**, **Porto Digital (`222`)**, **Polícia Federal**, **TRF5 (`70,6 m`)**, **TRT-6**, **Estações BRT Via Livre** e **Prefeitura do Recife (`925`, `60 m`)**.
- **225 Logradouros, Calçadões e Pontes 1:1:** Av. Rio Branco em pedra portuguesa contínua, Rua do Bom Jesus, Rua da Guia, Rua da Moeda (com mesas, guarda-sóis e cadeiras plásticas nos bares), Cais do Apolo, Alfredo Lisboa, Marquês de Olinda e as pontes **Maurício de Nassau**, **Buarque de Macedo**, **12 de Setembro (Giratória)** e **Limoeiro**.
- **Dados Abertos Oficiais PCR:** `739` postes de iluminação pública (LED e vapor de sódio), `31` semáforos CTTU sincronizados, `50` paraciclos, `10` estações Bike PE e árvores tombadas.

### 2. Personagens Jogáveis: Humano (`1,75 m`), Capivaras (`0,82 m`) & Tralalero Tralala (`1,15 m`)
Troque de skin em tempo real pelo **Menu Estilo GTA (`ESC` / `Start`)** ou tecla **`K`**:
- **`HUMANO 1.75M`:** avatar articulado em escala humana real (`1,75 m`), jogável em **1ª Pessoa** e **3ª Pessoa**.
- **`CAPIVARA LOW-POLY` (`Carpincho_LowPoly_Playable.fbx`) & `CAPIVARA 2` (`Capivara_Playable_082m.fbx`):**
  - Escala fiel de **capivara em pé (`0,82 m` bípede / `0,54 m` quadrúpede)** — nunca esticada para tamanho humano.
  - Esqueleto de **21 ossos** gerado via Blender 5.3 com **8 clipes de animação nativos**: `Capy_Idle`, `Capy_Walk`, `Capy_Run`, `Capy_Jump` (em pé), `Capy_Quad_Idle`, `Capy_Quad_Walk`, `Capy_Quad_Run` (4 patas) e `Capy_Swim` (nado).
  - **Alternância Bípede ↔ Quadrúpede em tempo real:** pressione **`G` / `Tab`** no teclado (ou **`△` / `Y`** no controle quando estiver com a Capivara fora de veículos) para alternar entre andar em pé e correr nas 4 patas (até `11,2 m/s`).
- **`TRALALERO TRALALA` (`Tralalero.fbx` — PBR + Tênis Azuis, `1,15 m`):**
  - Tubarão bípede texturizado em **URP PBR** (*Albedo*, *Normal* e *MetallicSmoothness*), jogável a pé (`Idle`/`Walk`/`Swim`), atirando com a **Pistola 3D** (a pé ou em *drive-by*), pilotando visivelmente **Moto 160cc**, **Bike PE**, **Patinete Elétrico** e **Carro**.
  - **Ataque de Mordida:** pressione **`R1` (`RB`)** ou **`RT` (`R2`)** no controle (ou **`R`** / clique no mouse) para dar um bote frontal com estalo de mandíbula que derruba NPCs e impacta veículos.

![Tralalero Tralala na Moto 160cc no Marco Zero](Renders_Preview/unity_render_54_tralalero_na_moto.png)

### 3. Pistola 3D Funcional (1ª e 3ª Pessoa + Drive-By)
- O personagem sempre inicia **desarmado**; equipe ou guarde a pistola pelo **Menu de Pausa (`ESC`)**.
- Habilitada para **Humano (`1,75 m`)**, **Capivaras (`0,82 m`)** e **Tralalero Tralala (`1,15 m`)**, em **1ª Pessoa** (*viewmodel* 3D com recuo do ferrolho prateado e *muzzle flash*), **3ª Pessoa** e *drive-by* sobre Moto, Bike e Patinete.
- Balística interativa com faíscas, ricochete sonoro e reação física em veículos, pedestres, ciclistas, água e câmeras da CTTU.

### 4. Trânsito Oficial CTTU, Roubo Estilo GTA (`[F]`), Motos, Bikes e Patinetes
- **Fluxo Viário Fiel à CTTU & Horário Dinâmico:** sentidos reais de mão única e mão dupla nas pontes e avenidas, densidade/velocidade variável por horário (pico, comercial, noturno, madrugada **Linha 515 Bacurau**), ônibus do Grande Recife integrados ao **RUMO** (tecla `O`) e bloqueio veicular nos calçadões pedonais.
- **Roubo / Montaria Estilo GTA (`[F]` ou `△` / `Y`):**
  - Aproxime-se (`<= 7,5 m`) de qualquer **Bike PE**, **Patinete Elétrico**, **Moto 160cc**, **Carro** ou **Ônibus** (em movimento ou estacionados no Marco Zero) e pressione **`F`** (ou **`△` / `Y`** no controle) para derrubar o piloto e assumir o veículo em 3ª pessoa; pressione novamente para sair.
  - Também é possível alternar direto entre **Andar (1A/3A)**, **Carro (1A/3A)**, **Moto 160cc**, **Bike PE**, **Patinete** e **Modo Deus/Voo** pela tecla **`V`** ou pelo Menu.
- **Física de Batida e Queda (`RecifeVehicle` & `RecifeCityLifeSystem`):** colisões geram derrapagem, giro, tombamento lateral de motos, som de batida, fumaça, pisca-alerta e ejeção separada de ciclistas e bicicletas.

### 5. Câmeras de Trânsito CTTU / Serttel Estilo *Watch Dogs (ctOS)*
- Ícones 3D ciano flutuantes nas coordenadas reais das câmeras da Prefeitura do Recife (`CAMFT009` Marco Zero, `CAM-LB14` Av. Rio Branco, `CTTU-AP01` Cais do Apolo × Buarque de Macedo, `CAMFT008` Prefeitura e `CAM-LB13` Cais de Santa Rita) + indicadores `CAM` no radar circular.
- **Hack por Mira e Tiro:** aponte a mira para o ícone da câmera na rua (linha de conexão *ctOS* trava no alvo) e **atire/clique** para abrir na tela a caixa com as imagens em tempo real da Serttel/CTTU (ou pressione `C` a qualquer momento).

### 6. Água Texturizada do Rio Capibaribe, Tubarões, Peixinhos e Barquinhos
- **Textura Estuarina + Normal Map Animado (`RecifeWaterSystem` & `RecifeWaterAnimation`):** ondulação contínua, reflexo especular, som de marola e escadaria de granito no píer do Marco Zero para descer na água e subir de volta.
- **Fauna Marinha (`Shark.fbx` + 28 Peixinhos Soltos):**
  - **3 Tubarões 3D** rigados com animações `Swim`, `Bite` e `Jump` patrulhando o estuário do Marco Zero e o Rio Capibaribe, realizando **mordidas com splash** e **saltos parabólicos altos para fora da água**.
  - **28 peixinhos coloridos soltos** nadando e saltando próximos às margens, fugindo quando o tubarão avança.
- **Natação Completa:** **Humano**, **Capivaras** e **Tralalero** flutuam com empuxo físico, anéis de espuma 3D e áudio de braçadas/*splash*.
- **Frota de Barquinhos:** catamarã da travessia Marco Zero ↔ Brennand + **10 barquinhos coloridos** navegando pelo estuário e pelo Rio Capibaribe (com convés sólido onde o jogador pode subir).

### 7. Ciclo Solar 24h, Minimapa GTA V, GPS & Iluminação Noturna Viva
- **Minimapa & Mapa Interativo GTA V (`[M]`):** zoom, marcação de waypoint e rota roxa via **Dijkstra** sobre o grafo real das ruas (`RecifeRoadGraph.json`).
- À noite, **apenas o céu escurece (`#030612` estrelado)** enquanto os prédios históricos permanecem nítidos e coloridos, com janelas acesas (`17h40–03h00`), postes públicos iluminados (`17h40–05h00`) e bares da Rua da Moeda movimentados (`17h00–03h00`).

---

## Controles (PC, Gamepad e Meta Quest 3S)

| Ação | Teclado & Mouse | Controle (PS / Xbox) | Meta Quest 3S (OpenXR) |
| :--- | :--- | :--- | :--- |
| **Mover / Nadar / Pilotar** | `W A S D` / Setas | Analógico Esquerdo (`RT`/`LT` no veículo) | Thumbstick Esquerdo |
| **Olhar / Mirar** | Mouse (`Botão Direito` mira) | Analógico Direito (`LT` mira) | Visão 6DoF + Controle Direito |
| **Atirar (quando equipado)** | `Clique Esquerdo` | `RT` (`R2`) | Gatilho Direito (`Trigger`) |
| **Mordida do Tralalero Tralala** | `R` / `Clique Direito` (ou Esq. desarmado) | **`R1` (`RB`) ou `RT` (`R2`)** | Grip Direito (ou Trigger desarmado) |
| **Trocar Skin (Humano/Capivaras/Tralalero)** | `K` (ou Menu `ESC`) | Menu `Start` | Menu HUD |
| **Correr / Nadar Rápido** | `Shift Esquerdo` | `L3` / `LB` | Grip Esquerdo |
| **Pular / Impulso n'Água** | `Espaço` | `✕` / `A` (`Button South`) | Botão `A` |
| **Roubar / Entrar / Sair de Veículo (Bike/Moto/Carro)** | **`F`** | **`△` / `Y`** (perto ou dentro do veículo) | Menu / Grip |
| **Alternar Bípede ↔ Quadrúpede (Capivara)** | `G` ou `Tab` | `△` / `Y` (longe de veículos) | Botão `Y` |
| **Ciclar Modo (Pedestre/Carro/Moto/Bike/Voo)** | `V` (`P` troca 1ª/3ª pessoa) | `○` / `B` | Botão `B` |
| **Câmeras CTTU / Painel Ônibus RUMO** | `C` (CTTU) · `O` (Ônibus) · `L` (Letterbox) | `D-Pad Cima` | Menu HUD |
| **Menu Principal / Mapa GTA V (GPS)** | `ESC` (Menu) · `M` (Mapa) | `Start` / `Options` | Botão Menu |

---

## Estrutura do Repositório

```text
metaverso/
├── RecifeVR_Unity/                     # Projeto Principal Unity 6 (6000.6.8f1) — OpenXR + Desktop
│   ├── Assets/
│   │   ├── Editor/
│   │   │   ├── RecifeVRSceneSetup.cs   # Construtor procedural 1:1 completo da Ilha do Recife
│   │   │   └── RecifeVRBuildScript.cs  # Script de build Android ARM64 (Meta Quest 3S)
│   │   ├── Recife3D/
│   │   │   ├── Capivara/               # FBXs jogáveis (0,82m), Texturas e AnimatorControllers (8 clips)
│   │   │   ├── Sharks/                 # Tubarão 3D rigado (Shark.fbx + Swim/Bite/Jump) e prefab
│   │   │   ├── Tralalero/              # Skin jogável Tralalero Tralala (Tralalero.fbx + texturas URP PBR)
│   │   │   ├── Props/                  # Torre de Cristal, Chico Science e Cadeira de Bar (.obj)
│   │   │   ├── Generated/              # Materiais e texturas procedurais geradas pelo setup
│   │   │   ├── city_database_unity.json
│   │   │   └── recife_open_data_gis.json
│   │   ├── Scenes/
│   │   │   └── RecifeMarcoZeroVR.unity # Cena principal 1:1 pronta para Play
│   │   └── Scripts/                    # Controladores C# (Player, Pistola, Água, Trânsito, CTTU, HUD...)
│   ├── Packages/manifest.json
│   └── ProjectSettings/
├── Modelos_3D/                         # Pipelines Blender 5.3 + Python de Rigging e Escultura 3D
│   ├── Carpincho_LowPoly/              # Capivara Low-Poly facetada (rig 21 ossos + 8 animações)
│   ├── Capivara_3D/                    # Capivara estilizada 2K (rig bípede/quadrúpede/nado + GIF)
│   └── Retrato_3D/                     # Escultura 3D facial procedural em Blender
├── Renders_Preview/                    # Renders 16:9 gerados direto da câmera do Unity 6
├── tools/                              # Extratores Python (LiDAR PCR, IPTU, OSM, Dados Abertos)
├── index.html / app.js / styles.css    # Protótipo WebXR / Salas 360° (BBTS & Comunidade IV)
├── Guia_Transito_E_Cameras_CTTU_Recife_Antigo.md
├── Catalogo_Recife_Antigo_Construcoes_E_Lugares.md
└── Catalogo_Construcoes_Recife_Antigo.csv
```

---

## Como Executar

### Opção A — Unity 6 (Cena Interativa Completa 1:1 / Meta Quest 3S)
1. Abra a pasta `RecifeVR_Unity` no **Unity Hub** com o **Unity `6000.6.8f1`** (suporte Android + OpenXR instalados caso vá exportar para Quest).
2. Abra a cena `Assets/Scenes/RecifeMarcoZeroVR.unity` e clique em **Play**.
3. Caso queira regerar toda a cidade proceduralmente do zero a partir das bases JSON/GIS, use o menu superior do Editor:
   - `RecifeVR 1:1 -> Reconstruir Cidade do Recife 1:1 Completa` (executa `RecifeVRSceneSetup.BuildCompleteRecifeCity`).

### Opção B — Visualizador WebXR / Salas 360° no Navegador
```bash
python3 -m http.server 8080
```
Acesse `http://localhost:8080` no navegador desktop ou no **Meta Quest Browser**.

---

## Esteira de Desenvolvimento Alpha — Para Devs & Assistentes de IA

> **Novo no time? Comece por aqui para contextualizar você e sua IA em 1 minuto:**

1. **[AI_ONBOARDING.md — Manual Completo de Contexto para sua IA](AI_ONBOARDING.md)**  
   Consolidado com todas as regras arquiteturais, projeção geodésica `1:1`, convenções dos scripts, proteção ao bake estático (`UInt32` / `StaticBatching`), comportamento noturno e checklist de validação visual.
2. **[Requisitos e Parâmetros Oficiais — Fase Alpha](docs/REQUISITOS_E_PARAMETROS.md)**  
   Matriz de requisitos (`RF-01..10`, `RNF-01..05`), tabela de constantes do projeto, horários do ciclo 24h e alvos de compilação Android / Meta Quest 3S (`IL2CPP`, `ARM64`, `MinSdkVersion 29`).
3. **[Catálogo Categorizado de Referências e Fontes](docs/CATALOGO_REFERENCIAS_E_FONTES.md)**  
   Inventário completo das fontes geoespaciais (`OSM`, `IPTU 2026`, `LiDAR`, `Dados Abertos PCR`, `CTTU/Serttel`), referências arquitetônicas reais setor a setor e pipelines Blender/Python.
4. **[Skills Portáteis do Projeto (`skills/INSTALL_SKILLS.md`)](skills/INSTALL_SKILLS.md)**  
   4 skills no padrão `SKILL.md` (`recife-vr-arquitetura-gis`, `recife-vr-otimizacao-quest`, `recife-vr-sistemas-gameplay`, `recife-vr-verificacao-visual`) prontas para instalar no **Antigravity**, **Claude Code** ou **Cursor**.

### Compilação Headless de Cena e APK (Meta Quest 3S)
> Feche antes qualquer janela aberta do Unity Editor para evitar bloqueio da pasta `Library/`.

```bash
# 1. Reconstruir cena procedural 1:1 + gerar renders de verificação
/Applications/Unity/Hub/Editor/6000.6.8f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -quit -projectPath "RecifeVR_Unity" \
  -executeMethod RecifeVRSceneSetup.BuildCompleteRecifeCity \
  -logFile "RecifeVR_Unity/build_scene.log"

# 2. Compilar APK Android ARM64 para Meta Quest 3S (RecifeVR_Unity/Builds/Android/RecifeMarcoZeroVR.apk)
/Applications/Unity/Hub/Editor/6000.6.8f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -quit -projectPath "RecifeVR_Unity" \
  -executeMethod RecifeVR.Editor.RecifeVRBuildScript.BuildAndroidAPK \
  -logFile "RecifeVR_Unity/build_apk.log"
```

---

## Documentação Complementar
- **[Manual de Onboarding para IA (`AI_ONBOARDING.md`)](AI_ONBOARDING.md)**
- **[Requisitos e Parâmetros (`docs/REQUISITOS_E_PARAMETROS.md`)](docs/REQUISITOS_E_PARAMETROS.md)**
- **[Catálogo de Referências e Fontes (`docs/CATALOGO_REFERENCIAS_E_FONTES.md`)](docs/CATALOGO_REFERENCIAS_E_FONTES.md)**
- **[Guia de Instalação das Skills (`skills/INSTALL_SKILLS.md`)](skills/INSTALL_SKILLS.md)**
- **[Guia Oficial de Trânsito, Sentidos Viários e Câmeras CTTU](Guia_Transito_E_Cameras_CTTU_Recife_Antigo.md)** — regras reais de mão única/dupla nas pontes e avenidas + lista das câmeras ao vivo Serttel/CTTU.
- **[Catálogo Completo 1:1 de Construções e Marcos do Recife Antigo](Catalogo_Recife_Antigo_Construcoes_E_Lugares.md)** (+ planilha completa em `Catalogo_Construcoes_Recife_Antigo.csv`).
- **[Pipeline de Modelos e Animações 3D no Blender (`Modelos_3D/README.md`)](Modelos_3D/README.md)**.
