# Guia Oficial de Trânsito, Sentidos Viários e Câmeras CTTU — Bairro do Recife (Recife Antigo)

Consolidado a partir das bases oficiais da **Prefeitura do Recife / CTTU** ([dados.recife.pe.gov.br](https://dados.recife.pe.gov.br)), da **Central de Monitoramento em Tempo Real Serttel** ([transito-recife.serttel.com.br](https://transito-recife.serttel.com.br/)) e da base viária georreferenciada do **OpenStreetMap**.

---

## 1. Pontes de Acesso à Ilha do Recife (Mão Única vs. Mão Dupla & Ônibus)

| Ponte | Regime de Circulação (CTTU) | Sentido Oficial | Faixas / Velocidade | Regras de Ônibus / Restrições |
| :--- | :--- | :--- | :--- | :--- |
| **Ponte Conde Maurício de Nassau** | **Mão Única** (`oneway=yes`) | **Entrada na Ilha** (Santo Antônio → Av. Marquês de Olinda) | 3 faixas • 30 km/h | Recebe o corredor prioritário/exclusivo da **Rua 1º de Março / Av. Guararapes** (`psv=yes`, `motorcycle=yes`, restrição a carros particulares Seg–Sex 06h–20h e Sáb 06h–13h). Ciclovia bidirecional. |
| **Ponte Buarque de Macedo** | **Mão Única** (`oneway=yes`) | **Saída da Ilha** (Cais do Apolo → Praça da República / Santo Antônio) | 3 faixas • 30 km/h | Escoa tanto carros quanto linhas de ônibus que descem pelo Cais do Apolo rumo ao Centro. Ciclovia bidirecional. |
| **Ponte 12 de Setembro (Giratória)** | **Mão Dupla Dividida** (2 pistas `oneway`) | **Entrada** (Sul → Av. Alfredo Lisboa) e **Saída** (Madre de Deus / Cais da Alfândega → Cais de Santa Rita) | 2 faixas por sentido • 60 km/h | Fluxo misto (carros, táxis, motos e linhas circulares/sul). *(Sujeita a interdições temporárias da PCR em obras estruturais).* |
| **Ponte do Limoeiro (Norte)** | **Mão Dupla Dividida** | **Entrada** (Av. Norte / Brum → Av. Militar) e **Saída** (Av. Cais do Apolo Norte → Santo Amaro) | 2 faixas por sentido • 60 km/h | Fluxo misto conectando Zona Norte e Porto do Recife. |

---

## 2. Principais Avenidas e Ruas Internas do Bairro do Recife

| Via | Regime | Sentido Oficial CTTU | Velocidade | Observações |
| :--- | :--- | :--- | :--- | :--- |
| **Av. Rio Branco** | **100% Pedonal** (`motor_vehicle=no`) | Exclusiva para pedestres + ciclofaixa | — | Proibido trânsito de veículos automotores em toda a extensão até o Marco Zero. |
| **Rua da Moeda** / **Rua da Alfândega** / **Rua do Bom Jesus** *(trecho sul)* | **Pedonal** (`highway=pedestrian`) | Exclusivas para pedestres | — | Calçadões históricos e polo gastronômico/cultural. |
| **Av. Marquês de Olinda** | **Mão Única** | **Oeste → Leste** (Ponte Maurício de Nassau → Av. Alfredo Lisboa) | 30 km/h | Eixo principal de entrada de ônibus e táxis vindos do Centro. |
| **Av. Alfredo Lisboa** | **Mão Única** | **Sul → Norte** (Ponte 12 de Setembro → Marco Zero → Av. Militar) | 60 km/h | Contorna a Praça Rio Branco (Marco Zero) pela borda oeste dos armazéns. |
| **Av. Cais do Apolo (Trecho Norte — Porto Digital / Prefeitura)** | **Mão Dupla Dividida** | **Pista Leste:** Sul → Norte<br>**Pista Oeste:** Norte → Sul | 60 km/h | Duas pistas separadas por canteiro central até a Ponte do Limoeiro. |
| **Cais do Apolo (Trecho Sul — entre Ponte Buarque e Maurício de Nassau)** | **Mão Única** | **Norte → Sul** (Ponte Buarque → Cais da Alfândega) | 30 km/h | **Atenção:** sentido único Sul! Quem deseja ir ao Norte sobe pela **Rua Madre de Deus**. |
| **Rua Madre de Deus** | **Mão Única Divergente** | A partir da Marquês de Olinda:<br>• **Norte:** sobe até a Av. Cais do Apolo<br>• **Sul:** desce pelo Paço Alfândega até a Ponte 12 de Setembro | 30 km/h | Principal conector interno Norte/Sul da ilha. |
| **Cais da Alfândega** | **Mão Única** | **Norte → Sul → Leste** (frente ao Paço Alfândega até Alfredo Lisboa / Ponte 12 de Setembro) | 30 km/h | Interditado apenas em grandes eventos (Rec-Beat / Carnaval). |
| **Rua Mariz e Barros** → **Rua do Apolo** → **Rua do Brum** | **Mão Única** | **Sul → Norte** (atravessa a Rua da Moeda no sentido Sul → Norte) | 30 km/h | Corredor interno de subida pelo centro histórico da ilha. |
| **Rua da Guia** → **Rua Dona Maria César** | **Mão Única** | **Norte → Sul** (Praça do Arsenal → Rio Branco → Marquês de Olinda → Moeda) | 30 km/h | Corredor interno de descida; possui câmera CTTU no cruzamento com a Rio Branco. |

---

## 3. Câmeras Oficiais em Tempo Real (Serttel / CTTU) — Mecânica *Watch Dogs (ctOS)*

Todas as **5 câmeras abaixo** estão instanciadas nas coordenadas georreferenciadas exatas `1:1` com **ícones 3D ciano flutuantes** na rua e indicadores **`CAM`** no radar circular:

- **Como hackear e abrir pela rua (*Watch Dogs*):** aponte a mira para o ícone flutuante da câmera (uma linha ciano *ctOS* conecta o personagem ao sensor) e **atire / clique com o botão esquerdo** (ou gatilho no controle/VR) para abrir imediatamente a janela flutuante com as imagens ao vivo da câmera local.
- **Acesso rápido:** também é possível abrir o painel de monitoramento a qualquer momento pela tecla **`C`** (alternando câmeras com `[` e `]`) ou pelo menu `ESC -> CAMERAS CTTU`.

1. **`CAMFT009` (`IdCamera: 263`)** — **Av. Alfredo Lisboa - Marco Zero** `(X: 0.2m, Z: 21.5m)`
2. **`CAM-LB14` (`IdCamera: 197` / `CTTU #38`)** — **Av. Rio Branco × Rua Dona Maria César** `(X: -150.1m, Z: 45.9m)`
3. **`CTTU-AP01` (`Portal CTTU #14`)** — **Av. Cais do Apolo × Ponte Buarque de Macedo** `(X: -299.0m, Z: 89.5m)`
4. **`CAMFT008` (`IdCamera: 262`)** — **Prefeitura do Recife - Av. Cais do Apolo** `(X: -92.0m, Z: 979.9m)`
5. **`CAM-LB13` (`IdCamera: 196`)** — **Cais de Santa Rita / Terminal** `(X: -457.5m, Z: -711.7m)`

---

## 4. Rede Oficial de Ônibus & Paradas Grande Recife (`SEI` + API RUMO em Tempo Real)

As paradas oficiais e linhas de ônibus do Bairro do Recife seguem as coordenadas **UTM Zone 25S** extraídas diretamente dos endpoints JSON do sistema oficial **RUMO Grande Recife** (`https://virtual.granderecife.pe.gov.br/rumo/`):

### Endpoints Públicos Descobertos (RUMO CTM)
- **Mapa completo de paradas (`7.187` pontos na RMR):** `GET /rumo/json_mapa_paradas`
- **Linhas e atendimento por parada:** `GET /rumo/json_modal_paradas?codigo-parada=<CODIGO>`
- **Calendário operacional:** `GET /rumo/json_calendario_operacional/?data=YYYY-MM-DD`
- **Quadro horário e tarifas:** `GET /rumo/json-quadro-horario/?diatipo=DUT&codigolinha=<LINHA>&dtiniciovalidade=...&dtterminovalidade=...`
- **Traçado (shape) e paradas da sublinha:** `GET /rumo/json_shape/?codigoSublinha=...` e `GET /rumo/json_paradas_linha/?codigoSublinha=...`

### Paradas Oficiais Instanciadas na Ilha (`1:1`) & Pinturas SEI (`RecifeGrandeRecifeBusAPI.cs`)
- **Corredor Marquês de Olinda / Alfredo Lisboa:** `180567` (Marquês de Olinda, 35), `180034` (Cais do Sertão / Gramado), `180553` (Oposto Rua do Moinho) — atendidas pelas linhas **`521` (Alto Santa Isabel · Azul Radial)**, **`117` (TI Recife/PCR · Azul Radial)**, **`032` (Setúbal · Azul Radial)** e **`064` (Piedade Opcional · Amarelo/Branco)** + **`515` (Nova Descoberta Bacurau · Azul-Marinho/Amarelo)**.
- **Corredor Cais do Apolo / Prefeitura (`925`):** `180566` (Ponte Maurício de Nassau), `180335` (Av. Rio Branco), `180044` (Pista Oeste), `180038` (Frente nº 142), **Estação BRT `180514` (Istmo do Recife)**, `180040` (Praça Tiradentes / TRF5), `180039` (Oposto TRT-6), **Estação BRT `180372` (Forte do Brum)** e `180041` (Prefeitura / Pilar) — atendidas pelas linhas **`1076` (TI Pelópidas BRT Via Livre · Vermelho/Prata)**, **`1971` (Amparo Conorte · Verde Interterminal)** e **`746` (Alto do Capitão · Vermelho Troncal/Comum)**.
- Pressione **`O`** perto de qualquer parada na cena para abrir o painel **Grande Recife RUMO** sincronizado ao relógio da ilha e com consulta ao vivo à API.

---

## 5. Simulação de Colisões, Batidas e Vida Viária na Cena 3D

Além de seguir estritamente os sentidos oficiais acima (`RecifeTrafficSystem`), os veículos e modais leves contam com física reativa (`RecifeVehicle` e `RecifeCityLifeSystem`):
- **Colisões entre veículos e disparos:** derrapagem com impulso físico, rotação de impacto, inclinação de chassi (motos tombam lateralmente), som de batida + freada + buzina, fumaça no capô e acionamento automático do pisca-alerta âmbar.
- **Ciclistas e patinetes elétricos:** em caso de colisão ou impacto balístico, o condutor se desprende da bicicleta/patinete (que tomba no asfalto com som metálico) e se recupera após alguns segundos.
