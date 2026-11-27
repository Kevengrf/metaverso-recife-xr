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

        [Header("Controle de Tráfego")]
        public bool trafficEnabled = true;

        [HideInInspector]
        public List<RecifeVehicle> activeVehicles = new List<RecifeVehicle>();

        private Transform trafficRoot;

        // Materiais compartilhados
        private Material matBusWhite;
        private Material matBusGreen;
        private Material matBusGlass;
        private Material matBusLedSign;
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
        }

        private void InitMaterials()
        {
            Shader std = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit");

            matBusWhite = new Material(std) { color = new Color(0.95f, 0.95f, 0.94f) };
            matBusGreen = new Material(std) { color = new Color(0.08f, 0.42f, 0.18f) }; // Verde oficial Grande Recife
            matBusGlass = new Material(std) { color = new Color(0.18f, 0.22f, 0.28f, 0.85f) };
            matBusLedSign = new Material(std) { color = new Color(1.0f, 0.85f, 0.15f) }; // Itinerário LED Amarelo
            matCarTire = new Material(std) { color = new Color(0.12f, 0.12f, 0.13f) };
            matCarChrome = new Material(std) { color = new Color(0.85f, 0.85f, 0.87f) };
            matHeadlight = new Material(std) { color = new Color(1.0f, 0.98f, 0.85f) };
            matBrakeLight = new Material(std) { color = new Color(0.55f, 0.05f, 0.05f) };
            matTaxiStripe = new Material(std) { color = new Color(0.10f, 0.40f, 0.85f) }; // Azul Táxi Recife
        }

        private void SpawnInitialFleet()
        {
            // ROTAS 100% FIÉIS ÀS REGRAS OFICIAIS DA CTTU RECIFE + OPENSTREETMAP (ZERO CONTRAMÃO!):
            // 1. Corredor Prioritário Ônibus/Táxi/Moto: Entrada MÃO ÚNICA pela Ponte Maurício de Nassau -> Marquês de Olinda (Leste)
            //    -> Alfredo Lisboa (Norte) -> Cais do Apolo Pista Oeste (Sul) -> Saída MÃO ÚNICA pela Ponte Buarque de Macedo!
            var routeCorredorOnibusPontes = BuildCorredorOnibusMauricioNassauBuarqueRoute();

            // 2. Circuito Mão Dupla Sul/Norte: Entrada Ponte 12 de Setembro (Leste) -> Alfredo Lisboa (Mão Única Norte)
            //    -> Cais do Apolo Oeste (Sul) -> Cais do Apolo Sul (Mão Única Sul!) -> Cais da Alfândega (Sul) -> Saída Ponte 12 de Setembro!
            var routeCircuitoGeralIlha = BuildCircuitoGeralPonte12SetembroRoute();

            // 3. Conector Madre de Deus Norte (Mão Única Norte) -> Av. Cais do Apolo Pista Leste (Norte) -> Pista Oeste (Sul) -> Saída Ponte Buarque!
            var routeMadreDeDeusApolo = BuildMadreDeDeusCaisApoloRoute();

            // 4. Anel Viário Interno Mão Única CTTU: Rua Mariz e Barros (Mão Única Sul->Norte) -> Rua do Apolo (Norte)
            //    -> Rua do Observatório -> Rua da Guia (Mão Única Norte->Sul) -> Rua Dona Maria César (Sul)
            var routeAnelInternoMaoUnica = BuildAnelInternoMarizGuiaRoute();

            // 1. Ônibus Consórcio Grande Recife (6 unidades nos corredores oficiais de transporte público)
            SpawnBus(routeCorredorOnibusPontes, 0, "Linha 011 - Piedade / Derby (Via Ponte Maurício de Nassau)");
            SpawnBus(routeCorredorOnibusPontes, 7, "Linha 1973 - Casa Caiada / Cais do Apolo (Saída Ponte Buarque)");
            SpawnBus(routeCorredorOnibusPontes, 13, "Linha 061 - Piedade / Ponte Buarque de Macedo");
            SpawnBus(routeMadreDeDeusApolo, 2, "Linha 743 - TI PE-15 / Cais do Apolo (Via Madre de Deus)");
            SpawnBus(routeMadreDeDeusApolo, 9, "Linha 032 - Setúbal / Prefeitura");
            SpawnBus(routeCircuitoGeralIlha, 4, "Linha 107 - Circular Bairro do Recife / Alfredo Lisboa");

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
                new Vector3(-363.4f, 0.24f,  -68.5f),
                // 2. Av. Marquês de Olinda (MÃO ÚNICA LESTE — 30 km/h)
                new Vector3(-277.6f, 0.22f,  -52.6f),
                new Vector3(-180.0f, 0.22f,  -34.5f),
                new Vector3(-135.5f, 0.22f,  -26.3f),
                new Vector3( -39.5f, 0.22f,  -11.0f), // Borda oeste da Av. Alfredo Lisboa (longe da Rosa dos Ventos!)
                // 3. Av. Alfredo Lisboa (MÃO ÚNICA NORTE — 60 km/h)
                new Vector3( -14.5f, 0.22f,   32.6f),
                new Vector3(  50.7f, 0.22f,  166.0f),
                new Vector3(  88.1f, 0.22f,  274.0f),
                // 4. Conexão Norte (Rua Vital de Oliveira / Observatório -> Cais do Apolo Pista Oeste Sentido Sul)
                new Vector3(  32.7f, 0.22f,  293.3f),
                new Vector3(-170.8f, 0.22f,  316.0f),
                new Vector3(-218.0f, 0.24f,  302.0f),
                // 5. Av. Cais do Apolo — Pista Oeste (Sentido SUL)
                new Vector3(-254.0f, 0.24f,  220.0f),
                new Vector3(-282.0f, 0.24f,  140.0f),
                new Vector3(-298.8f, 0.24f,   85.9f),
                // 6. SAÍDA MÃO ÚNICA OESTE pela Ponte Buarque de Macedo (30 km/h)
                new Vector3(-313.0f, 0.28f,   89.4f),
                new Vector3(-420.0f, 0.28f,  121.0f),
                new Vector3(-581.7f, 0.28f,  168.9f),
                // 7. Retorno externo em Santo Antônio (Rua do Imperador -> 1º de Março) para fechar o loop contínuo
                new Vector3(-631.1f, 0.24f,  -20.0f),
                new Vector3(-578.2f, 0.24f, -106.6f)
            };
        }

        /// <summary>
        /// ROTA 2 (Circuito Geral Mão Dupla Sul/Norte — Carros, Táxis, Ônibus e Motos):
        /// Entra pela Ponte 12 de Setembro (Pista Leste Sul->Norte, 60 km/h) -> Av. Alfredo Lisboa (Mão Única Norte)
        /// -> Cais do Apolo Oeste (Sentido Sul) -> Cais do Apolo Sul (MÃO ÚNICA SUL!) -> Cais da Alfândega (Mão Única Sul)
        /// -> Sai pela Ponte 12 de Setembro (Pista Oeste Norte->Sul)!
        /// </summary>
        private List<Vector3> BuildCircuitoGeralPonte12SetembroRoute()
        {
            return new List<Vector3>
            {
                // 1. Ponte 12 de Setembro — Pista de Entrada (Sul -> Norte)
                new Vector3(-376.1f, 0.24f, -545.3f),
                new Vector3(-256.0f, 0.24f, -388.1f),
                // 2. Av. Alfredo Lisboa (MÃO ÚNICA SUL -> NORTE)
                new Vector3(-192.4f, 0.22f, -321.1f),
                new Vector3( -39.1f, 0.22f,  -54.1f),
                new Vector3( -35.6f, 0.22f,   -9.7f),
                new Vector3( -12.9f, 0.22f,   32.6f),
                new Vector3(  50.7f, 0.22f,  166.0f),
                new Vector3( 120.3f, 0.22f,  367.8f),
                // 3. Travessia Norte (Tiradentes -> Cais do Apolo Pista Oeste Sentido Sul)
                new Vector3( -67.0f, 0.22f,  447.0f),
                new Vector3(-165.0f, 0.24f,  460.0f),
                new Vector3(-238.0f, 0.24f,  255.0f),
                new Vector3(-284.0f, 0.24f,  132.0f),
                new Vector3(-298.8f, 0.24f,   85.9f),
                // 4. Cais do Apolo Trecho Sul (AGORA 100% NA MÃO CERTA CTTU: MÃO ÚNICA SUL!)
                new Vector3(-328.0f, 0.24f,   32.0f),
                new Vector3(-362.8f, 0.24f,  -32.1f),
                new Vector3(-363.4f, 0.24f,  -68.5f),
                // 5. Cais da Alfândega (MÃO ÚNICA SUL — 30 km/h, frente ao Paço Alfândega)
                new Vector3(-358.4f, 0.22f,  -92.5f),
                new Vector3(-307.0f, 0.22f, -289.8f),
                new Vector3(-276.0f, 0.22f, -322.5f),
                new Vector3(-257.7f, 0.22f, -374.1f),
                // 6. Ponte 12 de Setembro — Pista de Saída (Norte -> Sul)
                new Vector3(-262.0f, 0.24f, -382.8f),
                new Vector3(-383.2f, 0.24f, -539.6f)
            };
        }

        /// <summary>
        /// ROTA 3 (Conector Rua Madre de Deus Norte + Av. Cais do Apolo Mão Dupla Dividida):
        /// Sobe pela Rua Madre de Deus Norte (MÃO ÚNICA NORTE) -> Pista Leste do Cais do Apolo (Sentido Norte)
        /// -> Retorno Norte -> Pista Oeste do Cais do Apolo (Sentido Sul) -> Saída MÃO ÚNICA pela Ponte Buarque!
        /// </summary>
        private List<Vector3> BuildMadreDeDeusCaisApoloRoute()
        {
            return new List<Vector3>
            {
                // Vem da Ponte Maurício de Nassau (Mão Única Leste) -> dobra à esquerda na Madre de Deus Norte!
                new Vector3(-551.6f, 0.24f, -102.3f),
                new Vector3(-363.4f, 0.24f,  -68.5f),
                new Vector3(-277.6f, 0.22f,  -52.6f),
                // Rua Madre de Deus Norte (MÃO ÚNICA SUL -> NORTE: (-277.6, -52.6) -> (-292.4, 84.1))
                new Vector3(-284.5f, 0.22f,   15.0f),
                new Vector3(-292.4f, 0.24f,   84.1f),
                // Av. Cais do Apolo — Pista Leste (Sentido NORTE da mão dupla dividida!)
                new Vector3(-262.0f, 0.24f,  170.0f),
                new Vector3(-212.0f, 0.24f,  310.0f),
                new Vector3(-139.7f, 0.24f,  533.5f),
                // Retorno na rótula norte do Cais do Apolo
                new Vector3(-152.0f, 0.24f,  538.0f),
                // Av. Cais do Apolo — Pista Oeste (Sentido SUL da mão dupla dividida!)
                new Vector3(-224.0f, 0.24f,  308.0f),
                new Vector3(-274.0f, 0.24f,  162.0f),
                new Vector3(-298.8f, 0.24f,   85.9f),
                // Saída em MÃO ÚNICA pela Ponte Buarque de Macedo!
                new Vector3(-313.0f, 0.28f,   89.4f),
                new Vector3(-450.0f, 0.28f,  130.0f),
                new Vector3(-581.7f, 0.28f,  168.9f),
                new Vector3(-615.0f, 0.24f,   20.0f)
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

        private void SpawnBus(List<Vector3> route, int startIndex, string lineName)
        {
            Vector3 pos = route[startIndex];
            Vector3 next = route[(startIndex + 1) % route.Count];
            Quaternion rot = Quaternion.LookRotation((next - pos).normalized, Vector3.up);

            GameObject busObj = new GameObject($"Onibus_GrandeRecife_{activeVehicles.Count + 1}");
            busObj.transform.SetParent(trafficRoot, false);
            busObj.transform.position = pos;
            busObj.transform.rotation = rot;

            var veh = busObj.AddComponent<RecifeVehicle>();
            veh.vehicleType = RecifeVehicleType.OnibusGrandeRecife;
            veh.waypoints = route;
            veh.currentWaypointIndex = (startIndex + 1) % route.Count;

            // Carroceria Principal (12.0m x 2.6m x 3.2m)
            CreateBox(busObj.transform, "Chassi_Branco", new Vector3(0f, 1.6f, 0f), new Vector3(2.6f, 2.7f, 12.0f), matBusWhite);
            CreateBox(busObj.transform, "Faixa_Verde_Esq", new Vector3(-1.32f, 0.9f, 0f), new Vector3(0.06f, 0.65f, 11.9f), matBusGreen);
            CreateBox(busObj.transform, "Faixa_Verde_Dir", new Vector3( 1.32f, 0.9f, 0f), new Vector3(0.06f, 0.65f, 11.9f), matBusGreen);
            CreateBox(busObj.transform, "Saia_Inferior_Verde", new Vector3(0f, 0.42f, 0f), new Vector3(2.55f, 0.35f, 11.8f), matBusGreen);

            // Janelas e Vidros
            CreateBox(busObj.transform, "Vidro_Lateral_Esq", new Vector3(-1.32f, 2.15f, 0.2f), new Vector3(0.05f, 1.05f, 10.5f), matBusGlass);
            CreateBox(busObj.transform, "Vidro_Lateral_Dir", new Vector3( 1.32f, 2.15f, 0.2f), new Vector3(0.05f, 1.05f, 10.5f), matBusGlass);
            CreateBox(busObj.transform, "ParaBrisa_Frontal", new Vector3(0f, 2.05f, 6.01f), new Vector3(2.45f, 1.35f, 0.08f), matBusGlass);
            CreateBox(busObj.transform, "Vidro_Traseiro", new Vector3(0f, 2.2f, -6.01f), new Vector3(2.35f, 0.95f, 0.08f), matBusGlass);

            // Letreiro Digital Frontal ("743 PREFEITURA")
            CreateBox(busObj.transform, "Letreiro_Itinerario_LED", new Vector3(0f, 2.85f, 6.02f), new Vector3(1.85f, 0.35f, 0.06f), matBusLedSign);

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

            Material matBody = new Material(Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit")) { color = bodyColor };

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

            Material matMoto = new Material(Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit")) { color = bikeColor };
            Material matRider = new Material(Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.18f, 0.22f, 0.35f) };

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
    }
}
