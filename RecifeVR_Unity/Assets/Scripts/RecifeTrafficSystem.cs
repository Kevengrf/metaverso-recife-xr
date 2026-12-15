using UnityEngine;
using System.Collections.Generic;

namespace RecifeVR
{
    /// <summary>
    /// Gerenciador do Sistema de Tráfego Urbano da Ilha do Recife 1:1.
    /// Totalmente autônomo e independente do personagem protagonista.
    /// Regras de Trânsito 1:1:
    /// - Os veículos andam EXCLUSIVAMENTE nas pistas de asfalto das ruas e pontes;
    /// - NENHUM veículo entra em calçadas, praças de pedestres (Marco Zero) ou na água do mar/rio;
    /// - Circulação contínua com inteligência anti-colisão e luzes de freio operacionais.
    /// </summary>
    public class RecifeTrafficSystem : MonoBehaviour
    {
        public static RecifeTrafficSystem Instance { get; private set; }

        [Header("Controle de Tráfego por Horário CTTU")]
        public bool trafficEnabled = true;
        public string currentTrafficRegimeLabel = "Pico Comercial";

        [HideInInspector]
        public List<RecifeVehicle> activeVehicles = new List<RecifeVehicle>();

        private Transform trafficRoot;
        private float timeFlowTimer = 0f;

        // Materiais compartilhados (Pinturas Oficiais Grande Recife / Consórcio Recife / MobiBrasil / Metropolitana + Via Livre BRT!)
        private Material matBusWhite;
        private Material matBusPurpleMobi;
        private Material matBusOrangeBand;
        private Material matBusWindowBlack;
        private Material matBusAcBadgeCyan;
        private Material matBusGrandeRecifeLogoDecal;
        private Material matBusGreen;
        private Material matBusBlueRadial;
        private Material matBusRedTroncal;
        private Material matBusYellowAlim;
        private Material matBusBacurauDark;
        private Material matBusBrtRed;
        private Material matBusBrtSilver;
        private Material matBusGlass;
        private Material matBusLedSign;
        private Material matBusLedWhite;
        private Material matCarTire;
        private Material matCarChrome;
        private Material matHeadlight;
        private Material matBrakeLight;
        private Material matTaxiStripe;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }

            // Garante independência TOTAL do jogador: raiz própria em coordenadas mundiais
            GameObject rootGo = new GameObject("05_Frota_Trafego_Autonomo_Ruas");
            rootGo.transform.SetParent(null, false); // NUNCA filho de jogador ou câmera!
            rootGo.transform.position = Vector3.zero;
            rootGo.transform.rotation = Quaternion.identity;
            trafficRoot = rootGo.transform;

            InitMaterials();
            SpawnInitialFleet();
            UpdateTimeBasedTrafficFlow(force: true);
        }

        void Update()
        {
            timeFlowTimer += Time.deltaTime;
            if (timeFlowTimer >= 1.5f)
            {
                timeFlowTimer = 0f;
                UpdateTimeBasedTrafficFlow(force: false);
            }
        }

        /// <summary>
        /// Regra real CTTU de volume viário conforme o horário do dia e dia da semana:
        /// - Pico Manhã (06:30–09:00) & Pico Tarde (16:30–19:30) Seg–Sex: 100% da frota + velocidade de retenção (0.76x);
        /// - Horário Comercial (09:00–16:30): ~68% da frota, fluidez 1.0x;
        /// - Noite Cultural (19:30–23:30): ~42% dos carros/táxis e ônibus reduzidos;
        /// - Madrugada Bacurau (00:00–05:30): ~18% (táxis, motos raras e linha 515 Nova Descoberta Bacurau!).
        /// </summary>
        public void UpdateTimeBasedTrafficFlow(bool force)
        {
            if (!trafficEnabled) return;
            var sun = RecifeSunSkyController.Instance;
            float h = sun != null ? sun.timeOfDay : 10.0f;
            int dow = sun != null ? sun.dayOfWeekIndex : 1; // 0=DOM
            bool isWeekend = (dow == 0 || dow == 6);

            float activeRatio;
            float speedScale;
            bool isMadrugada = (h >= 0f && h < 5.5f);

            if (!isWeekend && ((h >= 6.5f && h < 9.0f) || (h >= 16.5f && h < 19.5f)))
            {
                activeRatio = 1.0f;
                speedScale = 0.76f;
                currentTrafficRegimeLabel = (h < 12f) ? "Pico Manha CTTU (100% Frota · Entrada Ilha)" : "Pico Tarde CTTU (100% Frota · Saida Cais do Apolo)";
            }
            else if (h >= 9.0f && h < 16.5f && dow != 0)
            {
                activeRatio = isWeekend ? 0.45f : 0.72f;
                speedScale = 1.0f;
                currentTrafficRegimeLabel = isWeekend ? "Sabado Comercial (45% Frota)" : "Horario Comercial (72% Frota)";
            }
            else if (h >= 19.5f && h < 23.8f)
            {
                activeRatio = 0.42f;
                speedScale = 1.08f;
                currentTrafficRegimeLabel = "Noite Cultural / Bares (42% Frota · Fluido)";
            }
            else if (isMadrugada)
            {
                activeRatio = 0.20f;
                speedScale = 1.12f;
                currentTrafficRegimeLabel = "Madrugada · Operacao Bacurau 515 (20% Frota)";
            }
            else
            {
                activeRatio = dow == 0 ? 0.35f : 0.55f;
                speedScale = 1.05f;
                currentTrafficRegimeLabel = dow == 0 ? "Domingo Turistico (35% Frota)" : "Transicao Viaria (55% Frota)";
            }

            int total = activeVehicles.Count;
            int maxActive = Mathf.Max(2, Mathf.RoundToInt(total * activeRatio));
            for (int i = 0; i < total; i++)
            {
                var v = activeVehicles[i];
                if (v == null) continue;
                bool isParked = (v.waypoints == null || v.waypoints.Count == 0);
                bool isBacurauBus = (v.vehicleType == RecifeVehicleType.OnibusGrandeRecife && v.lineDisplay.Contains("515"));
                bool shouldBeActive;
                if (isParked)
                    shouldBeActive = true;
                else if (isMadrugada)
                    shouldBeActive = isBacurauBus || (v.vehicleType == RecifeVehicleType.CarroTaxiRecife && (i % 2 == 0)) || (i % 6 == 0);
                else if (v.vehicleType == RecifeVehicleType.Moto160cc)
                    shouldBeActive = (i % 2 == 0) || (activeRatio >= 0.55f);
                else
                    shouldBeActive = (i < maxActive) && !(isBacurauBus && activeRatio > 0.6f); // 515 roda à noite/madrugada; diurnos no resto!

                if (v.gameObject.activeSelf != shouldBeActive)
                    v.gameObject.SetActive(shouldBeActive);
                if (shouldBeActive)
                    v.SetTrafficTimeScale(speedScale);
            }
        }

        private void InitMaterials()
        {
            Shader std = RecifeShaderHelper.GetLitShader();

            matBusWhite = RecifeShaderHelper.CreateLitMaterial(new Color(0.96f, 0.96f, 0.96f), 0.58f, 0.06f);
            matBusPurpleMobi = RecifeShaderHelper.CreateLitMaterial(new Color(0.49f, 0.25f, 0.84f), 0.58f, 0.08f);  // Roxo MobiBrasil / Grande Recife (foto 1 e 3)
            matBusOrangeBand = RecifeShaderHelper.CreateLitMaterial(new Color(0.93f, 0.31f, 0.08f), 0.55f, 0.06f);  // Faixa Laranja-Coral Grande Recife
            matBusWindowBlack = RecifeShaderHelper.CreateLitMaterial(new Color(0.07f, 0.08f, 0.10f), 0.72f, 0.12f); // Máscara preta das janelas Caio/Marcopolo
            matBusAcBadgeCyan = RecifeShaderHelper.CreateLitMaterial(new Color(0.06f, 0.76f, 0.88f), 0.50f, 0.0f);  // Selo azul-ciano "AR CONDICIONADO"
            matBusGreen = RecifeShaderHelper.CreateLitMaterial(new Color(0.08f, 0.44f, 0.20f), 0.55f, 0.08f);       // SEI Verde Interterminal / Conorte
            matBusBlueRadial = RecifeShaderHelper.CreateLitMaterial(new Color(0.06f, 0.40f, 0.78f), 0.58f, 0.08f);  // Azul Consórcio Recife (917 / .206 / 2.524)
            matBusRedTroncal = RecifeShaderHelper.CreateLitMaterial(new Color(0.80f, 0.14f, 0.16f), 0.55f, 0.08f);  // SEI Vermelho Perimetral/Troncal
            matBusYellowAlim = RecifeShaderHelper.CreateLitMaterial(new Color(0.96f, 0.76f, 0.09f), 0.58f, 0.08f);  // Amarelo Metropolitana (222)
            matBusBacurauDark = RecifeShaderHelper.CreateLitMaterial(new Color(0.10f, 0.16f, 0.34f), 0.58f, 0.12f); // Bacurau Noturno 515
            matBusBrtRed = RecifeShaderHelper.CreateLitMaterial(new Color(0.86f, 0.10f, 0.12f), 0.58f, 0.08f);      // BRT Via Livre Vermelho
            matBusBrtSilver = RecifeShaderHelper.CreateLitMaterial(new Color(0.82f, 0.84f, 0.87f), 0.65f, 0.45f);   // BRT Via Livre Prata
            matBusGlass = RecifeShaderHelper.CreateLitMaterial(new Color(0.14f, 0.20f, 0.26f, 0.90f), 0.88f, 0.18f);
            matBusLedSign = new Material(std) { color = new Color(1.0f, 0.78f, 0.10f) };     // Letreiro LED Âmbar
            matBusLedWhite = new Material(std) { color = new Color(0.96f, 0.97f, 0.98f) };
            matCarTire = RecifeShaderHelper.CreateLitMaterial(new Color(0.12f, 0.12f, 0.13f), 0.14f, 0f);
            matCarChrome = RecifeShaderHelper.CreateLitMaterial(new Color(0.85f, 0.85f, 0.87f), 0.88f, 0.90f);
            matHeadlight = new Material(std) { color = new Color(1.0f, 0.98f, 0.85f) };
            matBrakeLight = new Material(std) { color = new Color(0.55f, 0.05f, 0.05f) };
            matTaxiStripe = new Material(std) { color = new Color(0.10f, 0.40f, 0.85f) }; // Azul Táxi Recife

            // Habilita GPU Instancing em todos os materiais da frota para máxima performance no Meta Quest 3S
            matBusWhite.enableInstancing = true;
            matBusPurpleMobi.enableInstancing = true;
            matBusOrangeBand.enableInstancing = true;
            matBusWindowBlack.enableInstancing = true;
            matBusAcBadgeCyan.enableInstancing = true;
            matBusGreen.enableInstancing = true;
            matBusBlueRadial.enableInstancing = true;
            matBusRedTroncal.enableInstancing = true;
            matBusYellowAlim.enableInstancing = true;
            matBusBacurauDark.enableInstancing = true;
            matBusBrtRed.enableInstancing = true;
            matBusBrtSilver.enableInstancing = true;
            matBusGlass.enableInstancing = true;
            matCarTire.enableInstancing = true;
            matCarChrome.enableInstancing = true;

            matBusGrandeRecifeLogoDecal = CreateGrandeRecifeLogoDecalMaterial();
        }

        /// <summary>
        /// Gera uma textura procedural nítida 256x128 com o emblema tricolor "GRANDE X RECIFE — CONSORCIO DE TRANSPORTE / PREFEITURA DO RECIFE"
        /// fiel à marca lateral dos ônibus das fotos de referência (compartilhada por toda a frota em 1 único Material).
        /// </summary>
        private Material CreateGrandeRecifeLogoDecalMaterial()
        {
            int w = 256, h = 96;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            Color bgWhite = new Color(0.96f, 0.96f, 0.96f, 1f);
            Color cRed = new Color(0.88f, 0.20f, 0.14f, 1f);
            Color cYellow = new Color(0.96f, 0.76f, 0.08f, 1f);
            Color cGreen = new Color(0.10f, 0.62f, 0.30f, 1f);
            Color cBlue = new Color(0.08f, 0.42f, 0.82f, 1f);

            Color[] px = new Color[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = bgWhite;

            // Desenha o "X" estilizado de 4 fitas coloridas no centro-esquerdo (x = 96..152, y = 12..84)
            for (int y = 10; y < h - 10; y++)
            {
                float ny = (y - h * 0.5f) / (h * 0.38f);
                for (int x = 86; x < 162; x++)
                {
                    float nx = (x - 124f) / 30f;
                    float d1 = Mathf.Abs(nx - ny);
                    float d2 = Mathf.Abs(nx + ny);
                    if (d1 < 0.26f)
                        px[y * w + x] = (ny >= 0f) ? cYellow : cGreen;
                    else if (d2 < 0.26f)
                        px[y * w + x] = (ny >= 0f) ? cRed : cBlue;
                }
            }

            // Barra tricolor superior fina (laranja + amarelo + azul Prefeitura/Consórcio)
            for (int y = h - 10; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    px[y * w + x] = (x < w / 3) ? cRed : (x < (2 * w) / 3 ? cYellow : cBlue);
                }
            }

            tex.SetPixels(px);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.Apply();

            Material m = new Material(RecifeShaderHelper.GetLitShader());
            RecifeShaderHelper.ApplyPbrProperties(m, Color.white, tex, 0.45f, 0f);
            m.enableInstancing = true;
            return m;
        }

        private void SpawnInitialFleet()
        {
            // ROTAS 100% FIÉIS ÀS REGRAS ATUAIS DA CTTU + GRANDE RECIFE RUMO (SEM SUBIR EM CALÇADAS!):
            var routeCorredorOnibusPontes = BuildCorredorOnibusMauricioNassauBuarqueRoute();
            var routeCircuitoGeralIlha = BuildCircuitoGeralPonte12SetembroRoute();
            var routeMadreDeDeusApolo = BuildMadreDeDeusCaisApoloRoute();
            var routeAnelInternoMaoUnica = BuildAnelInternoMarizGuiaRoute();

            // 1. Frota Oficial Grande Recife / Consórcio Recife / MobiBrasil / Metropolitana (fiel às fotos enviadas!)
            SpawnBus(routeCorredorOnibusPontes, 1, "521 ALTO STA ISABEL", matBusPurpleMobi, true);      // Roxo MobiBrasil 2.604 c/ Ar Condicionado
            SpawnBus(routeCorredorOnibusPontes, 6, "917 DO INACIO / PCR", matBusBlueRadial, true);      // Azul Consórcio Recife 917 (Prefeitura)
            SpawnBus(routeCorredorOnibusPontes, 10, "531 N. DESCOBERTA", matBusBlueRadial, false);      // Azul Consórcio Recife .206
            SpawnBus(routeCorredorOnibusPontes, 14, "064 PIEDADE METROPOLITANA", matBusYellowAlim, false); // Amarelo Metropolitana 222
            SpawnBus(routeMadreDeDeusApolo, 1, "1076 PELOPIDAS BRT", matBusBrtRed, true);               // Estações BRT 180514 & 180372
            SpawnBus(routeMadreDeDeusApolo, 6, "2450 CAMARAGIBE MOBIBRASIL", matBusPurpleMobi, true);   // Roxo MobiBrasil 2.563 Caio
            SpawnBus(routeMadreDeDeusApolo, 10, "746 ALTO DO CAPITAO", matBusBlueRadial, true);         // Azul Caio 2.524 c/ faixa tricolor
            SpawnBus(routeCircuitoGeralIlha, 4, "515 N. DESCOBERTA BACURAU", matBusBacurauDark, false); // Linha 515 Rumo Grande Recife!

            // 2. Carros Urbanos e Táxis (18 unidades respeitando restrição de ônibus/táxi na Maurício de Nassau!)
            Color[] carColors = new Color[] {
                new Color(0.88f, 0.88f, 0.90f), // Prata
                new Color(0.15f, 0.15f, 0.16f), // Preto
                new Color(0.75f, 0.12f, 0.12f), // Vermelho
                new Color(0.35f, 0.38f, 0.42f), // Grafite
                new Color(0.95f, 0.95f, 0.95f), // Táxi Recife 1
                new Color(0.82f, 0.72f, 0.55f), // Areia
                new Color(0.18f, 0.35f, 0.65f), // Azul Metálico
                new Color(0.95f, 0.95f, 0.95f), // Táxi Recife 2
                new Color(0.92f, 0.92f, 0.94f), // Branco
                new Color(0.22f, 0.24f, 0.28f), // Chumbo
                new Color(0.65f, 0.14f, 0.18f), // Vinho
                new Color(0.95f, 0.95f, 0.95f), // Táxi Recife 3
                new Color(0.16f, 0.45f, 0.35f), // Verde Escuro
                new Color(0.84f, 0.84f, 0.86f), // Prata Claro
                new Color(0.20f, 0.28f, 0.52f), // Azul Marinho
                new Color(0.95f, 0.95f, 0.95f), // Táxi Recife 4
                new Color(0.42f, 0.44f, 0.48f), // Cinza
                new Color(0.78f, 0.36f, 0.14f)  // Laranja Metálico
            };

            List<Vector3>[] generalCarRoutes = new[] { routeCircuitoGeralIlha, routeMadreDeDeusApolo };
            for (int i = 0; i < carColors.Length; i++)
            {
                bool isTaxi = (i == 4 || i == 7 || i == 11 || i == 15);
                // Regra CTTU (psv=yes): Táxis podem usar livremente o corredor 1º de Março -> Ponte Maurício de Nassau;
                // carros particulares usam as rotas gerais permitidas!
                List<Vector3> route = isTaxi ? routeCorredorOnibusPontes : generalCarRoutes[i % generalCarRoutes.Length];
                int startWp = (i * 2 + 1) % route.Count;
                SpawnCar(route, startWp, carColors[i], isTaxi);
            }

            // 3. Motocicletas (8 unidades — motorcycle=yes liberado em todas as rotas viárias CTTU)
            Color[] bikeColors = new Color[] {
                new Color(0.85f, 0.15f, 0.15f),
                new Color(0.15f, 0.20f, 0.55f),
                new Color(0.18f, 0.18f, 0.20f),
                new Color(0.90f, 0.85f, 0.15f),
                new Color(0.88f, 0.88f, 0.90f),
                new Color(0.78f, 0.12f, 0.14f),
                new Color(0.14f, 0.14f, 0.16f),
                new Color(0.12f, 0.48f, 0.82f)
            };

            List<Vector3>[] motoRoutes = new[] { routeCorredorOnibusPontes, routeCircuitoGeralIlha, routeMadreDeDeusApolo };
            for (int m = 0; m < bikeColors.Length; m++)
            {
                List<Vector3> route = motoRoutes[m % motoRoutes.Length];
                int startWp = (m * 2 + 2) % route.Count;
                SpawnMotorcycle(route, startWp, bikeColors[m]);
            }

            // 4. Trânsito esporádico no Anel Interno (Rua Mariz e Barros MÃO ÚNICA SUL->NORTE + Rua da Guia MÃO ÚNICA NORTE->SUL)
            SpawnCar(routeAnelInternoMaoUnica, 0, new Color(0.86f, 0.86f, 0.88f), false);
            SpawnMotorcycle(routeAnelInternoMaoUnica, 6, new Color(0.82f, 0.14f, 0.14f));

            // 5. Moto estacionada sem piloto no Marco Zero (pronta para subir com [F] a qualquer momento!)
            SpawnParkedMotorcycle(new Vector3(19.0f, 0.18f, -15.5f), -42f, new Color(0.88f, 0.15f, 0.14f));
        }

        private void SpawnParkedMotorcycle(Vector3 pos, float yawDeg, Color bikeColor)
        {
            GameObject motoObj = new GameObject("Moto_Estacionada_MarcoZero");
            motoObj.transform.SetParent(trafficRoot, false);
            motoObj.transform.position = pos;
            motoObj.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

            var veh = motoObj.AddComponent<RecifeVehicle>();
            veh.vehicleType = RecifeVehicleType.Moto160cc;
            veh.waypoints = null;

            Material matMoto = RecifeShaderHelper.CreateLitMaterial(bikeColor, 0.68f, 0.25f);
            CreateBox(motoObj.transform, "Tanque_Moto", new Vector3(0f, 0.72f, 0.2f), new Vector3(0.42f, 0.35f, 0.75f), matMoto);
            CreateBox(motoObj.transform, "Quadro_Motor", new Vector3(0f, 0.45f, 0.05f), new Vector3(0.32f, 0.42f, 0.95f), matCarChrome);
            CreateBox(motoObj.transform, "Assento_Preto", new Vector3(0f, 0.75f, -0.32f), new Vector3(0.35f, 0.12f, 0.65f), matCarTire);
            CreateBox(motoObj.transform, "Guidao_Moto", new Vector3(0f, 0.88f, 0.54f), new Vector3(0.62f, 0.05f, 0.05f), matCarChrome);
            CreateBox(motoObj.transform, "Farol_Moto", new Vector3(0f, 0.85f, 0.72f), new Vector3(0.20f, 0.18f, 0.08f), matHeadlight);
            for (int w = 0; w < 2; w++)
            {
                GameObject wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                wheel.name = $"Roda_Moto_Est_{w + 1}";
                wheel.transform.SetParent(motoObj.transform, false);
                wheel.transform.localPosition = new Vector3(0f, 0.32f, w == 0 ? 0.76f : -0.68f);
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                wheel.transform.localScale = new Vector3(0.64f, 0.08f, 0.64f);
                DestroyImmediate(wheel.GetComponent<Collider>());
                wheel.GetComponent<Renderer>().sharedMaterial = matCarTire;
            }
            var col = motoObj.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.75f, 0f);
            col.size = new Vector3(0.85f, 1.4f, 2.2f);
            activeVehicles.Add(veh);
        }

        // =========================================================================
        // ROTAS 100% GEORREFERENCIADAS PELAS REGRAS DE MÃO ÚNICA / DUPLA DA CTTU
        // =========================================================================

        /// <summary>
        /// ROTA 1 (Corredor Ônibus, Táxis e Motos — CTTU psv=yes / motorcycle=yes):
        /// Entra em MÃO ÚNICA pela Ponte Maurício de Nassau -> Av. Marquês de Olinda (Mão Única Leste)
        /// -> Av. Alfredo Lisboa (Mão Única Norte, contornando por trás do Marco Zero sem tocar na praça!)
        /// -> atravessa para a pista Oeste do Cais do Apolo (Sentido Sul)
        /// -> SAI em MÃO ÚNICA pela Ponte Buarque de Macedo -> retorna pelo anel de Santo Antônio!
        /// </summary>
        private List<Vector3> BuildCorredorOnibusMauricioNassauBuarqueRoute()
        {
            return new List<Vector3>
            {
                // 1. Entrada MÃO ÚNICA LESTE pela Ponte Conde Maurício de Nassau
                new Vector3(-551.6f, 0.24f, -102.3f),
                new Vector3(-460.0f, 0.24f,  -85.5f),
                new Vector3(-372.1f, 0.24f,  -69.8f),
                new Vector3(-363.4f, 0.22f,  -68.0f),
                // 2. Av. Marquês de Olinda (eixo exato: passa na parada 180567)
                new Vector3(-277.6f, 0.20f,  -52.2f),
                new Vector3(-135.5f, 0.20f,  -26.1f),
                new Vector3( -38.6f, 0.20f,   -9.8f),
                // 3. Av. Alfredo Lisboa (eixo exato seg[3], seg[7], seg[1], seg[9] — ZERO invasão de praça ou calçada!)
                new Vector3( -13.8f, 0.20f,   35.2f),
                new Vector3(  45.1f, 0.20f,  166.9f),
                new Vector3(  61.5f, 0.20f,  214.0f), // Parada 180034 (Cais do Sertão / Gramado)
                new Vector3(  82.4f, 0.20f,  274.1f),
                new Vector3( 114.7f, 0.20f,  367.3f),
                new Vector3( 152.0f, 0.20f,  495.0f), // Parada 180553 (Moinho)
                // 4. Retorno viário exato pela Travessa Tiradentes seg[1]->seg[0]->seg[2] -> Cais do Apolo
                new Vector3( 121.2f, 0.20f,  386.3f),
                new Vector3(  63.6f, 0.20f,  408.0f),
                new Vector3( -67.0f, 0.20f,  444.0f),
                new Vector3(-148.7f, 0.20f,  462.8f),
                // 5. Av. Cais do Apolo — Pista Oeste EXATA seg[1] (100% no asfalto, fora dos prédios/rio!)
                new Vector3(-156.8f, 0.22f,  487.4f),
                new Vector3(-169.2f, 0.22f,  401.6f),
                new Vector3(-179.0f, 0.22f,  334.7f),
                new Vector3(-187.8f, 0.22f,  294.4f),
                new Vector3(-214.0f, 0.22f,  244.9f),
                new Vector3(-231.0f, 0.22f,  215.4f),
                new Vector3(-263.2f, 0.22f,  157.7f),
                new Vector3(-284.6f, 0.22f,  120.2f),
                new Vector3(-298.8f, 0.22f,   85.3f),
                // 6. SAÍDA MÃO ÚNICA OESTE pela Ponte Buarque de Macedo seg[0]->seg[2]->seg[4]
                new Vector3(-313.1f, 0.24f,   88.8f),
                new Vector3(-420.0f, 0.24f,  120.5f),
                new Vector3(-581.7f, 0.24f,  167.8f),
                new Vector3(-631.1f, 0.22f,  -20.0f),
                new Vector3(-578.2f, 0.22f, -106.6f)
            };
        }

        private List<Vector3> BuildCircuitoGeralPonte12SetembroRoute()
        {
            return new List<Vector3>
            {
                // 1. Ponte 12 de Setembro — Entrada (Sul -> Norte)
                new Vector3(-376.1f, 0.24f, -545.3f),
                new Vector3(-256.0f, 0.24f, -385.5f),
                // 2. Av. Alfredo Lisboa (eixo exato!)
                new Vector3(-197.0f, 0.20f, -315.1f),
                new Vector3( -44.4f, 0.20f,  -51.0f),
                new Vector3( -38.6f, 0.20f,   -9.8f),
                new Vector3( -13.8f, 0.20f,   35.2f),
                new Vector3(  45.1f, 0.20f,  166.9f),
                new Vector3(  82.4f, 0.20f,  274.1f),
                // 3. Rua do Observatório EXATA -> Pista Oeste Cais do Apolo seg[1]!
                new Vector3(  16.3f, 0.20f,  269.1f),
                new Vector3( -33.1f, 0.20f,  277.1f),
                new Vector3(-170.8f, 0.20f,  313.9f),
                new Vector3(-181.7f, 0.22f,  315.3f),
                new Vector3(-187.8f, 0.22f,  294.4f),
                new Vector3(-214.0f, 0.22f,  244.9f),
                new Vector3(-231.0f, 0.22f,  215.4f),
                new Vector3(-263.2f, 0.22f,  157.7f),
                new Vector3(-284.6f, 0.22f,  120.2f),
                new Vector3(-298.8f, 0.22f,   85.3f),
                // 4. Cais do Apolo Sul EXATO -> Cais da Alfândega EXATO -> Ponte 12 de Setembro
                new Vector3(-362.8f, 0.22f,  -31.9f),
                new Vector3(-363.4f, 0.22f,  -68.0f),
                new Vector3(-358.4f, 0.20f,  -91.8f),
                new Vector3(-307.0f, 0.20f, -287.9f),
                new Vector3(-276.0f, 0.20f, -320.3f),
                new Vector3(-257.8f, 0.20f, -371.6f),
                new Vector3(-262.0f, 0.24f, -380.2f),
                new Vector3(-383.2f, 0.24f, -539.6f)
            };
        }

        private List<Vector3> BuildMadreDeDeusCaisApoloRoute()
        {
            return new List<Vector3>
            {
                // Entrada Ponte Maurício Nassau -> Marquês Olinda -> Rua Madre de Deus Norte EXATA
                new Vector3(-551.6f, 0.24f, -101.6f),
                new Vector3(-363.4f, 0.22f,  -68.0f),
                new Vector3(-277.6f, 0.20f,  -52.2f),
                new Vector3(-284.8f, 0.20f,   15.0f),
                new Vector3(-292.4f, 0.22f,   83.5f),
                // Av. Cais do Apolo Pista Leste EXATA seg[0] & seg[3] (100% na pista — passa pelo Istmo 695755253 & Prefeitura 925!)
                new Vector3(-265.9f, 0.22f,  140.8f),
                new Vector3(-241.9f, 0.22f,  179.4f),
                new Vector3(-223.9f, 0.22f,  210.9f),
                new Vector3(-195.4f, 0.22f,  260.9f),
                new Vector3(-179.2f, 0.22f,  288.0f),
                new Vector3(-166.0f, 0.22f,  357.5f),
                new Vector3(-153.6f, 0.22f,  434.5f),
                new Vector3(-146.2f, 0.22f,  478.5f),
                new Vector3(-139.7f, 0.22f,  529.9f),
                new Vector3(-125.7f, 0.22f,  627.8f),
                new Vector3(-109.2f, 0.22f,  741.7f),
                new Vector3(-100.2f, 0.22f,  815.2f),
                new Vector3( -89.2f, 0.22f,  899.3f), // Estação BRT Forte do Brum
                new Vector3( -74.3f, 0.22f, 1012.8f), // Parada 180041 Prefeitura
                // Retorno Norte seg[2] -> Volta pela Pista Oeste EXATA seg[1]!
                new Vector3( -81.8f, 0.22f, 1043.8f),
                new Vector3( -90.0f, 0.22f,  979.9f),
                new Vector3(-100.0f, 0.22f,  911.9f),
                new Vector3(-119.6f, 0.22f,  772.8f),
                new Vector3(-139.4f, 0.22f,  611.3f),
                new Vector3(-156.8f, 0.22f,  487.4f), // Parada 180040 Praça Tiradentes / TRF5
                new Vector3(-174.7f, 0.22f,  364.8f),
                new Vector3(-187.8f, 0.22f,  294.4f),
                new Vector3(-214.0f, 0.22f,  244.9f),
                new Vector3(-240.3f, 0.22f,  199.4f),
                new Vector3(-263.2f, 0.22f,  157.7f),
                new Vector3(-284.6f, 0.22f,  120.2f),
                new Vector3(-298.8f, 0.22f,   85.3f),
                // Saída Ponte Buarque
                new Vector3(-313.1f, 0.24f,   88.8f),
                new Vector3(-581.7f, 0.24f,  167.8f),
                new Vector3(-615.0f, 0.22f,   20.0f)
            };
        }

        /// <summary>
        /// ROTA 4 (Anel Interno de Mão Única CTTU — 30 km/h):
        /// Sobe pela Rua Mariz e Barros (MÃO ÚNICA SUL -> NORTE, cruzando a Rua da Moeda na mão certa!)
        /// -> Rua do Apolo (MÃO ÚNICA NORTE) -> Rua da Guia (MÃO ÚNICA NORTE -> SUL) -> Rua Dona Maria César (MÃO ÚNICA SUL)!
        /// </summary>
        private List<Vector3> BuildAnelInternoMarizGuiaRoute()
        {
            return new List<Vector3>
            {
                // Subida MÃO ÚNICA SUL -> NORTE na Rua Mariz e Barros
                new Vector3(-163.0f, 0.18f, -285.0f),
                new Vector3(-174.8f, 0.18f, -239.3f),
                new Vector3(-181.6f, 0.18f, -197.3f),
                new Vector3(-188.7f, 0.18f, -158.0f), // Cruza a Rua da Moeda (entre Lado A e Lado B)
                new Vector3(-200.4f, 0.18f,  -84.1f),
                new Vector3(-224.2f, 0.18f,   64.3f),
                // Continua MÃO ÚNICA NORTE na Rua do Apolo
                new Vector3(-197.0f, 0.18f,  100.4f),
                new Vector3(-167.0f, 0.18f,  134.1f),
                new Vector3( -73.2f, 0.18f,  290.8f),
                new Vector3( -33.2f, 0.18f,  279.0f),
                // Descida MÃO ÚNICA NORTE -> SUL na Rua da Guia
                new Vector3( -55.1f, 0.18f,  209.8f),
                new Vector3(-135.6f, 0.18f,   73.3f),
                new Vector3(-151.8f, 0.18f,   43.4f),
                // Continua MÃO ÚNICA SUL na Rua Dona Maria César -> Vigário Tenório -> Cais da Alfândega
                new Vector3(-135.5f, 0.18f,  -26.3f),
                new Vector3( -95.1f, 0.18f, -155.9f),
                new Vector3(-135.1f, 0.18f, -238.2f)
            };
        }

        // =========================================================================
        // CONSTRUTORES PROCEDURAIS DOS VEÍCULOS 1:1
        // =========================================================================

        private void SpawnBus(List<Vector3> route, int startIndex, string lineName, Material liveryStripeMat, bool hasRoofAc)
        {
            Vector3 pos = route[startIndex];
            Vector3 next = route[(startIndex + 1) % route.Count];
            Quaternion rot = Quaternion.LookRotation((next - pos).normalized, Vector3.up);

            string safeLine = lineName.Replace("/", "_").Replace(" ", "_");
            GameObject busObj = new GameObject($"Onibus_{safeLine}_{activeVehicles.Count + 1}");
            busObj.transform.SetParent(trafficRoot, false);
            busObj.transform.position = pos;
            busObj.transform.rotation = rot;

            var veh = busObj.AddComponent<RecifeVehicle>();
            veh.vehicleType = RecifeVehicleType.OnibusGrandeRecife;
            veh.lineDisplay = lineName;
            veh.waypoints = route;
            veh.currentWaypointIndex = (startIndex + 1) % route.Count;

            bool isBrt = (liveryStripeMat == matBusBrtRed);
            bool isBacurau = (liveryStripeMat == matBusBacurauDark);
            bool isPurpleMobi = (liveryStripeMat == matBusPurpleMobi);
            bool isYellowMetro = (liveryStripeMat == matBusYellowAlim);
            Material bodyMat = isBrt ? matBusBrtSilver : (isBacurau ? matBusBacurauDark : matBusWhite);
            Material accentMat = liveryStripeMat ?? matBusBlueRadial;

            // Numeração real de frota e operadora conforme as fotos enviadas (2.604, 2.563, 917, .206, 222)
            int busIndex = activeVehicles.Count + 1;
            string fleetCode = isPurpleMobi ? (busIndex % 2 == 1 ? "2.604" : "2.563")
                             : (isYellowMetro ? "222" : (busIndex % 2 == 0 ? "917" : "2.524"));
            string operatorLabel = isPurpleMobi ? "mobibrasil"
                                 : (isYellowMetro ? "METROPOLITANA" : "CONSORCIO RECIFE");

            // 1. Carroceria Principal (12.0m x 2.6m x 3.2m) — saia e laterais inferiores brancas + máscara preta nas janelas!
            CreateBox(busObj.transform, "Chassi_Branco_Inferior", new Vector3(0f, 1.02f, 0f), new Vector3(2.60f, 1.48f, 12.0f), bodyMat);
            CreateBox(busObj.transform, "Mascara_Preta_Janelas", new Vector3(0f, 2.22f, 0f), new Vector3(2.58f, 1.12f, 11.96f), isBrt ? matBusBrtSilver : matBusWindowBlack);
            CreateBox(busObj.transform, "Teto_Cor_Consorcio", new Vector3(0f, 2.86f, 0f), new Vector3(2.64f, 0.24f, 12.02f), accentMat);

            // 2. Faixas Laterais Tricolores Grande Recife ( Roxo/Azul/Amarelo + Laranja + Amarelo logo abaixo das janelas!)
            CreateBox(busObj.transform, "Faixa_Cor_Principal_Esq", new Vector3(-1.315f, 1.63f, 0f), new Vector3(0.04f, 0.11f, 11.92f), accentMat);
            CreateBox(busObj.transform, "Faixa_Cor_Principal_Dir", new Vector3( 1.315f, 1.63f, 0f), new Vector3(0.04f, 0.11f, 11.92f), accentMat);
            if (!isBrt && !isBacurau)
            {
                // Bloco frontal Laranja-Coral + continuação Amarelo-Ouro exatamente como nas fotos da MobiBrasil / Metropolitana!
                CreateBox(busObj.transform, "Faixa_Laranja_Esq", new Vector3(-1.315f, 1.50f, 3.15f), new Vector3(0.04f, 0.14f, 4.2f), matBusOrangeBand);
                CreateBox(busObj.transform, "Faixa_Laranja_Dir", new Vector3( 1.315f, 1.50f, 3.15f), new Vector3(0.04f, 0.14f, 4.2f), matBusOrangeBand);
                CreateBox(busObj.transform, "Faixa_Amarela_Esq", new Vector3(-1.315f, 1.50f, -1.85f), new Vector3(0.04f, 0.14f, 5.8f), matBusYellowAlim);
                CreateBox(busObj.transform, "Faixa_Amarela_Dir", new Vector3( 1.315f, 1.50f, -1.85f), new Vector3(0.04f, 0.14f, 5.8f), matBusYellowAlim);
            }

            // 3. Frente Caio / Marcopolo: Máscara colorida do consórcio + Para-choque branco + Grade preta + Numeração!
            CreateBox(busObj.transform, "Mascara_Frontal_Cor", new Vector3(0f, 1.05f, 6.01f), new Vector3(2.58f, 0.62f, 0.06f), accentMat);
            CreateBox(busObj.transform, "Parachoque_Frontal_Branco", new Vector3(0f, 0.50f, 6.01f), new Vector3(2.56f, 0.46f, 0.07f), matBusWhite);
            CreateBox(busObj.transform, "Grade_Preta_Caio", new Vector3(0f, 1.24f, 6.03f), new Vector3(1.95f, 0.20f, 0.05f), matBusWindowBlack);
            CreateBox(busObj.transform, "Coluna_Frontal_Esq", new Vector3(-1.24f, 2.05f, 5.99f), new Vector3(0.14f, 1.45f, 0.10f), accentMat);
            CreateBox(busObj.transform, "Coluna_Frontal_Dir", new Vector3( 1.24f, 2.05f, 5.99f), new Vector3(0.14f, 1.45f, 0.10f), accentMat);

            // Placa frontal numérica + marca operadora + "CONSORCIO RECIFE / PREFEITURA DO RECIFE"
            CreateBusTextMesh(busObj.transform, "Num_Frota_Frente", fleetCode, new Vector3(-0.74f, 0.96f, 6.06f), Quaternion.Euler(0f, 180f, 0f), Color.white, 0.030f);
            CreateBusTextMesh(busObj.transform, "Marca_Frente", $"{operatorLabel}\nPREFEITURA DO RECIFE", new Vector3(0.55f, 0.96f, 6.06f), Quaternion.Euler(0f, 180f, 0f), Color.white, 0.014f);

            // 4. Emblema Lateral Oficial "GRANDE X RECIFE" + Operadora + Número de Frota + Assinatura Prefeitura do Recife (nos 2 lados e traseira!)
            if (matBusGrandeRecifeLogoDecal != null)
            {
                CreateBox(busObj.transform, "Decal_GrandeRecife_Esq", new Vector3(-1.322f, 1.10f, 3.25f), new Vector3(0.02f, 0.42f, 1.25f), matBusGrandeRecifeLogoDecal);
                CreateBox(busObj.transform, "Decal_GrandeRecife_Dir", new Vector3( 1.322f, 1.10f, 3.25f), new Vector3(0.02f, 0.42f, 1.25f), matBusGrandeRecifeLogoDecal);
            }
            Color darkInk = isBacurau ? Color.white : new Color(0.10f, 0.13f, 0.18f);
            string sideBrandText = $"GRANDE RECIFE  •  {operatorLabel}  |  {fleetCode}";
            CreateBusTextMesh(busObj.transform, "Texto_Lateral_Esq", sideBrandText, new Vector3(-1.335f, 1.10f, 0.35f), Quaternion.Euler(0f, 90f, 0f), darkInk, 0.024f);
            CreateBusTextMesh(busObj.transform, "Texto_Lateral_Dir", sideBrandText, new Vector3( 1.335f, 1.10f, 0.35f), Quaternion.Euler(0f, -90f, 0f), darkInk, 0.024f);
            CreateBusTextMesh(busObj.transform, "Subtexto_Prefeitura_Esq", "PREFEITURA DO RECIFE  •  SISTEMA INTEGRADO", new Vector3(-1.335f, 0.76f, 0.35f), Quaternion.Euler(0f, 90f, 0f), new Color(0.08f, 0.34f, 0.72f), 0.015f);
            CreateBusTextMesh(busObj.transform, "Subtexto_Prefeitura_Dir", "PREFEITURA DO RECIFE  •  SISTEMA INTEGRADO", new Vector3( 1.335f, 0.76f, 0.35f), Quaternion.Euler(0f, -90f, 0f), new Color(0.08f, 0.34f, 0.72f), 0.015f);
            CreateBusTextMesh(busObj.transform, "Texto_Traseiro_PCR", $"GRANDE RECIFE  •  PREFEITURA DO RECIFE\n{fleetCode}", new Vector3(0f, 1.32f, -6.05f), Quaternion.identity, darkInk, 0.019f);

            if (hasRoofAc)
            {
                CreateBox(busObj.transform, "Condensador_Ar_Teto", new Vector3(0f, 3.12f, -0.4f), new Vector3(1.45f, 0.34f, 3.2f), matBusWhite);
                // Adesivo azul-ciano "AR CONDICIONADO" no para-brisa exatamente como nas fotos 1 e 3!
                CreateBox(busObj.transform, "Selo_ArCondicionado", new Vector3(0.42f, 1.62f, 6.055f), new Vector3(1.05f, 0.20f, 0.02f), matBusAcBadgeCyan);
                CreateBusTextMesh(busObj.transform, "Txt_ArCondicionado", "❄ AR CONDICIONADO", new Vector3(0.42f, 1.62f, 6.075f), Quaternion.Euler(0f, 180f, 0f), Color.white, 0.012f);
            }

            // Janelas e Vidros
            CreateBox(busObj.transform, "Vidro_Lateral_Esq", new Vector3(-1.32f, 2.15f, 0.2f), new Vector3(0.05f, 1.05f, 10.5f), matBusGlass);
            CreateBox(busObj.transform, "Vidro_Lateral_Dir", new Vector3( 1.32f, 2.15f, 0.2f), new Vector3(0.05f, 1.05f, 10.5f), matBusGlass);
            CreateBox(busObj.transform, "ParaBrisa_Frontal", new Vector3(0f, 2.05f, 6.01f), new Vector3(2.45f, 1.35f, 0.08f), matBusGlass);
            CreateBox(busObj.transform, "Vidro_Traseiro", new Vector3(0f, 2.2f, -6.01f), new Vector3(2.35f, 0.95f, 0.08f), matBusGlass);

            // Letreiro Digital LED Frontal com TEXTO REAL da linha!
            CreateBox(busObj.transform, "Painel_Preto_Letreiro", new Vector3(0f, 2.86f, 6.01f), new Vector3(2.05f, 0.38f, 0.05f), matCarTire);
            CreateBusTextMesh(busObj.transform, "Letreiro_Frontal_LED", lineName, new Vector3(0f, 2.86f, 6.05f), Quaternion.Euler(0f, 180f, 0f), new Color(1.0f, 0.80f, 0.14f), 0.022f);
            CreateBusTextMesh(busObj.transform, "Letreiro_Lateral_LED", lineName, new Vector3(-1.34f, 2.66f, 3.2f), Quaternion.Euler(0f, 90f, 0f), new Color(1.0f, 0.80f, 0.14f), 0.018f);

            // Faróis e Lanternas de Freio
            GameObject hl1 = CreateBox(busObj.transform, "Farol_Dian_Esq", new Vector3(-0.95f, 0.85f, 6.02f), new Vector3(0.35f, 0.25f, 0.08f), matHeadlight);
            GameObject hl2 = CreateBox(busObj.transform, "Farol_Dian_Dir", new Vector3( 0.95f, 0.85f, 6.02f), new Vector3(0.35f, 0.25f, 0.08f), matHeadlight);
            GameObject bl1 = CreateBox(busObj.transform, "Lanterna_Freio_Esq", new Vector3(-1.05f, 0.95f, -6.02f), new Vector3(0.25f, 0.45f, 0.08f), matBrakeLight);
            GameObject bl2 = CreateBox(busObj.transform, "Lanterna_Freio_Dir", new Vector3( 1.05f, 0.95f, -6.02f), new Vector3(0.25f, 0.45f, 0.08f), matBrakeLight);

            veh.headlightObjects = new GameObject[] { hl1, hl2 };
            veh.brakeLightRenderers = new Renderer[] { bl1.GetComponent<Renderer>(), bl2.GetComponent<Renderer>() };

            // Rodas (6 unidades)
            Vector3[] wheelPos = new Vector3[] {
                new Vector3(-1.25f, 0.52f,  3.8f), new Vector3( 1.25f, 0.52f,  3.8f),
                new Vector3(-1.25f, 0.52f, -3.2f), new Vector3( 1.25f, 0.52f, -3.2f),
                new Vector3(-1.25f, 0.52f, -4.5f), new Vector3( 1.25f, 0.52f, -4.5f)
            };
            Transform[] wheels = new Transform[wheelPos.Length];
            for (int w = 0; w < wheelPos.Length; w++)
            {
                GameObject wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                wheel.name = $"Roda_Onibus_{w + 1}";
                wheel.transform.SetParent(busObj.transform, false);
                wheel.transform.localPosition = wheelPos[w];
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                wheel.transform.localScale = new Vector3(1.04f, 0.18f, 1.04f);
                DestroyImmediate(wheel.GetComponent<Collider>());
                wheel.GetComponent<Renderer>().sharedMaterial = matCarTire;
                wheels[w] = wheel.transform;
            }
            veh.wheelTransforms = wheels;

            var col = busObj.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 1.6f, 0f);
            col.size = new Vector3(2.7f, 3.2f, 12.2f);

            activeVehicles.Add(veh);
        }

        private void CreateBusTextMesh(Transform parent, string name, string text, Vector3 localPos, Quaternion localRot, Color col, float charSize)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.characterSize = charSize;
            tm.fontSize = 48;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = col;
            tm.fontStyle = FontStyle.Bold;
        }

        private void SpawnCar(List<Vector3> route, int startIndex, Color bodyColor, bool isTaxi)
        {
            Vector3 pos = route[startIndex];
            Vector3 next = route[(startIndex + 1) % route.Count];
            Quaternion rot = Quaternion.LookRotation((next - pos).normalized, Vector3.up);

            GameObject carObj = new GameObject($"Carro_{(isTaxi ? "Taxi" : "Urbano")}_{activeVehicles.Count + 1}");
            carObj.transform.SetParent(trafficRoot, false);
            carObj.transform.position = pos;
            carObj.transform.rotation = rot;

            var veh = carObj.AddComponent<RecifeVehicle>();
            veh.vehicleType = isTaxi ? RecifeVehicleType.CarroTaxiRecife : RecifeVehicleType.CarroSedan;
            veh.waypoints = route;
            veh.currentWaypointIndex = (startIndex + 1) % route.Count;

            Material matBody = RecifeShaderHelper.CreateLitMaterial(bodyColor, 0.68f, 0.18f);

            // Chassi e Cabine
            CreateBox(carObj.transform, "Chassi_Inferior", new Vector3(0f, 0.45f, 0f), new Vector3(1.85f, 0.55f, 4.5f), matBody);
            CreateBox(carObj.transform, "Cabine_Superior", new Vector3(0f, 1.05f, -0.2f), new Vector3(1.55f, 0.65f, 2.4f), matBody);
            CreateBox(carObj.transform, "ParaBrisa_Dianteiro", new Vector3(0f, 1.05f, 1.05f), new Vector3(1.48f, 0.58f, 0.08f), matBusGlass);
            CreateBox(carObj.transform, "Vidro_Traseiro", new Vector3(0f, 1.05f, -1.45f), new Vector3(1.48f, 0.58f, 0.08f), matBusGlass);

            // Faixa azul do Táxi Recife
            if (isTaxi)
            {
                CreateBox(carObj.transform, "Faixa_Taxi_Esq", new Vector3(-0.94f, 0.52f, 0f), new Vector3(0.04f, 0.12f, 4.4f), matTaxiStripe);
                CreateBox(carObj.transform, "Faixa_Taxi_Dir", new Vector3( 0.94f, 0.52f, 0f), new Vector3(0.04f, 0.12f, 4.4f), matTaxiStripe);
                CreateBox(carObj.transform, "Luminoso_Taxi_Teto", new Vector3(0f, 1.45f, 0f), new Vector3(0.45f, 0.15f, 0.18f), matBusLedSign);
            }

            // Faróis e Freio
            GameObject hl1 = CreateBox(carObj.transform, "Farol_Dian_Esq", new Vector3(-0.68f, 0.52f, 2.26f), new Vector3(0.28f, 0.18f, 0.06f), matHeadlight);
            GameObject hl2 = CreateBox(carObj.transform, "Farol_Dian_Dir", new Vector3( 0.68f, 0.52f, 2.26f), new Vector3(0.28f, 0.18f, 0.06f), matHeadlight);
            GameObject bl1 = CreateBox(carObj.transform, "Freio_Traseiro_Esq", new Vector3(-0.72f, 0.55f, -2.26f), new Vector3(0.24f, 0.18f, 0.06f), matBrakeLight);
            GameObject bl2 = CreateBox(carObj.transform, "Freio_Traseiro_Dir", new Vector3( 0.72f, 0.55f, -2.26f), new Vector3(0.24f, 0.18f, 0.06f), matBrakeLight);

            veh.headlightObjects = new GameObject[] { hl1, hl2 };
            veh.brakeLightRenderers = new Renderer[] { bl1.GetComponent<Renderer>(), bl2.GetComponent<Renderer>() };

            // 4 Rodas
            Vector3[] wheelPos = new Vector3[] {
                new Vector3(-0.92f, 0.32f,  1.35f), new Vector3( 0.92f, 0.32f,  1.35f),
                new Vector3(-0.92f, 0.32f, -1.35f), new Vector3( 0.92f, 0.32f, -1.35f)
            };
            Transform[] wheels = new Transform[4];
            for (int w = 0; w < 4; w++)
            {
                GameObject wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                wheel.name = $"Roda_Carro_{w + 1}";
                wheel.transform.SetParent(carObj.transform, false);
                wheel.transform.localPosition = wheelPos[w];
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                wheel.transform.localScale = new Vector3(0.64f, 0.14f, 0.64f);
                DestroyImmediate(wheel.GetComponent<Collider>());
                wheel.GetComponent<Renderer>().sharedMaterial = matCarTire;
                wheels[w] = wheel.transform;
            }
            veh.wheelTransforms = wheels;

            var col = carObj.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.75f, 0f);
            col.size = new Vector3(1.95f, 1.5f, 4.6f);

            activeVehicles.Add(veh);
        }

        private void SpawnMotorcycle(List<Vector3> route, int startIndex, Color bikeColor)
        {
            Vector3 pos = route[startIndex];
            Vector3 next = route[(startIndex + 1) % route.Count];
            Quaternion rot = Quaternion.LookRotation((next - pos).normalized, Vector3.up);

            GameObject motoObj = new GameObject($"Moto_{activeVehicles.Count + 1}");
            motoObj.transform.SetParent(trafficRoot, false);
            motoObj.transform.position = pos;
            motoObj.transform.rotation = rot;

            var veh = motoObj.AddComponent<RecifeVehicle>();
            veh.vehicleType = RecifeVehicleType.Moto160cc;
            veh.waypoints = route;
            veh.currentWaypointIndex = (startIndex + 1) % route.Count;

            Material matMoto = RecifeShaderHelper.CreateLitMaterial(bikeColor, 0.65f, 0.22f);
            Material matRider = RecifeShaderHelper.CreateLitMaterial(new Color(0.18f, 0.22f, 0.35f), 0.20f, 0f);

            // Chassi e Tanque
            CreateBox(motoObj.transform, "Tanque_Moto", new Vector3(0f, 0.72f, 0.2f), new Vector3(0.42f, 0.35f, 0.75f), matMoto);
            CreateBox(motoObj.transform, "Quadro_Motor", new Vector3(0f, 0.45f, 0.05f), new Vector3(0.32f, 0.42f, 0.95f), matCarChrome);
            CreateBox(motoObj.transform, "Assento_Preto", new Vector3(0f, 0.75f, -0.32f), new Vector3(0.35f, 0.12f, 0.65f), matCarTire);
            CreateBox(motoObj.transform, "Bau_Entregador", new Vector3(0f, 0.92f, -0.75f), new Vector3(0.48f, 0.42f, 0.45f), matBusWhite);

            // Condutor / Piloto Estilizado
            CreateBox(motoObj.transform, "Piloto_Corpo", new Vector3(0f, 1.15f, -0.2f), new Vector3(0.45f, 0.65f, 0.35f), matRider);
            GameObject helmet = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            helmet.name = "Piloto_Capacete";
            helmet.transform.SetParent(motoObj.transform, false);
            helmet.transform.localPosition = new Vector3(0f, 1.58f, -0.15f);
            helmet.transform.localScale = new Vector3(0.32f, 0.35f, 0.32f);
            DestroyImmediate(helmet.GetComponent<Collider>());
            helmet.GetComponent<Renderer>().sharedMaterial = matCarTire;

            // Farol e Lanterna Traseira
            GameObject hl = CreateBox(motoObj.transform, "Farol_Moto", new Vector3(0f, 0.85f, 0.82f), new Vector3(0.22f, 0.22f, 0.10f), matHeadlight);
            GameObject bl = CreateBox(motoObj.transform, "Freio_Moto", new Vector3(0f, 0.72f, -1.02f), new Vector3(0.18f, 0.12f, 0.06f), matBrakeLight);

            veh.headlightObjects = new GameObject[] { hl };
            veh.brakeLightRenderers = new Renderer[] { bl.GetComponent<Renderer>() };

            // 2 Rodas (Dianteira e Traseira)
            Transform[] wheels = new Transform[2];
            Vector3[] wheelPos = new Vector3[] { new Vector3(0f, 0.32f, 0.78f), new Vector3(0f, 0.32f, -0.68f) };
            for (int w = 0; w < 2; w++)
            {
                GameObject wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                wheel.name = $"Roda_Moto_{w + 1}";
                wheel.transform.SetParent(motoObj.transform, false);
                wheel.transform.localPosition = wheelPos[w];
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                wheel.transform.localScale = new Vector3(0.64f, 0.08f, 0.64f);
                DestroyImmediate(wheel.GetComponent<Collider>());
                wheel.GetComponent<Renderer>().sharedMaterial = matCarTire;
                wheels[w] = wheel.transform;
            }
            veh.wheelTransforms = wheels;

            var col = motoObj.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.85f, 0f);
            col.size = new Vector3(0.85f, 1.7f, 2.2f);

            activeVehicles.Add(veh);
        }

        private GameObject CreateBox(Transform parent, string name, Vector3 pos, Vector3 size, Material mat)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = pos;
            box.transform.localScale = size;
            DestroyImmediate(box.GetComponent<Collider>());
            box.GetComponent<Renderer>().sharedMaterial = mat;
            return box;
        }

        public void SetTrafficActive(bool active)
        {
            trafficEnabled = active;
            for (int i = 0; i < activeVehicles.Count; i++)
            {
                if (activeVehicles[i] != null)
                {
                    activeVehicles[i].enabled = active;
                }
            }
        }

        public bool GetNearestStealableVehicleInfo(Vector3 playerPos, float maxDist, out RecifeVehicleType vehType, out Vector3 vehPos)
        {
            vehType = RecifeVehicleType.CarroSedan;
            vehPos = Vector3.zero;
            float bestSq = maxDist * maxDist;
            bool found = false;
            for (int i = 0; i < activeVehicles.Count; i++)
            {
                var v = activeVehicles[i];
                if (v == null || !v.gameObject.activeSelf) continue;
                float dx = v.transform.position.x - playerPos.x;
                float dz = v.transform.position.z - playerPos.z;
                float sq = dx * dx + dz * dz;
                if (sq <= bestSq)
                {
                    bestSq = sq;
                    vehType = v.vehicleType;
                    vehPos = v.transform.position;
                    found = true;
                }
            }
            return found;
        }

        public bool TryHijackNearestTrafficVehicle(Vector3 playerPos, float maxDist, out RecifeVehicleType stolenType, out Vector3 stolenPos, out Quaternion stolenRot, out Color stolenColor)
        {
            stolenType = RecifeVehicleType.CarroSedan;
            stolenPos = playerPos;
            stolenRot = Quaternion.identity;
            stolenColor = new Color(0.85f, 0.22f, 0.18f);

            int bestIdx = -1;
            float bestSq = maxDist * maxDist;
            for (int i = 0; i < activeVehicles.Count; i++)
            {
                var v = activeVehicles[i];
                if (v == null || !v.gameObject.activeSelf) continue;
                float dx = v.transform.position.x - playerPos.x;
                float dz = v.transform.position.z - playerPos.z;
                float sq = dx * dx + dz * dz;
                if (sq <= bestSq)
                {
                    bestSq = sq;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0) return false;

            var target = activeVehicles[bestIdx];
            stolenType = target.vehicleType;
            stolenPos = target.transform.position;
            stolenRot = target.transform.rotation;

            // Tenta extrair a cor principal do chassi/tanque
            var rend = target.GetComponentInChildren<Renderer>();
            if (rend != null && rend.sharedMaterial != null)
                stolenColor = rend.sharedMaterial.color;

            RecifeVehicle.PlayCrashSoundAt(stolenPos, 0.55f, true);
            target.gameObject.SetActive(false);
            activeVehicles.RemoveAt(bestIdx);
            return true;
        }
    }
}
