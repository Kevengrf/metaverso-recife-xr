using UnityEngine;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine.XR;
using InputDevice = UnityEngine.XR.InputDevice;
using CommonUsages = UnityEngine.XR.CommonUsages;
using InputDevices = UnityEngine.XR.InputDevices;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace RecifeVR
{
    /// <summary>
    /// Interface HUD In-Game + Menu de Pausa em Pilha fiel ao Grand Theft Auto: San Andreas (PC Clássico),
    /// conectada diretamente aos sistemas reais do Recife Marco Zero VR 1:1 (sem afetar o menu 3D do Meta Quest VR).
    /// - Fundo preto sólido plano (#000000 90%), seleção azul-acinzentado (#6B8E9F), zero caixas arredondadas.
    /// - Barras segmentadas de 16 blocos verticais (Hora do Sol, Sensibilidade, Volume SFX, Distância de Visão).
    /// - HUD básica: Relógio HH:MM + Quadrado de Modo (canto sup. direito), Radar Circular giratório (inf. esquerdo),
    ///   Nome da região/rua e veículo com fade automático (inf. direito).
    /// - Navegação híbrida Mouse + Teclado simultâneos + cliques secos procedurais estilo PS2/PC.
    /// </summary>
    public class RecifeGtaSaHudAndMenu : MonoBehaviour
    {
        public static RecifeGtaSaHudAndMenu Instance { get; private set; }

        public enum RadarMode { MapaEIcones = 0, SoIcones = 1, Desligado = 2 }

        private enum MenuPage
        {
            MainMenu = 0,
            Options = 1,
            Controls = 2,
            ClimateSun = 3,
            DisplayHud = 4,
            Audio = 5,
            CityExplore = 6,
            Map = 7,
            ConfirmReset = 8,
            ConfirmQuit = 9,
            GameModeSelect = 10,
            RevitalizeChoice = 11,
            Results = 12
        }

        [Header("Preferências HUD & Vídeo (GTA SA)")]
        public bool hudEnabled = true;
        public RadarMode radarMode = RadarMode.MapaEIcones;
        [Range(0f, 1f)] public float sfxVolume = 0.80f;
        [Range(0f, 1f)] public float radioVolume = 0.50f; // Hook pronto para futuras rádios locais do Recife
        [Range(0f, 1f)] public float drawDistanceNorm = 0.85f;

        private RecifeVRPlayerController player;
        private readonly Stack<MenuPage> pageStack = new Stack<MenuPage>();
        private MenuPage currentPage = MenuPage.GameModeSelect;
        private bool forceSpecialPageOnPause = false;
        private MenuPage pendingForcedPage = MenuPage.GameModeSelect;
        private int selectedIndex = 0;
        private int lastHoveredIndex = -1;

        // Texturas procedurais e mapa tático GTA V (2048x2048 + Grafo GPS Dijkstra)
        private Texture2D whiteTex;
        private Texture2D radarCircleTex;
        private Texture2D radarRingTex;
        private Texture2D radarBlipTex;
        private Texture2D radarArrowTex;
        private Texture2D gtaMapTex;
        private Texture2D gtaLegendBgTex;

        private const float MAP_MIN_X = -870f;
        private const float MAP_MIN_Z = -460f;
        private const float MAP_SIZE = 1600f;

        [Serializable]
        private class RoadGraphPayload
        {
            public float[] nx;
            public float[] nz;
            public int[] ea;
            public int[] eb;
        }
        private struct RoadEdge { public int to; public float cost; }
        private Vector2[] roadNodes;
        private List<RoadEdge>[] roadAdj;

        // Estado Interativo do Mapa GTA V + Navegação GPS Ativa
        private bool openMapOnNextPause = false;
        private Vector2 mapCamWorldXZ = new Vector2(-120f, 160f);
        private float mapZoomPxPerM = 1.05f;
        private bool isDraggingMap = false;
        private Vector2 dragStartMouse = Vector2.zero;
        private Vector2 dragLastMouse = Vector2.zero;
        private int selectedPoiIndex = 0;
        private float poiScrollOffset = 0f;

        public bool hasWaypoint = false;
        public Vector2 waypointXZ = Vector2.zero;
        public string waypointLabel = "MARCADOR GPS";
        private readonly List<Vector2> gpsRoutePoints = new List<Vector2>();
        private float gpsRouteDistanceM = 0f;
        private float routeRefreshTimer = 0f;

        // Áudio procedural estilo menu GTA SA (cliques secos PS2/PC)
        private AudioSource uiAudio;
        private AudioClip sfxMove;
        private AudioClip sfxSelect;
        private AudioClip sfxBack;

        // Fade automático de nome de bairro/rua e veículo (canto inferior direito)
        private string currentZoneName = "";
        private string displayedZoneName = "";
        private float zoneFadeTimer = 0f;
        private RecifeVRPlayerController.LocomotionMode lastMode;
        private RecifeVRPlayerController.PlayerSkin lastSkin;
        private bool lastQuadruped;
        private bool lastSwimming;
        private string displayedVehicleName = "";
        private float vehicleFadeTimer = 0f;

        // =========================================================================
        // CAMADA 3D WORLD-SPACE PARA VR (META QUEST 3S) — MESMA ESTÉTICA GTA SA!
        // =========================================================================
        private GameObject vrPauseRoot;
        private TextMesh vrPauseTitle;
        private TextMesh vrPauseLeftCol;
        private TextMesh vrPauseRightCol;
        private TextMesh vrPauseFooter;

        private GameObject vrHudRoot;
        private TextMesh vrHudClockText;
        private TextMesh vrHudModeText;
        private TextMesh vrHudZoneText;
        private TextMesh vrHudTimerText;
        private TextMesh vrHudBarsText;
        private Transform vrHpBarFill;
        private Transform vrCitizenBarFill;
        private Renderer vrCitizenBarRenderer;
        private GameObject vrRadarRoot;
        private Renderer vrRadarBgRenderer;
        private Transform[] vrRadarBlips;
        private Transform vrRadarNorthMarker;

        // Debounces de controles VR / Gamepad para o Menu GTA SA
        private bool navUpLatched, navDownLatched, navLeftLatched, navRightLatched;
        private bool btnALatched, btnBLatched;
        private bool vrWasPaused = false;

        // Paleta oficial GTA San Andreas
        private static readonly Color COL_BG_PAUSE = new Color(0.0f, 0.0f, 0.0f, 0.90f);
        private static readonly Color COL_TEXT_IDLE = new Color(0.71f, 0.71f, 0.71f, 1.0f);   // #B4B4B4
        private static readonly Color COL_TEXT_ACTIVE = new Color(0.55f, 0.71f, 0.79f, 1.0f); // #8CB5C9 (azul-acinzentado GTA SA)
        private static readonly Color COL_TITLE = new Color(0.95f, 0.95f, 0.95f, 1.0f);
        private static readonly Color COL_BAR_ON = new Color(0.42f, 0.56f, 0.62f, 1.0f);      // #6B8E9F
        private static readonly Color COL_BAR_OFF = new Color(0.22f, 0.25f, 0.27f, 0.85f);
        private static readonly Color COL_HUD_WHITE = new Color(0.96f, 0.96f, 0.96f, 1.0f);
        private static readonly Color COL_ZONE_GOLD = new Color(0.88f, 0.74f, 0.36f, 1.0f);
        private static readonly Color COL_VEH_GREEN = new Color(0.45f, 0.78f, 0.45f, 1.0f);

        private struct LandmarkBlip
        {
            public string label;
            public string fullName;
            public Vector2 posXZ;
            public Color color;
            public LandmarkBlip(string l, string fn, float x, float z, Color c) { label = l; fullName = fn; posXZ = new Vector2(x, z); color = c; }
        }

        private static readonly LandmarkBlip[] LANDMARKS = new LandmarkBlip[]
        {
            new LandmarkBlip("MZ",  "Marco Zero / Rosa dos Ventos",              2f,    0f, new Color(0.98f, 0.84f, 0.22f)),
            new LandmarkBlip("BB",  "Banco do Brasil / Ponto BB (Rio Branco)",-240f,  105f, new Color(0.98f, 0.86f, 0.14f)),
            new LandmarkBlip("RA",  "Rua dos Amores / Av. Barbosa Lima",      -205f,  156f, new Color(0.98f, 0.34f, 0.66f)),
            new LandmarkBlip("PA",  "Praça do Arsenal (Malakoff & Frevo)",     -16f,  233f, new Color(0.96f, 0.36f, 0.68f)),
            new LandmarkBlip("BJ",  "Rua do Bom Jesus (Sinagoga & Feirinha)",  -27f,  152f, new Color(0.95f, 0.58f, 0.22f)),
            new LandmarkBlip("CS",  "Museu Cais do Sertão & Gramado",          118f,  308f, new Color(0.94f, 0.68f, 0.22f)),
            new LandmarkBlip("RM",  "Rua da Moeda (Bares & Chico Science)",   -180f, -158f, new Color(0.95f, 0.28f, 0.24f)),
            new LandmarkBlip("SF",  "Shopping Paço Alfândega (Cais)",         -306f, -184f, new Color(0.96f, 0.72f, 0.26f)),
            new LandmarkBlip("PD",  "Porto Digital 222 (Bandepe)",            -305f,    3f, new Color(0.28f, 0.62f, 0.98f)),
            new LandmarkBlip("RG",  "Rua da Guia (Bares & Sobrados)",          -88f,  178f, new Color(0.32f, 0.86f, 0.54f)),
            new LandmarkBlip("MO",  "Av. Marquês de Olinda (Palacetes)",      -178f,  -34f, new Color(0.88f, 0.70f, 0.38f)),
            new LandmarkBlip("TR",  "TRF5 / Cais do Apolo Central",           -190f,  512f, new Color(0.32f, 0.72f, 0.96f)),
            new LandmarkBlip("PR",  "Prefeitura do Recife (Apolo 925)",       -145f,  965f, new Color(0.98f, 0.42f, 0.26f)),
            new LandmarkBlip("PT",  "Praça Tiradentes (EMPREL & CESAR)",      -104f,  487f, new Color(0.32f, 0.84f, 0.40f)),
            new LandmarkBlip("MR",  "Moinho Recife & Moendo na Laje",          112f,  468f, new Color(0.96f, 0.52f, 0.24f)),
            new LandmarkBlip("MP",  "Mirante do Paço & Armazém 14",           -200f, -275f, new Color(0.90f, 0.82f, 0.42f)),
            new LandmarkBlip("CC",  "Caixa Cultural Recife",                   -17f,   56f, new Color(0.96f, 0.88f, 0.42f)),
            new LandmarkBlip("TB",  "Torre de Cristal de Brennand",            216.5f, -91.3f, new Color(0.35f, 0.88f, 0.82f)),
            new LandmarkBlip("PB",  "Ponte Buarque de Macedo",                -308f,   87f, new Color(0.85f, 0.85f, 0.90f)),
            new LandmarkBlip("PN",  "Ponte Maurício de Nassau",               -180f, -120f, new Color(0.85f, 0.85f, 0.90f)),
            // Ícones Ciano das Câmeras de Trânsito CTTU / Serttel (visíveis quando ativadas no menu)
            new LandmarkBlip("CAM", "CAMFT009 Marco Zero",                       0.2f,  21.5f, new Color(0.00f, 0.92f, 1.00f)),
            new LandmarkBlip("CAM", "CAM-LB14 Av. Rio Branco",                -150.1f,  45.9f, new Color(0.00f, 0.92f, 1.00f)),
            new LandmarkBlip("CAM", "CTTU-AP01 Ponte Buarque x Apolo",        -296.0f,  88.5f, new Color(0.00f, 0.92f, 1.00f)),
            new LandmarkBlip("CAM", "CAMFT008 Prefeitura do Recife",           -92.0f, 979.9f, new Color(0.00f, 0.92f, 1.00f)),
            new LandmarkBlip("CAM", "CAM-LB13 Cais Santa Rita",               -457.5f,-711.7f, new Color(0.00f, 0.92f, 1.00f))
        };

        void OnEnable()
        {
            if (Instance == null) Instance = this;
            if (whiteTex == null || radarCircleTex == null) CreateTextures();
        }

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(this); return; }

            player = GetComponent<RecifeVRPlayerController>() ?? FindFirstObjectByType<RecifeVRPlayerController>();
            if (player != null)
            {
                lastMode = player.currentMode;
                lastSkin = player.currentSkin;
            }

            CreateTextures();
            CreateUiAudio();
            CreateVrGtaSaUI();
        }

        private void CreateVrGtaSaUI()
        {
            Shader unlitCol = RecifeShaderHelper.GetUnlitShader();
            Shader unlitTex = RecifeShaderHelper.GetTransparentShader();

            // 1. MENU DE PAUSA VR (Plano Preto Sólido GTA SA + Linha Azul-Acinzentada + 2 Colunas)
            vrPauseRoot = new GameObject("GTA_SA_VR_PauseMenu");
            vrPauseRoot.transform.SetParent(null);

            GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.name = "GTA_SA_BG";
            bg.transform.SetParent(vrPauseRoot.transform, false);
            bg.transform.localScale = new Vector3(2.40f, 1.42f, 1f);
            Destroy(bg.GetComponent<Collider>());
            bg.GetComponent<Renderer>().sharedMaterial = new Material(unlitTex) { color = new Color(0f, 0f, 0f, 0.92f) };

            GameObject line = GameObject.CreatePrimitive(PrimitiveType.Quad);
            line.name = "GTA_SA_HeaderLine";
            line.transform.SetParent(vrPauseRoot.transform, false);
            line.transform.localPosition = new Vector3(0f, 0.44f, -0.005f);
            line.transform.localScale = new Vector3(2.12f, 0.010f, 1f);
            Destroy(line.GetComponent<Collider>());
            line.GetComponent<Renderer>().sharedMaterial = new Material(unlitCol) { color = COL_BAR_ON };

            vrPauseTitle = CreateVrText(vrPauseRoot.transform, "GTA_Title", new Vector3(-1.05f, 0.56f, -0.01f), 0.028f, 34, TextAnchor.MiddleLeft, TextAlignment.Left, COL_TITLE);
            vrPauseLeftCol = CreateVrText(vrPauseRoot.transform, "GTA_LeftCol", new Vector3(-1.02f, 0.34f, -0.01f), 0.020f, 28, TextAnchor.UpperLeft, TextAlignment.Left, COL_HUD_WHITE);
            vrPauseRightCol = CreateVrText(vrPauseRoot.transform, "GTA_RightCol", new Vector3(1.04f, 0.34f, -0.01f), 0.020f, 28, TextAnchor.UpperRight, TextAlignment.Right, COL_TEXT_ACTIVE);
            vrPauseFooter = CreateVrText(vrPauseRoot.transform, "GTA_Footer", new Vector3(0f, -0.60f, -0.01f), 0.014f, 24, TextAnchor.MiddleCenter, TextAlignment.Center, COL_TEXT_IDLE);

            vrPauseRoot.SetActive(false);

            // 2. HUD IN-GAME VR (Relógio + Quadrado de Modo no Topo Direito, Radar Circular embaixo à Esquerda, Região embaixo à Direita)
            vrHudRoot = new GameObject("GTA_SA_VR_InGameHUD");
            vrHudRoot.transform.SetParent(null);

            // Topo Direito: Quadrado do Modo + Relógio HH:MM
            GameObject badgeBg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            badgeBg.transform.SetParent(vrHudRoot.transform, false);
            badgeBg.transform.localPosition = new Vector3(0.62f, 0.35f, 0f);
            badgeBg.transform.localScale = new Vector3(0.16f, 0.16f, 1f);
            Destroy(badgeBg.GetComponent<Collider>());
            badgeBg.GetComponent<Renderer>().sharedMaterial = new Material(unlitTex) { color = new Color(0.05f, 0.07f, 0.10f, 0.88f) };

            vrHudModeText = CreateVrText(vrHudRoot.transform, "VR_ModeBadge", new Vector3(0.62f, 0.35f, -0.006f), 0.014f, 24, TextAnchor.MiddleCenter, TextAlignment.Center, COL_TEXT_ACTIVE);
            vrHudClockText = CreateVrText(vrHudRoot.transform, "VR_Clock", new Vector3(0.51f, 0.35f, -0.006f), 0.017f, 28, TextAnchor.MiddleRight, TextAlignment.Right, COL_HUD_WHITE);

            // Topo Central VR: Cronômetro do Modo MISTÉRIO
            vrHudTimerText = CreateVrText(vrHudRoot.transform, "VR_MysteryTimer", new Vector3(0f, 0.37f, -0.006f), 0.020f, 30, TextAnchor.MiddleCenter, TextAlignment.Center, COL_HUD_WHITE);

            // Topo Esquerdo VR: Barras Duplas (Vida + Bom Cidadão)
            GameObject hpBg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            hpBg.transform.SetParent(vrHudRoot.transform, false);
            hpBg.transform.localPosition = new Vector3(-0.52f, 0.37f, 0f);
            hpBg.transform.localScale = new Vector3(0.32f, 0.028f, 1f);
            Destroy(hpBg.GetComponent<Collider>());
            hpBg.GetComponent<Renderer>().sharedMaterial = new Material(unlitTex) { color = new Color(0.05f, 0.07f, 0.10f, 0.88f) };

            GameObject hpFill = GameObject.CreatePrimitive(PrimitiveType.Quad);
            hpFill.transform.SetParent(vrHudRoot.transform, false);
            hpFill.transform.localPosition = new Vector3(-0.52f, 0.37f, -0.004f);
            hpFill.transform.localScale = new Vector3(0.31f, 0.020f, 1f);
            Destroy(hpFill.GetComponent<Collider>());
            hpFill.GetComponent<Renderer>().sharedMaterial = new Material(unlitCol) { color = new Color(0.24f, 0.82f, 0.38f, 1f) };
            vrHpBarFill = hpFill.transform;

            GameObject citBg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            citBg.transform.SetParent(vrHudRoot.transform, false);
            citBg.transform.localPosition = new Vector3(-0.52f, 0.325f, 0f);
            citBg.transform.localScale = new Vector3(0.32f, 0.028f, 1f);
            Destroy(citBg.GetComponent<Collider>());
            citBg.GetComponent<Renderer>().sharedMaterial = new Material(unlitTex) { color = new Color(0.05f, 0.07f, 0.10f, 0.88f) };

            GameObject citFill = GameObject.CreatePrimitive(PrimitiveType.Quad);
            citFill.transform.SetParent(vrHudRoot.transform, false);
            citFill.transform.localPosition = new Vector3(-0.52f, 0.325f, -0.004f);
            citFill.transform.localScale = new Vector3(0.31f, 0.020f, 1f);
            Destroy(citFill.GetComponent<Collider>());
            vrCitizenBarRenderer = citFill.GetComponent<Renderer>();
            vrCitizenBarRenderer.sharedMaterial = new Material(unlitCol) { color = new Color(0.22f, 0.72f, 0.96f, 1f) };
            vrCitizenBarFill = citFill.transform;

            vrHudBarsText = CreateVrText(vrHudRoot.transform, "VR_DualBarsLabel", new Vector3(-0.68f, 0.39f, -0.008f), 0.011f, 20, TextAnchor.UpperLeft, TextAlignment.Left, COL_HUD_WHITE);

            // Canto Inferior Direito: Nome da Região / Rua e Veículo
            vrHudZoneText = CreateVrText(vrHudRoot.transform, "VR_Zone", new Vector3(0.68f, -0.34f, -0.006f), 0.016f, 26, TextAnchor.LowerRight, TextAlignment.Right, COL_ZONE_GOLD);

            // Canto Inferior Esquerdo: Radar Circular 3D giratório!
            vrRadarRoot = new GameObject("VR_RadarCircular");
            vrRadarRoot.transform.SetParent(vrHudRoot.transform, false);
            vrRadarRoot.transform.localPosition = new Vector3(-0.56f, -0.30f, 0f);

            GameObject radarQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            radarQuad.transform.SetParent(vrRadarRoot.transform, false);
            radarQuad.transform.localScale = new Vector3(0.28f, 0.28f, 1f);
            Destroy(radarQuad.GetComponent<Collider>());
            vrRadarBgRenderer = radarQuad.GetComponent<Renderer>();
            Material radarMat = new Material(unlitTex);
            radarMat.mainTexture = radarCircleTex;
            vrRadarBgRenderer.sharedMaterial = radarMat;

            // Jogador no centro do radar VR
            GameObject pDot = GameObject.CreatePrimitive(PrimitiveType.Quad);
            pDot.transform.SetParent(vrRadarRoot.transform, false);
            pDot.transform.localPosition = new Vector3(0f, 0f, -0.008f);
            pDot.transform.localScale = new Vector3(0.018f, 0.018f, 1f);
            Destroy(pDot.GetComponent<Collider>());
            pDot.GetComponent<Renderer>().sharedMaterial = new Material(unlitCol) { color = Color.white };

            // Blips dos marcos históricos no radar VR
            vrRadarBlips = new Transform[LANDMARKS.Length];
            for (int i = 0; i < LANDMARKS.Length; i++)
            {
                GameObject bp = GameObject.CreatePrimitive(PrimitiveType.Quad);
                bp.transform.SetParent(vrRadarRoot.transform, false);
                bp.transform.localScale = new Vector3(0.020f, 0.020f, 1f);
                Destroy(bp.GetComponent<Collider>());
                bp.GetComponent<Renderer>().sharedMaterial = new Material(unlitCol) { color = LANDMARKS[i].color };
                vrRadarBlips[i] = bp.transform;
            }

            // Indicador N (Norte) no radar VR
            vrRadarNorthMarker = CreateVrText(vrRadarRoot.transform, "VR_RadarN", new Vector3(0f, 0.13f, -0.01f), 0.010f, 22, TextAnchor.MiddleCenter, TextAlignment.Center, Color.white).transform;
            vrRadarNorthMarker.GetComponent<TextMesh>().text = "N";

            vrHudRoot.SetActive(false);
        }

        private TextMesh CreateVrText(Transform parent, string name, Vector3 localPos, float scale, int fontSize, TextAnchor anchor, TextAlignment align, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = Vector3.one * scale;
            TextMesh tm = go.AddComponent<TextMesh>();
            tm.fontSize = fontSize;
            tm.fontStyle = FontStyle.Bold;
            tm.anchor = anchor;
            tm.alignment = align;
            tm.color = col;
            tm.richText = true;
            return tm;
        }

        private void CreateTextures()
        {
            whiteTex = Texture2D.whiteTexture;

            // Disco do radar circular (128x128) com fundo azul-estuário + borda preta espessa 4px
            int S = 128;
            radarCircleTex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            radarRingTex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            float half = S * 0.5f;
            float rOuter = half - 1f;
            float rInner = half - 5.5f;

            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = x - half + 0.5f;
                    float dy = y - half + 0.5f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);

                    Color bg = Color.clear;
                    Color ring = Color.clear;

                    if (d <= rOuter)
                    {
                        if (d >= rInner)
                        {
                            bg = new Color(0f, 0f, 0f, 0.96f);
                            ring = new Color(0f, 0f, 0f, 0.96f);
                        }
                        else
                        {
                            // Fundo azul-acinzentado clássico do mar/mapa do GTA SA
                            bg = new Color(0.18f, 0.30f, 0.42f, 0.82f);
                            ring = new Color(0.08f, 0.12f, 0.16f, 0.38f);
                        }
                    }
                    radarCircleTex.SetPixel(x, y, bg);
                    radarRingTex.SetPixel(x, y, ring);
                }
            }
            radarCircleTex.Apply();
            radarRingTex.Apply();

            // Blip quadrado com borda preta
            int B = 16;
            radarBlipTex = new Texture2D(B, B, TextureFormat.RGBA32, false);
            for (int y = 0; y < B; y++)
            {
                for (int x = 0; x < B; x++)
                {
                    bool border = (x < 2 || y < 2 || x >= B - 2 || y >= B - 2);
                    radarBlipTex.SetPixel(x, y, border ? Color.black : Color.white);
                }
            }
            radarBlipTex.Apply();

            // Seta direcional branca do jogador estilo GTA V (16x16)
            radarArrowTex = new Texture2D(B, B, TextureFormat.RGBA32, false);
            for (int y = 0; y < B; y++)
            {
                for (int x = 0; x < B; x++)
                {
                    float nx = (x - 7.5f) / 7.5f;
                    float ny = (y - 7.5f) / 7.5f; // +1 = topo (frente)
                    bool inside = (ny >= -0.45f) && (Mathf.Abs(nx) <= (1f - (ny + 0.45f) / 1.40f)) && (ny >= -0.35f + Mathf.Abs(nx) * 0.45f - 0.15f);
                    bool edge = (ny >= -0.58f) && (Mathf.Abs(nx) <= (1f - (ny + 0.58f) / 1.65f) + 0.14f) && (ny >= -0.48f + Mathf.Abs(nx) * 0.45f - 0.22f);
                    radarArrowTex.SetPixel(x, y, inside ? Color.white : (edge ? Color.black : Color.clear));
                }
            }
            radarArrowTex.filterMode = FilterMode.Bilinear;
            radarArrowTex.Apply();

            gtaLegendBgTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            for (int i = 0; i < 4; i++) gtaLegendBgTex.SetPixel(i % 2, i / 2, new Color(0.04f, 0.06f, 0.08f, 0.90f));
            gtaLegendBgTex.Apply();

            LoadGtaVMapAndGraph();
        }

        public void RequestOpenMapPage()
        {
            openMapOnNextPause = true;
        }

        public void ShowHudToast(string msg, float durationSec = 3.6f)
        {
            displayedVehicleName = msg;
            vehicleFadeTimer = durationSec;
        }

        public void SetGpsTarget(Vector2 targetXZ, string label)
        {
            if (gtaMapTex == null || roadNodes == null) LoadGtaVMapAndGraph();
            SetWaypointAndComputeRoute(targetXZ, label);
        }

        public void ClearWaypointPublic()
        {
            ClearWaypoint();
        }

        public void OpenRevitalizeChoiceMenu()
        {
            pendingForcedPage = MenuPage.RevitalizeChoice;
            forceSpecialPageOnPause = true;
            selectedIndex = 0;
            if (player != null) player.ShowStartMenu();
        }

        public void OpenResultsScreen()
        {
            pendingForcedPage = MenuPage.Results;
            forceSpecialPageOnPause = true;
            selectedIndex = 0;
            if (player != null) player.ShowStartMenu();
        }

        private bool graphCrosswalksBuilt = false;

        private void LoadGtaVMapAndGraph()
        {
            if (gtaMapTex == null) gtaMapTex = Resources.Load<Texture2D>("RecifeGTAV_Map");
            if (roadNodes == null)
            {
                TextAsset ta = Resources.Load<TextAsset>("RecifeRoadGraph");
                if (ta != null && !string.IsNullOrEmpty(ta.text))
                {
                    RoadGraphPayload pg = JsonUtility.FromJson<RoadGraphPayload>(ta.text);
                    if (pg != null && pg.nx != null && pg.nz != null && pg.nx.Length == pg.nz.Length)
                    {
                        int baseN = pg.nx.Length;
                        List<Vector2> nodesList = new List<Vector2>(baseN * 2);
                        for (int i = 0; i < baseN; i++)
                            nodesList.Add(new Vector2(pg.nx[i], pg.nz[i]));

                        List<Vector2Int> rawEdges = new List<Vector2Int>();
                        if (pg.ea != null && pg.eb != null)
                        {
                            int eCount = Mathf.Min(pg.ea.Length, pg.eb.Length);
                            for (int i = 0; i < eCount; i++)
                            {
                                int a = pg.ea[i], b = pg.eb[i];
                                if (a < 0 || a >= baseN || b < 0 || b >= baseN || a == b) continue;
                                Vector2 pa = nodesList[a];
                                Vector2 pb = nodesList[b];
                                float dist = Vector2.Distance(pa, pb);
                                // Subdivide trechos longos a cada ~11m para conectar esquinas em T e portas de casarões sem dar voltas!
                                if (dist > 14f)
                                {
                                    int steps = Mathf.Clamp(Mathf.CeilToInt(dist / 11f), 2, 16);
                                    int prevNode = a;
                                    for (int s = 1; s < steps; s++)
                                    {
                                        Vector2 mid = Vector2.Lerp(pa, pb, s / (float)steps);
                                        int midIdx = nodesList.Count;
                                        nodesList.Add(mid);
                                        rawEdges.Add(new Vector2Int(prevNode, midIdx));
                                        prevNode = midIdx;
                                    }
                                    rawEdges.Add(new Vector2Int(prevNode, b));
                                }
                                else
                                {
                                    rawEdges.Add(new Vector2Int(a, b));
                                }
                            }
                        }

                        int totalN = nodesList.Count;
                        roadNodes = nodesList.ToArray();
                        roadAdj = new List<RoadEdge>[totalN];
                        for (int i = 0; i < totalN; i++) roadAdj[i] = new List<RoadEdge>(6);

                        for (int i = 0; i < rawEdges.Count; i++)
                        {
                            int a = rawEdges[i].x, b = rawEdges[i].y;
                            float c = Vector2.Distance(roadNodes[a], roadNodes[b]);
                            roadAdj[a].Add(new RoadEdge { to = b, cost = c });
                            roadAdj[b].Add(new RoadEdge { to = a, cost = c });
                        }
                    }
                }
            }

            if (roadNodes != null && !graphCrosswalksBuilt && Time.frameCount > 0)
            {
                BuildPedestrianCrosswalksAndPlazaLinks();
            }
        }

        private static bool IsClearWalkLine(Vector2 a, Vector2 b)
        {
            Vector3 p1 = new Vector3(a.x, 2.4f, a.y);
            Vector3 p2 = new Vector3(b.x, 2.4f, b.y);
            return !Physics.Linecast(p1, p2, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        private void BuildPedestrianCrosswalksAndPlazaLinks()
        {
            graphCrosswalksBuilt = true;
            if (roadNodes == null || roadAdj == null) return;
            int n = roadNodes.Length;

            // Conecta travessias de pedestres, esquinas próximas (<= 17m) e praças abertas (Marco Zero / Arsenal <= 34m)
            // verificando colisão real a Y=2.4m para NUNCA atravessar paredes de prédios!
            const float CELL = 20f;
            var grid = new Dictionary<long, List<int>>(n);
            for (int i = 0; i < n; i++)
            {
                int cx = Mathf.FloorToInt(roadNodes[i].x / CELL);
                int cz = Mathf.FloorToInt(roadNodes[i].y / CELL);
                long key = ((long)cx << 32) ^ (uint)cz;
                if (!grid.TryGetValue(key, out var bucket))
                {
                    bucket = new List<int>(8);
                    grid[key] = bucket;
                }
                bucket.Add(i);
            }

            for (int i = 0; i < n; i++)
            {
                Vector2 pi = roadNodes[i];
                bool inOpenPlaza = (pi.x >= -55f && pi.x <= 48f && pi.y >= -48f && pi.y <= 72f) ||
                                   (pi.x >= -55f && pi.x <= 32f && pi.y >= 172f && pi.y <= 282f);
                float maxLink = inOpenPlaza ? 34f : 17f;
                float maxSq = maxLink * maxLink;

                int cx = Mathf.FloorToInt(pi.x / CELL);
                int cz = Mathf.FloorToInt(pi.y / CELL);
                for (int dx = -2; dx <= 2; dx++)
                {
                    for (int dz = -2; dz <= 2; dz++)
                    {
                        long key = ((long)(cx + dx) << 32) ^ (uint)(cz + dz);
                        if (!grid.TryGetValue(key, out var bucket)) continue;
                        for (int bi = 0; bi < bucket.Count; bi++)
                        {
                            int j = bucket[bi];
                            if (j <= i) continue;
                            float dSq = (roadNodes[j] - pi).sqrMagnitude;
                            if (dSq > maxSq || dSq < 0.05f) continue;

                            bool alreadyLinked = false;
                            var adjI = roadAdj[i];
                            for (int k = 0; k < adjI.Count; k++)
                            {
                                if (adjI[k].to == j) { alreadyLinked = true; break; }
                            }
                            if (alreadyLinked) continue;

                            if (IsClearWalkLine(pi, roadNodes[j]))
                            {
                                float d = Mathf.Sqrt(dSq);
                                roadAdj[i].Add(new RoadEdge { to = j, cost = d * 1.04f });
                                roadAdj[j].Add(new RoadEdge { to = i, cost = d * 1.04f });
                            }
                        }
                    }
                }
            }
        }

        private void CreateUiAudio()
        {
            uiAudio = gameObject.AddComponent<AudioSource>();
            uiAudio.playOnAwake = false;
            uiAudio.spatialBlend = 0f;
            uiAudio.ignoreListenerPause = true;

            sfxMove = MakeClickClip(0.032f, 620f, 440f, 0.35f);
            sfxSelect = MakeClickClip(0.055f, 880f, 1180f, 0.45f);
            sfxBack = MakeClickClip(0.050f, 420f, 240f, 0.42f);
        }

        private AudioClip MakeClickClip(float duration, float fStart, float fEnd, float amp)
        {
            int sr = 22050;
            int samples = Mathf.Max(64, Mathf.FloorToInt(sr * duration));
            float[] data = new float[samples];
            float phase = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)samples;
                float freq = Mathf.Lerp(fStart, fEnd, t);
                phase += (2f * Mathf.PI * freq) / sr;
                float env = Mathf.Pow(1f - t, 2.2f);
                data[i] = Mathf.Sin(phase) * env * amp;
            }
            AudioClip clip = AudioClip.Create("GTA_SA_UI_Click", samples, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void PlaySfx(AudioClip clip)
        {
            if (uiAudio != null && clip != null && sfxVolume > 0.01f)
                uiAudio.PlayOneShot(clip, sfxVolume);
        }

        void Update()
        {
            if (player == null) player = FindFirstObjectByType<RecifeVRPlayerController>();
            if (player == null) return;

            bool isVR = UnityEngine.XR.XRSettings.isDeviceActive;

            // Atualiza zona/rua, rota GPS e nome de veículo em jogo (PC e VR!)
            if (player.isGameActive)
            {
                UpdateZoneAndVehiclePopups();
                // No modo MISTÉRIO, só limpa o waypoint se não restar prédio pendente ou ao revitalizar
                if (hasWaypoint)
                {
                    Vector2 pXZ = new Vector2(player.transform.position.x, player.transform.position.z);
                    bool keepForRevitalize = waypointLabel != null &&
                        (waypointLabel.StartsWith("[REVITALIZAR]") || waypointLabel.StartsWith("[RUINA]"));
                    if (!keepForRevitalize && Vector2.Distance(pXZ, waypointXZ) < 10f)
                    {
                        hasWaypoint = false;
                        gpsRoutePoints.Clear();
                        displayedVehicleName = "Destino Alcancado!";
                        vehicleFadeTimer = 3.0f;
                    }
                    else
                    {
                        routeRefreshTimer += Time.deltaTime;
                        if (gpsRoutePoints.Count > 0) gpsRoutePoints[0] = pXZ;
                        if (routeRefreshTimer >= 0.75f)
                        {
                            routeRefreshTimer = 0f;
                            RecomputeGpsRoute();
                        }
                    }
                }
                if (pageStack.Count > 0 || currentPage != MenuPage.MainMenu)
                {
                    pageStack.Clear();
                    currentPage = MenuPage.MainMenu;
                    selectedIndex = 0;
                }
                vrWasPaused = false;
            }
            else
            {
                var gm = RecifeGameModeManager.Instance;
                if (forceSpecialPageOnPause)
                {
                    forceSpecialPageOnPause = false;
                    pageStack.Clear();
                    currentPage = pendingForcedPage;
                    selectedIndex = 0;
                }
                else if (gm != null && !gm.HasSelectedMode && currentPage != MenuPage.GameModeSelect && pageStack.Count == 0)
                {
                    currentPage = MenuPage.GameModeSelect;
                    selectedIndex = 0;
                }
                else if (openMapOnNextPause)
                {
                    openMapOnNextPause = false;
                    pageStack.Clear();
                    pageStack.Push(MenuPage.MainMenu);
                    currentPage = MenuPage.Map;
                    mapCamWorldXZ = new Vector2(player.transform.position.x, player.transform.position.z);
                }
                if (isVR) HandleVrAndGamepadMenuInputs();
                else
                {
                    if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
                    if (!Cursor.visible) Cursor.visible = true;
                    HandleMenuKeyboardAndMouseBack();
                    HandleVrAndGamepadMenuInputs(); // Permite navegar o menu GTA SA também com Joystick Xbox no PC/Mac!
                }
            }

            if (isVR)
            {
                UpdateVrGtaSaDisplay();
            }
            else
            {
                if (vrPauseRoot != null && vrPauseRoot.activeSelf) vrPauseRoot.SetActive(false);
                if (vrHudRoot != null && vrHudRoot.activeSelf) vrHudRoot.SetActive(false);
            }
        }

        private void HandleVrAndGamepadMenuInputs()
        {
            Vector2 nav = Vector2.zero;
            bool pressA = false, pressB = false;

            InputDevice leftHand = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

            if (leftHand.isValid && leftHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 lStick) && lStick.sqrMagnitude > 0.04f)
                nav = lStick;
            else if (rightHand.isValid && rightHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 rStick) && rStick.sqrMagnitude > 0.04f)
                nav = rStick;

            if (rightHand.isValid)
            {
                if (rightHand.TryGetFeatureValue(CommonUsages.primaryButton, out bool a) && a) pressA = true;
                if (rightHand.TryGetFeatureValue(CommonUsages.secondaryButton, out bool b) && b) pressB = true;
                if (rightHand.TryGetFeatureValue(CommonUsages.triggerButton, out bool trig) && trig) pressA = true;
            }

#if ENABLE_INPUT_SYSTEM
            var gp = Gamepad.current;
            if (gp != null)
            {
                Vector2 dpad = gp.dpad.ReadValue();
                Vector2 ls = gp.leftStick.ReadValue();
                if (dpad.sqrMagnitude > 0.04f) nav = dpad;
                else if (ls.sqrMagnitude > 0.04f) nav = ls;
                if (gp.aButton.isPressed) pressA = true;
                if (gp.bButton.isPressed) pressB = true;
            }
#endif

            int count = GetCurrentPageItemCount();
            if (count > 0)
            {
                if (nav.y < -0.55f && !navDownLatched) { navDownLatched = true; selectedIndex = (selectedIndex + 1) % count; PlaySfx(sfxMove); }
                else if (nav.y > 0.55f && !navUpLatched) { navUpLatched = true; selectedIndex = (selectedIndex - 1 + count) % count; PlaySfx(sfxMove); }
                else if (Mathf.Abs(nav.y) < 0.25f) { navDownLatched = false; navUpLatched = false; }

                if (nav.x > 0.55f && !navRightLatched) { navRightLatched = true; AdjustCurrentOption(1); }
                else if (nav.x < -0.55f && !navLeftLatched) { navLeftLatched = true; AdjustCurrentOption(-1); }
                else if (Mathf.Abs(nav.x) < 0.25f) { navRightLatched = false; navLeftLatched = false; }
            }

            if (pressA && !btnALatched) { btnALatched = true; ActivateCurrentOption(); }
            else if (!pressA) btnALatched = false;

            if (pressB && !btnBLatched) { btnBLatched = true; PopPageOrResume(); }
            else if (!pressB) btnBLatched = false;
        }

        private void UpdateVrGtaSaDisplay()
        {
            Transform cam = (player.cameraTransform != null) ? player.cameraTransform : Camera.main?.transform;
            if (cam == null) return;

            bool transitioning = (RecifeGTACameraTransition.Instance != null && RecifeGTACameraTransition.Instance.isTransitioning);
            bool showPause = !player.isGameActive && !transitioning;
            bool showHud = player.isGameActive && hudEnabled && !transitioning;

            if (vrPauseRoot != null)
            {
                vrPauseRoot.SetActive(showPause);
                if (showPause)
                {
                    Vector3 flatFwd = cam.forward; flatFwd.y = 0f;
                    if (flatFwd.sqrMagnitude < 0.02f) flatFwd = player.transform.forward;
                    flatFwd.Normalize();

                    Vector3 targetPos = cam.position + flatFwd * 1.90f;
                    Quaternion targetRot = Quaternion.LookRotation(flatFwd, Vector3.up);
                    if (!vrWasPaused)
                    {
                        vrPauseRoot.transform.position = targetPos;
                        vrPauseRoot.transform.rotation = targetRot;
                        vrWasPaused = true;
                    }
                    else
                    {
                        vrPauseRoot.transform.position = Vector3.Lerp(vrPauseRoot.transform.position, targetPos, Time.deltaTime * 4.5f);
                        vrPauseRoot.transform.rotation = Quaternion.Slerp(vrPauseRoot.transform.rotation, targetRot, Time.deltaTime * 4.5f);
                    }

                    // Renderiza as mesmas colunas e barras segmentadas de 16 blocos do GTA SA no VR!
                    vrPauseTitle.text = GetPageTitle(currentPage);
                    int count = GetCurrentPageItemCount();
                    if (selectedIndex >= count) selectedIndex = Mathf.Max(0, count - 1);

                    StringBuilder sbLeft = new StringBuilder();
                    StringBuilder sbRight = new StringBuilder();
                    for (int i = 0; i < count; i++)
                    {
                        GetRowInfo(i, out string lbl, out string val, out bool isBar, out float barNorm);
                        bool act = (i == selectedIndex);
                        string hex = act ? "#8CB5C9" : "#B4B4B4";
                        string arrow = act ? "► " : "   ";
                        sbLeft.AppendLine($"<color={hex}>{arrow}{lbl}</color>");

                        if (isBar)
                        {
                            int lit = Mathf.RoundToInt(Mathf.Clamp01(barNorm) * 16f);
                            string barStr = new string('▮', lit) + "<color=#444B50>" + new string('▮', 16 - lit) + "</color>";
                            sbRight.AppendLine($"<color={hex}>{val}  {barStr}</color>");
                        }
                        else
                        {
                            sbRight.AppendLine($"<color={hex}>{val}</color>");
                        }
                    }
                    vrPauseLeftCol.text = sbLeft.ToString();
                    vrPauseRightCol.text = sbRight.ToString();
                    vrPauseFooter.text = "ANALOGICO: NAVEGAR / AJUSTAR   |   [A / GATILHO]: CONFIRMAR   |   [B]: VOLTAR";
                }
            }

            if (vrHudRoot != null)
            {
                vrHudRoot.SetActive(showHud);
                if (showHud)
                {
                    Vector3 targetPos = cam.position + cam.forward * 1.55f;
                    vrHudRoot.transform.position = Vector3.Lerp(vrHudRoot.transform.position, targetPos, Time.deltaTime * 9f);
                    vrHudRoot.transform.rotation = Quaternion.Slerp(vrHudRoot.transform.rotation, cam.rotation, Time.deltaTime * 9f);

                    // Relógio + Modo
                    var sun = RecifeSunSkyController.Instance;
                    string clockStr = "17:45";
                    string dayStr = "SEG · DIA 1";
                    if (sun != null)
                    {
                        int hh = Mathf.FloorToInt(sun.timeOfDay) % 24;
                        int mm = Mathf.FloorToInt((sun.timeOfDay - Mathf.FloorToInt(sun.timeOfDay)) * 60f);
                        string[] days = { "DOM", "SEG", "TER", "QUA", "QUI", "SEX", "SAB" };
                        clockStr = $"{hh:D2}:{mm:D2}";
                        dayStr = $"{days[sun.dayOfWeekIndex % 7]} · DIA {sun.currentDayNumber}";
                    }
                    vrHudClockText.text = $"{clockStr}\n<size=16><color=#B4B4B4>{dayStr}</color></size>";

                    int mIdx = player.GetExplorationModeIndex();
                    bool isCapy = player.IsCapybaraSkinActive();
                    bool isTrala = player.IsTralaleroSkinActive();
                    string pedTag = player.isSwimming ? "NADO" : (isTrala ? "TRAL" : (isCapy ? (player.isQuadrupedMode ? "CAP4" : "CAP") : "PED"));
                    string mTag = mIdx switch
                    {
                        0 => $"{pedTag}\n1A",
                        1 => $"{pedTag}\n3A",
                        2 => "CAR\n1A",
                        3 => "CAR\n3A",
                        4 => "MOTO\n3A",
                        5 => "BIKE\n3A",
                        6 => "PAT\n3A",
                        _ => "DEUS\nVOO"
                    };
                    vrHudModeText.text = mTag;

                    // Nome do Bairro / Veículo com fade
                    string zOut = "";
                    if (vehicleFadeTimer > 0f && !string.IsNullOrEmpty(displayedVehicleName))
                        zOut += $"<color=#73C773>{displayedVehicleName}</color>\n";
                    if (zoneFadeTimer > 0f && !string.IsNullOrEmpty(displayedZoneName))
                        zOut += displayedZoneName;
                    vrHudZoneText.text = zOut;

                    // Barras Duplas (Vida + Bom Cidadão) e Cronômetro do Modo MISTÉRIO no Meta Quest 3S
                    var cit = RecifeCitizenSystem.Instance;
                    var gm = RecifeGameModeManager.Instance;
                    if (cit != null && vrHpBarFill != null && vrCitizenBarFill != null)
                    {
                        float hpN = Mathf.Clamp01(cit.health / 100f);
                        float ctN = Mathf.Clamp01(cit.citizenIndex / 100f);
                        vrHpBarFill.localScale = new Vector3(0.31f * Mathf.Max(0.01f, hpN), 0.020f, 1f);
                        vrHpBarFill.localPosition = new Vector3(-0.52f - 0.155f * (1f - hpN), 0.37f, -0.004f);

                        vrCitizenBarFill.localScale = new Vector3(0.31f * Mathf.Max(0.01f, ctN), 0.020f, 1f);
                        vrCitizenBarFill.localPosition = new Vector3(-0.52f - 0.155f * (1f - ctN), 0.325f, -0.004f);
                        if (vrCitizenBarRenderer != null)
                        {
                            vrCitizenBarRenderer.sharedMaterial.color = cit.isCitizenCriticalActive
                                ? new Color(0.95f, 0.22f, 0.20f, 1f)
                                : new Color(0.22f, 0.72f, 0.96f, 1f);
                        }
                        if (vrHudBarsText != null)
                        {
                            string warn = !string.IsNullOrEmpty(cit.lastStatusWarning) ? $"\n<color=#FF6655>{cit.lastStatusWarning}</color>" : "";
                            vrHudBarsText.text = $"VIDA {Mathf.RoundToInt(cit.health)}%\n\nCIDADAO {Mathf.RoundToInt(cit.citizenIndex)}%{warn}";
                        }
                    }

                    if (vrHudTimerText != null)
                    {
                        if (gm != null && gm.IsTimedMysteryMode)
                        {
                            string col = gm.remainingTimeSec <= 60f ? "#FF4444" : "#FFE66D";
                            string bonus = gm.bonusFlashTimer > 0f ? $"  <color=#55FF88>{gm.bonusFlashText}</color>" : "";
                            string mystVr = RecifeMysteryInvestigation.Instance != null
                                ? $"\n<size=14><color=#FFD966>{RecifeMysteryInvestigation.Instance.GetHudObjectiveLine(player.transform.position)}</color></size>"
                                : "";
                            vrHudTimerText.text = $"<color={col}>MISTERIO  {gm.GetFormattedTimer()}</color>{bonus}\n<size=17>CASOS: {gm.buildingsRevitalizedCount}/{gm.totalTargetBuildings}</size>{mystVr}";
                        }
                        else if (gm != null && gm.currentMode == RecifeGameModeManager.GameMode.Caos)
                        {
                            vrHudTimerText.text = $"<size=18><color=#8CB5C9>MODO CAOS  •  PREDIOS: {gm.buildingsRevitalizedCount}/{gm.totalTargetBuildings}</color></size>";
                        }
                        else
                        {
                            vrHudTimerText.text = "";
                        }
                    }

                    // Radar Circular VR giratório
                    if (vrRadarRoot != null)
                    {
                        bool showRadar = (radarMode != RadarMode.Desligado);
                        vrRadarRoot.SetActive(showRadar);
                        if (showRadar)
                        {
                            if (vrRadarBgRenderer != null)
                                vrRadarBgRenderer.sharedMaterial.mainTexture = (radarMode == RadarMode.MapaEIcones) ? radarCircleTex : radarRingTex;

                            float yawRad = cam.eulerAngles.y * Mathf.Deg2Rad;
                            float cosY = Mathf.Cos(yawRad);
                            float sinY = Mathf.Sin(yawRad);
                            float radMeters = 0.125f;
                            float worldRange = 360f;
                            Vector2 pPos = new Vector2(player.transform.position.x, player.transform.position.z);

                            for (int i = 0; i < LANDMARKS.Length && i < vrRadarBlips.Length; i++)
                            {
                                Vector2 d = LANDMARKS[i].posXZ - pPos;
                                float rx = d.x * cosY - d.y * sinY;
                                float rz = d.x * sinY + d.y * cosY;
                                Vector2 off = new Vector2(rx, rz) / worldRange * radMeters;
                                if (off.magnitude > radMeters - 0.01f) off = off.normalized * (radMeters - 0.01f);
                                vrRadarBlips[i].localPosition = new Vector3(off.x, off.y, -0.008f);
                            }

                            if (vrRadarNorthMarker != null)
                                vrRadarNorthMarker.localPosition = new Vector3(-sinY * (radMeters + 0.005f), cosY * (radMeters + 0.005f), -0.012f);
                        }
                    }
                }
            }
        }

        private void UpdateZoneAndVehiclePopups()
        {
            if (zoneFadeTimer > 0f) zoneFadeTimer -= Time.deltaTime;
            if (vehicleFadeTimer > 0f) vehicleFadeTimer -= Time.deltaTime;

            string zone = ResolveRecifeZoneName(player.transform.position);
            if (zone != currentZoneName)
            {
                currentZoneName = zone;
                displayedZoneName = zone;
                zoneFadeTimer = 4.2f;
            }

            if (player.currentSkin != lastSkin)
            {
                lastSkin = player.currentSkin;
                displayedVehicleName = lastSkin switch
                {
                    RecifeVRPlayerController.PlayerSkin.Capivara_Carpincho_LowPoly => "Skin: Capivara Low-Poly (Pistola + Triangulo)",
                    RecifeVRPlayerController.PlayerSkin.Capivara_Em_Pe_0_82m => "Skin: Capivara 2 (Pistola + Triangulo)",
                    RecifeVRPlayerController.PlayerSkin.Tralalero_Tralala => "Skin: Tralalero Tralala (Tenis Azul + Moto + Pistola)",
                    _ => "Skin: Humano (1.75m)"
                };
                vehicleFadeTimer = 3.8f;
            }

            if (player.isQuadrupedMode != lastQuadruped)
            {
                lastQuadruped = player.isQuadrupedMode;
                if (player.IsCapybaraSkinActive())
                {
                    displayedVehicleName = lastQuadruped ? "Capivara: Quadrupede (4 Patas)" : "Capivara: Em Pe + Pistolinha";
                    vehicleFadeTimer = 3.2f;
                }
            }

            if (player.isSwimming != lastSwimming)
            {
                lastSwimming = player.isSwimming;
                if (lastSwimming)
                {
                    displayedVehicleName = "Nadando no Rio Capibaribe";
                    vehicleFadeTimer = 3.5f;
                }
            }

            if (player.currentMode != lastMode)
            {
                lastMode = player.currentMode;
                if (player.currentMode == RecifeVRPlayerController.LocomotionMode.Veiculo_Urbano_Recife)
                {
                    displayedVehicleName = "Sedan Urbano Recife";
                    vehicleFadeTimer = 3.8f;
                }
                else if (player.currentMode == RecifeVRPlayerController.LocomotionMode.Modo_Voo_Drone_360)
                {
                    displayedVehicleName = "Drone 360° Recife";
                    vehicleFadeTimer = 3.2f;
                }
            }
        }

        private string ResolveRecifeZoneName(Vector3 pos)
        {
            if (pos.x > 160f) return "Parque das Esculturas";
            if (Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(2f, 0f)) < 48f) return "Marco Zero";
            if (pos.x < -315f && pos.z > 65f && pos.z < 185f) return "Ponte Buarque de Macedo";
            if (pos.x >= -265f && pos.x <= -95f && pos.z >= -176f && pos.z <= -140f) return "Rua da Moeda";
            if (pos.x >= -75f && pos.x <= 55f && pos.z >= 175f && pos.z <= 282f) return "Praça do Arsenal · Malakoff & Frevo";
            if (Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(-17f, 52f)) < 26f) return "Caixa Cultural · Marco Zero";
            if (Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(118f, 308f)) < 75f) return "Museu Cais do Sertão · Varanda Urbana";
            if (Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(78f, 196f)) < 48f) return "Gramado Cais do Sertão · Artesanato";
            if (Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(-210f, -278f)) < 68f) return "Mirante do Paço & Armazém 14";
            if (pos.x >= -170f && pos.x <= 240f && pos.z >= -320f && pos.z <= 710f && Mathf.Abs(pos.x - pos.z * 0.42f) < 60f) return "Av. Alfredo Lisboa · Armazéns do Porto";
            if (pos.x >= -360f && pos.x <= -260f && pos.z >= -230f && pos.z <= -105f) return "Shopping Paço Alfândega · Cais";
            if (pos.x >= -145f && pos.x <= -32f && pos.z >= 75f && pos.z <= 275f) return "Rua da Guia · Bares & Sobrados";
            if (pos.x >= -365f && pos.x <= -42f && pos.z >= -75f && pos.z <= -5f) return "Av. Marquês de Olinda · Palacetes";
            if (pos.x >= -295f && pos.x <= -32f && pos.z >= 5f && pos.z <= 92f) return "Avenida Rio Branco";
            if (Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(-145f, 965f)) < 85f) return "Prefeitura do Recife · Palácio Capibaribe";
            if (Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(-104f, 470f)) < 58f) return "Praça Tiradentes · EMPREL & CESAR";
            if (Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(-28f, 355f)) < 42f) return "Gramado & Quadra Poliesportiva";
            if (Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(105f, 465f)) < 68f) return "Moinho Recife & Moendo na Laje";
            if (Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(-180f, 512f)) < 68f) return "TRF5 / CESAR · Av. Cais do Apolo";
            if (pos.x >= -265f && pos.x <= -30f && pos.z > 200f && pos.z < 1090f) return "Avenida Cais do Apolo";
            if (pos.x < -210f && pos.z > -60f && pos.z < 340f) return "Cais do Apolo / Porto Digital";
            if (pos.x >= -65f && pos.x <= 24f && pos.z >= 55f && pos.z <= 185f) return "Rua do Bom Jesus · Sinagoga & Casario";
            return "Bairro do Recife Antigo";
        }

        private void HandleMenuKeyboardAndMouseBack()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            var mouse = Mouse.current;

            if (currentPage == MenuPage.Map)
            {
                if (kb != null)
                {
                    float panSpd = (360f / Mathf.Max(0.3f, mapZoomPxPerM)) * Time.unscaledDeltaTime;
                    if (kb.wKey.isPressed || kb.upArrowKey.isPressed) mapCamWorldXZ.y += panSpd;
                    if (kb.sKey.isPressed || kb.downArrowKey.isPressed) mapCamWorldXZ.y -= panSpd;
                    if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) mapCamWorldXZ.x -= panSpd;
                    if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) mapCamWorldXZ.x += panSpd;
                    if (kb.equalsKey.wasPressedThisFrame || kb.numpadPlusKey.wasPressedThisFrame) mapZoomPxPerM = Mathf.Clamp(mapZoomPxPerM * 1.28f, 0.45f, 5.5f);
                    if (kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame) mapZoomPxPerM = Mathf.Clamp(mapZoomPxPerM / 1.28f, 0.45f, 5.5f);
                    if (kb.deleteKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame || kb.cKey.wasPressedThisFrame) ClearWaypoint();
                    if (kb.tKey.wasPressedThisFrame && hasWaypoint) TeleportToWaypointAndResume();
                }
                return;
            }

            int count = GetCurrentPageItemCount();
            if (kb != null && count > 0)
            {
                if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame)
                {
                    selectedIndex = (selectedIndex + 1) % count;
                    PlaySfx(sfxMove);
                }
                else if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame)
                {
                    selectedIndex = (selectedIndex - 1 + count) % count;
                    PlaySfx(sfxMove);
                }
                else if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame)
                {
                    AdjustCurrentOption(1);
                }
                else if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame)
                {
                    AdjustCurrentOption(-1);
                }
                else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                {
                    ActivateCurrentOption();
                }
                else if (currentPage == MenuPage.GameModeSelect || currentPage == MenuPage.RevitalizeChoice)
                {
                    int quickIdx = -1;
                    if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) quickIdx = 0;
                    else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) quickIdx = 1;
                    else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) quickIdx = 2;
                    else if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame) quickIdx = 3;
                    else if (kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame) quickIdx = 4;

                    if (quickIdx >= 0 && quickIdx < count)
                    {
                        selectedIndex = quickIdx;
                        ActivateCurrentOption();
                    }
                }
            }

            // Botão Direito do Mouse volta 1 nível exato na pilha (padrão GTA SA PC!)
            if (mouse != null && mouse.rightButton.wasPressedThisFrame)
            {
                PopPageOrResume();
            }
#endif
        }

        private void PushPage(MenuPage next)
        {
            pageStack.Push(currentPage);
            currentPage = next;
            selectedIndex = 0;
            lastHoveredIndex = -1;
            PlaySfx(sfxSelect);
        }

        private void PopPageOrResume()
        {
            var gm = RecifeGameModeManager.Instance;
            if (currentPage == MenuPage.GameModeSelect && gm != null && !gm.HasSelectedMode)
            {
                // Antes de escolher o modo inicial (MISTÉRIO ou CAOS), não fecha o menu sem seleção
                return;
            }
            if (currentPage == MenuPage.Results)
            {
                PlaySfx(sfxBack);
                pageStack.Clear();
                currentPage = MenuPage.GameModeSelect;
                selectedIndex = 0;
                return;
            }
            if (currentPage == MenuPage.RevitalizeChoice)
            {
                PlaySfx(sfxBack);
                pageStack.Clear();
                currentPage = MenuPage.MainMenu;
                if (player != null) player.ResumeGame();
                return;
            }

            PlaySfx(sfxBack);
            if (pageStack.Count > 0)
            {
                currentPage = pageStack.Pop();
                selectedIndex = 0;
                lastHoveredIndex = -1;
            }
            else if (player != null)
            {
                player.ResumeGame();
            }
        }

        // =========================================================================
        // RENDERIZAÇÃO ONGUI (HUD IN-GAME + MENU DE PAUSA GTA SAN ANDREAS)
        // =========================================================================

        void OnGUI()
        {
            if (UnityEngine.XR.XRSettings.isDeviceActive || player == null) return;

            // Durante transição Sky-Cam GTA V, oculta HUD/Menu para cinema puro
            if (RecifeGTACameraTransition.Instance != null && RecifeGTACameraTransition.Instance.isTransitioning)
                return;

            if (player.isGameActive)
            {
                if (hudEnabled) DrawInGameHud();
            }
            else
            {
                DrawPauseMenu();
            }
        }

        // -------------------------------------------------------------------------
        // 1. HUD IN-GAME (RELÓGIO + QUADRADO DE MODO + RADAR CIRCULAR + REGIÃO)
        // -------------------------------------------------------------------------
        private void DrawInGameHud()
        {
            float sw = Screen.width;
            float sh = Screen.height;
            float hs = Mathf.Clamp(Mathf.Min(sw / 1280f, sh / 720f), 0.46f, 1.15f);
            int S(int px) => Mathf.Max(8, Mathf.RoundToInt(px * hs));
            int T(int th) => Mathf.Max(1, Mathf.RoundToInt(th * hs));

            // A. CANTO SUPERIOR DIREITO: Badge Claro de Locomoção/Câmera + Relógio HH:MM e Dia
            float iconW = 140f * hs;
            float iconH = 64f * hs;
            float marginR = 20f * hs;
            float marginT = 16f * hs;
            Rect iconBox = new Rect(sw - marginR - iconW, marginT, iconW, iconH);

            DrawSolidRect(new Rect(iconBox.x - 2f, iconBox.y - 2f, iconBox.width + 4f, iconBox.height + 4f), Color.black);
            DrawSolidRect(iconBox, new Color(0.08f, 0.11f, 0.15f, 0.90f));

            int modeIdx = player.GetExplorationModeIndex();
            bool isCapySkin = player.IsCapybaraSkinActive();
            bool isTralaSkin = player.IsTralaleroSkinActive();
            string pedLabel = player.isSwimming ? "NADANDO" : (isTralaSkin ? "TRALALERO" : (isCapySkin ? "CAPIVARA" : "A PE"));
            string pedSub = player.isSwimming ? "RIO [V]" : (isCapySkin && player.isQuadrupedMode ? "4 PATAS [G]" : (modeIdx == 1 ? "3ª PESSOA [P]" : "1ª PESSOA [V]"));
            string modeTag = modeIdx switch
            {
                0 => pedLabel,
                1 => pedLabel,
                2 => "CARRO",
                3 => "CARRO",
                4 => "MOTO",
                5 => "BIKE PE",
                6 => "PATINETE",
                _ => "VOO LIVRE"
            };
            string subTag = modeIdx switch
            {
                0 => pedSub,
                1 => pedSub,
                2 => "1ª PESSOA [P]",
                3 => "3ª PESSOA [P]",
                4 => "3ª PESSOA [F]",
                5 => "3ª PESSOA [F]",
                6 => "3ª PESSOA [F]",
                _ => "DRONE 360 [V]"
            };

            GUIStyle iconTextStyle = MakeStyle(S(18), FontStyle.Bold, TextAnchor.MiddleCenter);
            DrawOutlinedText(new Rect(iconBox.x + 4f * hs, iconBox.y + 5f * hs, iconBox.width - 8f * hs, 30f * hs), modeTag, iconTextStyle, COL_TEXT_ACTIVE, T(2));
            GUIStyle subStyle = MakeStyle(S(12), FontStyle.Bold, TextAnchor.MiddleCenter);
            DrawOutlinedText(new Rect(iconBox.x + 4f * hs, iconBox.y + 35f * hs, iconBox.width - 8f * hs, 24f * hs), subTag, subStyle, COL_HUD_WHITE, 1);

            // Relógio HH:MM e Dia da Semana imediatamente à esquerda do badge (sem cortes!)
            var sun = RecifeSunSkyController.Instance;
            string clockStr = "17:45";
            string dayStr = "SEG · DIA 1";
            if (sun != null)
            {
                int hh = Mathf.FloorToInt(sun.timeOfDay) % 24;
                int mm = Mathf.FloorToInt((sun.timeOfDay - Mathf.FloorToInt(sun.timeOfDay)) * 60f);
                clockStr = $"{hh:D2}:{mm:D2}";
                string[] days = { "DOM", "SEG", "TER", "QUA", "QUI", "SEX", "SAB" };
                dayStr = $"{days[sun.dayOfWeekIndex % 7]} · DIA {sun.currentDayNumber}";
            }

            float clockW = 165f * hs;
            float clockX = iconBox.x - clockW - 12f * hs;
            GUIStyle clockStyle = MakeStyle(S(32), FontStyle.Bold, TextAnchor.MiddleRight);
            DrawOutlinedText(new Rect(clockX, marginT, clockW, 38f * hs), clockStr, clockStyle, COL_HUD_WHITE, T(2));

            GUIStyle dayStyle = MakeStyle(S(14), FontStyle.Bold, TextAnchor.MiddleRight);
            DrawOutlinedText(new Rect(clockX, marginT + 38f * hs, clockW, 26f * hs), dayStr, dayStyle, COL_TEXT_IDLE, T(2));

            // B. CANTO INFERIOR ESQUERDO: MINIMAPA RETANGULAR ESTILO GTA V + GPS ROTA ROXA + BARRAS DE STATUS
            if (radarMode != RadarMode.Desligado)
            {
                DrawGtaVMinimap(new Rect(20f * hs, sh - 166f * hs, 236f * hs, 138f * hs));
            }

            // B1. TOPO CENTRAL: CRONÔMETRO E DOSSIÊ DE ENIGMAS DO MODO MISTÉRIO
            var gm = RecifeGameModeManager.Instance;
            if (gm != null && gm.HasSelectedMode)
            {
                string cleanTarget = hasWaypoint ? waypointLabel.Replace("[REVITALIZAR] ", "").Trim() : "";
                if (gm.IsTimedMysteryMode)
                {
                    var myst = RecifeMysteryInvestigation.Instance;
                    string mystLine = myst != null ? myst.GetHudObjectiveLine(player.transform.position) : "";
                    bool hasThirdLine = !string.IsNullOrEmpty(mystLine) || !string.IsNullOrEmpty(cleanTarget);
                    float tBoxW = Mathf.Min(sw - 340f * hs, 590f * hs);
                    if (tBoxW < 380f * hs) tBoxW = 380f * hs;
                    float tBoxH = (hasThirdLine ? 96f : 62f) * hs;
                    Rect tBox = new Rect(sw * 0.5f - tBoxW * 0.5f, 14f * hs, tBoxW, tBoxH);
                    DrawSolidRect(new Rect(tBox.x - 2f, tBox.y - 2f, tBox.width + 4f, tBox.height + 4f), Color.black);
                    DrawSolidRect(tBox, new Color(0.05f, 0.07f, 0.11f, 0.92f));
                    bool urgent = gm.remainingTimeSec <= 60f && (Mathf.FloorToInt(Time.time * 4f) % 2 == 0);
                    Color tCol = urgent ? new Color(1.0f, 0.26f, 0.24f, 1f) : new Color(1.0f, 0.90f, 0.36f, 1f);
                    DrawOutlinedText(new Rect(tBox.x + 6f * hs, tBox.y + 3f * hs, tBox.width - 12f * hs, 30f * hs),
                        $"MISTERIO   {gm.GetFormattedTimer()}", MakeStyle(S(23), FontStyle.Bold, TextAnchor.MiddleCenter), tCol, T(2));
                    DrawOutlinedText(new Rect(tBox.x + 6f * hs, tBox.y + 33f * hs, tBox.width - 12f * hs, 20f * hs),
                        $"CASOS / RUINAS RESTAURADAS: {gm.buildingsRevitalizedCount} / {gm.totalTargetBuildings}   •   LIXO: {gm.trashCollectedCount}",
                        MakeStyle(S(12), FontStyle.Bold, TextAnchor.MiddleCenter), COL_HUD_WHITE, 1);

                    string line3 = !string.IsNullOrEmpty(mystLine)
                        ? mystLine
                        : (!string.IsNullOrEmpty(cleanTarget) ? $"ALVO: {cleanTarget} ({Mathf.RoundToInt(gpsRouteDistanceM)}m)" : "");
                    if (!string.IsNullOrEmpty(line3))
                    {
                        GUIStyle mystSt = MakeStyle(S(11), FontStyle.Bold, TextAnchor.MiddleCenter);
                        mystSt.wordWrap = true;
                        Color mCol = (myst != null && myst.IsCurrentCluePending)
                            ? new Color(1.0f, 0.84f, 0.32f, 1f)
                            : new Color(0.86f, 0.62f, 1.0f, 1f);
                        DrawOutlinedText(new Rect(tBox.x + 8f * hs, tBox.y + 53f * hs, tBox.width - 16f * hs, 39f * hs),
                            line3, mystSt, mCol, 1);
                    }

                    if (gm.bonusFlashTimer > 0f)
                    {
                        DrawOutlinedText(new Rect(tBox.xMax + 10f * hs, tBox.y + 8f * hs, 175f * hs, 36f * hs),
                            gm.bonusFlashText, MakeStyle(S(21), FontStyle.Bold, TextAnchor.MiddleLeft), new Color(0.30f, 0.98f, 0.52f, 1f), T(2));
                    }
                }
                else
                {
                    Rect cBox = new Rect(sw * 0.5f - 190f * hs, 14f * hs, 380f * hs, 34f * hs);
                    DrawSolidRect(cBox, new Color(0.05f, 0.07f, 0.11f, 0.84f));
                    DrawOutlinedText(cBox,
                        $"MODO CAOS (LIVRE)  •  PREDIOS: {gm.buildingsRevitalizedCount}/{gm.totalTargetBuildings}  •  LIXO: {gm.trashCollectedCount}",
                        MakeStyle(S(12), FontStyle.Bold, TextAnchor.MiddleCenter), COL_TEXT_ACTIVE, 1);
                }
            }

            // B2. CANTO SUPERIOR ESQUERDO: BARRAS DUPLAS (VIDA + BOM CIDADÃO) E INDICADORES DO ECOSSISTEMA
            float nextPromptY = 20f * hs;
            var cit = RecifeCitizenSystem.Instance;
            if (cit != null)
            {
                Rect hudCard = new Rect(20f * hs, 16f * hs, 336f * hs, 96f * hs);
                DrawSolidRect(new Rect(hudCard.x - 2f, hudCard.y - 2f, hudCard.width + 4f, hudCard.height + 4f), Color.black);
                DrawSolidRect(hudCard, new Color(0.05f, 0.07f, 0.10f, 0.88f));

                // 1) Barra de Vida (HP)
                float hpNorm = Mathf.Clamp01(cit.health / 100f);
                Color hpCol = cit.damageFlashTimer > 0f
                    ? new Color(1.0f, 0.30f, 0.26f, 1f)
                    : (hpNorm < 0.30f ? new Color(0.95f, 0.34f, 0.24f, 1f) : new Color(0.24f, 0.84f, 0.40f, 1f));
                DrawOutlinedText(new Rect(hudCard.x + 10f * hs, hudCard.y + 5f * hs, 120f * hs, 20f * hs), "VIDA", MakeStyle(S(13), FontStyle.Bold, TextAnchor.MiddleLeft), COL_HUD_WHITE, 1);
                DrawOutlinedText(new Rect(hudCard.x + hudCard.width - 114f * hs, hudCard.y + 5f * hs, 104f * hs, 20f * hs), $"{Mathf.RoundToInt(cit.health)}%", MakeStyle(S(13), FontStyle.Bold, TextAnchor.MiddleRight), hpCol, 1);
                Rect hpBgR = new Rect(hudCard.x + 10f * hs, hudCard.y + 26f * hs, hudCard.width - 20f * hs, 11f * hs);
                DrawSolidRect(hpBgR, new Color(0.16f, 0.18f, 0.20f, 0.95f));
                DrawSolidRect(new Rect(hpBgR.x, hpBgR.y, hpBgR.width * hpNorm, hpBgR.height), hpCol);

                // 2) Barra de Bom Cidadão (com marca visual do limite crítico de 25%)
                float citNorm = Mathf.Clamp01(cit.citizenIndex / 100f);
                bool blinkCrit = cit.isCitizenCriticalActive && (Mathf.FloorToInt(Time.time * 5f) % 2 == 0);
                Color citCol = cit.isCitizenCriticalActive
                    ? (blinkCrit ? new Color(1.0f, 0.20f, 0.18f, 1f) : new Color(0.88f, 0.42f, 0.18f, 1f))
                    : new Color(0.22f, 0.74f, 0.98f, 1f);
                DrawOutlinedText(new Rect(hudCard.x + 10f * hs, hudCard.y + 41f * hs, 165f * hs, 20f * hs), "BOM CIDADAO", MakeStyle(S(13), FontStyle.Bold, TextAnchor.MiddleLeft), COL_HUD_WHITE, 1);
                DrawOutlinedText(new Rect(hudCard.x + hudCard.width - 114f * hs, hudCard.y + 41f * hs, 104f * hs, 20f * hs), $"{Mathf.RoundToInt(cit.citizenIndex)}%", MakeStyle(S(13), FontStyle.Bold, TextAnchor.MiddleRight), citCol, 1);
                Rect citBgR = new Rect(hudCard.x + 10f * hs, hudCard.y + 62f * hs, hudCard.width - 20f * hs, 11f * hs);
                DrawSolidRect(citBgR, new Color(0.16f, 0.18f, 0.20f, 0.95f));
                DrawSolidRect(new Rect(citBgR.x, citBgR.y, citBgR.width * citNorm, citBgR.height), citCol);
                // Marcador de 25% na barra de Bom Cidadão
                DrawSolidRect(new Rect(citBgR.x + citBgR.width * 0.25f - 1f, citBgR.y - 1f, 2f, citBgR.height + 2f), new Color(1f, 0.85f, 0.25f, 0.95f));

                // Sub-linha compacta: Saciedade + Saúde do Mangue / Caranguejos-Uçá
                var eco = RecifeMangroveEcology.Instance;
                int crabs = eco != null ? eco.aliveCrabsCount : 0;
                int mangClean = eco != null ? Mathf.RoundToInt((1f - eco.MangrovePollutionNormalized) * 100f) : 100;
                DrawOutlinedText(new Rect(hudCard.x + 10f * hs, hudCard.y + 76f * hs, hudCard.width - 20f * hs, 18f * hs),
                    $"SACIEDADE: {Mathf.RoundToInt(100f - cit.hunger)}%   •   MANGUE: {mangClean}% ({crabs} UCA)",
                    MakeStyle(S(11), FontStyle.Bold, TextAnchor.MiddleLeft), new Color(0.76f, 0.82f, 0.86f, 0.95f), 1);

                nextPromptY = hudCard.yMax + 7f * hs;

                if (!string.IsNullOrEmpty(cit.lastStatusWarning))
                {
                    Rect wBox = new Rect(20f * hs, nextPromptY, 440f * hs, 28f * hs);
                    DrawSolidRect(wBox, new Color(0.32f, 0.06f, 0.06f, 0.92f));
                    DrawOutlinedText(new Rect(wBox.x + 8f * hs, wBox.y, wBox.width - 16f * hs, wBox.height),
                        cit.lastStatusWarning, MakeStyle(S(12), FontStyle.Bold, TextAnchor.MiddleLeft), new Color(1f, 0.85f, 0.78f, 1f), 1);
                    nextPromptY = wBox.yMax + 5f * hs;
                }
            }

            // B3. PROMPTS CONTEXTUAIS: INTERAÇÃO [E / C / CLIQUE] (LIXO / CARANGUEJO / CASARÃO) E VEÍCULO [F]
            string interactPrompt = player.GetContextInteractionPromptText();
            if (!string.IsNullOrEmpty(interactPrompt))
            {
                float eBoxW = Mathf.Min(sw - 40f * hs, 540f * hs);
                Rect eBox = new Rect(20f * hs, nextPromptY, eBoxW, 40f * hs);
                DrawSolidRect(new Rect(eBox.x - 2f, eBox.y - 2f, eBox.width + 4f, eBox.height + 4f), Color.black);
                DrawSolidRect(eBox, new Color(0.05f, 0.11f, 0.14f, 0.94f));
                DrawSolidRect(new Rect(eBox.x, eBox.y, 5f * hs, eBox.height), new Color(0.28f, 0.96f, 0.54f, 1f));
                GUIStyle eStyle = MakeStyle(S(14), FontStyle.Bold, TextAnchor.MiddleLeft);
                eStyle.clipping = TextClipping.Clip;
                DrawOutlinedText(new Rect(eBox.x + 12f * hs, eBox.y, eBox.width - 18f * hs, eBox.height),
                    interactPrompt, eStyle, new Color(0.95f, 1.0f, 0.92f, 1f), 1);
                nextPromptY = eBox.yMax + 6f * hs;
            }

            string hijackPrompt = player.GetHijackPromptText();
            if (!string.IsNullOrEmpty(hijackPrompt) && player.currentMode == RecifeVRPlayerController.LocomotionMode.Pedestre_1aPessoa_1_70m)
            {
                Rect pBox = new Rect(20f * hs, nextPromptY, 286f * hs, 36f * hs);
                DrawSolidRect(pBox, new Color(0.05f, 0.07f, 0.10f, 0.88f));
                DrawSolidRect(new Rect(pBox.x, pBox.y, 4f * hs, pBox.height), COL_ZONE_GOLD);
                GUIStyle pStyle = MakeStyle(S(15), FontStyle.Bold, TextAnchor.MiddleLeft);
                DrawOutlinedText(new Rect(pBox.x + 12f * hs, pBox.y, pBox.width - 18f * hs, pBox.height), hijackPrompt, pStyle, COL_HUD_WHITE, 1);
            }

            // C. CANTO INFERIOR DIREITO: Nome do Bairro/Rua e Veículo com fade automático
            if (vehicleFadeTimer > 0f && !string.IsNullOrEmpty(displayedVehicleName))
            {
                float a = Mathf.Clamp01(vehicleFadeTimer > 3.3f ? (3.8f - vehicleFadeTimer) * 2f : vehicleFadeTimer);
                GUIStyle vStyle = MakeStyle(S(23), FontStyle.BoldAndItalic, TextAnchor.LowerRight);
                DrawOutlinedText(new Rect(sw - 420f * hs, sh - 88f * hs, 396f * hs, 32f * hs), displayedVehicleName, vStyle, new Color(COL_VEH_GREEN.r, COL_VEH_GREEN.g, COL_VEH_GREEN.b, a), T(2));
            }
            if (zoneFadeTimer > 0f && !string.IsNullOrEmpty(displayedZoneName))
            {
                float a = Mathf.Clamp01(zoneFadeTimer > 3.7f ? (4.2f - zoneFadeTimer) * 2f : zoneFadeTimer);
                GUIStyle zStyle = MakeStyle(S(28), FontStyle.BoldAndItalic, TextAnchor.LowerRight);
                DrawOutlinedText(new Rect(sw - 460f * hs, sh - 52f * hs, 436f * hs, 38f * hs), displayedZoneName, zStyle, new Color(COL_ZONE_GOLD.r, COL_ZONE_GOLD.g, COL_ZONE_GOLD.b, a), T(2));
            }
        }

        private Vector2 WorldToMinimapPx(Vector2 worldXZ, Vector2 playerXZ, float playerYawDeg, Vector2 pivot, float pxPerM)
        {
            Vector2 d = worldXZ - playerXZ;
            float a = -playerYawDeg * Mathf.Deg2Rad;
            float ca = Mathf.Cos(a);
            float sa = Mathf.Sin(a);
            // Em tela OnGUI (+X direita, +Y baixo): vx = d.x, vy = -d.y
            float rx = d.x * ca - (-d.y) * sa;
            float ry = d.x * sa + (-d.y) * ca;
            return pivot + new Vector2(rx, ry) * pxPerM;
        }

        private static bool ClipSegmentToRect(ref Vector2 a, ref Vector2 b, float minX, float minY, float maxX, float maxY)
        {
            float t0 = 0f, t1 = 1f;
            float dx = b.x - a.x;
            float dy = b.y - a.y;

            bool ClipTest(float p, float q, ref float u0, ref float u1)
            {
                if (Mathf.Abs(p) < 1e-6f) return q >= 0f;
                float r = q / p;
                if (p < 0f) { if (r > u1) return false; if (r > u0) u0 = r; }
                else { if (r < u0) return false; if (r < u1) u1 = r; }
                return true;
            }

            if (!ClipTest(-dx, a.x - minX, ref t0, ref t1)) return false;
            if (!ClipTest(dx, maxX - a.x, ref t0, ref t1)) return false;
            if (!ClipTest(-dy, a.y - minY, ref t0, ref t1)) return false;
            if (!ClipTest(dy, maxY - a.y, ref t0, ref t1)) return false;

            Vector2 origA = a;
            a = origA + new Vector2(dx, dy) * t0;
            b = origA + new Vector2(dx, dy) * t1;
            return true;
        }

        private void DrawGuiThickLine(Vector2 a, Vector2 b, float thickness, Color col)
        {
            Vector2 delta = b - a;
            float len = delta.magnitude;
            if (len < 0.5f) return;
            float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            Matrix4x4 prevMat = GUI.matrix;
            Color prevCol = GUI.color;
            GUIUtility.RotateAroundPivot(angle, a);
            GUI.color = col;
            GUI.DrawTexture(new Rect(a.x, a.y - thickness * 0.5f, len, thickness), whiteTex ?? Texture2D.whiteTexture);
            GUI.matrix = prevMat;
            GUI.color = prevCol;
        }

        private void DrawGtaVMinimap(Rect r)
        {
            if (gtaMapTex == null || roadNodes == null) LoadGtaVMapAndGraph();

            // Moldura preta estilo GTA V + fundo oceano
            DrawSolidRect(new Rect(r.x - 3f, r.y - 3f, r.width + 6f, r.height + 6f), Color.black);
            DrawSolidRect(r, new Color(0.09f, 0.14f, 0.19f, 0.96f));

            float playerYawDeg = player.cameraTransform != null ? player.cameraTransform.eulerAngles.y : player.transform.eulerAngles.y;
            Vector2 pPos = new Vector2(player.transform.position.x, player.transform.position.z);
            bool driving = player.currentMode == RecifeVRPlayerController.LocomotionMode.Veiculo_Urbano_Recife;
            float pxPerM = driving ? 0.68f : 0.92f; // Zoom dinâmico estilo GTA V (mais aberto dirigindo)

            GUI.BeginGroup(r);
            Vector2 pivot = new Vector2(r.width * 0.5f, r.height * 0.66f);

            // 1. Mapa vetorial GTA V 2048x2048 rotacionado pela direção da câmera/veículo
            if (radarMode == RadarMode.MapaEIcones && gtaMapTex != null)
            {
                Matrix4x4 prevM = GUI.matrix;
                GUIUtility.RotateAroundPivot(-playerYawDeg, pivot);
                float texDrawSize = MAP_SIZE * pxPerM;
                float texX = pivot.x + (MAP_MIN_X - pPos.x) * pxPerM;
                float texY = pivot.y - (MAP_MIN_Z + MAP_SIZE - pPos.y) * pxPerM;
                GUI.DrawTexture(new Rect(texX, texY, texDrawSize, texDrawSize), gtaMapTex);
                GUI.matrix = prevM;
            }

            // 2. Traçado da Rota GPS Roxa estilo GTA V ao longo das ruas reais (recortado estritamente dentro da moldura do minimapa!)
            if (hasWaypoint && gpsRoutePoints.Count >= 2)
            {
                Color casingCol = new Color(0.18f, 0.04f, 0.28f, 0.95f);
                Color routeCol = new Color(0.76f, 0.34f, 1.00f, 1.00f);
                float clipPad = 3f;
                for (int i = 0; i < gpsRoutePoints.Count - 1; i++)
                {
                    Vector2 pa = WorldToMinimapPx(gpsRoutePoints[i], pPos, playerYawDeg, pivot, pxPerM);
                    Vector2 pb = WorldToMinimapPx(gpsRoutePoints[i + 1], pPos, playerYawDeg, pivot, pxPerM);
                    if (ClipSegmentToRect(ref pa, ref pb, clipPad, clipPad, r.width - clipPad, r.height - clipPad))
                        DrawGuiThickLine(pa, pb, 5.5f, casingCol);
                }
                for (int i = 0; i < gpsRoutePoints.Count - 1; i++)
                {
                    Vector2 pa = WorldToMinimapPx(gpsRoutePoints[i], pPos, playerYawDeg, pivot, pxPerM);
                    Vector2 pb = WorldToMinimapPx(gpsRoutePoints[i + 1], pPos, playerYawDeg, pivot, pxPerM);
                    if (ClipSegmentToRect(ref pa, ref pb, clipPad, clipPad, r.width - clipPad, r.height - clipPad))
                        DrawGuiThickLine(pa, pb, 3.2f, routeCol);
                }
            }

            // 3. Blips dos pontos de interesse (limitados dentro da borda do minimapa como no GTA V!)
            var cttu = RecifeCttuLiveCameras.Instance;
            bool showCamBlips = (cttu != null && cttu.cttuSensorsVisible);
            float pad = 8f;
            for (int i = 0; i < LANDMARKS.Length; i++)
            {
                if (LANDMARKS[i].label == "CAM" && !showCamBlips) continue;
                Vector2 bp = WorldToMinimapPx(LANDMARKS[i].posXZ, pPos, playerYawDeg, pivot, pxPerM);
                bp.x = Mathf.Clamp(bp.x, pad, r.width - pad);
                bp.y = Mathf.Clamp(bp.y, pad, r.height - pad);
                Color prev = GUI.color;
                GUI.color = LANDMARKS[i].color;
                GUI.DrawTexture(new Rect(bp.x - 4.5f, bp.y - 4.5f, 9f, 9f), radarBlipTex);
                GUI.color = prev;
            }

            // 4. Ônibus Grande Recife em tempo real (blips verdes)
            var traffic = RecifeTrafficSystem.Instance;
            if (traffic != null)
            {
                for (int vi = 0; vi < traffic.activeVehicles.Count; vi++)
                {
                    var veh = traffic.activeVehicles[vi];
                    if (veh == null || !veh.gameObject.activeInHierarchy || veh.vehicleType != RecifeVehicleType.OnibusGrandeRecife) continue;
                    Vector2 bp = WorldToMinimapPx(new Vector2(veh.transform.position.x, veh.transform.position.z), pPos, playerYawDeg, pivot, pxPerM);
                    if (bp.x < 0f || bp.x > r.width || bp.y < 0f || bp.y > r.height) continue;
                    Color prev = GUI.color;
                    GUI.color = new Color(0.20f, 0.94f, 0.42f, 1f);
                    GUI.DrawTexture(new Rect(bp.x - 3.5f, bp.y - 3.5f, 7f, 7f), radarBlipTex);
                    GUI.color = prev;
                }
            }

            // 4B. Prédios em Ruínas / Restaurados (no Modo Mistério, ruínas com escritura desaparecida ficam ocultas até decifrar a pista!)
            var rev = RecifeBuildingRevitalizer.Instance;
            var mystMini = RecifeMysteryInvestigation.Instance;
            if (rev != null)
            {
                var revList = rev.Entries;
                for (int ri = 0; ri < revList.Count; ri++)
                {
                    var bEntry = revList[ri];
                    if (mystMini != null && mystMini.IsMysteryActive && !bEntry.isRevitalized &&
                        !mystMini.IsBuildingUnlockedForRestoration(bEntry.osmId))
                    {
                        continue;
                    }
                    Vector2 bp = WorldToMinimapPx(bEntry.EntranceXZ, pPos, playerYawDeg, pivot, pxPerM);
                    bp.x = Mathf.Clamp(bp.x, pad, r.width - pad);
                    bp.y = Mathf.Clamp(bp.y, pad, r.height - pad);
                    Color bCol = bEntry.isRevitalized
                        ? new Color(0.24f, 0.96f, 0.48f, 1f)
                        : new Color(1.00f, 0.56f, 0.14f, 1f);
                    DrawSolidRect(new Rect(bp.x - 5.5f, bp.y - 5.5f, 11f, 11f), Color.black);
                    DrawSolidRect(new Rect(bp.x - 4.0f, bp.y - 4.0f, 8f, 8f), bCol);
                }
            }

            // 5. Pino Roxo de Destino Marcado (travado na borda se distante)
            if (hasWaypoint)
            {
                Vector2 wp = WorldToMinimapPx(waypointXZ, pPos, playerYawDeg, pivot, pxPerM);
                wp.x = Mathf.Clamp(wp.x, pad, r.width - pad);
                wp.y = Mathf.Clamp(wp.y, pad, r.height - pad);
                DrawSolidRect(new Rect(wp.x - 6f, wp.y - 6f, 12f, 12f), Color.black);
                DrawSolidRect(new Rect(wp.x - 4f, wp.y - 4f, 8f, 8f), new Color(0.82f, 0.36f, 1.0f, 1f));
            }

            // 6. Indicador de Norte (N) correndo pela borda + Seta do Jogador GTA V fixa no centro inferior
            Vector2 northDir = (WorldToMinimapPx(pPos + Vector2.up * 100f, pPos, playerYawDeg, Vector2.zero, 1f)).normalized;
            float scaleX = Mathf.Abs(northDir.x) > 0.001f ? ((r.width * 0.5f - 9f) / Mathf.Abs(northDir.x)) : 9999f;
            float scaleY = Mathf.Abs(northDir.y) > 0.001f ? ((r.height * 0.5f - 9f) / Mathf.Abs(northDir.y)) : 9999f;
            Vector2 nPos = new Vector2(r.width * 0.5f, r.height * 0.5f) + northDir * Mathf.Min(scaleX, scaleY);
            DrawSolidRect(new Rect(nPos.x - 7f, nPos.y - 7f, 14f, 14f), Color.black);
            GUI.color = new Color(0.92f, 0.92f, 0.92f, 1f);
            GUI.Label(new Rect(nPos.x - 7f, nPos.y - 8f, 14f, 15f), "N", MakeStyle(10, FontStyle.Bold, TextAnchor.MiddleCenter));
            GUI.color = Color.white;

            if (radarArrowTex != null)
                GUI.DrawTexture(new Rect(pivot.x - 8f, pivot.y - 8f, 16f, 16f), radarArrowTex);
            else
                DrawSolidRect(new Rect(pivot.x - 4f, pivot.y - 4f, 8f, 8f), Color.white);

            GUI.EndGroup();

            // 7. Barras sincronizadas com Vida & Bom Cidadão abaixo do minimapa + Distância da Rota
            var citMini = RecifeCitizenSystem.Instance;
            float hpMini = citMini != null ? Mathf.Clamp01(citMini.health / 100f) : 1f;
            float ctMini = citMini != null ? Mathf.Clamp01(citMini.citizenIndex / 100f) : 0.7f;
            float fdMini = citMini != null ? Mathf.Clamp01((100f - citMini.hunger) / 100f) : 0.85f;
            float barY = r.yMax + 5f;
            float segW = (r.width - 4f) / 3f;
            DrawSolidRect(new Rect(r.x - 3f, barY - 2f, r.width + 6f, 9f), Color.black);
            DrawSolidRect(new Rect(r.x, barY, segW * hpMini, 5f), new Color(0.32f, 0.78f, 0.36f, 0.95f));
            DrawSolidRect(new Rect(r.x + segW + 2f, barY, segW * ctMini, 5f), new Color(0.24f, 0.68f, 0.90f, 0.95f));
            DrawSolidRect(new Rect(r.x + (segW + 2f) * 2f, barY, segW * fdMini, 5f), new Color(0.92f, 0.78f, 0.24f, 0.95f));

            float hsMini = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.46f, 1.15f);
            int gpsFont = Mathf.Max(10, Mathf.RoundToInt(12f * hsMini));
            if (hasWaypoint)
            {
                string cleanLbl = waypointLabel.Replace("[REVITALIZAR] ", "").Replace("[OCIOSO] ", "").Trim();
                string gpsStr = $"GPS ({Mathf.RoundToInt(gpsRouteDistanceM)}m): {cleanLbl}";
                float bannerH = Mathf.Max(20f, 25f * hsMini);
                float bannerW = Mathf.Min(Screen.width - r.x - 16f, Mathf.Max(340f, 520f * hsMini));
                Rect gpsBg = new Rect(r.x - 2f, r.y - bannerH - 6f, bannerW, bannerH);
                DrawSolidRect(gpsBg, new Color(0.05f, 0.06f, 0.11f, 0.88f));
                DrawSolidRect(new Rect(gpsBg.x, gpsBg.y, 3f, gpsBg.height), new Color(0.84f, 0.44f, 1.0f, 1f));
                GUIStyle gSt = MakeStyle(gpsFont, FontStyle.Bold, TextAnchor.MiddleLeft);
                gSt.clipping = TextClipping.Clip;
                DrawOutlinedText(new Rect(gpsBg.x + 8f, gpsBg.y, gpsBg.width - 12f, gpsBg.height),
                    gpsStr, gSt, new Color(0.92f, 0.72f, 1.0f, 1f), 1);
            }
            else
            {
                float bannerH = Mathf.Max(18f, 22f * hsMini);
                DrawOutlinedText(new Rect(r.x, r.y - bannerH - 5f, 320f * hsMini, bannerH),
                    "[M] MAPA GTA V  •  [O] ONIBUS RUMO", MakeStyle(Mathf.Max(9, Mathf.RoundToInt(11f * hsMini)), FontStyle.Bold, TextAnchor.MiddleLeft), new Color(0.75f, 0.79f, 0.84f, 0.9f), 1);
            }
        }

        // -------------------------------------------------------------------------
        // 2. MENU DE PAUSA EM PILHA (PADRÃO GTA SAN ANDREAS PC)
        // -------------------------------------------------------------------------
        private void DrawPauseMenu()
        {
            float sw = Screen.width;
            float sh = Screen.height;
            // Escala responsiva proporcional (referência 1366x768) para funcionar perfeitamente
            // tanto em Game View acoplada pequena no Unity Editor (ex: 582x315) quanto em FullHD/4K!
            float s = Mathf.Clamp(Mathf.Min(sw / 1366f, sh / 768f), 0.36f, 1.15f);
            int S(int px) => Mathf.Max(8, Mathf.RoundToInt(px * s));
            int T(int th) => Mathf.Max(1, Mathf.RoundToInt(th * s));

            // Fundo tela inteira preto plano (#000000 92%), sem blur e sem caixas arredondadas
            DrawSolidRect(new Rect(0, 0, sw, sh), new Color(0f, 0f, 0f, 0.93f));

            float padX = 56f * s;
            // Topo Esquerdo: Título grande estilo Pricedown (caixa alta + contorno preto espesso)
            GUIStyle titleStyle = MakeStyle(S(38), FontStyle.Bold, TextAnchor.MiddleLeft);
            titleStyle.clipping = TextClipping.Clip;
            DrawOutlinedText(new Rect(padX, 28f * s, sw - padX * 2f, 54f * s), GetPageTitle(currentPage), titleStyle, COL_TITLE, T(3));

            // Linha horizontal sutil abaixo do título
            DrawSolidRect(new Rect(padX, 88f * s, sw - padX * 2f, Mathf.Max(1f, 2f * s)), new Color(0.42f, 0.56f, 0.62f, 0.65f));

            if (currentPage == MenuPage.Map)
            {
                DrawGtaVMapMenu(sw, sh);
                return;
            }

            int itemCount = GetCurrentPageItemCount();
            if (selectedIndex >= itemCount) selectedIndex = Mathf.Max(0, itemCount - 1);

            // Conteúdo da tela atual com botões clicáveis claros e colunas sem sobreposição
            bool isModeCardPage = (currentPage == MenuPage.GameModeSelect || currentPage == MenuPage.RevitalizeChoice);
            float startY = (isModeCardPage ? 128f : 114f) * s;
            float rowH = (isModeCardPage ? 68f : 44f) * s;
            float leftX = 68f * s;
            float rightX = sw - 68f * s;
            Vector2 mousePos = Event.current.mousePosition;
            bool leftClick = (Event.current.type == EventType.MouseDown && Event.current.button == 0);

            for (int i = 0; i < itemCount; i++)
            {
                Rect rowRect = new Rect(leftX, startY + i * rowH, rightX - leftX, rowH - 6f * s);
                bool hovered = rowRect.Contains(mousePos);
                if (hovered && i != selectedIndex)
                {
                    selectedIndex = i;
                    if (lastHoveredIndex != i) { lastHoveredIndex = i; PlaySfx(sfxMove); }
                }

                bool active = (i == selectedIndex);
                Color bgCol = active
                    ? new Color(0.20f, 0.34f, 0.44f, 0.62f)
                    : new Color(0.10f, 0.13f, 0.17f, 0.42f);
                DrawSolidRect(rowRect, bgCol);
                if (active)
                {
                    DrawSolidRect(new Rect(rowRect.x, rowRect.y, Mathf.Max(3f, 5f * s), rowRect.height), COL_TEXT_ACTIVE);
                }

                Color textCol = active ? COL_TEXT_ACTIVE : COL_TEXT_IDLE;

                GetRowInfo(i, out string label, out string valueStr, out bool isBar, out float barNorm);

                float innerPad = 14f * s;
                string prefix = active ? "► " : "   ";
                GUIStyle rowStyle = MakeStyle(S(isModeCardPage ? 23 : 21), FontStyle.Bold, TextAnchor.MiddleLeft);
                rowStyle.clipping = TextClipping.Clip;
                float leftColW = string.IsNullOrEmpty(valueStr) && !isBar
                    ? (rowRect.width - innerPad * 2f)
                    : (rowRect.width * 0.50f - innerPad);
                DrawOutlinedText(new Rect(rowRect.x + innerPad, rowRect.y, leftColW, rowRect.height), prefix + label, rowStyle, textCol, T(2));

                if (isBar)
                {
                    float barW = 220f * s;
                    float barH = 22f * s;
                    Rect barRect = new Rect(rowRect.xMax - innerPad - barW, rowRect.y + (rowRect.height - barH) * 0.5f, barW, barH);
                    DrawSegmentedBar16(barRect, barNorm, active);
                    if (!string.IsNullOrEmpty(valueStr))
                    {
                        GUIStyle valStyle = MakeStyle(S(17), FontStyle.Bold, TextAnchor.MiddleRight);
                        valStyle.clipping = TextClipping.Clip;
                        DrawOutlinedText(new Rect(barRect.x - 135f * s, rowRect.y, 125f * s, rowRect.height), valueStr, valStyle, textCol, T(2));
                    }
                    if (leftClick && barRect.Contains(mousePos))
                    {
                        float clickedNorm = Mathf.Clamp01((mousePos.x - barRect.x) / barRect.width);
                        SetCurrentOptionBarValue(i, clickedNorm);
                        Event.current.Use();
                    }
                }
                else if (!string.IsNullOrEmpty(valueStr))
                {
                    GUIStyle valStyle = MakeStyle(S(isModeCardPage ? 17 : 19), FontStyle.Bold, TextAnchor.MiddleRight);
                    valStyle.clipping = TextClipping.Clip;
                    float rightColX = rowRect.x + rowRect.width * 0.51f;
                    float rightColW = rowRect.xMax - innerPad - rightColX;
                    DrawOutlinedText(new Rect(rightColX, rowRect.y, rightColW, rowRect.height), valueStr, valStyle, active ? COL_HUD_WHITE : textCol, T(2));
                }

                if (leftClick && hovered && !isBar)
                {
                    selectedIndex = i;
                    ActivateCurrentOption();
                    Event.current.Use();
                }
            }

            // Rodapé limpo estilo GTA SA
            bool hideBackOnInitialMode = (currentPage == MenuPage.GameModeSelect && RecifeGameModeManager.Instance != null && !RecifeGameModeManager.Instance.HasSelectedMode);
            if (!hideBackOnInitialMode)
            {
                Rect backRect = new Rect(padX, sh - 58f * s, 240f * s, 36f * s);
                bool backHover = backRect.Contains(mousePos);
                GUIStyle backStyle = MakeStyle(S(20), FontStyle.Bold, TextAnchor.MiddleLeft);
                string backLabel = (currentPage == MenuPage.MainMenu) ? "ESC  CONTINUAR" : "VOLTAR";
                DrawOutlinedText(backRect, backLabel, backStyle, backHover ? COL_TEXT_ACTIVE : COL_TEXT_IDLE, T(2));
                if (leftClick && backHover)
                {
                    PopPageOrResume();
                    Event.current.Use();
                }
            }

            GUIStyle hintStyle = MakeStyle(S(14), FontStyle.Bold, TextAnchor.MiddleRight);
            hintStyle.clipping = TextClipping.Clip;
            string hintMsg = (currentPage == MenuPage.GameModeSelect)
                ? "CLIQUE NA OPCAO OU PRESSIONE [1] MISTERIO  /  [2] CAOS  /  [ENTER] INICIAR"
                : "SETAS / MOUSE: NAVEGAR   |   ENTER / CLIQUE: SELECIONAR   |   ESC / BOTAO DIR: VOLTAR";
            DrawOutlinedText(new Rect(padX, sh - 54f * s, sw - padX * 2f, 30f * s),
                hintMsg, hintStyle, new Color(0.65f, 0.72f, 0.78f, 1f), 1);
        }

        private void DrawGtaVMapMenu(float sw, float sh)
        {
            if (gtaMapTex == null || roadNodes == null) LoadGtaVMapAndGraph();

            float s = Mathf.Clamp(Mathf.Min(sw / 1366f, sh / 768f), 0.36f, 1.15f);
            float padX = 56f * s;
            float topY = 98f * s;
            float botY = sh - 66f * s;
            float totalH = Mathf.Max(140f, botY - topY);
            float legW = Mathf.Clamp(sw * 0.27f, 165f, 360f);
            Rect mapRect = new Rect(padX, topY, Mathf.Max(160f, sw - padX * 2f - legW - 12f * s), totalH);
            Rect legRect = new Rect(mapRect.xMax + 12f * s, topY, legW, totalH);

            Vector2 mousePos = Event.current.mousePosition;
            Event ev = Event.current;

            // Zoom via ScrollWheel dentro do mapa
            if (mapRect.Contains(mousePos) && ev.type == EventType.ScrollWheel)
            {
                float oldZoom = mapZoomPxPerM;
                float factor = ev.delta.y < 0f ? 1.18f : (1f / 1.18f);
                float newZoom = Mathf.Clamp(oldZoom * factor, 0.45f, 5.5f);
                // Mantém o ponto sob o cursor fixo durante o zoom!
                Vector2 cursorWorldBefore = new Vector2(
                    mapCamWorldXZ.x + (mousePos.x - mapRect.center.x) / oldZoom,
                    mapCamWorldXZ.y - (mousePos.y - mapRect.center.y) / oldZoom);
                mapZoomPxPerM = newZoom;
                mapCamWorldXZ = new Vector2(
                    cursorWorldBefore.x - (mousePos.x - mapRect.center.x) / newZoom,
                    cursorWorldBefore.y + (mousePos.y - mapRect.center.y) / newZoom);
                ev.Use();
            }

            // Arrastar mapa (Pan) ou Marcar Rota (Clique Simples)
            if (ev.type == EventType.MouseDown && ev.button == 0 && mapRect.Contains(mousePos))
            {
                isDraggingMap = true;
                dragStartMouse = mousePos;
                dragLastMouse = mousePos;
                ev.Use();
            }
            else if (ev.type == EventType.MouseDrag && ev.button == 0 && isDraggingMap)
            {
                Vector2 d = mousePos - dragLastMouse;
                mapCamWorldXZ.x -= d.x / mapZoomPxPerM;
                mapCamWorldXZ.y += d.y / mapZoomPxPerM;
                dragLastMouse = mousePos;
                ev.Use();
            }
            else if (ev.type == EventType.MouseUp && ev.button == 0 && isDraggingMap)
            {
                bool wasClick = Vector2.Distance(mousePos, dragStartMouse) < 6f;
                isDraggingMap = false;
                if (wasClick && mapRect.Contains(mousePos))
                {
                    Vector2 clickedWorld = new Vector2(
                        mapCamWorldXZ.x + (mousePos.x - mapRect.center.x) / mapZoomPxPerM,
                        mapCamWorldXZ.y - (mousePos.y - mapRect.center.y) / mapZoomPxPerM);

                    // Snap em um POI próximo (dentro de 14px)
                    int snapIdx = -1;
                    float bestDist = 14f;
                    var cttuCheck = RecifeCttuLiveCameras.Instance;
                    bool showCam = cttuCheck != null && cttuCheck.cttuSensorsVisible;
                    for (int i = 0; i < LANDMARKS.Length; i++)
                    {
                        if (LANDMARKS[i].label == "CAM" && !showCam) continue;
                        Vector2 pScr = new Vector2(
                            mapRect.center.x + (LANDMARKS[i].posXZ.x - mapCamWorldXZ.x) * mapZoomPxPerM,
                            mapRect.center.y - (LANDMARKS[i].posXZ.y - mapCamWorldXZ.y) * mapZoomPxPerM);
                        float dScr = Vector2.Distance(mousePos, pScr);
                        if (dScr < bestDist) { bestDist = dScr; snapIdx = i; }
                    }

                    if (snapIdx >= 0)
                    {
                        selectedPoiIndex = snapIdx;
                        SetWaypointAndComputeRoute(LANDMARKS[snapIdx].posXZ, LANDMARKS[snapIdx].fullName);
                    }
                    else
                    {
                        SetWaypointAndComputeRoute(clickedWorld, $"PONTO ({clickedWorld.x:F0}, {clickedWorld.y:F0})");
                    }
                    PlaySfx(sfxSelect);
                }
                ev.Use();
            }
            else if (ev.type == EventType.MouseDown && ev.button == 1 && mapRect.Contains(mousePos))
            {
                if (hasWaypoint) { ClearWaypoint(); PlaySfx(sfxBack); }
                else PopPageOrResume();
                ev.Use();
            }

            // Fundo & Moldura do Viewport do Mapa
            DrawSolidRect(new Rect(mapRect.x - 2f, mapRect.y - 2f, mapRect.width + 4f, mapRect.height + 4f), new Color(0.28f, 0.36f, 0.44f, 0.9f));
            DrawSolidRect(mapRect, new Color(0.08f, 0.13f, 0.18f, 1f));

            GUI.BeginGroup(mapRect);
            Vector2 mCenter = new Vector2(mapRect.width * 0.5f, mapRect.height * 0.5f);
            if (gtaMapTex != null)
            {
                float texDrawSize = MAP_SIZE * mapZoomPxPerM;
                float texX = mCenter.x + (MAP_MIN_X - mapCamWorldXZ.x) * mapZoomPxPerM;
                float texY = mCenter.y - (MAP_MIN_Z + MAP_SIZE - mapCamWorldXZ.y) * mapZoomPxPerM;
                GUI.DrawTexture(new Rect(texX, texY, texDrawSize, texDrawSize), gtaMapTex);
            }

            // Rota GPS Roxa no Mapa Completo
            if (hasWaypoint && gpsRoutePoints.Count >= 2)
            {
                Color casingCol = new Color(0.16f, 0.04f, 0.25f, 0.95f);
                Color routeCol = new Color(0.76f, 0.34f, 1.00f, 1.00f);
                for (int i = 0; i < gpsRoutePoints.Count - 1; i++)
                {
                    Vector2 pa = mCenter + new Vector2(gpsRoutePoints[i].x - mapCamWorldXZ.x, -(gpsRoutePoints[i].y - mapCamWorldXZ.y)) * mapZoomPxPerM;
                    Vector2 pb = mCenter + new Vector2(gpsRoutePoints[i + 1].x - mapCamWorldXZ.x, -(gpsRoutePoints[i + 1].y - mapCamWorldXZ.y)) * mapZoomPxPerM;
                    DrawGuiThickLine(pa, pb, 6.5f, casingCol);
                }
                for (int i = 0; i < gpsRoutePoints.Count - 1; i++)
                {
                    Vector2 pa = mCenter + new Vector2(gpsRoutePoints[i].x - mapCamWorldXZ.x, -(gpsRoutePoints[i].y - mapCamWorldXZ.y)) * mapZoomPxPerM;
                    Vector2 pb = mCenter + new Vector2(gpsRoutePoints[i + 1].x - mapCamWorldXZ.x, -(gpsRoutePoints[i + 1].y - mapCamWorldXZ.y)) * mapZoomPxPerM;
                    DrawGuiThickLine(pa, pb, 3.8f, routeCol);
                }
            }

            // Pontos de Interesse (POIs)
            var cttu = RecifeCttuLiveCameras.Instance;
            bool showCamBlips = cttu != null && cttu.cttuSensorsVisible;
            int hoveredPoi = -1;
            for (int i = 0; i < LANDMARKS.Length; i++)
            {
                if (LANDMARKS[i].label == "CAM" && !showCamBlips) continue;
                Vector2 bp = mCenter + new Vector2(LANDMARKS[i].posXZ.x - mapCamWorldXZ.x, -(LANDMARKS[i].posXZ.y - mapCamWorldXZ.y)) * mapZoomPxPerM;
                if (bp.x < -20 || bp.x > mapRect.width + 20 || bp.y < -20 || bp.y > mapRect.height + 20) continue;

                Rect iconR = new Rect(bp.x - 6f, bp.y - 6f, 12f, 12f);
                if (iconR.Contains(mousePos - mapRect.position)) hoveredPoi = i;
                bool isSel = (i == selectedPoiIndex || i == hoveredPoi);
                if (isSel) DrawSolidRect(new Rect(bp.x - 9f, bp.y - 9f, 18f, 18f), Color.white);
                Color prev = GUI.color;
                GUI.color = LANDMARKS[i].color;
                GUI.DrawTexture(iconR, radarBlipTex);
                GUI.color = prev;
                if (mapZoomPxPerM >= 0.85f || isSel)
                    DrawOutlinedText(new Rect(bp.x - 55f, bp.y - 22f, 110f, 16f), LANDMARKS[i].label, MakeStyle(10, FontStyle.Bold, TextAnchor.MiddleCenter), Color.white, 1);
            }

            // Ônibus Grande Recife em tempo real no Mapa
            var traffic = RecifeTrafficSystem.Instance;
            if (traffic != null)
            {
                for (int vi = 0; vi < traffic.activeVehicles.Count; vi++)
                {
                    var veh = traffic.activeVehicles[vi];
                    if (veh == null || !veh.gameObject.activeInHierarchy || veh.vehicleType != RecifeVehicleType.OnibusGrandeRecife) continue;
                    Vector2 bp = mCenter + new Vector2(veh.transform.position.x - mapCamWorldXZ.x, -(veh.transform.position.z - mapCamWorldXZ.y)) * mapZoomPxPerM;
                    if (bp.x < 0 || bp.x > mapRect.width || bp.y < 0 || bp.y > mapRect.height) continue;
                    Color prev = GUI.color;
                    GUI.color = new Color(0.20f, 0.94f, 0.42f, 1f);
                    GUI.DrawTexture(new Rect(bp.x - 4f, bp.y - 4f, 8f, 8f), radarBlipTex);
                    GUI.color = prev;
                }
            }

            // Prédios em Ruínas / Restaurados no Mapa Completo (no Modo Mistério só exibe após decifrar a Escritura!)
            var revMap = RecifeBuildingRevitalizer.Instance;
            var mystFullMap = RecifeMysteryInvestigation.Instance;
            if (revMap != null)
            {
                var rEntries = revMap.Entries;
                for (int ri = 0; ri < rEntries.Count; ri++)
                {
                    var re = rEntries[ri];
                    if (mystFullMap != null && mystFullMap.IsMysteryActive && !re.isRevitalized &&
                        !mystFullMap.IsBuildingUnlockedForRestoration(re.osmId))
                    {
                        continue;
                    }
                    Vector2 bp = mCenter + new Vector2(re.EntranceXZ.x - mapCamWorldXZ.x, -(re.EntranceXZ.y - mapCamWorldXZ.y)) * mapZoomPxPerM;
                    if (bp.x < 0 || bp.x > mapRect.width || bp.y < 0 || bp.y > mapRect.height) continue;
                    Color bCol = re.isRevitalized ? new Color(0.24f, 0.96f, 0.48f, 1f) : new Color(1.00f, 0.56f, 0.14f, 1f);
                    DrawSolidRect(new Rect(bp.x - 7f, bp.y - 7f, 14f, 14f), Color.black);
                    DrawSolidRect(new Rect(bp.x - 5f, bp.y - 5f, 10f, 10f), bCol);
                    string tag = re.isRevitalized ? "VENDE-SE" : "RUINA";
                    DrawOutlinedText(new Rect(bp.x - 45f, bp.y - 22f, 90f, 16f), tag, MakeStyle(10, FontStyle.Bold, TextAnchor.MiddleCenter), bCol, 1);
                }
            }

            // Waypoint marcado
            if (hasWaypoint)
            {
                Vector2 wp = mCenter + new Vector2(waypointXZ.x - mapCamWorldXZ.x, -(waypointXZ.y - mapCamWorldXZ.y)) * mapZoomPxPerM;
                DrawSolidRect(new Rect(wp.x - 8f, wp.y - 8f, 16f, 16f), Color.black);
                DrawSolidRect(new Rect(wp.x - 6f, wp.y - 6f, 12f, 12f), new Color(0.84f, 0.36f, 1.0f, 1f));
                DrawOutlinedText(new Rect(wp.x + 10f, wp.y - 10f, 220f, 20f), $"{waypointLabel} ({gpsRouteDistanceM:F0}m)", MakeStyle(12, FontStyle.Bold, TextAnchor.MiddleLeft), new Color(0.90f, 0.68f, 1f), 2);
            }

            // Jogador no Mapa Completo
            Vector2 pPos = new Vector2(player.transform.position.x, player.transform.position.z);
            Vector2 pScrPos = mCenter + new Vector2(pPos.x - mapCamWorldXZ.x, -(pPos.y - mapCamWorldXZ.y)) * mapZoomPxPerM;
            float yaw = player.cameraTransform != null ? player.cameraTransform.eulerAngles.y : player.transform.eulerAngles.y;
            Matrix4x4 pm = GUI.matrix;
            GUIUtility.RotateAroundPivot(yaw, pScrPos);
            if (radarArrowTex != null) GUI.DrawTexture(new Rect(pScrPos.x - 9f, pScrPos.y - 9f, 18f, 18f), radarArrowTex);
            else DrawSolidRect(new Rect(pScrPos.x - 5f, pScrPos.y - 5f, 10f, 10f), Color.white);
            GUI.matrix = pm;

            // Controles de Zoom [+] [-] e [C] no canto superior esquerdo do mapa
            Rect btnPlus = new Rect(12f, 12f, 32f, 28f);
            Rect btnMinus = new Rect(48f, 12f, 32f, 28f);
            Rect btnCenter = new Rect(84f, 12f, 92f, 28f);
            DrawSolidRect(btnPlus, new Color(0.08f, 0.11f, 0.15f, 0.9f));
            DrawSolidRect(btnMinus, new Color(0.08f, 0.11f, 0.15f, 0.9f));
            DrawSolidRect(btnCenter, new Color(0.08f, 0.11f, 0.15f, 0.9f));
            GUI.Label(btnPlus, "+", MakeStyle(18, FontStyle.Bold, TextAnchor.MiddleCenter));
            GUI.Label(btnMinus, "-", MakeStyle(18, FontStyle.Bold, TextAnchor.MiddleCenter));
            GUI.Label(btnCenter, "EU [FOCO]", MakeStyle(12, FontStyle.Bold, TextAnchor.MiddleCenter));

            if (ev.type == EventType.MouseDown && ev.button == 0)
            {
                Vector2 locM = mousePos - mapRect.position;
                if (btnPlus.Contains(locM)) { mapZoomPxPerM = Mathf.Clamp(mapZoomPxPerM * 1.28f, 0.45f, 5.5f); ev.Use(); }
                else if (btnMinus.Contains(locM)) { mapZoomPxPerM = Mathf.Clamp(mapZoomPxPerM / 1.28f, 0.45f, 5.5f); ev.Use(); }
                else if (btnCenter.Contains(locM)) { mapCamWorldXZ = pPos; ev.Use(); }
            }

            if (hoveredPoi >= 0)
            {
                Vector2 mLoc = mousePos - mapRect.position;
                Rect tipR = new Rect(Mathf.Min(mLoc.x + 14f, mapRect.width - 250f), Mathf.Max(8f, mLoc.y - 34f), 240f, 28f);
                DrawSolidRect(tipR, new Color(0.05f, 0.08f, 0.11f, 0.95f));
                DrawOutlinedText(tipR, LANDMARKS[hoveredPoi].fullName, MakeStyle(12, FontStyle.Bold, TextAnchor.MiddleCenter), Color.white, 1);
            }
            GUI.EndGroup();

            // LEGENDA INTERATIVA ESTILO GTA V (coluna direita)
            if (gtaLegendBgTex != null) GUI.DrawTexture(legRect, gtaLegendBgTex);
            DrawOutlinedText(new Rect(legRect.x + 14f, legRect.y + 10f, legRect.width - 28f, 28f),
                "LEGENDA / DESTINOS (GPS)", MakeStyle(17, FontStyle.Bold, TextAnchor.MiddleLeft), COL_TEXT_ACTIVE, 1);

            float btnAreaTop = legRect.yMax - 82f;
            float listTop = legRect.y + 44f;
            float listH = btnAreaTop - listTop - 6f;
            Rect listView = new Rect(legRect.x + 8f, listTop, legRect.width - 16f, listH);

            if (listView.Contains(mousePos) && ev.type == EventType.ScrollWheel)
            {
                poiScrollOffset = Mathf.Max(0f, poiScrollOffset + ev.delta.y * 18f);
                ev.Use();
            }

            GUI.BeginGroup(listView);
            float rowY = -poiScrollOffset;

            // Prédios em Ruínas / Restaurados na legenda do GPS (sem spoiler no Modo Mistério antes de decifrar a Escritura!)
            if (revMap != null)
            {
                var rEntries = revMap.Entries;
                for (int ri = 0; ri < rEntries.Count; ri++)
                {
                    var re = rEntries[ri];
                    if (mystFullMap != null && mystFullMap.IsMysteryActive && !re.isRevitalized &&
                        !mystFullMap.IsBuildingUnlockedForRestoration(re.osmId))
                    {
                        continue;
                    }
                    Rect rPoi = new Rect(0f, rowY, listView.width, 28f);
                    bool h = rPoi.Contains(mousePos - listView.position);
                    if (h) DrawSolidRect(rPoi, new Color(0.45f, 0.30f, 0.14f, 0.45f));
                    Color cBlip = re.isRevitalized ? new Color(0.24f, 0.96f, 0.48f, 1f) : new Color(1.00f, 0.56f, 0.14f, 1f);
                    DrawSolidRect(new Rect(6f, rowY + 8f, 12f, 12f), cBlip);
                    string st = re.isRevitalized ? "[VENDE-SE]" : "[RUINA]";
                    DrawOutlinedText(new Rect(24f, rowY, listView.width - 68f, 28f), $"{st} {re.displayLabel}",
                        MakeStyle(12, FontStyle.Bold, TextAnchor.MiddleLeft), re.isRevitalized ? COL_VEH_GREEN : new Color(1f, 0.80f, 0.45f), 1);
                    float distB = Vector2.Distance(pPos, re.EntranceXZ);
                    DrawOutlinedText(new Rect(listView.width - 54f, rowY, 48f, 28f), $"{distB:F0}m", MakeStyle(12, FontStyle.Normal, TextAnchor.MiddleRight), COL_TEXT_IDLE, 1);

                    if (ev.type == EventType.MouseDown && ev.button == 0 && h)
                    {
                        mapCamWorldXZ = re.EntranceXZ;
                        SetWaypointAndComputeRoute(re.EntranceXZ, $"[REVITALIZAR] {re.displayLabel}");
                        PlaySfx(sfxSelect);
                        ev.Use();
                    }
                    rowY += 30f;
                }
            }

            for (int i = 0; i < LANDMARKS.Length; i++)
            {
                if (LANDMARKS[i].label == "CAM" && !showCamBlips) continue;
                Rect rPoi = new Rect(0f, rowY, listView.width, 28f);
                bool h = rPoi.Contains(mousePos - listView.position);
                bool act = (i == selectedPoiIndex);
                if (act || h) DrawSolidRect(rPoi, new Color(0.28f, 0.42f, 0.50f, act ? 0.55f : 0.30f));

                DrawSolidRect(new Rect(6f, rowY + 8f, 12f, 12f), LANDMARKS[i].color);
                DrawOutlinedText(new Rect(26f, rowY, listView.width - 70f, 28f), LANDMARKS[i].fullName, MakeStyle(13, FontStyle.Bold, TextAnchor.MiddleLeft), act ? Color.white : COL_TEXT_IDLE, 1);
                float dist = Vector2.Distance(pPos, LANDMARKS[i].posXZ);
                DrawOutlinedText(new Rect(listView.width - 54f, rowY, 48f, 28f), $"{dist:F0}m", MakeStyle(12, FontStyle.Normal, TextAnchor.MiddleRight), COL_TEXT_IDLE, 1);

                if (ev.type == EventType.MouseDown && ev.button == 0 && h)
                {
                    selectedPoiIndex = i;
                    mapCamWorldXZ = LANDMARKS[i].posXZ;
                    SetWaypointAndComputeRoute(LANDMARKS[i].posXZ, LANDMARKS[i].fullName);
                    PlaySfx(sfxSelect);
                    ev.Use();
                }
                rowY += 30f;
            }
            GUI.EndGroup();

            // Botões GPS & Teleporte no rodapé da legenda
            Rect tpBtn = new Rect(legRect.x + 12f, btnAreaTop, legRect.width - 24f, 34f);
            Rect clrBtn = new Rect(legRect.x + 12f, btnAreaTop + 40f, legRect.width - 24f, 34f);
            DrawSolidRect(tpBtn, hasWaypoint ? new Color(0.46f, 0.22f, 0.72f, 0.92f) : new Color(0.20f, 0.24f, 0.28f, 0.7f));
            DrawSolidRect(clrBtn, new Color(0.24f, 0.28f, 0.32f, 0.9f));
            DrawOutlinedText(tpBtn, hasWaypoint ? "TELEPORTAR AO MARCADOR [T]" : "CLIQUE NO MAPA PARA MARCAR", MakeStyle(13, FontStyle.Bold, TextAnchor.MiddleCenter), Color.white, 1);
            DrawOutlinedText(clrBtn, "LIMPAR ROTA GPS [DEL / C]", MakeStyle(13, FontStyle.Bold, TextAnchor.MiddleCenter), Color.white, 1);

            if (ev.type == EventType.MouseDown && ev.button == 0)
            {
                if (tpBtn.Contains(mousePos) && hasWaypoint) { TeleportToWaypointAndResume(); ev.Use(); }
                else if (clrBtn.Contains(mousePos)) { ClearWaypoint(); PlaySfx(sfxBack); ev.Use(); }
            }

            // Rodapé
            Rect backRect = new Rect(72f, sh - 66f, 200f, 38f);
            bool backHover = backRect.Contains(mousePos);
            DrawOutlinedText(backRect, "VOLTAR [ESC / M]", MakeStyle(20, FontStyle.Bold, TextAnchor.MiddleLeft), backHover ? COL_TEXT_ACTIVE : COL_TEXT_IDLE, 2);
            if (ev.type == EventType.MouseDown && ev.button == 0 && backHover) { PopPageOrResume(); ev.Use(); }
            DrawOutlinedText(new Rect(sw - 780f, sh - 60f, 708f, 30f),
                "ARRASTAR: MOVER  |  SCROLL / +-: ZOOM  |  CLIQUE ESQ: MARCAR ROTA GPS  |  CLIQUE DIR / DEL: LIMPAR",
                MakeStyle(13, FontStyle.Normal, TextAnchor.MiddleRight), new Color(0.65f, 0.69f, 0.74f, 1f), 1);
        }

        private void SetWaypointAndComputeRoute(Vector2 targetXZ, string label)
        {
            hasWaypoint = true;
            waypointXZ = targetXZ;
            waypointLabel = label;
            RecomputeGpsRoute();
        }

        private void ClearWaypoint()
        {
            hasWaypoint = false;
            gpsRoutePoints.Clear();
            gpsRouteDistanceM = 0f;
        }

        private void TeleportToWaypointAndResume()
        {
            if (!hasWaypoint || player == null) return;
            PlaySfx(sfxSelect);
            player.TeleportTo(new Vector3(waypointXZ.x, 0.8f, waypointXZ.y), player.transform.eulerAngles.y);
            player.ResumeGame();
        }

        private void RecomputeGpsRoute()
        {
            gpsRoutePoints.Clear();
            gpsRouteDistanceM = 0f;
            if (!hasWaypoint || player == null) return;

            if (roadNodes != null && !graphCrosswalksBuilt && Time.frameCount > 0)
                BuildPedestrianCrosswalksAndPlazaLinks();

            Vector2 startXZ = new Vector2(player.transform.position.x, player.transform.position.z);
            float directDist = Vector2.Distance(startXZ, waypointXZ);

            // Se já estiver na mesma rua/praça próxima com linha de visão livre (sem prédio no meio), traça linha direta sem dar voltas!
            if (directDist <= 55f && IsClearWalkLine(startXZ, waypointXZ))
            {
                gpsRoutePoints.Add(startXZ);
                gpsRoutePoints.Add(waypointXZ);
                gpsRouteDistanceM = directDist;
                return;
            }

            if (roadNodes == null || roadNodes.Length == 0 || roadAdj == null)
            {
                gpsRoutePoints.Add(startXZ);
                gpsRoutePoints.Add(waypointXZ);
                gpsRouteDistanceM = directDist;
                return;
            }

            int startIdx = FindNearestVisibleOrCloseRoadNode(startXZ);
            int goalIdx = FindNearestVisibleOrCloseRoadNode(waypointXZ);
            int n = roadNodes.Length;

            float[] dist = new float[n];
            int[] prev = new int[n];
            bool[] visited = new bool[n];
            for (int i = 0; i < n; i++) { dist[i] = float.MaxValue; prev[i] = -1; }
            dist[startIdx] = 0f;

            for (int iter = 0; iter < n; iter++)
            {
                int u = -1;
                float best = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    if (!visited[i] && dist[i] < best) { best = dist[i]; u = i; }
                }
                if (u < 0 || u == goalIdx) break;
                visited[u] = true;

                var edges = roadAdj[u];
                for (int e = 0; e < edges.Count; e++)
                {
                    int v = edges[e].to;
                    float nd = dist[u] + edges[e].cost;
                    if (nd < dist[v])
                    {
                        dist[v] = nd;
                        prev[v] = u;
                    }
                }
            }

            List<Vector2> rawRoute = new List<Vector2>();
            rawRoute.Add(startXZ);
            if (prev[goalIdx] >= 0 || startIdx == goalIdx)
            {
                List<int> rev = new List<int>();
                for (int cur = goalIdx; cur >= 0; cur = prev[cur]) rev.Add(cur);
                for (int i = rev.Count - 1; i >= 0; i--) rawRoute.Add(roadNodes[rev[i]]);
            }
            rawRoute.Add(waypointXZ);

            // String-pulling leve (elimina "cotovelos" e desvios curtos <= 48m quando há visão limpa na mesma via/praça!)
            int curPt = 0;
            gpsRoutePoints.Add(rawRoute[0]);
            while (curPt < rawRoute.Count - 1)
            {
                int nextPt = curPt + 1;
                int maxLook = Mathf.Min(rawRoute.Count - 1, curPt + 6);
                for (int cand = maxLook; cand > curPt + 1; cand--)
                {
                    if (Vector2.Distance(rawRoute[curPt], rawRoute[cand]) <= 48f &&
                        IsClearWalkLine(rawRoute[curPt], rawRoute[cand]))
                    {
                        nextPt = cand;
                        break;
                    }
                }
                gpsRoutePoints.Add(rawRoute[nextPt]);
                curPt = nextPt;
            }

            for (int i = 0; i < gpsRoutePoints.Count - 1; i++)
                gpsRouteDistanceM += Vector2.Distance(gpsRoutePoints[i], gpsRoutePoints[i + 1]);
        }

        private int FindNearestVisibleOrCloseRoadNode(Vector2 p)
        {
            int bestVisible = -1;
            float bestVisSq = float.MaxValue;
            int bestAny = 0;
            float bestAnySq = float.MaxValue;

            for (int i = 0; i < roadNodes.Length; i++)
            {
                float dSq = (roadNodes[i] - p).sqrMagnitude;
                if (dSq < bestAnySq) { bestAnySq = dSq; bestAny = i; }
                // Prefere sempre o nó da rua que está DO MESMO LADO da parede (com visão livre p/ a porta do casarão!)
                if (dSq <= 42f * 42f && dSq < bestVisSq && IsClearWalkLine(p, roadNodes[i]))
                {
                    bestVisSq = dSq;
                    bestVisible = i;
                }
            }
            return bestVisible >= 0 ? bestVisible : bestAny;
        }

        /// <summary>
        /// Barra segmentada clássica do GTA San Andreas: 16 blocos retangulares verticais (sem bolinha!).
        /// </summary>
        private void DrawSegmentedBar16(Rect r, float norm01, bool isSelected)
        {
            const int SEGMENTS = 16;
            int litCount = Mathf.RoundToInt(Mathf.Clamp01(norm01) * SEGMENTS);
            float gap = 3f;
            float segW = (r.width - gap * (SEGMENTS - 1)) / SEGMENTS;

            for (int s = 0; s < SEGMENTS; s++)
            {
                bool lit = (s < litCount);
                // No GTA SA os blocos crescem levemente em altura da esquerda para a direita
                float hFrac = Mathf.Lerp(0.55f, 1.0f, s / (float)(SEGMENTS - 1));
                float segH = r.height * hFrac;
                Rect sr = new Rect(r.x + s * (segW + gap), r.y + (r.height - segH), segW, segH);
                Color col = lit ? (isSelected ? COL_TEXT_ACTIVE : COL_BAR_ON) : COL_BAR_OFF;
                DrawSolidRect(sr, col);
            }
        }

        private string GetPageTitle(MenuPage p)
        {
            if (p == MenuPage.Results && RecifeGameModeManager.Instance != null)
            {
                return RecifeGameModeManager.Instance.lastEndReason switch
                {
                    RecifeGameModeManager.RunEndReason.Vitoria => "★ VITORIA! RECIFE ANTIGO REVITALIZADO! ★",
                    RecifeGameModeManager.RunEndReason.TempoEsgotado => "TEMPO ESGOTADO — FIM DO MODO MISTERIO",
                    RecifeGameModeManager.RunEndReason.Morte => "VOCE ADOECEU / MORREU — FIM DE PARTIDA",
                    _ => "RESULTADO DA PARTIDA"
                };
            }
            if (p == MenuPage.RevitalizeChoice && RecifeBuildingRevitalizer.Instance?.PendingChoiceBuilding != null)
            {
                return $"REVITALIZAR: {RecifeBuildingRevitalizer.Instance.PendingChoiceBuilding.displayLabel.ToUpperInvariant()}";
            }
            return p switch
            {
                MenuPage.GameModeSelect => "METAVERSO RECIFE 1:1 XR  —  ESCOLHA O MODO DE JOGO",
                MenuPage.RevitalizeChoice => "ESCOLHA O FUTURO USO DO IMOVEL HISTORICO",
                MenuPage.Results => "RESULTADO DA PARTIDA",
                MenuPage.MainMenu => "RECIFE MARCO ZERO  —  MENU DE PAUSA",
                MenuPage.Options => "OPCOES",
                MenuPage.Controls => "CONFIGURACAO DE CONTROLES",
                MenuPage.ClimateSun => "CLIMA E HORA DO SOL",
                MenuPage.DisplayHud => "VIDEO E HUD",
                MenuPage.Audio => "CONFIGURACAO DE AUDIO",
                MenuPage.CityExplore => "CIDADE E EXPLORACAO",
                MenuPage.Map => "MAPA DE RECIFE  —  GPS ESTILO GTA V",
                MenuPage.ConfirmReset => "REINICIAR NO MARCO ZERO?",
                MenuPage.ConfirmQuit => "SAIR DO JOGO?",
                _ => "MENU"
            };
        }

        private int GetCurrentPageItemCount() => currentPage switch
        {
            MenuPage.GameModeSelect => 3,
            MenuPage.RevitalizeChoice => 5,
            MenuPage.Results => 5,
            MenuPage.MainMenu => 11,
            MenuPage.Options => 6,
            MenuPage.Controls => 5,
            MenuPage.ClimateSun => 7,
            MenuPage.DisplayHud => 6,
            MenuPage.Audio => 3,
            MenuPage.CityExplore => 7,
            MenuPage.Map => 1,
            MenuPage.ConfirmReset => 2,
            MenuPage.ConfirmQuit => 2,
            _ => 1
        };

        private void GetRowInfo(int idx, out string label, out string val, out bool isBar, out float barNorm)
        {
            label = ""; val = ""; isBar = false; barNorm = 0f;
            var sun = RecifeSunSkyController.Instance;

            switch (currentPage)
            {
                case MenuPage.GameModeSelect:
                    if (idx == 0)
                    {
                        label = "MODO MISTERIO (INVESTIGACAO — 10:00)";
                        val = "ENIGMAS HISTORICOS • ESCRITURAS • URUBU & CTTU";
                    }
                    else if (idx == 1)
                    {
                        label = "MODO CAOS (TEMPO LIVRE — SANDBOX)";
                        val = "MAPA ABERTO • PESCA & MANGUE • RUINAS VENDE-SE";
                    }
                    else
                    {
                        label = "OPCOES E CONFIGURACOES";
                        val = "CONTROLES / CLIMA / VR";
                    }
                    break;

                case MenuPage.RevitalizeChoice:
                    if (idx == 0) { label = "1. CENTRO CULTURAL"; val = "+22 BOM CIDADAO • +0:45 TEMPO"; }
                    else if (idx == 1) { label = "2. HUB CRIATIVO (PORTO DIGITAL)"; val = "+22 BOM CIDADAO • +0:45 TEMPO"; }
                    else if (idx == 2) { label = "3. CAFE / GALERIA DE ARTE"; val = "+22 BOM CIDADAO • +0:45 TEMPO"; }
                    else if (idx == 3) { label = "4. MORADIA ESTUDANTIL"; val = "+22 BOM CIDADAO • +0:45 TEMPO"; }
                    else { label = "CANCELAR"; val = "VOLTAR A RUA"; }
                    break;

                case MenuPage.Results:
                    var gmRes = RecifeGameModeManager.Instance;
                    int revDone = gmRes != null ? gmRes.buildingsRevitalizedCount : 0;
                    int revTot = gmRes != null ? gmRes.totalTargetBuildings : 6;
                    int trashCnt = gmRes != null ? gmRes.trashCollectedCount : 0;
                    int citFinal = gmRes != null ? Mathf.RoundToInt(gmRes.finalCitizenIndex) : 0;
                    if (idx == 0) { label = "RESUMO — PREDIOS REFORMADOS"; val = $"{revDone} DE {revTot} IMOVEIS"; }
                    else if (idx == 1) { label = "RESUMO — LIXO COLETADO"; val = $"{trashCnt} ITENS RECOLHIDOS"; }
                    else if (idx == 2) { label = "RESUMO — INDICE FINAL DE BOM CIDADAO"; val = $"{citFinal}%"; }
                    else if (idx == 3) { label = "► JOGAR NOVAMENTE (MODO MISTERIO 10:00)"; val = "REINICIAR"; }
                    else { label = "► IR PARA MODO CAOS (TEMPO LIVRE)"; val = "EXPLORAR"; }
                    break;

                case MenuPage.MainMenu:
                    string[] mainItems = {
                        "CONTINUAR",
                        "MODO DE JOGO (MISTERIO / CAOS)",
                        "MODO DE EXPLORACAO",
                        "SKIN DO PERSONAGEM (TECLA K)",
                        "PISTOLA 3D (EQUIPAR / GUARDAR)",
                        "MAPA DO RECIFE (GTA V / TECLA M)",
                        "ONIBUS GRANDE RECIFE (RUMO TEMPO REAL)",
                        "CAMERAS CTTU (DA SUA RUA / TECLA H)",
                        "OPCOES",
                        "REINICIAR NO MARCO ZERO",
                        "SAIR DO JOGO"
                    };
                    label = mainItems[idx];
                    if (idx == 1) val = RecifeGameModeManager.Instance != null ? RecifeGameModeManager.Instance.GetModeDisplayName() : "ESCOLHER";
                    else if (idx == 2) val = GetModeLabel(player.GetExplorationModeIndex());
                    else if (idx == 3) val = player.GetCurrentSkinLabel();
                    else if (idx == 4)
                    {
                        var pistol = RecifeCapybaraPistol.Instance;
                        val = (pistol != null && pistol.isPistolEquipped) ? "EQUIPADA" : "DESEQUIPADA";
                    }
                    else if (idx == 5) val = hasWaypoint ? $"{gpsRouteDistanceM:F0}M ATIVO" : "GPS + TELEPORTE";
                    else if (idx == 6) val = "TECLA O";
                    else if (idx == 7)
                    {
                        var cttu = RecifeCttuLiveCameras.Instance;
                        val = (cttu != null && cttu.cttuSensorsVisible) ? "ATIVADAS" : "DESATIVADAS";
                    }
                    break;

                case MenuPage.Options:
                    string[] optItems = { "CONTROLES", "CLIMA E HORA DO SOL", "VIDEO E HUD", "AUDIO", "CIDADE E EXPLORACAO", "VOLTAR" };
                    label = optItems[idx];
                    break;

                case MenuPage.Controls:
                    if (idx == 0) { label = "CONFIGURACAO"; val = player.controlScheme == RecifeVRPlayerController.InputControlScheme.Joystick_VR_Xbox ? "JOYSTICK / VR" : (player.controlScheme == RecifeVRPlayerController.InputControlScheme.Mouse_E_Teclado ? "MOUSE + TECLADO" : "AUTO"); }
                    else if (idx == 1) { label = "SENSIBILIDADE MOUSE"; isBar = true; barNorm = Mathf.InverseLerp(0.04f, 0.40f, player.mouseSensitivity); val = $"{Mathf.RoundToInt(barNorm * 100)}%"; }
                    else if (idx == 2) { label = "INVERTER MOUSE VERTICAL"; val = player.invertMouseY ? "ON" : "OFF"; }
                    else if (idx == 3) { label = "MODO DE GIRO VR"; val = player.snapTurnEnabled ? "SNAP 45°" : "SUAVE 360°"; }
                    else label = "VOLTAR";
                    break;

                case MenuPage.ClimateSun:
                    if (idx == 0)
                    {
                        label = "HORA DO JOGO";
                        isBar = true;
                        float h = sun != null ? sun.timeOfDay : 17.75f;
                        barNorm = h / 24f;
                        int hh = Mathf.FloorToInt(h) % 24;
                        int mm = Mathf.FloorToInt((h - Mathf.FloorToInt(h)) * 60f);
                        val = $"{hh:D2}:{mm:D2}";
                    }
                    else if (idx == 1) { label = "CICLO AUTOMATICO DIA/NOITE"; val = (sun != null && sun.autoAdvanceTime) ? "ON" : "OFF"; }
                    else if (idx == 2) { label = "AMANHECER NO LESTE (MARCO ZERO)"; val = "05:30"; }
                    else if (idx == 3) { label = "MANHA TROPICAL"; val = "09:00"; }
                    else if (idx == 4) { label = "POR DO SOL (POSTES ACESOS)"; val = "17:45"; }
                    else if (idx == 5) { label = "NOITE ESTRELADA E LUA"; val = "20:30"; }
                    else label = "VOLTAR";
                    break;

                case MenuPage.DisplayHud:
                    if (idx == 0) { label = "MODO HUD"; val = hudEnabled ? "ON" : "OFF"; }
                    else if (idx == 1) { label = "MODO RADAR"; val = radarMode == RadarMode.MapaEIcones ? "MAPA E ICONES" : (radarMode == RadarMode.SoIcones ? "SO ICONES" : "OFF"); }
                    else if (idx == 2) { label = "DISTANCIA DE VISAO"; isBar = true; barNorm = drawDistanceNorm; val = $"{Mathf.RoundToInt(Mathf.Lerp(500f, 3000f, drawDistanceNorm))}M"; }
                    else if (idx == 3) { label = "FILTRO CINEMA (2.39:1)"; val = (RecifeCinematicFilter.Instance != null && RecifeCinematicFilter.Instance.showCinematicBars) ? "ON" : "OFF"; }
                    else if (idx == 4) { label = "RESTAURAR PADROES"; }
                    else label = "VOLTAR";
                    break;

                case MenuPage.Audio:
                    if (idx == 0) { label = "VOLUME SFX"; isBar = true; barNorm = sfxVolume; val = $"{Mathf.RoundToInt(sfxVolume * 100)}%"; }
                    else if (idx == 1) { label = "RADIO"; isBar = true; barNorm = radioVolume; val = $"{Mathf.RoundToInt(radioVolume * 100)}%"; }
                    else label = "VOLTAR";
                    break;

                case MenuPage.CityExplore:
                    if (idx == 0) { label = "LOCOMOCAO"; val = player.currentMode == RecifeVRPlayerController.LocomotionMode.Pedestre_1aPessoa_1_70m ? "PEDESTRE" : (player.currentMode == RecifeVRPlayerController.LocomotionMode.Veiculo_Urbano_Recife ? "CARRO" : "VOO 360°"); }
                    else if (idx == 1) { label = "CAMERA"; val = player.isThirdPerson ? "3A PESSOA" : "1A PESSOA"; }
                    else if (idx == 2) { label = "SKIN DO PERSONAGEM (TECLA K)"; val = player.GetCurrentSkinLabel(); }
                    else if (idx == 3) { label = "TRANSITO AUTONOMO"; val = (RecifeTrafficSystem.Instance != null && RecifeTrafficSystem.Instance.trafficEnabled) ? "ON" : "OFF"; }
                    else if (idx == 4) { label = "PEDESTRES E BIKES"; val = (RecifeCityLifeSystem.Instance != null && RecifeCityLifeSystem.Instance.cityLifeEnabled) ? "ON" : "OFF"; }
                    else if (idx == 5)
                    {
                        bool srv = RecifeRuntimeObjImporter.Instance != null && RecifeRuntimeObjImporter.Instance.isServerRunning;
                        label = "SERVIDOR UPLOAD 3D WI-FI";
                        val = srv ? $"{RecifeRuntimeObjImporter.Instance.localIpAddress}:8088" : "OFF";
                    }
                    else label = "VOLTAR";
                    break;

                case MenuPage.Map:
                    label = hasWaypoint ? $"DESTINO ATIVO: {waypointLabel}" : "SELECIONE UM PONTO NO MAPA";
                    break;

                case MenuPage.ConfirmReset:
                case MenuPage.ConfirmQuit:
                    label = (idx == 0) ? "SIM" : "NAO";
                    break;
            }
        }

        private string GetModeLabel(int idx) => idx switch
        {
            0 => "ANDAR - 1A PESSOA",
            1 => "ANDAR - 3A PESSOA",
            2 => "CARRO - 1A PESSOA",
            3 => "CARRO - 3A PESSOA",
            4 => "MOTO 160CC - 3A PESSOA",
            5 => "BICICLETA BIKE PE - 3A PESSOA",
            6 => "PATINETE ELETRICO - 3A PESSOA",
            _ => "VOANDO (MODO DEUS)"
        };

        private void AdjustCurrentOption(int dir)
        {
            float step = 1f / 16f;
            var sun = RecifeSunSkyController.Instance;

            switch (currentPage)
            {
                case MenuPage.MainMenu:
                    if (selectedIndex == 2) { player.SetExplorationModeIndex(player.GetExplorationModeIndex() + dir); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 3) { player.CyclePlayerSkin(); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 4 && RecifeCapybaraPistol.Instance != null) { RecifeCapybaraPistol.Instance.TogglePistolEquipped(); PlaySfx(sfxSelect); }
                    break;

                case MenuPage.Controls:
                    if (selectedIndex == 0) { player.CycleControlScheme(); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 1)
                    {
                        float n = Mathf.Clamp01(Mathf.InverseLerp(0.04f, 0.40f, player.mouseSensitivity) + dir * step);
                        player.mouseSensitivity = Mathf.Lerp(0.04f, 0.40f, n);
                        PlaySfx(sfxMove);
                    }
                    else if (selectedIndex == 2) { player.invertMouseY = !player.invertMouseY; PlaySfx(sfxSelect); }
                    else if (selectedIndex == 3) { player.snapTurnEnabled = !player.snapTurnEnabled; PlaySfx(sfxSelect); }
                    break;

                case MenuPage.ClimateSun:
                    if (selectedIndex == 0 && sun != null)
                    {
                        sun.SetTimeOfDay(sun.timeOfDay + dir * 1.5f);
                        if (RecifeNightLightingController.Instance != null) RecifeNightLightingController.Instance.ApplyLightingForCurrentTime(true);
                        PlaySfx(sfxMove);
                    }
                    else if (selectedIndex == 1 && sun != null) { sun.autoAdvanceTime = !sun.autoAdvanceTime; PlaySfx(sfxSelect); }
                    break;

                case MenuPage.DisplayHud:
                    if (selectedIndex == 0) { hudEnabled = !hudEnabled; PlaySfx(sfxSelect); }
                    else if (selectedIndex == 1) { radarMode = (RadarMode)(((int)radarMode + dir + 3) % 3); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 2)
                    {
                        drawDistanceNorm = Mathf.Clamp01(drawDistanceNorm + dir * step);
                        ApplyDrawDistance();
                        PlaySfx(sfxMove);
                    }
                    else if (selectedIndex == 3 && RecifeCinematicFilter.Instance != null) { RecifeCinematicFilter.Instance.ToggleLetterboxBars(); PlaySfx(sfxSelect); }
                    break;

                case MenuPage.Audio:
                    if (selectedIndex == 0) { sfxVolume = Mathf.Clamp01(sfxVolume + dir * step); AudioListener.volume = sfxVolume; PlaySfx(sfxMove); }
                    else if (selectedIndex == 1) { radioVolume = Mathf.Clamp01(radioVolume + dir * step); PlaySfx(sfxMove); }
                    break;

                case MenuPage.CityExplore:
                    if (selectedIndex == 0) { player.CycleNextLocomotionMode(); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 1) { player.ToggleCameraPerspective(); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 2) { player.CyclePlayerSkin(); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 3 && RecifeTrafficSystem.Instance != null) { RecifeTrafficSystem.Instance.SetTrafficActive(!RecifeTrafficSystem.Instance.trafficEnabled); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 4 && RecifeCityLifeSystem.Instance != null) { RecifeCityLifeSystem.Instance.cityLifeEnabled = !RecifeCityLifeSystem.Instance.cityLifeEnabled; PlaySfx(sfxSelect); }
                    break;
            }
        }

        private void SetCurrentOptionBarValue(int idx, float norm01)
        {
            selectedIndex = idx;
            float snapped = Mathf.Round(norm01 * 16f) / 16f;
            if (currentPage == MenuPage.Controls && idx == 1)
                player.mouseSensitivity = Mathf.Lerp(0.04f, 0.40f, snapped);
            else if (currentPage == MenuPage.ClimateSun && idx == 0 && RecifeSunSkyController.Instance != null)
            {
                RecifeSunSkyController.Instance.SetTimeOfDay(snapped * 23.9f);
                if (RecifeNightLightingController.Instance != null) RecifeNightLightingController.Instance.ApplyLightingForCurrentTime(true);
            }
            else if (currentPage == MenuPage.DisplayHud && idx == 2)
            {
                drawDistanceNorm = snapped;
                ApplyDrawDistance();
            }
            else if (currentPage == MenuPage.Audio && idx == 0)
            {
                sfxVolume = snapped;
                AudioListener.volume = sfxVolume;
            }
            else if (currentPage == MenuPage.Audio && idx == 1)
                radioVolume = snapped;

            PlaySfx(sfxMove);
        }

        private void ApplyDrawDistance()
        {
            if (player != null && player.cameraTransform != null)
            {
                var cam = player.cameraTransform.GetComponent<Camera>();
                if (cam != null) cam.farClipPlane = Mathf.Lerp(500f, 3000f, drawDistanceNorm);
            }
        }

        private void ActivateCurrentOption()
        {
            var sun = RecifeSunSkyController.Instance;
            switch (currentPage)
            {
                case MenuPage.GameModeSelect:
                    var gmSelect = RecifeGameModeManager.Instance ?? FindFirstObjectByType<RecifeGameModeManager>();
                    if (gmSelect == null)
                    {
                        GameObject goGm = new GameObject("09_Loop_Gameplay_Recife");
                        gmSelect = goGm.AddComponent<RecifeGameModeManager>();
                    }
                    if (selectedIndex == 0)
                    {
                        PlaySfx(sfxSelect);
                        pageStack.Clear();
                        gmSelect.StartGameMode(RecifeGameModeManager.GameMode.Misterio);
                    }
                    else if (selectedIndex == 1)
                    {
                        PlaySfx(sfxSelect);
                        pageStack.Clear();
                        gmSelect.StartGameMode(RecifeGameModeManager.GameMode.Caos);
                    }
                    else if (selectedIndex == 2)
                    {
                        PushPage(MenuPage.Options);
                    }
                    break;

                case MenuPage.RevitalizeChoice:
                    if (selectedIndex >= 0 && selectedIndex <= 3 && RecifeBuildingRevitalizer.Instance != null)
                    {
                        PlaySfx(sfxSelect);
                        var use = (RecifeBuildingRevitalizer.RevitalizedUseType)selectedIndex;
                        pageStack.Clear();
                        currentPage = MenuPage.MainMenu;
                        if (player != null) player.ResumeGame();
                        RecifeBuildingRevitalizer.Instance.ConfirmRevitalizationChoice(use);
                    }
                    else
                    {
                        PopPageOrResume();
                    }
                    break;

                case MenuPage.Results:
                    if (selectedIndex <= 2)
                    {
                        PlaySfx(sfxMove);
                    }
                    else if (selectedIndex == 3 && RecifeGameModeManager.Instance != null)
                    {
                        PlaySfx(sfxSelect);
                        pageStack.Clear();
                        RecifeGameModeManager.Instance.StartGameMode(RecifeGameModeManager.GameMode.Misterio);
                    }
                    else if (selectedIndex == 4 && RecifeGameModeManager.Instance != null)
                    {
                        PlaySfx(sfxSelect);
                        pageStack.Clear();
                        RecifeGameModeManager.Instance.StartGameMode(RecifeGameModeManager.GameMode.Caos);
                    }
                    break;

                case MenuPage.MainMenu:
                    if (selectedIndex == 0)
                    {
                        PlaySfx(sfxSelect);
                        if (RecifeGameModeManager.Instance != null && !RecifeGameModeManager.Instance.HasSelectedMode)
                            RecifeGameModeManager.Instance.StartGameMode(RecifeGameModeManager.GameMode.Caos, false);
                        else
                            player.ResumeGame();
                    }
                    else if (selectedIndex == 1) { PushPage(MenuPage.GameModeSelect); }
                    else if (selectedIndex == 2) { player.SetExplorationModeIndex(player.GetExplorationModeIndex() + 1); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 3) { player.CyclePlayerSkin(); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 4 && RecifeCapybaraPistol.Instance != null)
                    {
                        RecifeCapybaraPistol.Instance.TogglePistolEquipped();
                        displayedVehicleName = RecifeCapybaraPistol.Instance.isPistolEquipped ? "Pistola 3D Equipada!" : "Sem Arma (Guardada)";
                        vehicleFadeTimer = 3.0f;
                        PlaySfx(sfxSelect);
                    }
                    else if (selectedIndex == 5)
                    {
                        mapCamWorldXZ = new Vector2(player.transform.position.x, player.transform.position.z);
                        PushPage(MenuPage.Map);
                    }
                    else if (selectedIndex == 6)
                    {
                        PlaySfx(sfxSelect);
                        player.ResumeGame();
                        var busApi = RecifeGrandeRecifeBusAPI.Instance ?? FindFirstObjectByType<RecifeGrandeRecifeBusAPI>();
                        if (busApi != null) busApi.OpenPanelFromMenu();
                    }
                    else if (selectedIndex == 7)
                    {
                        PlaySfx(sfxSelect);
                        var cttu = RecifeCttuLiveCameras.Instance ?? FindFirstObjectByType<RecifeCttuLiveCameras>();
                        if (cttu != null)
                        {
                            cttu.SetSensorsVisibleFromMenu(!cttu.cttuSensorsVisible);
                            if (cttu.cttuSensorsVisible)
                            {
                                player.ResumeGame();
                                cttu.OpenMonitorFromMenu();
                            }
                        }
                    }
                    else if (selectedIndex == 8) PushPage(MenuPage.Options);
                    else if (selectedIndex == 9) PushPage(MenuPage.ConfirmReset);
                    else if (selectedIndex == 10) PushPage(MenuPage.ConfirmQuit);
                    break;

                case MenuPage.Options:
                    if (selectedIndex == 0) PushPage(MenuPage.Controls);
                    else if (selectedIndex == 1) PushPage(MenuPage.ClimateSun);
                    else if (selectedIndex == 2) PushPage(MenuPage.DisplayHud);
                    else if (selectedIndex == 3) PushPage(MenuPage.Audio);
                    else if (selectedIndex == 4) PushPage(MenuPage.CityExplore);
                    else PopPageOrResume();
                    break;

                case MenuPage.Controls:
                    if (selectedIndex == 4) PopPageOrResume();
                    else AdjustCurrentOption(1);
                    break;

                case MenuPage.ClimateSun:
                    if (selectedIndex == 2 && sun != null) { sun.SetTimeOfDay(5.5f); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 3 && sun != null) { sun.SetTimeOfDay(9.0f); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 4 && sun != null) { sun.SetTimeOfDay(17.75f); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 5 && sun != null) { sun.SetTimeOfDay(20.5f); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 6) PopPageOrResume();
                    else AdjustCurrentOption(1);
                    if (RecifeNightLightingController.Instance != null) RecifeNightLightingController.Instance.ApplyLightingForCurrentTime(true);
                    break;

                case MenuPage.DisplayHud:
                    if (selectedIndex == 4)
                    {
                        hudEnabled = true; radarMode = RadarMode.MapaEIcones; drawDistanceNorm = 0.85f;
                        ApplyDrawDistance(); PlaySfx(sfxSelect);
                    }
                    else if (selectedIndex == 5) PopPageOrResume();
                    else AdjustCurrentOption(1);
                    break;

                case MenuPage.Audio:
                    if (selectedIndex == 2) PopPageOrResume();
                    else AdjustCurrentOption(1);
                    break;

                case MenuPage.CityExplore:
                    if (selectedIndex == 5 && RecifeRuntimeObjImporter.Instance != null)
                    {
                        RecifeRuntimeObjImporter.Instance.ToggleUploadServer();
                        PlaySfx(sfxSelect);
                    }
                    else if (selectedIndex == 6) PopPageOrResume();
                    else AdjustCurrentOption(1);
                    break;

                case MenuPage.Map:
                    if (hasWaypoint) TeleportToWaypointAndResume();
                    else PopPageOrResume();
                    break;

                case MenuPage.ConfirmReset:
                    if (selectedIndex == 0)
                    {
                        PlaySfx(sfxSelect);
                        player.TeleportTo(new Vector3(16f, 0.5f, -6f), -32f);
                        player.ResumeGame();
                    }
                    else PopPageOrResume();
                    break;

                case MenuPage.ConfirmQuit:
                    if (selectedIndex == 0)
                    {
                        PlaySfx(sfxSelect);
#if UNITY_EDITOR
                        UnityEditor.EditorApplication.isPlaying = false;
#else
                        Application.Quit();
#endif
                    }
                    else PopPageOrResume();
                    break;
            }
        }

        // =========================================================================
        // HELPERS DE DESENHO PLANO & TEXTO COM CONTORNO PRETO ESPESSO
        // =========================================================================

        private void DrawSolidRect(Rect r, Color c)
        {
            if (whiteTex == null) whiteTex = Texture2D.whiteTexture;
            Color prev = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, whiteTex);
            GUI.color = prev;
        }

        private GUIStyle MakeStyle(int size, FontStyle fs, TextAnchor align)
        {
            var s = new GUIStyle(GUI.skin.label);
            s.fontSize = size;
            s.fontStyle = fs;
            s.alignment = align;
            s.wordWrap = false;
            s.padding = new RectOffset(0, 0, 0, 0);
            s.margin = new RectOffset(0, 0, 0, 0);
            return s;
        }

        private void DrawOutlinedText(Rect r, string text, GUIStyle style, Color color, int thickness)
        {
            Color prev = GUI.color;
            Color outline = new Color(0f, 0f, 0f, color.a);
            GUI.color = outline;
            for (int ox = -thickness; ox <= thickness; ox += thickness)
            {
                for (int oy = -thickness; oy <= thickness; oy += thickness)
                {
                    if (ox == 0 && oy == 0) continue;
                    GUI.Label(new Rect(r.x + ox, r.y + oy, r.width, r.height), text, style);
                }
            }
            GUI.color = color;
            GUI.Label(r, text, style);
            GUI.color = prev;
        }
    }
}
