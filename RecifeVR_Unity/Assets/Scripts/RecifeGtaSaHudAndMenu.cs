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
            Teleports = 7,
            ConfirmReset = 8,
            ConfirmQuit = 9
        }

        [Header("Preferências HUD & Vídeo (GTA SA)")]
        public bool hudEnabled = true;
        public RadarMode radarMode = RadarMode.MapaEIcones;
        [Range(0f, 1f)] public float sfxVolume = 0.80f;
        [Range(0f, 1f)] public float radioVolume = 0.50f; // Hook pronto para futuras rádios locais do Recife
        [Range(0f, 1f)] public float drawDistanceNorm = 0.85f;

        private RecifeVRPlayerController player;
        private readonly Stack<MenuPage> pageStack = new Stack<MenuPage>();
        private MenuPage currentPage = MenuPage.MainMenu;
        private int selectedIndex = 0;
        private int lastHoveredIndex = -1;

        // Texturas procedurais planas (Radar circular, anel, blip, pixel)
        private Texture2D whiteTex;
        private Texture2D radarCircleTex;
        private Texture2D radarRingTex;
        private Texture2D radarBlipTex;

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
            public Vector2 posXZ;
            public Color color;
            public LandmarkBlip(string l, float x, float z, Color c) { label = l; posXZ = new Vector2(x, z); color = c; }
        }

        private static readonly LandmarkBlip[] LANDMARKS = new LandmarkBlip[]
        {
            new LandmarkBlip("MZ",    2f,    0f, new Color(0.98f, 0.84f, 0.22f)), // Marco Zero
            new LandmarkBlip("TB",  259f,   15f, new Color(0.35f, 0.88f, 0.82f)), // Torre Brennand
            new LandmarkBlip("PD", -305f,    3f, new Color(0.28f, 0.62f, 0.98f)), // Porto Digital
            new LandmarkBlip("RM", -180f, -158f, new Color(0.95f, 0.28f, 0.24f)), // Rua da Moeda
            new LandmarkBlip("BJ",  -58f,  125f, new Color(0.95f, 0.58f, 0.22f)), // Bom Jesus
            new LandmarkBlip("PB", -308f,   87f, new Color(0.85f, 0.85f, 0.90f)), // Ponte Buarque
            new LandmarkBlip("PN", -180f, -120f, new Color(0.85f, 0.85f, 0.90f)), // Ponte Nassau
            // Ícones Ciano das Câmeras de Trânsito CTTU / Serttel (Estilo Watch Dogs) nos seus lugares reais no mapa!
            new LandmarkBlip("CAM",   0.2f,   21.5f, new Color(0.00f, 0.92f, 1.00f)), // CAMFT009 Marco Zero
            new LandmarkBlip("CAM", -150.1f,  45.9f, new Color(0.00f, 0.92f, 1.00f)), // CAM-LB14 Rio Branco
            new LandmarkBlip("CAM", -296.0f,  88.5f, new Color(0.00f, 0.92f, 1.00f)), // CTTU-AP01 Ponte Buarque x Apolo
            new LandmarkBlip("CAM",  -92.0f, 979.9f, new Color(0.00f, 0.92f, 1.00f)), // CAMFT008 Prefeitura
            new LandmarkBlip("CAM", -457.5f,-711.7f, new Color(0.00f, 0.92f, 1.00f))  // CAM-LB13 Cais Santa Rita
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
            Shader unlitCol = Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
            Shader unlitTex = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? unlitCol;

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

            // Blip quadrado com borda preta (estilo radar GTA SA)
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

            // Atualiza zona/rua e nome de veículo em jogo (PC e VR!)
            if (player.isGameActive)
            {
                UpdateZoneAndVehiclePopups();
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
                if (isVR) HandleVrAndGamepadMenuInputs();
                else
                {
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
                    string pedTag = player.isSwimming ? "NADO" : (isCapy ? (player.isQuadrupedMode ? "CAP4" : "CAP") : "PED");
                    string mTag = mIdx == 0 ? $"{pedTag}\n1A" : (mIdx == 1 ? $"{pedTag}\n3A" : (mIdx == 2 ? "CAR\n1A" : (mIdx == 3 ? "CAR\n3A" : "DEUS\nVOO")));
                    vrHudModeText.text = mTag;

                    // Nome do Bairro / Veículo com fade
                    string zOut = "";
                    if (vehicleFadeTimer > 0f && !string.IsNullOrEmpty(displayedVehicleName))
                        zOut += $"<color=#73C773>{displayedVehicleName}</color>\n";
                    if (zoneFadeTimer > 0f && !string.IsNullOrEmpty(displayedZoneName))
                        zOut += displayedZoneName;
                    vrHudZoneText.text = zOut;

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
            if (pos.x >= -295f && pos.x <= -32f && pos.z >= 5f && pos.z <= 92f) return "Avenida Rio Branco";
            if (pos.x < -210f && pos.z > -60f && pos.z < 340f) return "Cais do Apolo / Porto Digital";
            if (pos.x >= -95f && pos.x <= -20f && pos.z >= 70f && pos.z <= 220f) return "Rua do Bom Jesus";
            return "Bairro do Recife Antigo";
        }

        private void HandleMenuKeyboardAndMouseBack()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            var mouse = Mouse.current;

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
                else if (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                {
                    ActivateCurrentOption();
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

            // A. CANTO SUPERIOR DIREITO: Quadrado de Modo + Relógio HH:MM
            float iconSize = 66f;
            float marginR = 26f;
            float marginT = 20f;
            Rect iconBox = new Rect(sw - marginR - iconSize, marginT, iconSize, iconSize);

            // Caixa quadrada plana com borda preta espessa (estilo ícone de arma GTA SA)
            DrawSolidRect(new Rect(iconBox.x - 3, iconBox.y - 3, iconBox.width + 6, iconBox.height + 6), Color.black);
            DrawSolidRect(iconBox, new Color(0.08f, 0.11f, 0.15f, 0.85f));

            int modeIdx = player.GetExplorationModeIndex();
            bool isCapySkin = player.IsCapybaraSkinActive();
            string pedLabel = player.isSwimming ? "NADO" : (isCapySkin ? (player.isQuadrupedMode ? "CAP4" : "CAP") : "PED");
            string modeTag = modeIdx switch
            {
                0 => pedLabel,
                1 => pedLabel,
                2 => "CAR",
                3 => "CAR",
                _ => "DEUS"
            };
            string subTag = modeIdx switch
            {
                0 => "1A",
                1 => "3A",
                2 => "1A",
                3 => "3A",
                _ => "VOO"
            };

            GUIStyle iconTextStyle = MakeStyle(24, FontStyle.Bold, TextAnchor.MiddleCenter);
            DrawOutlinedText(new Rect(iconBox.x, iconBox.y + 4, iconBox.width, 40), modeTag, iconTextStyle, COL_TEXT_ACTIVE, 2);
            GUIStyle subStyle = MakeStyle(13, FontStyle.Bold, TextAnchor.LowerCenter);
            DrawOutlinedText(new Rect(iconBox.x, iconBox.y + 42, iconBox.width, 20), subTag, subStyle, COL_HUD_WHITE, 2);

            // Relógio HH:MM imediatamente à esquerda do quadrado (padrão GTA SA)
            var sun = RecifeSunSkyController.Instance;
            string clockStr = "17:45";
            string dayStr = "SEG  DIA 1";
            if (sun != null)
            {
                int hh = Mathf.FloorToInt(sun.timeOfDay) % 24;
                int mm = Mathf.FloorToInt((sun.timeOfDay - Mathf.FloorToInt(sun.timeOfDay)) * 60f);
                clockStr = $"{hh:D2}:{mm:D2}";
                string[] days = { "DOM", "SEG", "TER", "QUA", "QUI", "SEX", "SAB" };
                dayStr = $"{days[sun.dayOfWeekIndex % 7]}  DIA {sun.currentDayNumber}";
            }

            GUIStyle clockStyle = MakeStyle(34, FontStyle.Bold, TextAnchor.UpperRight);
            DrawOutlinedText(new Rect(iconBox.x - 165, marginT - 2, 150, 42), clockStr, clockStyle, COL_HUD_WHITE, 2);

            GUIStyle dayStyle = MakeStyle(14, FontStyle.Bold, TextAnchor.UpperRight);
            DrawOutlinedText(new Rect(iconBox.x - 165, marginT + 38, 150, 22), dayStr, dayStyle, COL_TEXT_IDLE, 2);

            // B. CANTO INFERIOR ESQUERDO: MINIMAPA / RADAR CIRCULAR (4px borda preta)
            if (radarMode != RadarMode.Desligado)
            {
                DrawCircularRadar(new Rect(28f, sh - 178f, 150f, 150f));
            }

            // C. CANTO INFERIOR DIREITO: Nome do Bairro/Rua e Veículo com fade automático
            if (vehicleFadeTimer > 0f && !string.IsNullOrEmpty(displayedVehicleName))
            {
                float a = Mathf.Clamp01(vehicleFadeTimer > 3.3f ? (3.8f - vehicleFadeTimer) * 2f : vehicleFadeTimer);
                GUIStyle vStyle = MakeStyle(24, FontStyle.BoldAndItalic, TextAnchor.LowerRight);
                DrawOutlinedText(new Rect(sw - 420f, sh - 92f, 392f, 34f), displayedVehicleName, vStyle, new Color(COL_VEH_GREEN.r, COL_VEH_GREEN.g, COL_VEH_GREEN.b, a), 2);
            }
            if (zoneFadeTimer > 0f && !string.IsNullOrEmpty(displayedZoneName))
            {
                float a = Mathf.Clamp01(zoneFadeTimer > 3.7f ? (4.2f - zoneFadeTimer) * 2f : zoneFadeTimer);
                GUIStyle zStyle = MakeStyle(30, FontStyle.BoldAndItalic, TextAnchor.LowerRight);
                DrawOutlinedText(new Rect(sw - 460f, sh - 56f, 432f, 40f), displayedZoneName, zStyle, new Color(COL_ZONE_GOLD.r, COL_ZONE_GOLD.g, COL_ZONE_GOLD.b, a), 2);
            }
        }

        private void DrawCircularRadar(Rect r)
        {
            // Fundo circular (Mapa+Ícones ou só aro translúcido)
            GUI.DrawTexture(r, radarMode == RadarMode.MapaEIcones ? radarCircleTex : radarRingTex);

            Vector2 center = r.center;
            float radius = (r.width * 0.5f) - 10f;
            float worldRange = 360f; // Alcance visível no radar em metros
            float playerYawRad = (player.cameraTransform != null ? player.cameraTransform.eulerAngles.y : player.transform.eulerAngles.y) * Mathf.Deg2Rad;
            float cosY = Mathf.Cos(playerYawRad);
            float sinY = Mathf.Sin(playerYawRad);

            Vector2 pPos = new Vector2(player.transform.position.x, player.transform.position.z);

            // Desenha silhueta estilizada da Ilha no modo MapaEIcones
            if (radarMode == RadarMode.MapaEIcones)
            {
                // Bloco aproximado da Ilha do Recife centralizado em (-110, 80) girando com a câmera
                Vector2 relIsland = new Vector2(-110f, 80f) - pPos;
                Vector2 rotIsl = new Vector2(relIsland.x * cosY - relIsland.y * sinY, relIsland.x * sinY + relIsland.y * cosY);
                Vector2 islPx = center + new Vector2(rotIsl.x, -rotIsl.y) / worldRange * radius;
                float islW = (240f / worldRange) * radius;
                float islH = (420f / worldRange) * radius;
                // Apenas um marcador discreto de terra sob os blips dentro do raio
                Vector2 clamped = center + Vector2.ClampMagnitude(islPx - center, radius * 0.55f);
                DrawSolidRect(new Rect(clamped.x - islW * 0.25f, clamped.y - islH * 0.18f, islW * 0.5f, islH * 0.36f), new Color(0.32f, 0.36f, 0.34f, 0.45f));
            }

            // Blips dos marcos históricos (giram com a câmera e travam na borda circular!)
            for (int i = 0; i < LANDMARKS.Length; i++)
            {
                Vector2 delta = LANDMARKS[i].posXZ - pPos;
                float rx = delta.x * cosY - delta.y * sinY;
                float rz = delta.x * sinY + delta.y * cosY;
                Vector2 offsetPx = new Vector2(rx, -rz) / worldRange * radius;
                if (offsetPx.magnitude > radius - 4f)
                    offsetPx = offsetPx.normalized * (radius - 4f);

                Vector2 bp = center + offsetPx;
                Color prev = GUI.color;
                GUI.color = LANDMARKS[i].color;
                GUI.DrawTexture(new Rect(bp.x - 5f, bp.y - 5f, 10f, 10f), radarBlipTex);
                GUI.color = prev;
            }

            // Indicador de Norte (N) travado na borda do radar (clássico GTA SA!)
            Vector2 nOff = new Vector2(-sinY, -cosY) * (radius + 1f);
            Vector2 nPos = center + nOff;
            DrawSolidRect(new Rect(nPos.x - 8, nPos.y - 8, 16, 16), Color.black);
            GUIStyle nStyle = MakeStyle(11, FontStyle.Bold, TextAnchor.MiddleCenter);
            GUI.color = Color.white;
            GUI.Label(new Rect(nPos.x - 8, nPos.y - 8, 16, 16), "N", nStyle);

            // Jogador fixo no centro do radar
            DrawSolidRect(new Rect(center.x - 5, center.y - 5, 10, 10), Color.black);
            DrawSolidRect(new Rect(center.x - 3, center.y - 3, 6, 6), Color.white);
        }

        // -------------------------------------------------------------------------
        // 2. MENU DE PAUSA EM PILHA (PADRÃO GTA SAN ANDREAS PC)
        // -------------------------------------------------------------------------
        private void DrawPauseMenu()
        {
            float sw = Screen.width;
            float sh = Screen.height;

            // Fundo tela inteira preto plano (#000000 90%), sem blur e sem caixas arredondadas
            DrawSolidRect(new Rect(0, 0, sw, sh), COL_BG_PAUSE);

            // Topo Esquerdo: Título grande estilo Pricedown (caixa alta + contorno preto espesso)
            GUIStyle titleStyle = MakeStyle(44, FontStyle.Bold, TextAnchor.UpperLeft);
            DrawOutlinedText(new Rect(72f, 44f, sw - 144f, 60f), GetPageTitle(currentPage), titleStyle, COL_TITLE, 3);

            // Linha horizontal sutil abaixo do título
            DrawSolidRect(new Rect(72f, 106f, sw - 144f, 2f), new Color(0.42f, 0.56f, 0.62f, 0.55f));

            // Conteúdo da tela atual
            float startY = 148f;
            float rowH = 44f;
            float leftX = 96f;
            float rightX = sw - 96f;
            Vector2 mousePos = Event.current.mousePosition;
            bool leftClick = (Event.current.type == EventType.MouseDown && Event.current.button == 0);

            int itemCount = GetCurrentPageItemCount();
            if (selectedIndex >= itemCount) selectedIndex = Mathf.Max(0, itemCount - 1);

            for (int i = 0; i < itemCount; i++)
            {
                Rect rowRect = new Rect(leftX, startY + i * rowH, rightX - leftX, rowH - 4f);
                bool hovered = rowRect.Contains(mousePos);
                if (hovered && i != selectedIndex)
                {
                    selectedIndex = i;
                    if (lastHoveredIndex != i) { lastHoveredIndex = i; PlaySfx(sfxMove); }
                }

                bool active = (i == selectedIndex);
                Color textCol = active ? COL_TEXT_ACTIVE : COL_TEXT_IDLE;

                GetRowInfo(i, out string label, out string valueStr, out bool isBar, out float barNorm);

                GUIStyle rowStyle = MakeStyle(24, FontStyle.Bold, TextAnchor.MiddleLeft);
                DrawOutlinedText(new Rect(rowRect.x, rowRect.y, rowRect.width * 0.56f, rowRect.height), label, rowStyle, textCol, 2);

                if (isBar)
                {
                    float barW = 240f;
                    Rect barRect = new Rect(rightX - barW, rowRect.y + 8f, barW, 24f);
                    DrawSegmentedBar16(barRect, barNorm, active);
                    if (!string.IsNullOrEmpty(valueStr))
                    {
                        GUIStyle valStyle = MakeStyle(18, FontStyle.Bold, TextAnchor.MiddleRight);
                        DrawOutlinedText(new Rect(barRect.x - 125f, rowRect.y, 115f, rowRect.height), valueStr, valStyle, textCol, 2);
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
                    GUIStyle valStyle = MakeStyle(22, FontStyle.Bold, TextAnchor.MiddleRight);
                    DrawOutlinedText(new Rect(rowRect.x + rowRect.width * 0.52f, rowRect.y, rowRect.width * 0.48f, rowRect.height), valueStr, valStyle, textCol, 2);
                }

                if (leftClick && hovered && !isBar)
                {
                    selectedIndex = i;
                    ActivateCurrentOption();
                    Event.current.Use();
                }
            }

            // Rodapé limpo estilo GTA SA: BACK no canto inferior esquerdo + dicas discretas à direita
            Rect backRect = new Rect(72f, sh - 66f, 200f, 38f);
            bool backHover = backRect.Contains(mousePos);
            GUIStyle backStyle = MakeStyle(22, FontStyle.Bold, TextAnchor.MiddleLeft);
            string backLabel = (currentPage == MenuPage.MainMenu) ? "ESC  CONTINUAR" : "VOLTAR";
            DrawOutlinedText(backRect, backLabel, backStyle, backHover ? COL_TEXT_ACTIVE : COL_TEXT_IDLE, 2);
            if (leftClick && backHover)
            {
                PopPageOrResume();
                Event.current.Use();
            }

            GUIStyle hintStyle = MakeStyle(14, FontStyle.Normal, TextAnchor.MiddleRight);
            DrawOutlinedText(new Rect(sw - 620f, sh - 60f, 548f, 30f),
                "SETAS / MOUSE: NAVEGAR   |   ENTER / CLIQUE: SELECIONAR   |   ESC / BOTAO DIR: VOLTAR",
                hintStyle, new Color(0.55f, 0.58f, 0.62f, 1f), 1);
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

        private string GetPageTitle(MenuPage p) => p switch
        {
            MenuPage.MainMenu => "RECIFE MARCO ZERO  —  MENU PRINCIPAL",
            MenuPage.Options => "OPCOES",
            MenuPage.Controls => "CONFIGURACAO DE CONTROLES",
            MenuPage.ClimateSun => "CLIMA E HORA DO SOL",
            MenuPage.DisplayHud => "VIDEO E HUD",
            MenuPage.Audio => "CONFIGURACAO DE AUDIO",
            MenuPage.CityExplore => "CIDADE E EXPLORACAO",
            MenuPage.Teleports => "TELEPORTES  —  ILHA DO RECIFE",
            MenuPage.ConfirmReset => "REINICIAR NO MARCO ZERO?",
            MenuPage.ConfirmQuit => "SAIR DO JOGO?",
            _ => "MENU"
        };

        private int GetCurrentPageItemCount() => currentPage switch
        {
            MenuPage.MainMenu => 8,
            MenuPage.Options => 6,
            MenuPage.Controls => 5,
            MenuPage.ClimateSun => 7,
            MenuPage.DisplayHud => 6,
            MenuPage.Audio => 3,
            MenuPage.CityExplore => 7,
            MenuPage.Teleports => 8,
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
                case MenuPage.MainMenu:
                    string[] mainItems = {
                        "CONTINUAR",
                        "MODO DE EXPLORACAO",
                        "SKIN DO PERSONAGEM (TECLA K)",
                        "TELEPORTES RAPIDOS (MAPA)",
                        "CAMERAS CTTU AO VIVO (TECLA C)",
                        "OPCOES",
                        "REINICIAR NO MARCO ZERO",
                        "SAIR DO JOGO"
                    };
                    label = mainItems[idx];
                    if (idx == 1) val = GetModeLabel(player.GetExplorationModeIndex());
                    else if (idx == 2) val = player.GetCurrentSkinLabel();
                    else if (idx == 4) val = "SERTTEL RECIFE";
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

                case MenuPage.Teleports:
                    string[] tps = {
                        "1. MARCO ZERO / ROSA DOS VENTOS",
                        "2. TORRE DE CRISTAL DE BRENNAND",
                        "3. RUA DA MOEDA (BARES)",
                        "4. PORTO DIGITAL 222 (BANDEPE)",
                        "5. AV. RIO BRANCO / BANCO DO BRASIL",
                        "6. RUA DO BOM JESUS",
                        "7. PONTE BUARQUE DE MACEDO",
                        "VOLTAR"
                    };
                    label = tps[idx];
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
            _ => "VOANDO (MODO DEUS)"
        };

        private void AdjustCurrentOption(int dir)
        {
            float step = 1f / 16f;
            var sun = RecifeSunSkyController.Instance;

            switch (currentPage)
            {
                case MenuPage.MainMenu:
                    if (selectedIndex == 1) { player.SetExplorationModeIndex(player.GetExplorationModeIndex() + dir); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 2) { player.CyclePlayerSkin(); PlaySfx(sfxSelect); }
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
                case MenuPage.MainMenu:
                    if (selectedIndex == 0) { PlaySfx(sfxSelect); player.ResumeGame(); }
                    else if (selectedIndex == 1) { player.SetExplorationModeIndex(player.GetExplorationModeIndex() + 1); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 2) { player.CyclePlayerSkin(); PlaySfx(sfxSelect); }
                    else if (selectedIndex == 3) PushPage(MenuPage.Teleports);
                    else if (selectedIndex == 4)
                    {
                        PlaySfx(sfxSelect);
                        player.ResumeGame();
                        var cttu = RecifeCttuLiveCameras.Instance ?? FindFirstObjectByType<RecifeCttuLiveCameras>();
                        if (cttu != null) cttu.OpenMonitorFromMenu();
                    }
                    else if (selectedIndex == 5) PushPage(MenuPage.Options);
                    else if (selectedIndex == 6) PushPage(MenuPage.ConfirmReset);
                    else if (selectedIndex == 7) PushPage(MenuPage.ConfirmQuit);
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

                case MenuPage.Teleports:
                    if (selectedIndex == 7) { PopPageOrResume(); break; }
                    PlaySfx(sfxSelect);
                    if (selectedIndex == 0) player.TeleportTo(new Vector3(16f, 0.5f, -6f), -32f);
                    else if (selectedIndex == 1) player.TeleportTo(new Vector3(250f, 2.5f, -6f), 22f);
                    else if (selectedIndex == 2) player.TeleportTo(new Vector3(-235f, 0.5f, -163.5f), 82f);
                    else if (selectedIndex == 3) player.TeleportTo(new Vector3(-305.16f, 1.0f, 2.93f), -90f);
                    else if (selectedIndex == 4) player.TeleportTo(new Vector3(-243f, 1.0f, 46f), -90f);
                    else if (selectedIndex == 5) player.TeleportTo(new Vector3(-60f, 1.0f, 120f), 20f);
                    else if (selectedIndex == 6) player.TeleportTo(new Vector3(-297f, 3.5f, 75f), 135f);
                    player.ResumeGame();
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
