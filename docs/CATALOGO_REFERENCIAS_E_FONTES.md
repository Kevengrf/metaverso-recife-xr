# Catálogo de Referências e Fontes — Metaverso Recife 1:1 XR

Este catálogo categoriza todas as fontes de dados geoespaciais, referências arquitetônicas, normas viárias, ativos 3D e documentações acumuladas até a **Fase Alpha**.

---

## 1. Dados Geoespaciais, Cadastro & Infraestrutura Pública
| Fonte | Conteúdo Extraído | Consumo no Projeto |
| :--- | :--- | :--- |
| **OpenStreetMap (OSM)** | Polígonos (`poly_flat_xz`), `osm_id`, geometria de 225 logradouros, 4 pontes, sentidos `oneway`, parques e edifícios. | `tools/build_planta_completa_ilha.py` -> `Recife3D/city_database_unity.json` |
| **LiDAR PCR + IPTU 2026 (Prefeitura do Recife)** | Alturas reais de volumetria (`height_main_m`, `height_max_m`), pavimentos estimados, quadras (`Q001..Q321`) e área construída. | `tools/analyze_iptu_ilha.py`, `tools/extract_lidar_ilha.py` |
| **Portal Dados Abertos PCR** (`dados.recife.pe.gov.br`) | Localização georreferenciada de **739 postes**, **31 semáforos CTTU**, **50 paraciclos**, **10 estações Bike PE** e árvores. | `tools/fetch_recife_open_data.py` -> `Recife3D/recife_open_data_gis.json` |
| **CTTU Recife + Serttel** (`transito-recife.serttel.com.br`) | Sentidos oficiais de mão única/dupla nas pontes/vias, faixas exclusivas de ônibus e coordenadas + feeds ao vivo de **5 câmeras** (`CAMFT009`, `CAM-LB14`, `CTTU-AP01`, `CAMFT008`, `CAM-LB13`). | `Guia_Transito_E_Cameras_CTTU_Recife_Antigo.md`, `RecifeTrafficSystem.cs`, `RecifeCttuLiveCameras.cs` |
| **ESIG / IPHAN Recife Antigo** | Nomes históricos de casarões tombados e traçado patrimonial das Zonas Especiais de Preservação do Bairro do Recife. | `Catalogo_Recife_Antigo_Construcoes_E_Lugares.md` |

---

## 2. Referências Arquitetônicas & Urbanísticas por Setor (Validadas 1:1)

### 2.1 Marco Zero & Parque das Esculturas
- **Rosa dos Ventos de Cícero Dias (`43 m`)** — Praça Rio Branco (`Km 0`), textura aérea restaurada (`1024×1024`), letreiro turístico colorido **`RECIFE`** `(20.5, 0.08, 15.5)` e escadaria de granito para o rio.
- **Três Prédios Frontais do Marco Zero:** **Ed. Maurício de Nassau / Sul América** (esquina arredondada sul), **Wedge Santander / Av. Marquês de Olinda 58**, **Associação Comercial de Pernambuco — ACP (`1915`)** e **Caixa Cultural Recife (`371959997`, antigo Bank of London `1912`)** com cúpulas prateadas, frontão e colunas caneladas.
- **Molhe & Torre de Cristal (`32,3 m`)** de Francisco Brennand em `(259.0, 15.0)` — geometria `.obj` esculpida em Blender (`Torre_De_Cristal_Brennand_32m.obj`).

### 2.2 Eixos Históricos Leste–Oeste e Norte–Sul
- **Avenida Rio Branco (`motor_vehicle=no`):** calçadão completo em pedra portuguesa, edifícios Belle Époque dos dois lados e **Edifício Sede do Banco do Brasil / Ponto BB (`Ed. Capiba`, Rubem Serra `1960` + painéis Paulo Werneck)** em posição real oeste.
- **Avenida Marquês de Olinda:** palacetes bancários IPHAN, **Ed. Citibank (`1961`)**, **Bradesco Histórico**, **Caixa Econômica Federal**, **Café Libéral (`1817`)** e **Ed. Francisco Amorim** até a Ponte Maurício de Nassau.
- **Rua do Bom Jesus (antiga Rua dos Judeus):** trilhos de bonde, calçadas contínuas, palmeiras imperiais, **Embaixada de Pernambuco — Bonecos Gigantes (`183`)**, **Sinagoga Kahal Zur Israel (`197–207`)** e barraca/feirinha de domingo (`RecifeBomJesusFeiraSchedule`).
- **Rua da Guia:** casario colonial, **Boi Voador**, **Barracão da Guia**, **As Galerias**, mobiliário urbano e luminárias.
- **Rua da Moeda & Shopping Paço Alfândega:** fachadas coloniais completas (`35` prédios), **Estátua de Chico Science (`Estatua_Chico_Science_Manguebeat.obj`)**, bolinhas de concreto, bares noturnos (`Plastic_Chair.obj`, mesas, guarda-sóis) e o conjunto **Shopping Paço Alfândega + Igreja da Madre de Deus**.

### 2.3 Praça do Arsenal, Tiradentes, Gramado & Tecnologia (Miolo Norte)
- **Torre Malakoff (`371961535`, `1855`, `29,6 m`) + Muro do Pátio:** observatório astronômico com cúpula metálica, relógio histórico, anfiteatro nos fundos e muro em alvenaria creme com pilastras e gradil de ferro cercando o pátio lateral/posterior.
- **Museu Paço do Frevo (`1906 / 2014`):** antigo Western Telegraph, mirante panorâmico no 4º pavimento e sombrinhas de frevo aéreas.
- **Complexo Esportivo do Quartel:** pavilhões em `L` (`371964323` e `371961544`) com telhado cerâmico duas águas em terracota envolvendo o **Campo de Futebol Gramado (`46×29 m`)** e a **Quadra Poliesportiva Azul (`25×16,5 m`)**.
- **Praça Tiradentes, EMPREL & CESAR:**
  - **Praça Tiradentes (`x ~ -104, z ~ 487`):** caminhos ortogonais, 4 canteiros gramados arborizados, rotatória central, bancos, postes e busto de Tiradentes;
  - **EMPREL (`371964305`, Rua do Brum, 123):** sede tecnológica com travertino, fitas contínuas envidraçadas e friso/letreiro azul institucional;
  - **CESAR & CESAR School (`371964318`, `371961581` Prédio Bione `220`, `371961559` Sede Apolo `81`):** identidade visual terracota/laranja CESAR e brises em aço grafite.

### 2.4 Orla Portuária & Eixo Cívico (`Av. Alfredo Lisboa` & `Av. Cais do Apolo`)
- **Av. Alfredo Lisboa Sul → Norte:** **Mirante do Paço (`51829359`, Paulo Mendes da Rocha — brutalismo + tensoestrutura)**, **Itaipava Catorze (Armazém 14)**, **Armazéns do Porto (`7`, `11`, `12`, `13`)**, **Centro de Artesanato de Pernambuco**, **Museu Cais do Sertão (`619552657`, Brasil Arquitetura — concreto ocre protendido sobre vão livre + manto em cobogó branco 3D sobre fundo escuro contrastado)**, **Receita Federal (`371961592`)**, **Terminal Marítimo de Passageiros** e **Moinho Recife Business & Life + Moendo na Laje (`371961590`, `371961573`, `371961512`... — silos cilíndricos históricos `39 m`, retrofit vidro/aço e pergulado rooftop)**.
- **Av. Cais do Apolo Sul → Norte:** **Porto Digital / Antigo BANDEPE (`1969`, Acácio Gil Borsoi)**, **Estação BRT Via Livre Istmo do Recife (`695755253`)**, **Superintendência da Polícia Federal (`321`)**, **Caixa (`421`)**, **TRF5 (`70,6 m`)**, **TRT-6 (`739`)**, **Estação BRT Forte do Brum (`695755245`)** e **Prefeitura do Recife — Palácio Capibaribe Antônio Farias (`925`, `60 m`)**.

---

## 3. Ativos 3D, IA Texturas & Ferramentas Auxiliares
- **Pipelines Blender 5.3 (`Modelos_3D/`):** `Carpincho_LowPoly/build_carpincho_unity.py`, `Capivara_3D/export_capybara_unity.py`, `Retrato_3D/build_portrait_3d.py`.
- **Props `.obj` (`RecifeVR_Unity/Assets/Recife3D/Props/`):** `Torre_De_Cristal_Brennand_32m.obj`, `Estatua_Chico_Science_Manguebeat.obj`, `Plastic_Chair.obj`.
- **Texturas & Materiais Gerados (`RecifeVR_Unity/Assets/Recife3D/Generated/`):** texturas procedurais de paralelepípedo, pedra portuguesa, Rosa dos Ventos, fachadas do Marco Zero/Bom Jesus/Rio Branco e mapas estuarinos `Tex_Agua_Rio_Albedo.png` / `Tex_Agua_Rio_Normal.png`.
- **Fotogrametria / Extração & Protótipo WebXR (`tools/` + raiz):** extratores BGL/glTF (`assets/tiles/`), texturas IA (`assets/ai_textures/`) e visualizador 360° (`index.html`, `app.js`, `styles.css`).
- **Renders de Validação Visual (`Renders_Preview/`):** `unity_render_01` a `unity_render_46` capturados diretamente pela câmera do Unity 6 (`RenderCapybaraSkinVerification()`).
