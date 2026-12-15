using UnityEngine;
using System.Collections;
using System.Collections.Generic;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
#endif
using UnityEngine.XR;
using InputDevice = UnityEngine.XR.InputDevice;
using CommonUsages = UnityEngine.XR.CommonUsages;
using InputDevices = UnityEngine.XR.InputDevices;

namespace RecifeVR
{
    /// <summary>
    /// Controlador VR 360° Imersivo Definitivo para Meta Quest 3S, Controle Xbox One S e PC.
    /// - Rastreamento 6DOF Real 360°: HMD tracking contínuo via OpenXR + Failsafe direto via XRNode.CenterEye.
    /// - Menu Inicial 3D "Head-Locked Suave" (onde o usuário olha, o menu acompanha suavemente a ~1.7m).
    /// - Suporte Nativo Completo ao Controle Xbox One S (Bluetooth e USB).
    /// - Botão "SELECT / VIEW" do Xbox (ou Menu do Quest / Esc do PC) para retornar imediatamente ao Menu Inicial.
    /// - 3 Modos de Exploração 1:1: Pedestre (Caminhada/Corrida), Carro Urbano (65 km/h) e Vôo Livre (Drone 360°).
    /// - Câmeras: 1ª Pessoa 1:1 e 3ª Pessoa Orbital com Avatar Humano 3D ou Chassi do Veículo.
    /// - Teleportes Rápidos para todos os marcos históricos e culturais de Recife Antigo.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class RecifeVRPlayerController : MonoBehaviour
    {
        public static RecifeVRPlayerController Instance { get; private set; }

        public enum LocomotionMode
        {
            Pedestre_1aPessoa_1_70m = 0,
            Veiculo_Urbano_Recife = 1,
            Modo_Voo_Drone_360 = 2
        }

        public enum ActiveVehicleType
        {
            Car = 0,
            Moto = 1,
            Bicycle = 2,
            ElectricScooter = 3
        }

        public enum MenuState
        {
            StartMenu = 0,
            InGame = 1,
            SettingsMenu = 2,
            TeleportMenu = 3
        }

        public enum InputControlScheme
        {
            Auto_Detectar = 0,
            Joystick_VR_Xbox = 1,
            Mouse_E_Teclado = 2
        }

        public enum PlayerSkin
        {
            Humano_1_75m = 0,
            Capivara_Carpincho_LowPoly = 1,
            Capivara_Em_Pe_0_82m = 2,
            Tralalero_Tralala = 3
        }

        [Header("Estado do Jogo e Menus")]
        public MenuState currentMenuState = MenuState.StartMenu;
        public bool isGameActive = false;

        [Header("Esquema de Controle")]
        public InputControlScheme controlScheme = InputControlScheme.Auto_Detectar;
        public bool mouseLookLocked = false;

        [Header("Modos, Câmeras e Skins")]
        public LocomotionMode currentMode = LocomotionMode.Pedestre_1aPessoa_1_70m;
        public ActiveVehicleType activeVehicleType = ActiveVehicleType.Car;
        public bool isThirdPerson = false;
        public PlayerSkin currentSkin = PlayerSkin.Humano_1_75m;
        public bool isQuadrupedMode = false;
        public bool isSwimming = false;

        [Header("Pedestre 1:1 & Capivara em Pé (0.82m) / Quadrúpede")]
        public float humanEyeHeight = 1.70f;
        public float capybaraStandingHeight = 0.82f;
        public float capybaraEyeHeight = 0.72f;
        public float capybaraQuadEyeHeight = 0.48f;
        public float walkSpeed = 3.6f;
        public float sprintSpeed = 8.0f;
        public float quadWalkSpeed = 4.6f;
        public float quadSprintSpeed = 11.2f;
        public float swimSpeed = 4.2f;
        public float fastSwimSpeed = 7.2f;
        public float jumpForce = 4.2f;

        [Header("Carro Urbano 1:1")]
        public float vehicleDriverEyeHeight = 1.35f;
        public float vehicleMaxSpeed = 18.0f; // ~65 km/h
        public float vehicleAcceleration = 10.0f;
        public float vehicleBrakeDecel = 16.0f;
        public float vehicleTurnSpeed = 72.0f;
        private float currentVehicleSpeed = 0f;

        [Header("Modo Vôo / Drone 360°")]
        public float flightBaseSpeed = 16.0f;
        public float flightTurboSpeed = 38.0f;
        public float flightVerticalSpeed = 12.0f;
        private float currentFlightSpeed = 0f;

        [Header("Configurações de Giro e Conforto")]
        public float vrTurnSpeed = 85.0f;
        public float mouseSensitivity = 0.16f;
        public bool invertMouseY = false;
        public bool snapTurnEnabled = false;
        public float snapTurnAngle = 45.0f;
        private float snapTurnCooldown = 0f;

        [Header("Estrutura da Câmera 6DOF")]
        public Transform cameraRigOffset;
        public Transform cameraTransform;

        [Header("Visuais Tridimensionais & Skins")]
        public GameObject humanAvatarVisual;
        public GameObject capybaraLowPolyVisual;
        public Animator capybaraLowPolyAnimator;
        public GameObject capybaraAvatarVisual;
        public Animator capybaraAnimator;
        public GameObject tralaleroAvatarVisual;
        public Animator tralaleroAnimator;
        public GameObject vehicleVisualRoot;
        public GameObject vehicleInteriorRoot;
        public GameObject motoVisualRoot;
        public GameObject bicycleVisualRoot;
        public GameObject scooterVisualRoot;
        private Transform steeringWheelTransform;
        private float currentSteerAngle = 0f;
        private float currentTwoWheelerRoll = 0f;
        private float wheelSpinAngle = 0f;

        private Transform motoChassisPivot, motoFrontWheel, motoRearWheel, motoHandlebarPivot;
        private Transform bikeFrontWheel, bikeRearWheel, bikePedalCrank, bikeHandlebarPivot;
        private Transform scootFrontWheel, scootRearWheel, scootHandlebarPivot;
        private Material motoTankMat, bikeFrameMat, carBodyMat;
        private string currentHijackPrompt = "";

        // Ossos do Tralalero Tralala para mira da pistola, nado, mordida e pilotagem visível na moto/bike
        public Transform tralaArmRPublic => tralaArmR;
        public Transform tralaHeadPublic => tralaHead;
        private Transform tralaBody, tralaHead, tralaBlade, tralaArmL, tralaArmR, tralaLegL, tralaLegR, tralaTail1, tralaTail2, tralaTail3;
        private float tralaBiteTimer = 0f;
        private float tralaBiteCooldown = 0f;
        private bool tralaRtLatched = false;
        private bool tralaVrGripLatched = false;
        private AudioClip tralaBiteClip;

        // Estado de animação em tempo real (Idle / Walk / Run / Jump + rotação 3ª pessoa)
        private float currentAnimSpeedParam = 0f;
        private float targetAnimSpeedParam = 0f;
        private float avatarLocalYaw = 0f;
        public Transform humanArmRPublic => humanArmR;
        private Transform humanLegL, humanLegR, humanArmL, humanArmR, humanHead;
        private float humanWalkCyclePhase = 0f;

        // Estado de Colisão de Carro, Atropelamento do Jogador e Tremor de Câmera
        private Vector3 carCrashKnockbackVel = Vector3.zero;
        private Vector3 pedestrianKnockbackVel = Vector3.zero;
        private float cameraShakeTimer = 0f;
        private float crashCooldownTimer = 0f;
        private float swimRippleTimer = 0f;

        [Header("Menu Inicial 3D Head-Locked")]
        public GameObject headLockedMenuRoot;
        public TextMesh menuTitleText;
        public TextMesh menuItemsText;
        public TextMesh menuHintsText;
        public float menuDistance = 1.75f;
        public float menuFollowSpeed = 4.5f;

        [Header("Inspeção de Edifícios")]
        public RecifeBuildingMetadata selectedBuilding;

        private CharacterController cc;
        private float verticalVelocity = 0f;
        private float pitch = 0f;
        private float thirdPersonDistance = 4.2f;
        private float thirdPersonHeight = 2.4f;

        // Controle de seleção no menu
        private int selectedMenuIndex = 0;
        private int settingsMenuIndex = 0;
        private int teleportMenuIndex = 0;
        private const int SETTINGS_OPTIONS_COUNT = 8;
        private const int TELEPORT_OPTIONS_COUNT = 8;

        private readonly string[] startMenuOptions = new string[]
        {
            "JOGAR / EXPLORAR ILHA DO RECIFE 1:1",
            "MODO EDITOR CREATIVE (VARINHA MÁGICA + 3D)",
            "HORA DO JOGO / POSIÇÃO DO SOL",
            "CONTROLE (JOYSTICK VR ↔ MOUSE E TECLADO)",
            "MODO LOCOMOÇÃO (PEDESTRE / CARRO / VOO)",
            "CÂMERA (1ª PESSOA ↔ 3ª PESSOA)",
            "MODOS DE CINEMA & TRÂNSITO",
            "TELEPORTES RÁPIDOS (7 MARCOS)",
            "CONFIGURAÇÕES COMPLETAS (SOL, CONTROLE, VR)",
            "RESETAR POSIÇÃO NO MARCO ZERO"
        };

        // Debounces
        private bool vrBtnALatched = false;
        private bool vrBtnBLatched = false;
        private bool vrBtnYLatched = false;
        private bool vrBtnXLatched = false;
        private bool dpadUpLatched = false;
        private bool dpadDownLatched = false;
        private bool dpadLeftLatched = false;
        private bool dpadRightLatched = false;
        private bool vrLeftGripLatched = false;
        private float eKeyHoldTimer = 0f;

        // Estado de escorregão/queda em acúmulo de lixo e prompt contextual do ecossistema/revitalização
        private float slipFallTimer = 0f;
        private float currentPlanarSpeed = 0f;
        private string currentContextInteractionPrompt = "";
        public bool IsSlipping => slipFallTimer > 0f;
        public float CurrentPlanarSpeed => currentPlanarSpeed;

        void Awake()
        {
            if (Instance == null) Instance = this;
            cc = GetComponent<CharacterController>();
            if (cc != null)
            {
                cc.height = 1.80f;
                cc.center = new Vector3(0f, 0.90f, 0f);
                cc.radius = 0.38f;
                cc.stepOffset = 0.28f;
                cc.slopeLimit = 45f;
            }

            // Failsafe: garante Transição GTA V e HUD/Menu GTA San Andreas (Modo Editor removido conforme solicitado)
            if (GetComponent<RecifeGTACameraTransition>() == null && RecifeGTACameraTransition.Instance == null)
                gameObject.AddComponent<RecifeGTACameraTransition>();
            if (GetComponent<RecifeGtaSaHudAndMenu>() == null && RecifeGtaSaHudAndMenu.Instance == null)
                gameObject.AddComponent<RecifeGtaSaHudAndMenu>();
            var oldEditor = GetComponent<RecifeCreativeEditor>();
            if (oldEditor != null) oldEditor.enabled = false;

            SetupCameraRig();
            SetupHumanAvatarVisual();
            SetupCapybaraAvatarLookup();
            SetupTralaleroAvatarLookup();
            SetupVehicleVisual();
            SetupHeadLockedMenu();
            UpdateVisualsAndCamera();

            // Começa no Menu Inicial conforme solicitado pelo usuário
            ShowStartMenu();
        }

        private void SetupCameraRig()
        {
            if (cameraTransform == null)
            {
                Camera cam = GetComponentInChildren<Camera>();
                if (cam == null)
                {
                    GameObject camObj = new GameObject("Main Camera");
                    camObj.tag = "MainCamera";
                    cam = camObj.AddComponent<Camera>();
                    camObj.AddComponent<AudioListener>();
                }
                cameraTransform = cam.transform;
            }
            Camera mainCamComp = cameraTransform != null ? cameraTransform.GetComponent<Camera>() : null;
            if (mainCamComp != null)
            {
                // Evita cortar paredes externas de prédios quando o jogador encosta na fachada!
                mainCamComp.nearClipPlane = 0.08f;
            }

            Camera actualCam = cameraTransform.GetComponent<Camera>();
            if (actualCam != null)
            {
                actualCam.nearClipPlane = 0.05f;
                actualCam.farClipPlane = 3000f;
            }

            if (cameraRigOffset == null)
            {
                Transform parent = cameraTransform.parent;
                if (parent != null && parent != transform)
                {
                    cameraRigOffset = parent;
                }
                else
                {
                    GameObject rigObj = new GameObject("CameraRig_Offset");
                    rigObj.transform.SetParent(transform, false);
                    rigObj.transform.localPosition = new Vector3(0f, humanEyeHeight, 0f);
                    cameraRigOffset = rigObj.transform;
                    cameraTransform.SetParent(cameraRigOffset, false);
                    cameraTransform.localPosition = Vector3.zero;
                    cameraTransform.localRotation = Quaternion.identity;
                }
            }

#if ENABLE_INPUT_SYSTEM
            var tpd = cameraTransform.GetComponent<TrackedPoseDriver>();
            if (tpd == null)
            {
                tpd = cameraTransform.gameObject.AddComponent<TrackedPoseDriver>();
            }
            tpd.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
            tpd.positionAction = new InputAction("HMDPos", binding: "<XRHMD>/centerEyePosition");
            tpd.rotationAction = new InputAction("HMDRot", binding: "<XRHMD>/centerEyeRotation");
            bool xrOn = UnityEngine.XR.XRSettings.isDeviceActive;
            tpd.enabled = xrOn;
            if (xrOn)
            {
                tpd.positionAction.Enable();
                tpd.rotationAction.Enable();
            }
#endif
        }

        private void SetupHeadLockedMenu()
        {
            if (headLockedMenuRoot != null) return;

            Transform existing = transform.Find("HeadLocked_Start_Menu_VR");
            if (existing != null)
            {
                headLockedMenuRoot = existing.gameObject;
                return;
            }

            headLockedMenuRoot = new GameObject("HeadLocked_Start_Menu_VR");
            headLockedMenuRoot.transform.SetParent(null); // World space para suavização
            headLockedMenuRoot.transform.position = transform.position + transform.forward * menuDistance + Vector3.up * 1.5f;
            headLockedMenuRoot.transform.rotation = transform.rotation;

            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            // Placa de fundo de vidro Midnight (espaçosa para o texto no VR)
            GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bg.name = "Menu_Placa_Fundo";
            bg.transform.SetParent(headLockedMenuRoot.transform, false);
            bg.transform.localPosition = Vector3.zero;
            bg.transform.localScale = new Vector3(2.45f, 1.50f, 0.035f);
            Destroy(bg.GetComponent<Collider>());
            var bgr = bg.GetComponent<Renderer>();
            if (bgr != null)
            {
                Material m = new Material(s);
                m.color = new Color(0.03f, 0.06f, 0.12f, 0.96f);
                bgr.sharedMaterial = m;
            }

            // Friso superior dourado / ciano Recife
            GameObject topBar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            topBar.name = "Menu_Barra_Dourada";
            topBar.transform.SetParent(headLockedMenuRoot.transform, false);
            topBar.transform.localPosition = new Vector3(0f, 0.76f, 0.01f);
            topBar.transform.localScale = new Vector3(2.47f, 0.04f, 0.05f);
            Destroy(topBar.GetComponent<Collider>());
            var tbr = topBar.GetComponent<Renderer>();
            if (tbr != null)
            {
                Material mt = new Material(s);
                mt.color = new Color(0.92f, 0.76f, 0.28f); // Dourado Sol de Recife
                tbr.sharedMaterial = mt;
            }

            // Título
            GameObject titleObj = new GameObject("Menu_Title_Text");
            titleObj.transform.SetParent(headLockedMenuRoot.transform, false);
            titleObj.transform.localPosition = new Vector3(0f, 0.56f, -0.03f);
            titleObj.transform.localScale = Vector3.one * 0.030f;
            menuTitleText = titleObj.AddComponent<TextMesh>();
            menuTitleText.alignment = TextAlignment.Center;
            menuTitleText.anchor = TextAnchor.MiddleCenter;
            menuTitleText.fontSize = 26;
            menuTitleText.fontStyle = FontStyle.Bold;
            menuTitleText.color = new Color(0.95f, 0.85f, 0.40f);

            // Itens de Opção
            GameObject itemsObj = new GameObject("Menu_Items_Text");
            itemsObj.transform.SetParent(headLockedMenuRoot.transform, false);
            itemsObj.transform.localPosition = new Vector3(0f, 0.04f, -0.03f);
            itemsObj.transform.localScale = Vector3.one * 0.020f;
            menuItemsText = itemsObj.AddComponent<TextMesh>();
            menuItemsText.alignment = TextAlignment.Center;
            menuItemsText.anchor = TextAnchor.MiddleCenter;
            menuItemsText.fontSize = 22;
            menuItemsText.color = Color.white;

            // Dicas de Comando (Xbox One S / Quest)
            GameObject hintsObj = new GameObject("Menu_Hints_Text");
            hintsObj.transform.SetParent(headLockedMenuRoot.transform, false);
            hintsObj.transform.localPosition = new Vector3(0f, -0.56f, -0.03f);
            hintsObj.transform.localScale = Vector3.one * 0.017f;
            menuHintsText = hintsObj.AddComponent<TextMesh>();
            menuHintsText.alignment = TextAlignment.Center;
            menuHintsText.anchor = TextAnchor.MiddleCenter;
            menuHintsText.fontSize = 18;
            menuHintsText.color = new Color(0.70f, 0.88f, 1.0f);

            UpdateMenuDisplay();
        }

        private void SetupHumanAvatarVisual()
        {
            if (humanAvatarVisual == null)
            {
                Transform existing = transform.Find("Avatar_Humano_3D");
                if (existing != null) humanAvatarVisual = existing.gameObject;
            }

            if (humanAvatarVisual == null)
            {
                humanAvatarVisual = new GameObject("Avatar_Humano_3D");
                humanAvatarVisual.transform.SetParent(transform, false);
                humanAvatarVisual.transform.localPosition = Vector3.zero;

                Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Material mShirt = new Material(s) { color = new Color(0.12f, 0.45f, 0.78f) };
                Material mSkin = new Material(s) { color = new Color(0.85f, 0.68f, 0.54f) };
                Material mPants = new Material(s) { color = new Color(0.18f, 0.20f, 0.25f) };

                // Tronco (1.75m total height)
                MakeCarPart(humanAvatarVisual.transform, "Avatar_Torso", PrimitiveType.Cube, new Vector3(0f, 1.16f, 0f), new Vector3(0.46f, 0.62f, 0.26f), mShirt);
                // Cabeça
                humanHead = MakeCarPart(humanAvatarVisual.transform, "Avatar_Cabeca", PrimitiveType.Sphere, new Vector3(0f, 1.62f, 0f), new Vector3(0.26f, 0.30f, 0.26f), mSkin).transform;

                // Pivôs articulados para braços e pernas (animação de caminhada em 3ª pessoa)
                humanLegL = new GameObject("Pivot_Perna_Esq").transform;
                humanLegL.SetParent(humanAvatarVisual.transform, false);
                humanLegL.localPosition = new Vector3(-0.13f, 0.85f, 0f);
                MakeCarPart(humanLegL, "Perna_Esq", PrimitiveType.Cube, new Vector3(0f, -0.42f, 0f), new Vector3(0.19f, 0.85f, 0.22f), mPants);

                humanLegR = new GameObject("Pivot_Perna_Dir").transform;
                humanLegR.SetParent(humanAvatarVisual.transform, false);
                humanLegR.localPosition = new Vector3(0.13f, 0.85f, 0f);
                MakeCarPart(humanLegR, "Perna_Dir", PrimitiveType.Cube, new Vector3(0f, -0.42f, 0f), new Vector3(0.19f, 0.85f, 0.22f), mPants);

                humanArmL = new GameObject("Pivot_Braco_Esq").transform;
                humanArmL.SetParent(humanAvatarVisual.transform, false);
                humanArmL.localPosition = new Vector3(-0.31f, 1.42f, 0f);
                MakeCarPart(humanArmL, "Braco_Esq", PrimitiveType.Cube, new Vector3(0f, -0.30f, 0f), new Vector3(0.14f, 0.60f, 0.16f), mSkin);

                humanArmR = new GameObject("Pivot_Braco_Dir").transform;
                humanArmR.SetParent(humanAvatarVisual.transform, false);
                humanArmR.localPosition = new Vector3(0.31f, 1.42f, 0f);
                MakeCarPart(humanArmR, "Braco_Dir", PrimitiveType.Cube, new Vector3(0f, -0.30f, 0f), new Vector3(0.14f, 0.60f, 0.16f), mSkin);
            }
            else
            {
                humanHead = humanAvatarVisual.transform.Find("Avatar_Cabeca");
                humanLegL = humanAvatarVisual.transform.Find("Pivot_Perna_Esq");
                humanLegR = humanAvatarVisual.transform.Find("Pivot_Perna_Dir");
                humanArmL = humanAvatarVisual.transform.Find("Pivot_Braco_Esq");
                humanArmR = humanAvatarVisual.transform.Find("Pivot_Braco_Dir");
            }
        }

        private void SetupCapybaraAvatarLookup()
        {
            if (capybaraLowPolyVisual == null)
            {
                Transform exLp = transform.Find("Avatar_Carpincho_LowPoly_3D");
                if (exLp != null) capybaraLowPolyVisual = exLp.gameObject;
            }
            if (capybaraLowPolyVisual != null && capybaraLowPolyAnimator == null)
                capybaraLowPolyAnimator = capybaraLowPolyVisual.GetComponentInChildren<Animator>(true);
            if (capybaraLowPolyAnimator != null)
            {
                capybaraLowPolyAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                capybaraLowPolyAnimator.applyRootMotion = false;
            }

            if (capybaraAvatarVisual == null)
            {
                Transform existing = transform.Find("Avatar_Capivara_3D");
                if (existing != null) capybaraAvatarVisual = existing.gameObject;
            }
            if (capybaraAvatarVisual != null && capybaraAnimator == null)
            {
                capybaraAnimator = capybaraAvatarVisual.GetComponentInChildren<Animator>(true);
            }
            if (capybaraAnimator != null)
            {
                capybaraAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                capybaraAnimator.applyRootMotion = false;
            }
        }

        private void SetupTralaleroAvatarLookup()
        {
            if (tralaleroAvatarVisual == null)
            {
                Transform existing = transform.Find("Avatar_Tralalero_3D");
                if (existing != null) tralaleroAvatarVisual = existing.gameObject;
            }
            if (tralaleroAvatarVisual != null)
            {
                if (tralaleroAnimator == null)
                    tralaleroAnimator = tralaleroAvatarVisual.GetComponentInChildren<Animator>(true);
                if (tralaleroAnimator != null)
                {
                    tralaleroAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    tralaleroAnimator.applyRootMotion = false;
                }
                foreach (var tr in tralaleroAvatarVisual.GetComponentsInChildren<Transform>(true))
                {
                    switch (tr.name)
                    {
                        case "body": tralaBody = tr; break;
                        case "head": tralaHead = tr; break;
                        case "blade": tralaBlade = tr; break;
                        case "arm1.L": tralaArmL = tr; break;
                        case "arm1.R": tralaArmR = tr; break;
                        case "leg1.L": tralaLegL = tr; break;
                        case "leg1.R": tralaLegR = tr; break;
                        case "tail1": tralaTail1 = tr; break;
                        case "tail2": tralaTail2 = tr; break;
                        case "tail3": tralaTail3 = tr; break;
                    }
                }
            }
        }

        public bool IsCapybaraSkinActive()
        {
            return currentSkin == PlayerSkin.Capivara_Carpincho_LowPoly
                || currentSkin == PlayerSkin.Capivara_Em_Pe_0_82m;
        }

        public bool IsTralaleroSkinActive()
        {
            return currentSkin == PlayerSkin.Tralalero_Tralala && tralaleroAvatarVisual != null;
        }

        public GameObject GetActiveCapybaraVisual()
        {
            if (currentSkin == PlayerSkin.Capivara_Carpincho_LowPoly && capybaraLowPolyVisual != null)
                return capybaraLowPolyVisual;
            if (currentSkin == PlayerSkin.Capivara_Em_Pe_0_82m && capybaraAvatarVisual != null)
                return capybaraAvatarVisual;
            return capybaraLowPolyVisual != null ? capybaraLowPolyVisual : capybaraAvatarVisual;
        }

        public GameObject GetActiveCharacterVisual()
        {
            if (IsTralaleroSkinActive()) return tralaleroAvatarVisual;
            if (IsCapybaraSkinActive()) return GetActiveCapybaraVisual();
            return humanAvatarVisual;
        }

        public string GetCurrentSkinLabel()
        {
            return currentSkin switch
            {
                PlayerSkin.Capivara_Carpincho_LowPoly => "CAPIVARA LOW-POLY (0.82M)",
                PlayerSkin.Capivara_Em_Pe_0_82m => "CAPIVARA 2 (0.82M)",
                PlayerSkin.Tralalero_Tralala => "TRALALERO TRALALA (1.15M)",
                _ => "HUMANO (1.75M)"
            };
        }

        public void SetPlayerSkin(PlayerSkin newSkin, bool switchToThirdPersonOnFoot = true)
        {
            currentSkin = newSkin;
            SetupCapybaraAvatarLookup();
            SetupTralaleroAvatarLookup();

            if (switchToThirdPersonOnFoot && (IsCapybaraSkinActive() || IsTralaleroSkinActive()))
            {
                if (currentMode != LocomotionMode.Pedestre_1aPessoa_1_70m && currentMode != LocomotionMode.Veiculo_Urbano_Recife)
                    currentMode = LocomotionMode.Pedestre_1aPessoa_1_70m;
                isThirdPerson = true;
                pitch = 12f;
            }

            UpdateVisualsAndCamera();
            UpdateMenuDisplay();
        }

        public void CyclePlayerSkin()
        {
            int nextIdx = ((int)currentSkin + 1) % 4;
            PlayerSkin next = (PlayerSkin)nextIdx;
            if (next == PlayerSkin.Humano_1_75m || next == PlayerSkin.Tralalero_Tralala)
                isQuadrupedMode = false;
            SetPlayerSkin(next, true);
        }

        public void ToggleCapybaraQuadrupedStance()
        {
            if (!IsCapybaraSkinActive())
            {
                SetPlayerSkin(PlayerSkin.Capivara_Carpincho_LowPoly, true);
                isQuadrupedMode = true;
            }
            else
            {
                isQuadrupedMode = !isQuadrupedMode;
            }
            UpdateVisualsAndCamera();
        }

        private void SetupVehicleVisual()
        {
            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            if (vehicleVisualRoot == null)
            {
                Transform existing = transform.Find("Veiculo_Chassi_1to1");
                if (existing != null)
                {
                    vehicleVisualRoot = existing.gameObject;
                }
                else
                {
                    vehicleVisualRoot = new GameObject("Veiculo_Chassi_1to1");
                    vehicleVisualRoot.transform.SetParent(transform, false);
                    vehicleVisualRoot.transform.localPosition = Vector3.zero;

                    Material matRed = RecifeShaderHelper.CreateLitMaterial(new Color(0.84f, 0.14f, 0.16f), 0.72f, 0.25f);
                    carBodyMat = matRed;
                    Material matDarkCabin = new Material(s) { color = new Color(0.12f, 0.15f, 0.20f) };
                    Material matTire = new Material(s) { color = new Color(0.09f, 0.09f, 0.10f) };
                    Material matRim = new Material(s) { color = new Color(0.80f, 0.82f, 0.85f) };
                    Material matHead = new Material(s) { color = new Color(1.0f, 0.96f, 0.82f) };
                    Material matTail = new Material(s) { color = new Color(0.95f, 0.12f, 0.10f) };

                    // Carroceria inferior + capô + porta-malas
                    MakeCarPart(vehicleVisualRoot.transform, "Carroceria_Inferior", PrimitiveType.Cube, new Vector3(0f, 0.54f, 0f), new Vector3(1.86f, 0.56f, 4.45f), matRed);
                    MakeCarPart(vehicleVisualRoot.transform, "Cabine_Superior", PrimitiveType.Cube, new Vector3(0f, 1.06f, -0.18f), new Vector3(1.62f, 0.54f, 2.25f), matDarkCabin);
                    MakeCarPart(vehicleVisualRoot.transform, "Teto_Carro", PrimitiveType.Cube, new Vector3(0f, 1.35f, -0.18f), new Vector3(1.56f, 0.06f, 2.15f), matRed);

                    // Faróis dianteiros e lanternas traseiras
                    MakeCarPart(vehicleVisualRoot.transform, "Farol_Esq", PrimitiveType.Cube, new Vector3(-0.66f, 0.58f, 2.24f), new Vector3(0.34f, 0.16f, 0.06f), matHead);
                    MakeCarPart(vehicleVisualRoot.transform, "Farol_Dir", PrimitiveType.Cube, new Vector3( 0.66f, 0.58f, 2.24f), new Vector3(0.34f, 0.16f, 0.06f), matHead);
                    MakeCarPart(vehicleVisualRoot.transform, "Lanterna_Esq", PrimitiveType.Cube, new Vector3(-0.66f, 0.58f, -2.24f), new Vector3(0.36f, 0.16f, 0.06f), matTail);
                    MakeCarPart(vehicleVisualRoot.transform, "Lanterna_Dir", PrimitiveType.Cube, new Vector3( 0.66f, 0.58f, -2.24f), new Vector3(0.36f, 0.16f, 0.06f), matTail);

                    // 4 Rodas redondas normais com calota prateada
                    Vector3[] wheelPos = new Vector3[] {
                        new Vector3(-0.92f, 0.34f,  1.38f),
                        new Vector3( 0.92f, 0.34f,  1.38f),
                        new Vector3(-0.92f, 0.34f, -1.38f),
                        new Vector3( 0.92f, 0.34f, -1.38f)
                    };
                    for (int w = 0; w < 4; w++)
                    {
                        var wh = MakeCarPart(vehicleVisualRoot.transform, $"Roda_Carro_{w + 1}", PrimitiveType.Cylinder, wheelPos[w], new Vector3(0.68f, 0.13f, 0.68f), matTire);
                        wh.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                        var rim = MakeCarPart(wh.transform, "Calota", PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.58f, 1.06f, 0.58f), matRim);
                        rim.transform.localRotation = Quaternion.identity;
                    }
                }
            }

            // Interior 1ª Pessoa do Carro (Painel, Velocímetro, Volante 3D giratório, Colunas do Para-brisa e Retrovisor!)
            if (vehicleInteriorRoot == null)
            {
                vehicleInteriorRoot = new GameObject("Carro_Interior_1aPessoa_Painel_Volante");
                vehicleInteriorRoot.transform.SetParent(transform, false);
                vehicleInteriorRoot.transform.localPosition = Vector3.zero;

                Material matDash = new Material(s) { color = new Color(0.11f, 0.12f, 0.14f) };
                Material matTrim = new Material(s) { color = new Color(0.24f, 0.26f, 0.30f) };
                Material matGauge = new Material(s) { color = new Color(0.12f, 0.65f, 0.85f) };
                Material matHood = new Material(s) { color = new Color(0.84f, 0.14f, 0.16f) };
                Material matWheel = new Material(s) { color = new Color(0.08f, 0.08f, 0.09f) };

                // Capô visível à frente do para-brisa
                MakeCarPart(vehicleInteriorRoot.transform, "Capo_Visivel_1aPessoa", PrimitiveType.Cube, new Vector3(0f, 0.78f, 1.55f), new Vector3(1.68f, 0.10f, 1.35f), matHood);
                // Painel frontal completo
                MakeCarPart(vehicleInteriorRoot.transform, "Painel_Frontal", PrimitiveType.Cube, new Vector3(0f, 0.82f, 0.78f), new Vector3(1.56f, 0.28f, 0.42f), matDash);
                MakeCarPart(vehicleInteriorRoot.transform, "Cobertura_Instrumentos", PrimitiveType.Cube, new Vector3(0f, 0.99f, 0.74f), new Vector3(0.46f, 0.11f, 0.26f), matDash);
                MakeCarPart(vehicleInteriorRoot.transform, "Visor_Velocimetro", PrimitiveType.Cube, new Vector3(0f, 0.96f, 0.60f), new Vector3(0.36f, 0.08f, 0.02f), matGauge);
                // Console central
                MakeCarPart(vehicleInteriorRoot.transform, "Console_Central", PrimitiveType.Cube, new Vector3(0.46f, 0.72f, 0.68f), new Vector3(0.28f, 0.36f, 0.22f), matTrim);

                // Colunas A esquerda/direita + faixa superior do para-brisa + retrovisor (visão limpa da rua e semáforos!)
                var pilL = MakeCarPart(vehicleInteriorRoot.transform, "Coluna_A_Esq", PrimitiveType.Cube, new Vector3(-0.76f, 1.24f, 0.72f), new Vector3(0.08f, 0.64f, 0.08f), matDash);
                pilL.transform.localRotation = Quaternion.Euler(-24f, 0f, 6f);
                var pilR = MakeCarPart(vehicleInteriorRoot.transform, "Coluna_A_Dir", PrimitiveType.Cube, new Vector3( 0.76f, 1.24f, 0.72f), new Vector3(0.08f, 0.64f, 0.08f), matDash);
                pilR.transform.localRotation = Quaternion.Euler(-24f, 0f, -6f);
                MakeCarPart(vehicleInteriorRoot.transform, "Borda_Teto_Parabrisa", PrimitiveType.Cube, new Vector3(0f, 1.54f, 0.56f), new Vector3(1.54f, 0.08f, 0.18f), matDash);
                MakeCarPart(vehicleInteriorRoot.transform, "Retrovisor_Interno", PrimitiveType.Cube, new Vector3(0.26f, 1.44f, 0.60f), new Vector3(0.22f, 0.06f, 0.04f), matTrim);

                // Volante 3D giratório (gira automaticamente quando o jogador vira para esquerda/direita!)
                GameObject wheelPivot = new GameObject("Volante_3D_Pivot");
                wheelPivot.transform.SetParent(vehicleInteriorRoot.transform, false);
                wheelPivot.transform.localPosition = new Vector3(0f, 0.94f, 0.52f);
                wheelPivot.transform.localRotation = Quaternion.Euler(22f, 0f, 0f);
                steeringWheelTransform = wheelPivot.transform;

                MakeCarPart(wheelPivot.transform, "Cubo_Volante", PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.11f, 0.03f, 0.11f), matTrim).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                MakeCarPart(wheelPivot.transform, "Raio_Horizontal", PrimitiveType.Cube, Vector3.zero, new Vector3(0.32f, 0.035f, 0.025f), matTrim);
                MakeCarPart(wheelPivot.transform, "Raio_Inferior", PrimitiveType.Cube, new Vector3(0f, -0.08f, 0f), new Vector3(0.035f, 0.16f, 0.025f), matTrim);
                // Aro circular do volante em 12 segmentos
                for (int seg = 0; seg < 12; seg++)
                {
                    float a = (seg / 12f) * Mathf.PI * 2f;
                    var sGo = MakeCarPart(wheelPivot.transform, $"Aro_Volante_{seg}", PrimitiveType.Cube,
                        new Vector3(Mathf.Cos(a) * 0.17f, Mathf.Sin(a) * 0.17f, 0f),
                        new Vector3(0.035f, 0.095f, 0.035f), matWheel);
                    sGo.transform.localRotation = Quaternion.Euler(0f, 0f, a * Mathf.Rad2Deg);
                }
            }

            SetupTwoWheelerVisuals();
        }

        private void SetupTwoWheelerVisuals()
        {
            Shader std = RecifeShaderHelper.GetLitShader();
            Material matTire = RecifeShaderHelper.CreateLitMaterial(new Color(0.08f, 0.08f, 0.09f), 0.28f, 0f);
            Material matChrome = RecifeShaderHelper.CreateLitMaterial(new Color(0.76f, 0.79f, 0.83f), 0.82f, 0.88f);
            Material matBlackSeat = RecifeShaderHelper.CreateLitMaterial(new Color(0.11f, 0.11f, 0.13f), 0.25f, 0f);
            Material matHead = new Material(RecifeShaderHelper.GetUnlitShader()) { color = new Color(1.0f, 0.96f, 0.82f) };
            Material matTail = new Material(RecifeShaderHelper.GetUnlitShader()) { color = new Color(0.95f, 0.12f, 0.10f) };

            // 1. MOTOCICLETA 160CC (Visível em 3ª pessoa com Tralalero / Humano / Capivara montado no banco!)
            if (motoVisualRoot == null)
            {
                motoVisualRoot = new GameObject("Moto_Piloto_1to1");
                motoVisualRoot.transform.SetParent(transform, false);
                motoVisualRoot.transform.localPosition = Vector3.zero;

                GameObject chPivot = new GameObject("Moto_Chassi_Lean_Pivot");
                chPivot.transform.SetParent(motoVisualRoot.transform, false);
                motoChassisPivot = chPivot.transform;

                motoTankMat = RecifeShaderHelper.CreateLitMaterial(new Color(0.82f, 0.14f, 0.14f), 0.72f, 0.25f);
                MakeCarPart(motoChassisPivot, "Tanque_Moto", PrimitiveType.Cube, new Vector3(0f, 0.74f, 0.22f), new Vector3(0.36f, 0.30f, 0.66f), motoTankMat);
                MakeCarPart(motoChassisPivot, "Quadro_Motor", PrimitiveType.Cube, new Vector3(0f, 0.44f, 0.06f), new Vector3(0.28f, 0.40f, 0.88f), matChrome);
                MakeCarPart(motoChassisPivot, "Banco_Couro", PrimitiveType.Cube, new Vector3(0f, 0.72f, -0.34f), new Vector3(0.32f, 0.12f, 0.62f), matBlackSeat);
                MakeCarPart(motoChassisPivot, "Escape_Cromado", PrimitiveType.Cylinder, new Vector3(0.20f, 0.28f, -0.45f), new Vector3(0.09f, 0.55f, 0.09f), matChrome).transform.localRotation = Quaternion.Euler(84f, 0f, 0f);
                MakeCarPart(motoChassisPivot, "Lanterna_Freio", PrimitiveType.Cube, new Vector3(0f, 0.72f, -0.96f), new Vector3(0.16f, 0.10f, 0.06f), matTail);

                GameObject hbPivot = new GameObject("Guidao_Moto_Pivot");
                hbPivot.transform.SetParent(motoChassisPivot, false);
                hbPivot.transform.localPosition = new Vector3(0f, 0.78f, 0.52f);
                motoHandlebarPivot = hbPivot.transform;
                MakeCarPart(hbPivot.transform, "Garfo_Esq", PrimitiveType.Cylinder, new Vector3(-0.11f, -0.22f, 0.10f), new Vector3(0.045f, 0.28f, 0.045f), matChrome).transform.localRotation = Quaternion.Euler(22f, 0f, 0f);
                MakeCarPart(hbPivot.transform, "Garfo_Dir", PrimitiveType.Cylinder, new Vector3( 0.11f, -0.22f, 0.10f), new Vector3(0.045f, 0.28f, 0.045f), matChrome).transform.localRotation = Quaternion.Euler(22f, 0f, 0f);
                MakeCarPart(hbPivot.transform, "Guidao_Barra", PrimitiveType.Cylinder, new Vector3(0f, 0.16f, -0.02f), new Vector3(0.035f, 0.36f, 0.035f), matChrome).transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                MakeCarPart(hbPivot.transform, "Farol_Dianteiro", PrimitiveType.Cube, new Vector3(0f, 0.06f, 0.18f), new Vector3(0.20f, 0.18f, 0.10f), matHead);

                GameObject wf = MakeCarPart(hbPivot.transform, "Roda_Dianteira_Moto", PrimitiveType.Cylinder, new Vector3(0f, -0.46f, 0.22f), new Vector3(0.62f, 0.08f, 0.62f), matTire);
                wf.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                MakeCarPart(wf.transform, "Aro_F", PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.62f, 1.06f, 0.62f), matChrome);
                motoFrontWheel = wf.transform;

                GameObject wr = MakeCarPart(motoChassisPivot, "Roda_Traseira_Moto", PrimitiveType.Cylinder, new Vector3(0f, 0.31f, -0.68f), new Vector3(0.62f, 0.09f, 0.62f), matTire);
                wr.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                MakeCarPart(wr.transform, "Aro_T", PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.62f, 1.06f, 0.62f), matChrome);
                motoRearWheel = wr.transform;
                motoVisualRoot.SetActive(false);
            }

            // 2. BICICLETA BIKE PE
            if (bicycleVisualRoot == null)
            {
                bicycleVisualRoot = new GameObject("Bicicleta_Player_1to1");
                bicycleVisualRoot.transform.SetParent(transform, false);
                bicycleVisualRoot.transform.localPosition = Vector3.zero;
                bikeFrameMat = RecifeShaderHelper.CreateLitMaterial(new Color(0.94f, 0.42f, 0.06f), 0.55f, 0.15f);

                MakeCarPart(bicycleVisualRoot.transform, "Quadro_Tubo_Sup", PrimitiveType.Cube, new Vector3(0f, 0.68f, 0f), new Vector3(0.06f, 0.06f, 0.85f), bikeFrameMat);
                MakeCarPart(bicycleVisualRoot.transform, "Quadro_Tubo_Inf", PrimitiveType.Cube, new Vector3(0f, 0.46f, 0.04f), new Vector3(0.06f, 0.06f, 0.78f), bikeFrameMat).transform.localRotation = Quaternion.Euler(-28f, 0f, 0f);
                MakeCarPart(bicycleVisualRoot.transform, "Selim_Bike", PrimitiveType.Cube, new Vector3(0f, 0.82f, -0.22f), new Vector3(0.18f, 0.07f, 0.28f), matBlackSeat);

                GameObject hb = new GameObject("Guidao_Bike_Pivot");
                hb.transform.SetParent(bicycleVisualRoot.transform, false);
                hb.transform.localPosition = new Vector3(0f, 0.84f, 0.38f);
                bikeHandlebarPivot = hb.transform;
                MakeCarPart(hb.transform, "Haste_Guidao", PrimitiveType.Cylinder, new Vector3(0f, -0.18f, 0.04f), new Vector3(0.04f, 0.25f, 0.04f), matChrome);
                MakeCarPart(hb.transform, "Guidao_Bike", PrimitiveType.Cylinder, new Vector3(0f, 0.06f, 0f), new Vector3(0.03f, 0.28f, 0.03f), matChrome).transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                MakeCarPart(hb.transform, "Cesta_BikePE", PrimitiveType.Cube, new Vector3(0f, -0.04f, 0.16f), new Vector3(0.28f, 0.18f, 0.20f), bikeFrameMat);

                GameObject wf = MakeCarPart(hb.transform, "Roda_F_Bike", PrimitiveType.Cylinder, new Vector3(0f, -0.52f, 0.14f), new Vector3(0.64f, 0.04f, 0.64f), matTire);
                wf.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                bikeFrontWheel = wf.transform;

                GameObject wr = MakeCarPart(bicycleVisualRoot.transform, "Roda_T_Bike", PrimitiveType.Cylinder, new Vector3(0f, 0.32f, -0.48f), new Vector3(0.64f, 0.04f, 0.64f), matTire);
                wr.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                bikeRearWheel = wr.transform;

                GameObject crank = new GameObject("Pedivela_Bike");
                crank.transform.SetParent(bicycleVisualRoot.transform, false);
                crank.transform.localPosition = new Vector3(0f, 0.32f, -0.05f);
                bikePedalCrank = crank.transform;
                MakeCarPart(crank.transform, "Braco_Pedal", PrimitiveType.Cube, Vector3.zero, new Vector3(0.18f, 0.03f, 0.28f), matChrome);
                bicycleVisualRoot.SetActive(false);
            }

            // 3. PATINETE ELÉTRICO RECIFE
            if (scooterVisualRoot == null)
            {
                scooterVisualRoot = new GameObject("Patinete_Player_1to1");
                scooterVisualRoot.transform.SetParent(transform, false);
                scooterVisualRoot.transform.localPosition = Vector3.zero;
                Material matDeck = RecifeShaderHelper.CreateLitMaterial(new Color(0.14f, 0.15f, 0.18f), 0.55f, 0.55f);

                MakeCarPart(scooterVisualRoot.transform, "Base_Patinete", PrimitiveType.Cube, new Vector3(0f, 0.13f, -0.05f), new Vector3(0.22f, 0.05f, 0.92f), matDeck);
                GameObject hb = new GameObject("Haste_Patinete_Pivot");
                hb.transform.SetParent(scooterVisualRoot.transform, false);
                hb.transform.localPosition = new Vector3(0f, 0.16f, 0.36f);
                scootHandlebarPivot = hb.transform;
                MakeCarPart(hb.transform, "Haste_Vertical", PrimitiveType.Cylinder, new Vector3(0f, 0.44f, 0f), new Vector3(0.04f, 0.44f, 0.04f), matDeck);
                MakeCarPart(hb.transform, "Guidao_Patinete", PrimitiveType.Cylinder, new Vector3(0f, 0.88f, 0f), new Vector3(0.03f, 0.24f, 0.03f), matTire).transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                MakeCarPart(hb.transform, "Led_Frontal", PrimitiveType.Cube, new Vector3(0f, 0.78f, 0.04f), new Vector3(0.06f, 0.05f, 0.04f), matHead);

                GameObject wf = MakeCarPart(hb.transform, "Roda_F_Pat", PrimitiveType.Cylinder, new Vector3(0f, -0.06f, 0.05f), new Vector3(0.20f, 0.05f, 0.20f), matTire);
                wf.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                scootFrontWheel = wf.transform;

                GameObject wr = MakeCarPart(scooterVisualRoot.transform, "Roda_T_Pat", PrimitiveType.Cylinder, new Vector3(0f, 0.10f, -0.45f), new Vector3(0.20f, 0.05f, 0.20f), matTire);
                wr.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                scootRearWheel = wr.transform;
                scooterVisualRoot.SetActive(false);
            }
        }

        private GameObject MakeCarPart(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            Destroy(go.GetComponent<Collider>());
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        public void ShowStartMenu()
        {
            currentMenuState = MenuState.StartMenu;
            isGameActive = false;
            selectedMenuIndex = 0;
            mouseLookLocked = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (headLockedMenuRoot != null)
            {
                // Se o novo Menu GTA San Andreas (RecifeGtaSaHudAndMenu) estiver ativo, ele controla 100% o menu no PC e no VR!
                bool showLegacy3DMenu = UnityEngine.XR.XRSettings.isDeviceActive && RecifeGtaSaHudAndMenu.Instance == null;
                headLockedMenuRoot.SetActive(showLegacy3DMenu);
                if (showLegacy3DMenu) AlignMenuImmediatelyWithView();
            }
            UpdateMenuDisplay();
        }

        public void ResumeGame()
        {
            currentMenuState = MenuState.InGame;
            isGameActive = true;
            if (headLockedMenuRoot != null)
            {
                headLockedMenuRoot.SetActive(false);
            }

            // No PC/Mac (sem VR): ativa rotação 360° imediata com Mouse e Trackpad!
            if (!UnityEngine.XR.XRSettings.isDeviceActive)
            {
                mouseLookLocked = true;
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            // Na primeira entrada no jogo, dispara a transição cinematográfica Sky-Cam estilo GTA V!
            if (RecifeGTACameraTransition.Instance != null && !RecifeGTACameraTransition.Instance.hasPlayedIntro)
            {
                Vector3 landingPos = transform.position;
                float landingYaw = transform.eulerAngles.y;
                RecifeGTACameraTransition.Instance.PlayIntroDrop(landingPos, landingYaw, () =>
                {
                    pitch = 0f;
                    verticalVelocity = 0f;
                });
            }
        }

        public void ToggleMenu()
        {
            if (currentMenuState == MenuState.InGame)
            {
                ShowStartMenu();
            }
            else
            {
                ResumeGame();
            }
        }

        private void AlignMenuImmediatelyWithView()
        {
            if (headLockedMenuRoot == null) return;
            Vector3 fwd = cameraTransform != null ? cameraTransform.forward : transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.05f) fwd = transform.forward;
            fwd.Normalize();

            Vector3 eyePos = cameraTransform != null ? cameraTransform.position : transform.position + Vector3.up * humanEyeHeight;
            headLockedMenuRoot.transform.position = eyePos + fwd * menuDistance;
            headLockedMenuRoot.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
        }

        private void UpdateHeadLockedMenuPosition()
        {
            if (headLockedMenuRoot == null || !headLockedMenuRoot.activeSelf) return;

            Vector3 fwd = cameraTransform != null ? cameraTransform.forward : transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.05f) fwd = transform.forward;
            fwd.Normalize();

            Vector3 eyePos = cameraTransform != null ? cameraTransform.position : transform.position + Vector3.up * humanEyeHeight;
            Vector3 targetPos = eyePos + fwd * menuDistance;
            Quaternion targetRot = Quaternion.LookRotation(fwd, Vector3.up);

            // Interpolação suave para acompanhar o olhar sem tremer
            headLockedMenuRoot.transform.position = Vector3.Lerp(headLockedMenuRoot.transform.position, targetPos, Time.deltaTime * menuFollowSpeed);
            headLockedMenuRoot.transform.rotation = Quaternion.Slerp(headLockedMenuRoot.transform.rotation, targetRot, Time.deltaTime * menuFollowSpeed);
        }

        private string GetControlSchemeLabel() => controlScheme switch
        {
            InputControlScheme.Joystick_VR_Xbox => "JOYSTICK / VR",
            InputControlScheme.Mouse_E_Teclado => "MOUSE + TECLADO",
            _ => "AUTO (VR + MOUSE)"
        };

        public void CycleControlScheme()
        {
            controlScheme = (InputControlScheme)(((int)controlScheme + 1) % 3);
            if (controlScheme != InputControlScheme.Mouse_E_Teclado)
            {
                mouseLookLocked = false;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            UpdateMenuDisplay();
        }

        private void UpdateMenuDisplay()
        {
            if (menuTitleText == null || menuItemsText == null) return;

            string camStr = isThirdPerson ? "3ª PESSOA" : "1ª PESSOA";
            string modeStr = currentMode switch
            {
                LocomotionMode.Pedestre_1aPessoa_1_70m => "PEDESTRE",
                LocomotionMode.Veiculo_Urbano_Recife => "CARRO",
                LocomotionMode.Modo_Voo_Drone_360 => "VOO 360°",
                _ => "MODO"
            };
            string timeDesc = (RecifeSunSkyController.Instance != null)
                ? RecifeSunSkyController.Instance.GetCurrentTimeFormatted()
                : "05:30";
            string sunAngle = (RecifeSunSkyController.Instance != null)
                ? RecifeSunSkyController.Instance.GetSunAngleSummary()
                : "";
            bool editorOn = (RecifeCreativeEditor.Instance != null && RecifeCreativeEditor.Instance.isEditorActive);

            if (currentMenuState == MenuState.StartMenu)
            {
                menuTitleText.text = "★ RECIFE MARCO ZERO VR 1:1 ★\nMENU PRINCIPAL";

                string cinemaDesc = (RecifeCinematicModes.Instance != null && RecifeCinematicModes.Instance.isCinematicActive)
                    ? RecifeCinematicModes.Instance.GetCurrentModeName() : "Livre";
                string trafficDesc = (RecifeTrafficSystem.Instance != null && RecifeTrafficSystem.Instance.trafficEnabled)
                    ? "ON" : "OFF";

                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < startMenuOptions.Length; i++)
                {
                    string prefix = (i == selectedMenuIndex) ? "► " : "   ";
                    string suffix = (i == selectedMenuIndex) ? " ◄" : "";
                    string extra = "";
                    if (i == 1) extra = editorOn ? " [ATIVO]" : " [INICIAR]";
                    else if (i == 2) extra = $" [{timeDesc}]";
                    else if (i == 3) extra = $" [{GetControlSchemeLabel()}]";
                    else if (i == 4) extra = $" [{modeStr}]";
                    else if (i == 5) extra = $" [{camStr}]";
                    else if (i == 6) extra = $" [Câm: {cinemaDesc} | Trâns: {trafficDesc}]";

                    sb.AppendLine($"{prefix}{startMenuOptions[i]}{extra}{suffix}");
                }
                menuItemsText.text = sb.ToString();

                menuHintsText.text =
                    $"Sol: {sunAngle}  |  Controle: {GetControlSchemeLabel()}\n" +
                    "Cima/Baixo: Navegar | Esq/Dir: Ajustar Hora Sol | [A/Enter]: Confirmar\n" +
                    "Atalhos: [TAB/E] Modo Editor | [T] Sol | [V] Locomoção | [ESC/Menu] Menu";
            }
            else if (currentMenuState == MenuState.TeleportMenu)
            {
                menuTitleText.text = "TELEPORTES RÁPIDOS — ILHA DO RECIFE";
                string[] tpNames = new string[]
                {
                    "1. MARCO ZERO / ROSA DOS VENTOS",
                    "2. PARQUE DAS ESCULTURAS / COLUNA DE CRISTAL",
                    "3. PORTO DIGITAL 222 (EDIFÍCIO BANDEPE)",
                    "4. BANCO DO BRASIL / AV. RIO BRANCO",
                    "5. RUA DO BOM JESUS / SINAGOGA",
                    "6. PONTE MAURÍCIO DE NASSAU (1644)",
                    "7. PONTE BUARQUE DE MACEDO (1890)",
                    "← VOLTAR AO MENU PRINCIPAL"
                };

                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < tpNames.Length; i++)
                {
                    string p = (i == teleportMenuIndex) ? "► " : "   ";
                    string s = (i == teleportMenuIndex) ? " ◄" : "";
                    sb.AppendLine($"{p}{tpNames[i]}{s}");
                }
                menuItemsText.text = sb.ToString();
                menuHintsText.text = "Cima/Baixo: Escolher  |  [A/Enter]: Teleportar  |  [B/Esc]: Voltar";
            }
            else if (currentMenuState == MenuState.SettingsMenu)
            {
                menuTitleText.text = "CONFIGURAÇÕES — SOL, CONTROLE & VR";
                bool autoSun = RecifeSunSkyController.Instance != null && RecifeSunSkyController.Instance.autoAdvanceTime;
                bool filterOn = RecifeCinematicFilter.Instance != null && RecifeCinematicFilter.Instance.showCinematicBars;
                bool srvOn = RecifeRuntimeObjImporter.Instance != null && RecifeRuntimeObjImporter.Instance.isServerRunning;
                string srvInfo = srvOn ? $"ATIVO ({RecifeRuntimeObjImporter.Instance.localIpAddress}:8088)" : "DESLIGADO";

                string[] cfgLines = new string[]
                {
                    $"Hora do Jogo (Sol): < {timeDesc} >",
                    $"Ciclo Automático Dia/Noite: {(autoSun ? "LIGADO" : "PAUSADO")}",
                    $"Esquema de Controle: < {GetControlSchemeLabel()} >",
                    $"Sensibilidade de Giro: < {vrTurnSpeed:F0}°/s >",
                    $"Modo de Giro VR: {(snapTurnEnabled ? "SNAP TURN (45°)" : "SUAVE 360°")}",
                    $"Filtro Cinema (2.39:1): {(filterOn ? "LIGADO" : "DESLIGADO")}",
                    $"Servidor Upload 3D Wi-Fi: {srvInfo}",
                    "← SALVAR E VOLTAR AO MENU PRINCIPAL"
                };

                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < cfgLines.Length; i++)
                {
                    string p = (i == settingsMenuIndex) ? "► " : "   ";
                    string s = (i == settingsMenuIndex) ? " ◄" : "";
                    sb.AppendLine($"{p}{cfgLines[i]}{s}");
                }
                menuItemsText.text = sb.ToString();
                menuHintsText.text = $"Cima/Baixo: Escolher | Esq/Dir: Ajustar Valor | [A/Enter]: Alternar | {sunAngle}";
            }
        }

        private void NavigateMenuVertical(int dir)
        {
            if (currentMenuState == MenuState.StartMenu)
                selectedMenuIndex = (selectedMenuIndex + dir + startMenuOptions.Length) % startMenuOptions.Length;
            else if (currentMenuState == MenuState.SettingsMenu)
                settingsMenuIndex = (settingsMenuIndex + dir + SETTINGS_OPTIONS_COUNT) % SETTINGS_OPTIONS_COUNT;
            else if (currentMenuState == MenuState.TeleportMenu)
                teleportMenuIndex = (teleportMenuIndex + dir + TELEPORT_OPTIONS_COUNT) % TELEPORT_OPTIONS_COUNT;

            UpdateMenuDisplay();
        }

        private void NavigateMenuHorizontal(int dir)
        {
            if (currentMenuState == MenuState.StartMenu)
            {
                if (selectedMenuIndex == 2 && RecifeSunSkyController.Instance != null)
                {
                    RecifeSunSkyController.Instance.AdjustTime(dir * 0.5f);
                    UpdateMenuDisplay();
                }
                else if (selectedMenuIndex == 3)
                {
                    CycleControlScheme();
                }
                else if (selectedMenuIndex == 4)
                {
                    CycleNextLocomotionMode();
                    UpdateMenuDisplay();
                }
            }
            else if (currentMenuState == MenuState.SettingsMenu)
            {
                switch (settingsMenuIndex)
                {
                    case 0: // Hora do Jogo (±30 minutos)
                        if (RecifeSunSkyController.Instance != null)
                            RecifeSunSkyController.Instance.AdjustTime(dir * 0.5f);
                        break;
                    case 1: // Ciclo Dia/Noite
                        if (RecifeSunSkyController.Instance != null)
                            RecifeSunSkyController.Instance.autoAdvanceTime = !RecifeSunSkyController.Instance.autoAdvanceTime;
                        break;
                    case 2: // Esquema de Controle
                        controlScheme = (InputControlScheme)(((int)controlScheme + dir + 3) % 3);
                        break;
                    case 3: // Sensibilidade do Giro
                        vrTurnSpeed = Mathf.Clamp(vrTurnSpeed + dir * 10f, 35f, 160f);
                        break;
                    case 4: // Snap Turn
                        snapTurnEnabled = !snapTurnEnabled;
                        break;
                    case 5: // Filtro Cinema
                        if (RecifeCinematicFilter.Instance != null)
                            RecifeCinematicFilter.Instance.ToggleLetterboxBars();
                        break;
                    case 6: // Servidor Upload 3D
                        if (RecifeRuntimeObjImporter.Instance != null)
                            RecifeRuntimeObjImporter.Instance.ToggleUploadServer();
                        break;
                }
                UpdateMenuDisplay();
            }
        }

        private void ExecuteMenuSelection()
        {
            if (currentMenuState == MenuState.StartMenu)
            {
                switch (selectedMenuIndex)
                {
                    case 0: // Jogar
                        ResumeGame();
                        break;
                    case 1: // Modo Editor Creative (Minecraft Creative)
                        if (RecifeCreativeEditor.Instance != null)
                            RecifeCreativeEditor.Instance.SetEditorActive(true);
                        currentMode = LocomotionMode.Modo_Voo_Drone_360;
                        UpdateVisualsAndCamera();
                        ResumeGame();
                        break;
                    case 2: // Hora do Jogo / Sol (cicla presets rápidos; Esq/Dir ajusta fino)
                        if (RecifeSunSkyController.Instance != null)
                            RecifeSunSkyController.Instance.CycleNextPreset();
                        UpdateMenuDisplay();
                        break;
                    case 3: // Alternar Controle (Joystick VR ↔ Mouse + Teclado)
                        CycleControlScheme();
                        break;
                    case 4: // Alternar Locomoção (Pedestre / Carro / Voo)
                        CycleNextLocomotionMode();
                        UpdateMenuDisplay();
                        break;
                    case 5: // Alternar Câmera (1ª ↔ 3ª Pessoa)
                        ToggleCameraPerspective();
                        UpdateMenuDisplay();
                        break;
                    case 6: // Modos de Cinema & Trânsito
                        if (RecifeCinematicModes.Instance != null)
                            RecifeCinematicModes.Instance.CycleNextCinematicMode();
                        UpdateMenuDisplay();
                        break;
                    case 7: // Teleportes Rápidos
                        teleportMenuIndex = 0;
                        currentMenuState = MenuState.TeleportMenu;
                        UpdateMenuDisplay();
                        break;
                    case 8: // Configurações Completas
                        settingsMenuIndex = 0;
                        currentMenuState = MenuState.SettingsMenu;
                        UpdateMenuDisplay();
                        break;
                    case 9: // Resetar no Marco Zero
                        TeleportTo(new Vector3(16f, 0.2f, -6f), -32f);
                        ResumeGame();
                        break;
                }
            }
            else if (currentMenuState == MenuState.TeleportMenu)
            {
                switch (teleportMenuIndex)
                {
                    case 0: TeleportTo(new Vector3(16f, 0.2f, -6f), -32f); ResumeGame(); break;
                    case 1: TeleportTo(new Vector3(250f, 2.5f, -6f), 22f); ResumeGame(); break;
                    case 2: TeleportTo(new Vector3(-305.16f, 1.0f, 2.93f), -90f); ResumeGame(); break;
                    case 3: TeleportTo(new Vector3(-243f, 1.0f, 46f), -90f); ResumeGame(); break;
                    case 4: TeleportTo(new Vector3(-80f, 1.0f, 120f), 45f); ResumeGame(); break;
                    case 5: TeleportTo(new Vector3(-180f, 4.0f, -120f), 110f); ResumeGame(); break;
                    case 6: TeleportTo(new Vector3(-297f, 3.5f, 75f), 135f); ResumeGame(); break;
                    default: ShowStartMenu(); break;
                }
            }
            else if (currentMenuState == MenuState.SettingsMenu)
            {
                if (settingsMenuIndex == 7)
                    ShowStartMenu();
                else
                    NavigateMenuHorizontal(1);
            }
        }

        public void ToggleCameraPerspective()
        {
            isThirdPerson = !isThirdPerson;
            UpdateVisualsAndCamera();
        }

        public int GetExplorationModeIndex()
        {
            if (currentMode == LocomotionMode.Pedestre_1aPessoa_1_70m) return isThirdPerson ? 1 : 0;
            if (currentMode == LocomotionMode.Veiculo_Urbano_Recife)
            {
                if (activeVehicleType == ActiveVehicleType.Moto) return 4;
                if (activeVehicleType == ActiveVehicleType.Bicycle) return 5;
                if (activeVehicleType == ActiveVehicleType.ElectricScooter) return 6;
                return isThirdPerson ? 3 : 2;
            }
            return 7; // Voando (Modo Deus)
        }

        public void SetExplorationModeIndex(int idx)
        {
            idx = ((idx % 8) + 8) % 8;
            switch (idx)
            {
                case 0: currentMode = LocomotionMode.Pedestre_1aPessoa_1_70m; isThirdPerson = false; break;
                case 1: currentMode = LocomotionMode.Pedestre_1aPessoa_1_70m; isThirdPerson = true;  break;
                case 2: currentMode = LocomotionMode.Veiculo_Urbano_Recife;   activeVehicleType = ActiveVehicleType.Car;             isThirdPerson = false; break;
                case 3: currentMode = LocomotionMode.Veiculo_Urbano_Recife;   activeVehicleType = ActiveVehicleType.Car;             isThirdPerson = true;  break;
                case 4: currentMode = LocomotionMode.Veiculo_Urbano_Recife;   activeVehicleType = ActiveVehicleType.Moto;            isThirdPerson = true;  break;
                case 5: currentMode = LocomotionMode.Veiculo_Urbano_Recife;   activeVehicleType = ActiveVehicleType.Bicycle;         isThirdPerson = true;  break;
                case 6: currentMode = LocomotionMode.Veiculo_Urbano_Recife;   activeVehicleType = ActiveVehicleType.ElectricScooter; isThirdPerson = true;  break;
                default: currentMode = LocomotionMode.Modo_Voo_Drone_360;     isThirdPerson = false; break;
            }
            currentVehicleSpeed = 0f;
            currentFlightSpeed = 0f;
            verticalVelocity = 0f;
            pitch = (idx == 1) ? 8f : ((idx >= 3 && idx <= 6) ? 11f : 0f);
            UpdateVisualsAndCamera();
        }

        public string GetHijackPromptText()
        {
            if (currentMode == LocomotionMode.Veiculo_Urbano_Recife)
                return "[F] Sair do Veículo";
            return currentHijackPrompt;
        }

        public string GetContextInteractionPromptText()
        {
            return currentContextInteractionPrompt;
        }

        public void TriggerSlipFall(float durationSec = 1.25f)
        {
            slipFallTimer = Mathf.Max(slipFallTimer, durationSec);
            cameraShakeTimer = Mathf.Max(cameraShakeTimer, 0.45f);
            pedestrianKnockbackVel = transform.forward * 2.8f;
            verticalVelocity = 1.8f;
        }

        public bool TryContextInteract()
        {
            if (!isGameActive || currentMode != LocomotionMode.Pedestre_1aPessoa_1_70m)
                return false;

            Vector3 p = transform.position;
            if (RecifeMangroveEcology.Instance != null && RecifeMangroveEcology.Instance.TryInteractWithEcology(p))
                return true;

            if (RecifeBuildingRevitalizer.Instance != null && RecifeBuildingRevitalizer.Instance.TryStartRevitalizationInteraction(p))
                return true;

            return false;
        }

        private void UpdateContextInteractionPrompt()
        {
            if (currentMode != LocomotionMode.Pedestre_1aPessoa_1_70m || !isGameActive)
            {
                currentContextInteractionPrompt = "";
                return;
            }

            Vector3 p = transform.position;
            if (RecifeMangroveEcology.Instance != null)
            {
                string ecoP = RecifeMangroveEcology.Instance.GetNearbyEcologyPrompt(p);
                if (!string.IsNullOrEmpty(ecoP))
                {
                    currentContextInteractionPrompt = ecoP;
                    return;
                }
            }

            if (RecifeBuildingRevitalizer.Instance != null)
            {
                string revP = RecifeBuildingRevitalizer.Instance.GetNearbyRevitalizePrompt(p);
                if (!string.IsNullOrEmpty(revP))
                {
                    currentContextInteractionPrompt = revP;
                    return;
                }
            }

            currentContextInteractionPrompt = "";
        }

        private void UpdateNearbyHijackPrompt()
        {
            if (currentMode != LocomotionMode.Pedestre_1aPessoa_1_70m)
            {
                currentHijackPrompt = "";
                return;
            }

            float bestDist = 7.2f;
            string prompt = "";
            Vector3 p = transform.position;

            if (RecifeCityLifeSystem.Instance != null &&
                RecifeCityLifeSystem.Instance.GetNearestStealableVehicleInfo(p, bestDist, out var cKind, out Vector3 cPos))
            {
                float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(cPos.x, cPos.z));
                if (d < bestDist)
                {
                    bestDist = d;
                    prompt = (cKind == RecifeCityLifeSystem.CitizenKind.ElectricScooter) ? "[F] Pegar Patinete" : "[F] Pegar Bike PE";
                }
            }

            if (RecifeTrafficSystem.Instance != null &&
                RecifeTrafficSystem.Instance.GetNearestStealableVehicleInfo(p, bestDist, out var vType, out Vector3 vPos))
            {
                float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(vPos.x, vPos.z));
                if (d < bestDist)
                {
                    bestDist = d;
                    prompt = vType switch
                    {
                        RecifeVehicleType.Moto160cc => "[F] Pegar Moto",
                        RecifeVehicleType.OnibusGrandeRecife => "[F] Dirigir Ônibus",
                        _ => "[F] Pegar Carro"
                    };
                }
            }

            currentHijackPrompt = prompt;
        }

        public void TryHijackOrToggleVehicle()
        {
            if (currentMode == LocomotionMode.Veiculo_Urbano_Recife)
            {
                // Desce do veículo ao lado esquerdo!
                Vector3 exitPos = transform.position - transform.right * 1.35f + Vector3.up * 0.15f;
                cc.enabled = false;
                transform.position = exitPos;
                cc.enabled = true;
                currentMode = LocomotionMode.Pedestre_1aPessoa_1_70m;
                currentVehicleSpeed = 0f;
                currentTwoWheelerRoll = 0f;
                isThirdPerson = IsCapybaraSkinActive() || IsTralaleroSkinActive() || isThirdPerson;
                pitch = isThirdPerson ? 10f : 0f;
                UpdateVisualsAndCamera();
                UpdateMenuDisplay();
                return;
            }

            // Verifica qual veículo de NPC está mais perto (XZ dentro de 7.5m para nunca falhar por altura!)
            Vector3 p = transform.position;
            float maxStealRadius = 7.5f;
            float bestCityDist = float.MaxValue;
            Vector3 cPos = Vector3.zero;
            bool hasCity = RecifeCityLifeSystem.Instance != null &&
                           RecifeCityLifeSystem.Instance.GetNearestStealableVehicleInfo(p, maxStealRadius, out _, out cPos);
            if (hasCity) bestCityDist = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(cPos.x, cPos.z));

            float bestTrafDist = float.MaxValue;
            Vector3 tPos = Vector3.zero;
            bool hasTraf = RecifeTrafficSystem.Instance != null &&
                           RecifeTrafficSystem.Instance.GetNearestStealableVehicleInfo(p, maxStealRadius, out _, out tPos);
            if (hasTraf) bestTrafDist = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(tPos.x, tPos.z));

            if (hasCity && bestCityDist <= bestTrafDist)
            {
                if (RecifeCityLifeSystem.Instance.TryHijackNearestTwoWheeler(p, maxStealRadius, out var kind, out Vector3 sPos, out Quaternion sRot, out Color col))
                {
                    if (RecifeCitizenSystem.Instance != null) RecifeCitizenSystem.Instance.PenalizeVehicleTheft();
                    MountStolenVehicle(
                        kind == RecifeCityLifeSystem.CitizenKind.ElectricScooter ? ActiveVehicleType.ElectricScooter : ActiveVehicleType.Bicycle,
                        sPos, sRot, col);
                    return;
                }
            }
            else if (hasTraf)
            {
                if (RecifeTrafficSystem.Instance.TryHijackNearestTrafficVehicle(p, maxStealRadius, out var vType, out Vector3 sPos, out Quaternion sRot, out Color col))
                {
                    if (RecifeCitizenSystem.Instance != null) RecifeCitizenSystem.Instance.PenalizeVehicleTheft();
                    ActiveVehicleType avt = (vType == RecifeVehicleType.Moto160cc) ? ActiveVehicleType.Moto : ActiveVehicleType.Car;
                    MountStolenVehicle(avt, sPos, sRot, col);
                    return;
                }
            }
        }

        public void MountStolenVehicle(ActiveVehicleType vType, Vector3 pos, Quaternion rot, Color vehColor)
        {
            if (cc != null) cc.enabled = false;
            Vector3 safePos = pos;
            safePos.y = Mathf.Max(0.15f, pos.y);
            transform.position = safePos;
            transform.rotation = Quaternion.Euler(0f, rot.eulerAngles.y, 0f);
            if (cc != null) cc.enabled = true;

            currentMode = LocomotionMode.Veiculo_Urbano_Recife;
            activeVehicleType = vType;
            currentVehicleSpeed = 0f;
            isSwimming = false;
            isThirdPerson = true; // Mostra sempre em 3ª pessoa para ver Tralalero/Personagem na Moto/Bike/Patinete!
            pitch = 11f;

            if (vType == ActiveVehicleType.Moto && motoTankMat != null) motoTankMat.color = vehColor;
            else if (vType == ActiveVehicleType.Bicycle && bikeFrameMat != null) bikeFrameMat.color = vehColor;
            else if (vType == ActiveVehicleType.Car && carBodyMat != null) carBodyMat.color = vehColor;

            UpdateVisualsAndCamera();
            UpdateMenuDisplay();
        }

        public void CycleNextLocomotionMode()
        {
            SetExplorationModeIndex(GetExplorationModeIndex() + 1);
        }

        private void UpdateVisualsAndCamera()
        {
            bool isVeh = (currentMode == LocomotionMode.Veiculo_Urbano_Recife);
            bool isCar = isVeh && (activeVehicleType == ActiveVehicleType.Car);
            bool isMoto = isVeh && (activeVehicleType == ActiveVehicleType.Moto);
            bool isBike = isVeh && (activeVehicleType == ActiveVehicleType.Bicycle);
            bool isScooter = isVeh && (activeVehicleType == ActiveVehicleType.ElectricScooter);
            bool isOpenTwoWheeler = isMoto || isBike || isScooter;
            bool isPedestrian = (currentMode == LocomotionMode.Pedestre_1aPessoa_1_70m);
            bool isFlight = (currentMode == LocomotionMode.Modo_Voo_Drone_360);

            bool isCarpinchoLP = (currentSkin == PlayerSkin.Capivara_Carpincho_LowPoly && capybaraLowPolyVisual != null);
            bool isCapyClassic = (currentSkin == PlayerSkin.Capivara_Em_Pe_0_82m && capybaraAvatarVisual != null);
            bool isCapybara = isCarpinchoLP || isCapyClassic;
            bool isTralalero = IsTralaleroSkinActive();

            if (cc != null)
            {
                if (isPedestrian && isCapybara)
                {
                    if (isQuadrupedMode || isSwimming)
                    {
                        cc.height = 0.56f; cc.center = new Vector3(0f, 0.28f, 0f); cc.radius = 0.25f; cc.stepOffset = 0.25f;
                    }
                    else
                    {
                        cc.height = 0.84f; cc.center = new Vector3(0f, 0.42f, 0f); cc.radius = 0.26f; cc.stepOffset = 0.28f;
                    }
                }
                else if (isPedestrian && isTralalero)
                {
                    cc.height = 1.15f; cc.center = new Vector3(0f, 0.57f, 0f); cc.radius = 0.30f; cc.stepOffset = 0.30f;
                }
                else
                {
                    cc.height = 1.80f; cc.center = new Vector3(0f, 0.90f, 0f); cc.radius = 0.38f; cc.stepOffset = 0.28f;
                }
            }

            if (vehicleVisualRoot != null) vehicleVisualRoot.SetActive(isCar && isThirdPerson);
            if (vehicleInteriorRoot != null) vehicleInteriorRoot.SetActive(isCar && !isThirdPerson);
            if (motoVisualRoot != null) motoVisualRoot.SetActive(isMoto);
            if (bicycleVisualRoot != null) bicycleVisualRoot.SetActive(isBike);
            if (scooterVisualRoot != null) scooterVisualRoot.SetActive(isScooter);

            bool showChar3P = (isPedestrian && isThirdPerson) || (isOpenTwoWheeler && isThirdPerson);
            if (humanAvatarVisual != null) humanAvatarVisual.SetActive(showChar3P && !isCapybara && !isTralalero);
            if (capybaraLowPolyVisual != null) capybaraLowPolyVisual.SetActive(showChar3P && isCarpinchoLP);
            if (capybaraAvatarVisual != null) capybaraAvatarVisual.SetActive(showChar3P && isCapyClassic);
            if (tralaleroAvatarVisual != null) tralaleroAvatarVisual.SetActive(showChar3P && isTralalero);

            if (cameraRigOffset != null)
            {
                if (!isThirdPerson || isFlight)
                {
                    if (isCar) cameraRigOffset.localPosition = new Vector3(0f, 1.24f, 0.08f);
                    else if (isOpenTwoWheeler) cameraRigOffset.localPosition = new Vector3(0f, isMoto ? 1.48f : 1.52f, 0.12f);
                    else if (isFlight) cameraRigOffset.localPosition = new Vector3(0f, 1.30f, 0f);
                    else
                    {
                        float eyeY = isCapybara ? (isQuadrupedMode ? capybaraQuadEyeHeight : capybaraEyeHeight) : (isTralalero ? 1.02f : humanEyeHeight);
                        if (isSwimming) eyeY = isCapybara ? 0.38f : 0.45f;
                        cameraRigOffset.localPosition = new Vector3(0f, eyeY, 0f);
                    }
                }
                else
                {
                    float dist = isCar ? 6.2f : (isOpenTwoWheeler ? 3.9f : ((isCapybara || isTralalero) ? Mathf.Min(thirdPersonDistance, 2.75f) : thirdPersonDistance));
                    float height = isCar ? 2.65f : (isOpenTwoWheeler ? 1.88f : (isCapybara ? (isQuadrupedMode ? 1.05f : 1.22f) : (isTralalero ? 1.38f : (isSwimming ? 1.45f : 2.25f))));
                    cameraRigOffset.localPosition = new Vector3(0f, height, -dist);
                }
            }

            if (cameraTransform != null && !UnityEngine.XR.XRSettings.isDeviceActive)
            {
                cameraTransform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }
        }

        void Update()
        {
            UpdateHeadLockedMenuPosition();

            // Durante a transição Sky-Cam estilo GTA V, pausa a locomoção até pousar no jogador
            if (RecifeGTACameraTransition.Instance != null && RecifeGTACameraTransition.Instance.isTransitioning)
                return;

            HandleInputs();

            if (isGameActive && currentMenuState == MenuState.InGame)
            {
                if (currentMode == LocomotionMode.Pedestre_1aPessoa_1_70m)
                    UpdatePedestrianMovement();
                else if (currentMode == LocomotionMode.Veiculo_Urbano_Recife)
                {
                    targetAnimSpeedParam = 0f;
                    UpdateVehicleMovement();
                }
                else if (currentMode == LocomotionMode.Modo_Voo_Drone_360)
                {
                    targetAnimSpeedParam = 0f;
                    UpdateFlightMovement();
                }

                EnforceAntiFallBelowMap();
            }
            else
            {
                targetAnimSpeedParam = 0f;
            }

            UpdateCharacterSkinAnimations();
            UpdateNearbyHijackPrompt();
            UpdateContextInteractionPrompt();
            HandleBuildingInspection();
        }

        /// <summary>
        /// Failsafe absoluto anti-queda: impede o jogador (em Pedestre, Carro ou Voo) de atravessar o chão
        /// ou cair para baixo do mapa em qualquer situação (picos de FPS no Quest, emendas de malha ou teleporte).
        /// </summary>
        private void EnforceAntiFallBelowMap()
        {
            // Permite nadar no Rio Capibaribe (Y ~ -0.22m), bloqueando apenas quedas abaixo do leito (-2.2m)!
            float minAllowedY = (currentMode == LocomotionMode.Modo_Voo_Drone_360) ? 0.55f : -2.35f;
            if (transform.position.y >= minAllowedY) return;

            Vector3 safePos = transform.position;
            float targetY = (currentMode == LocomotionMode.Modo_Voo_Drone_360) ? 0.80f : 0.35f;

            // Raycast de cima para baixo para pousar exatamente sobre a rua, calçada ou ponte mais alta
            Vector3 probeOrigin = new Vector3(safePos.x, 45f, safePos.z);
            if (Physics.Raycast(probeOrigin, Vector3.down, out RaycastHit hit, 80f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider != null && hit.collider.transform.root != transform)
                {
                    targetY = Mathf.Max(targetY, hit.point.y + 0.18f);
                }
            }

            safePos.y = targetY;
            if (cc != null) cc.enabled = false;
            transform.position = safePos;
            verticalVelocity = 0f;
            if (cc != null) cc.enabled = true;
        }

        void LateUpdate()
        {
            // =========================================================================
            // FAILSAFE ABSOLUTO 6DOF: Rastreamento Direto de Rotação e Posição do HMD
            // Garante que mesmo sem bindings do Input System, o giroscópio do Quest 3S
            // rotacione a câmera em tempo real sem imagem estática!
            // =========================================================================
            InputDevice headDevice = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            if (headDevice.isValid && cameraTransform != null)
            {
                if (headDevice.TryGetFeatureValue(CommonUsages.centerEyeRotation, out Quaternion hmdRot) ||
                    headDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out hmdRot))
                {
                    cameraTransform.localRotation = hmdRot;
                }

                if (headDevice.TryGetFeatureValue(CommonUsages.centerEyePosition, out Vector3 hmdPos) ||
                    headDevice.TryGetFeatureValue(CommonUsages.devicePosition, out hmdPos))
                {
                    cameraTransform.localPosition = hmdPos;
                }
            }

            ApplyTwoWheelerRiderPoseLate();
            ApplyTralaleroBitePoseLate();
        }

        private void EnsureTralaleroBiteClip()
        {
            if (tralaBiteClip != null) return;
            int sr = 22050;
            int n = Mathf.CeilToInt(sr * 0.24f);
            float[] data = new float[n];
            System.Random rng = new System.Random(777);
            float ph = 0f, lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float env = Mathf.Exp(-t * 15f);
                float snap = (t < 0.08f) ? Mathf.Sin((t / 0.08f) * Mathf.PI) * 0.9f : 0f;
                float f = Mathf.Lerp(210f, 52f, t);
                ph += 2f * Mathf.PI * f / sr;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (noise - lp) * 0.45f;
                data[i] = Mathf.Clamp((Mathf.Sin(ph) * 0.7f + lp * 0.85f) * env + snap * 0.35f, -1f, 1f);
            }
            tralaBiteClip = AudioClip.Create("Tralalero_Bite_SFX", n, 1, sr, false);
            tralaBiteClip.SetData(data, 0);
        }

        public void TriggerTralaleroBite()
        {
            if (!IsTralaleroSkinActive() || !isGameActive || tralaBiteCooldown > 0f)
                return;

            tralaBiteTimer = 0.44f;
            tralaBiteCooldown = 0.48f;

            EnsureTralaleroBiteClip();
            if (tralaBiteClip != null)
                AudioSource.PlayClipAtPoint(tralaBiteClip, transform.position + Vector3.up * 0.6f, 0.92f);

            // Impulso / Bote para frente na mordida!
            if (currentMode == LocomotionMode.Pedestre_1aPessoa_1_70m)
            {
                pedestrianKnockbackVel += transform.forward * (isSwimming ? 7.5f : 5.6f);
                if (isSwimming && RecifeWaterSystem.Instance != null)
                    RecifeWaterSystem.Instance.TriggerSplash(transform.position + transform.forward * 0.8f, 1.35f, true);
            }

            // Aplica dano da mordida em NPCs, bikes e carros imediatamente à frente!
            Vector3 biteCenter = transform.position + transform.forward * 1.45f + Vector3.up * 0.65f;
            if (RecifeCityLifeSystem.Instance != null)
            {
                int bitNpcs = RecifeCityLifeSystem.Instance.CheckVehicleRunOver(biteCenter, transform.forward * 10.5f, 1.95f);
                if (bitNpcs > 0 && RecifeCitizenSystem.Instance != null)
                    RecifeCitizenSystem.Instance.PenalizeNpcAttack(bitNpcs);
            }

            if (RecifeTrafficSystem.Instance != null)
            {
                var fleet = RecifeTrafficSystem.Instance.activeVehicles;
                for (int i = 0; i < fleet.Count; i++)
                {
                    var ov = fleet[i];
                    if (ov == null || !ov.gameObject.activeSelf) continue;
                    Vector3 diff = ov.transform.position - biteCenter;
                    diff.y = 0f;
                    float hitR = (ov.vehicleType == RecifeVehicleType.Moto160cc) ? 2.1f : 3.0f;
                    if (diff.magnitude <= hitR)
                    {
                        ov.ApplyCollisionOrBulletImpact(biteCenter, transform.forward * 11f, false);
                        if (RecifeCapybaraPistol.Instance != null)
                            RecifeCapybaraPistol.Instance.SpawnSparkBurst(biteCenter, -transform.forward, 8, 1.1f);
                        break;
                    }
                }
            }
            cameraShakeTimer = Mathf.Max(cameraShakeTimer, 0.14f);
        }

        private void ApplyTralaleroBitePoseLate()
        {
            if (tralaBiteCooldown > 0f) tralaBiteCooldown -= Time.deltaTime;
            if (tralaBiteTimer <= 0f) return;

            tralaBiteTimer -= Time.deltaTime;
            if (!IsTralaleroSkinActive() || tralaleroAvatarVisual == null || !tralaleroAvatarVisual.activeSelf)
                return;

            // u vai de 0 -> 1 durante a mordida: abre boca/cabeça para cima (0..0.42), fecha com força (0.42..0.72), relaxa (0.72..1.0)
            float u = 1f - Mathf.Clamp01(tralaBiteTimer / 0.44f);
            float headPitch;
            float bodyPitch;
            if (u < 0.42f)
            {
                float k = u / 0.42f;
                headPitch = Mathf.Lerp(0f, -38f, k);
                bodyPitch = Mathf.Lerp(0f, -10f, k);
            }
            else if (u < 0.72f)
            {
                float k = (u - 0.42f) / 0.30f;
                headPitch = Mathf.Lerp(-38f, 22f, k);
                bodyPitch = Mathf.Lerp(-10f, 18f, k);
            }
            else
            {
                float k = (u - 0.72f) / 0.28f;
                headPitch = Mathf.Lerp(22f, 0f, k);
                bodyPitch = Mathf.Lerp(18f, 0f, k);
            }

            if (tralaHead != null) tralaHead.localRotation = Quaternion.Euler(headPitch, 0f, 0f);
            if (tralaBody != null) tralaBody.localRotation = Quaternion.Euler(bodyPitch, 0f, 0f);
            float snapSpread = Mathf.Sin(u * Mathf.PI);
            if (tralaArmL != null) tralaArmL.localRotation = Quaternion.Euler(-35f * snapSpread, 0f, -24f * snapSpread);
            if (tralaArmR != null) tralaArmR.localRotation = Quaternion.Euler(-35f * snapSpread, 0f,  24f * snapSpread);
            if (tralaTail1 != null) tralaTail1.localRotation = Quaternion.Euler(0f, Mathf.Sin(u * Mathf.PI * 3f) * 24f, 0f);
            if (tralaTail2 != null) tralaTail2.localRotation = Quaternion.Euler(0f, -Mathf.Sin(u * Mathf.PI * 3f) * 28f, 0f);
        }

        private void ApplyTwoWheelerRiderPoseLate()
        {
            if (currentMode != LocomotionMode.Veiculo_Urbano_Recife || activeVehicleType == ActiveVehicleType.Car || !isThirdPerson)
                return;

            float lean = currentTwoWheelerRoll;
            float t = Time.time;

            if (IsTralaleroSkinActive() && tralaleroAvatarVisual != null && tralaleroAvatarVisual.activeSelf)
            {
                // Posa o Tralalero Tralala montado com firmeza sobre a Moto / Bike / Patinete!
                float pedalOsc = (activeVehicleType == ActiveVehicleType.Bicycle) ? Mathf.Sin(wheelSpinAngle * 0.08f) * 28f : 0f;
                if (activeVehicleType == ActiveVehicleType.Moto)
                {
                    tralaleroAvatarVisual.transform.localPosition = new Vector3(0f, 0.76f, -0.25f);
                    tralaleroAvatarVisual.transform.localRotation = Quaternion.Euler(10f, 0f, lean);
                }
                else if (activeVehicleType == ActiveVehicleType.Bicycle)
                {
                    tralaleroAvatarVisual.transform.localPosition = new Vector3(0f, 0.62f, -0.18f);
                    tralaleroAvatarVisual.transform.localRotation = Quaternion.Euler(11f, 0f, lean);
                }
                else
                {
                    tralaleroAvatarVisual.transform.localPosition = new Vector3(0f, 0.16f, -0.06f);
                    tralaleroAvatarVisual.transform.localRotation = Quaternion.Euler(4f, 0f, lean);
                }

                if (tralaLegL != null) tralaLegL.localRotation = Quaternion.Euler(activeVehicleType == ActiveVehicleType.ElectricScooter ? 0f : -28f + pedalOsc, 0f, -14f);
                if (tralaLegR != null) tralaLegR.localRotation = Quaternion.Euler(activeVehicleType == ActiveVehicleType.ElectricScooter ? 0f : -28f - pedalOsc, 0f,  14f);
                if (tralaArmL != null) tralaArmL.localRotation = Quaternion.Euler(-38f, 0f, -10f);
                if (tralaArmR != null) tralaArmR.localRotation = Quaternion.Euler(-38f, 0f,  10f);
                if (tralaTail1 != null) tralaTail1.localRotation = Quaternion.Euler(12f, Mathf.Sin(t * 4.5f) * 14f, 0f);
                if (tralaTail2 != null) tralaTail2.localRotation = Quaternion.Euler(8f, Mathf.Sin(t * 4.5f - 0.8f) * 18f, 0f);
                return;
            }

            if (humanAvatarVisual != null && humanAvatarVisual.activeSelf)
            {
                float pedalOsc = (activeVehicleType == ActiveVehicleType.Bicycle) ? Mathf.Sin(wheelSpinAngle * 0.08f) * 32f : 0f;
                if (activeVehicleType == ActiveVehicleType.Moto)
                {
                    humanAvatarVisual.transform.localPosition = new Vector3(0f, 0.24f, -0.28f);
                    humanAvatarVisual.transform.localRotation = Quaternion.Euler(18f, 0f, lean);
                    if (humanLegL != null) humanLegL.localRotation = Quaternion.Euler(-38f, 0f, -14f);
                    if (humanLegR != null) humanLegR.localRotation = Quaternion.Euler(-38f, 0f,  14f);
                    if (humanArmL != null) humanArmL.localRotation = Quaternion.Euler(-68f, 0f, 0f);
                    if (humanArmR != null) humanArmR.localRotation = Quaternion.Euler(-68f, 0f, 0f);
                }
                else if (activeVehicleType == ActiveVehicleType.Bicycle)
                {
                    humanAvatarVisual.transform.localPosition = new Vector3(0f, 0.28f, -0.22f);
                    humanAvatarVisual.transform.localRotation = Quaternion.Euler(14f, 0f, lean);
                    if (humanLegL != null) humanLegL.localRotation = Quaternion.Euler(-30f + pedalOsc, 0f, 0f);
                    if (humanLegR != null) humanLegR.localRotation = Quaternion.Euler(-30f - pedalOsc, 0f, 0f);
                    if (humanArmL != null) humanArmL.localRotation = Quaternion.Euler(-62f, 0f, 0f);
                    if (humanArmR != null) humanArmR.localRotation = Quaternion.Euler(-62f, 0f, 0f);
                }
                else
                {
                    humanAvatarVisual.transform.localPosition = new Vector3(0f, 0.16f, -0.08f);
                    humanAvatarVisual.transform.localRotation = Quaternion.Euler(6f, 0f, lean);
                    if (humanLegL != null) humanLegL.localRotation = Quaternion.identity;
                    if (humanLegR != null) humanLegR.localRotation = Quaternion.identity;
                    if (humanArmL != null) humanArmL.localRotation = Quaternion.Euler(-52f, 0f, 0f);
                    if (humanArmR != null) humanArmR.localRotation = Quaternion.Euler(-52f, 0f, 0f);
                }
                return;
            }

            GameObject capyVis = GetActiveCapybaraVisual();
            if (capyVis != null && capyVis.activeSelf)
            {
                if (activeVehicleType == ActiveVehicleType.Moto)
                {
                    capyVis.transform.localPosition = new Vector3(0f, 0.72f, -0.24f);
                    capyVis.transform.localRotation = Quaternion.Euler(14f, 0f, lean);
                }
                else if (activeVehicleType == ActiveVehicleType.Bicycle)
                {
                    capyVis.transform.localPosition = new Vector3(0f, 0.78f, -0.20f);
                    capyVis.transform.localRotation = Quaternion.Euler(12f, 0f, lean);
                }
                else
                {
                    capyVis.transform.localPosition = new Vector3(0f, 0.16f, -0.08f);
                    capyVis.transform.localRotation = Quaternion.Euler(4f, 0f, lean);
                }
            }
        }

        private void HandleInputs()
        {
            bool allowJoystick = (controlScheme != InputControlScheme.Mouse_E_Teclado);
            bool allowMouseKb = (controlScheme != InputControlScheme.Joystick_VR_Xbox);
            bool editorActive = (RecifeCreativeEditor.Instance != null && RecifeCreativeEditor.Instance.isEditorActive);

            // 1. SUPORTE A CONTROLE DE XBOX ONE S (Bluetooth / USB)
#if ENABLE_INPUT_SYSTEM
            var gamepad = allowJoystick ? Gamepad.current : null;
            if (gamepad != null)
            {
                // Botão SELECT / VIEW (ou START / MENU): Abre/Retorna ao Menu Inicial instantaneamente
                if (gamepad.selectButton.wasPressedThisFrame || gamepad.startButton.wasPressedThisFrame)
                {
                    ToggleMenu();
                }

                if (!isGameActive)
                {
                    if (RecifeGtaSaHudAndMenu.Instance != null) return;
                    // Navegação Vertical (D-Pad ou Analógico Esquerdo)
                    float dY = gamepad.dpad.y.ReadValue();
                    float sY = gamepad.leftStick.y.ReadValue();
                    float navY = Mathf.Abs(dY) > 0.2f ? dY : sY;

                    if (navY < -0.55f && !dpadDownLatched)
                    {
                        dpadDownLatched = true;
                        NavigateMenuVertical(1);
                    }
                    else if (navY > 0.55f && !dpadUpLatched)
                    {
                        dpadUpLatched = true;
                        NavigateMenuVertical(-1);
                    }
                    else if (Mathf.Abs(navY) < 0.25f)
                    {
                        dpadDownLatched = false;
                        dpadUpLatched = false;
                    }

                    // Navegação Horizontal (Ajuste de Hora do Sol / Configurações)
                    float dX = gamepad.dpad.x.ReadValue();
                    float sX = gamepad.leftStick.x.ReadValue();
                    float navX = Mathf.Abs(dX) > 0.2f ? dX : sX;

                    if (navX > 0.55f && !dpadRightLatched)
                    {
                        dpadRightLatched = true;
                        NavigateMenuHorizontal(1);
                    }
                    else if (navX < -0.55f && !dpadLeftLatched)
                    {
                        dpadLeftLatched = true;
                        NavigateMenuHorizontal(-1);
                    }
                    else if (Mathf.Abs(navX) < 0.25f)
                    {
                        dpadRightLatched = false;
                        dpadLeftLatched = false;
                    }

                    if (gamepad.aButton.wasPressedThisFrame) ExecuteMenuSelection();
                    if (gamepad.bButton.wasPressedThisFrame && currentMenuState != MenuState.StartMenu) ShowStartMenu();
                    return; // Menu ativo pausa locomoção
                }

                // Em Jogo: Giro 360° com Analógico Direito do Xbox (quando não está transformando objeto no editor)
                Vector2 rStick = gamepad.rightStick.ReadValue();
                if (Mathf.Abs(rStick.x) > 0.12f)
                {
                    if (snapTurnEnabled)
                    {
                        if (Time.time > snapTurnCooldown)
                        {
                            transform.Rotate(0f, Mathf.Sign(rStick.x) * snapTurnAngle, 0f);
                            snapTurnCooldown = Time.time + 0.35f;
                        }
                    }
                    else
                    {
                        transform.Rotate(0f, rStick.x * vrTurnSpeed * Time.deltaTime, 0f);
                    }
                }

                // Altitude / Zoom com Analógico Direito Y
                if (Mathf.Abs(rStick.y) > 0.15f)
                {
                    if (currentMode == LocomotionMode.Modo_Voo_Drone_360)
                    {
                        cc.Move(Vector3.up * rStick.y * flightVerticalSpeed * Time.deltaTime);
                    }
                    else if (isThirdPerson)
                    {
                        thirdPersonDistance = Mathf.Clamp(thirdPersonDistance - rStick.y * 3.5f * Time.deltaTime, 1.8f, 9.0f);
                        UpdateVisualsAndCamera();
                    }
                }

                // Botão TRIÂNGULO (PlayStation) / Y (Xbox) [buttonNorth]:
                // Perto de veículo ou dentro de veículo -> Roubar / Entrar / Sair estilo GTA!
                // Caso contrário, alterna Bípede <-> Quadrúpede na Capivara ou Câmera 1ª/3ª!
                if (gamepad.yButton.wasPressedThisFrame)
                {
                    if (currentMode == LocomotionMode.Veiculo_Urbano_Recife || !string.IsNullOrEmpty(currentHijackPrompt))
                        TryHijackOrToggleVehicle();
                    else if (IsCapybaraSkinActive() && currentMode == LocomotionMode.Pedestre_1aPessoa_1_70m)
                        ToggleCapybaraQuadrupedStance();
                    else
                        ToggleCameraPerspective();
                }

                // MORDIDA DO TRALALERO TRALALA ao apertar R1 (RB) ou RT (R2)!!
                if (IsTralaleroSkinActive())
                {
                    if (gamepad.rightShoulder.wasPressedThisFrame)
                        TriggerTralaleroBite();

                    bool rtDown = gamepad.rightTrigger.ReadValue() > 0.45f;
                    if (rtDown && !tralaRtLatched)
                    {
                        tralaRtLatched = true;
                        TriggerTralaleroBite();
                    }
                    else if (!rtDown)
                    {
                        tralaRtLatched = false;
                    }
                }
                else
                {
                    tralaRtLatched = false;
                }

                // Pressionar o analógico direito (R3) sempre alterna 1ª <-> 3ª Pessoa mesmo jogando de Capivara!
                if (gamepad.rightStickButton.wasPressedThisFrame) ToggleCameraPerspective();

                // Botão B / Círculo: Interagir (Catar Lixo / Comer Caranguejo / Revitalizar Prédio) ou Ciclar Locomoção
                if (gamepad.bButton.wasPressedThisFrame)
                {
                    if (!TryContextInteract())
                        CycleNextLocomotionMode();
                }
            }
#endif

            // 2. SUPORTE A CONTROLES DO META QUEST 3S
            InputDevice rightHand = allowJoystick ? InputDevices.GetDeviceAtXRNode(XRNode.RightHand) : default;
            InputDevice leftHand = allowJoystick ? InputDevices.GetDeviceAtXRNode(XRNode.LeftHand) : default;

            // Navegação de Menu pelo Analógico Esquerdo ou Direito do Quest (apenas se o menu legado estiver ativo)
            if (!isGameActive && RecifeGtaSaHudAndMenu.Instance == null && (leftHand.isValid || rightHand.isValid))
            {
                Vector2 vrNav = Vector2.zero;
                if (leftHand.isValid && leftHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 lNav) && lNav.sqrMagnitude > 0.04f)
                    vrNav = lNav;
                else if (rightHand.isValid && rightHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 rNav) && rNav.sqrMagnitude > 0.04f)
                    vrNav = rNav;

                if (vrNav.y < -0.55f && !dpadDownLatched) { dpadDownLatched = true; NavigateMenuVertical(1); }
                else if (vrNav.y > 0.55f && !dpadUpLatched) { dpadUpLatched = true; NavigateMenuVertical(-1); }
                else if (Mathf.Abs(vrNav.y) < 0.25f) { dpadDownLatched = false; dpadUpLatched = false; }

                if (vrNav.x > 0.55f && !dpadRightLatched) { dpadRightLatched = true; NavigateMenuHorizontal(1); }
                else if (vrNav.x < -0.55f && !dpadLeftLatched) { dpadLeftLatched = true; NavigateMenuHorizontal(-1); }
                else if (Mathf.Abs(vrNav.x) < 0.25f) { dpadRightLatched = false; dpadLeftLatched = false; }
            }

            if (rightHand.isValid)
            {
                Vector2 rAxis = Vector2.zero;
                bool editorEditingGroup = editorActive && RecifeCreativeEditor.Instance.isSelectionConfirmed;
                if (!editorEditingGroup && rightHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out rAxis))
                {
                    if (Mathf.Abs(rAxis.x) > 0.12f && isGameActive)
                    {
                        if (snapTurnEnabled)
                        {
                            if (Time.time > snapTurnCooldown)
                            {
                                transform.Rotate(0f, Mathf.Sign(rAxis.x) * snapTurnAngle, 0f);
                                snapTurnCooldown = Time.time + 0.35f;
                            }
                        }
                        else
                        {
                            transform.Rotate(0f, rAxis.x * vrTurnSpeed * Time.deltaTime, 0f);
                        }
                    }

                    if (Mathf.Abs(rAxis.y) > 0.15f && isGameActive)
                    {
                        if (currentMode == LocomotionMode.Modo_Voo_Drone_360)
                            cc.Move(Vector3.up * rAxis.y * flightVerticalSpeed * Time.deltaTime);
                        else if (isThirdPerson)
                        {
                            thirdPersonDistance = Mathf.Clamp(thirdPersonDistance - rAxis.y * 3.5f * Time.deltaTime, 1.8f, 9.0f);
                            UpdateVisualsAndCamera();
                        }
                    }
                }

                // Botão A (no Modo Editor, o próprio Editor usa o botão A para trocar ferramenta)
                bool btnA = false;
                if (rightHand.TryGetFeatureValue(CommonUsages.primaryButton, out btnA))
                {
                    if (btnA && !vrBtnALatched)
                    {
                        vrBtnALatched = true;
                        if (!isGameActive && RecifeGtaSaHudAndMenu.Instance == null) ExecuteMenuSelection();
                        else if (isGameActive) ToggleCameraPerspective();
                    }
                    else if (!btnA) vrBtnALatched = false;
                }

                // Botão B
                bool btnB = false;
                if (rightHand.TryGetFeatureValue(CommonUsages.secondaryButton, out btnB))
                {
                    if (btnB && !vrBtnBLatched)
                    {
                        vrBtnBLatched = true;
                        if (!isGameActive && RecifeGtaSaHudAndMenu.Instance == null) ShowStartMenu();
                        else if (isGameActive) CycleNextLocomotionMode();
                    }
                    else if (!btnB) vrBtnBLatched = false;
                }

                // Grip / Trigger direito no Quest 3S -> Mordida do Tralalero Tralala!
                if (isGameActive && IsTralaleroSkinActive())
                {
                    bool vrGrip = false;
                    rightHand.TryGetFeatureValue(CommonUsages.gripButton, out vrGrip);
                    bool vrTrig = false;
                    bool unarmed = (RecifeCapybaraPistol.Instance == null || !RecifeCapybaraPistol.Instance.isPistolEquipped);
                    if (unarmed) rightHand.TryGetFeatureValue(CommonUsages.triggerButton, out vrTrig);
                    bool biteDown = vrGrip || vrTrig;
                    if (biteDown && !tralaVrGripLatched)
                    {
                        tralaVrGripLatched = true;
                        TriggerTralaleroBite();
                    }
                    else if (!biteDown)
                    {
                        tralaVrGripLatched = false;
                    }
                }
            }

            if (leftHand.isValid)
            {
                // Botão Y ou Menu do controle esquerdo: Botão SELECT / Abertura de Menu
                bool btnY = false;
                if (leftHand.TryGetFeatureValue(CommonUsages.secondaryButton, out btnY) ||
                    leftHand.TryGetFeatureValue(CommonUsages.menuButton, out btnY))
                {
                    if (btnY && !vrBtnYLatched)
                    {
                        vrBtnYLatched = true;
                        ToggleMenu();
                    }
                    else if (!btnY) vrBtnYLatched = false;
                }

                // Botão X (no Modo Editor, o próprio Editor usa X para limpar seleção)
                bool btnX = false;
                if (leftHand.TryGetFeatureValue(CommonUsages.primaryButton, out btnX))
                {
                    if (btnX && !vrBtnXLatched)
                    {
                        vrBtnXLatched = true;
                        if (isGameActive && !editorActive) CycleNextLocomotionMode();
                    }
                    else if (!btnX) vrBtnXLatched = false;
                }

                // Grip Esquerdo no Meta Quest 3S: Interação contextual (catar lixo, comer caranguejo-uçá, revitalizar prédio)
                if (leftHand.TryGetFeatureValue(CommonUsages.gripButton, out bool lGrip))
                {
                    if (lGrip && !vrLeftGripLatched)
                    {
                        vrLeftGripLatched = true;
                        if (isGameActive && !editorActive) TryContextInteract();
                    }
                    else if (!lGrip) vrLeftGripLatched = false;
                }
            }

            // 3. TECLADO & MOUSE PC
#if ENABLE_INPUT_SYSTEM
            var kb = allowMouseKb ? Keyboard.current : null;
            var mouse = allowMouseKb ? Mouse.current : null;
            bool overlayPanelOpen = RecifeGrandeRecifeBusAPI.IsPanelOpen ||
                                    (RecifeCttuLiveCameras.Instance != null && RecifeCttuLiveCameras.Instance.IsMonitorOpen);

            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame)
                {
                    if (RecifeGrandeRecifeBusAPI.IsPanelOpen && RecifeGrandeRecifeBusAPI.Instance != null)
                    {
                        RecifeGrandeRecifeBusAPI.Instance.CloseBusPanel();
                        return;
                    }
                    if (RecifeCttuLiveCameras.Instance != null && RecifeCttuLiveCameras.Instance.IsMonitorOpen)
                    {
                        RecifeCttuLiveCameras.Instance.CloseMonitorPublic(this);
                        return;
                    }
                    if (RecifeCinematicModes.Instance != null && RecifeCinematicModes.Instance.isCinematicActive)
                    {
                        RecifeCinematicModes.Instance.SetCinematicMode(CinematicCameraMode.Modo_Livre);
                        return;
                    }
                }

                if (kb.escapeKey.wasPressedThisFrame || kb.mKey.wasPressedThisFrame)
                {
                    if (RecifeGrandeRecifeBusAPI.IsPanelOpen && RecifeGrandeRecifeBusAPI.Instance != null)
                        RecifeGrandeRecifeBusAPI.Instance.CloseBusPanel();
                    if (RecifeCttuLiveCameras.Instance != null && RecifeCttuLiveCameras.Instance.IsMonitorOpen)
                        RecifeCttuLiveCameras.Instance.CloseMonitorPublic(this);
                    mouseLookLocked = false;
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                    if (kb.mKey.wasPressedThisFrame && isGameActive && RecifeGtaSaHudAndMenu.Instance != null)
                        RecifeGtaSaHudAndMenu.Instance.RequestOpenMapPage();
                    ToggleMenu();
                }

                if (!isGameActive)
                {
                    // No Desktop com a HUD/Menu GTA SA ativa, a navegação do menu é feita pelo RecifeGtaSaHudAndMenu
                    if (!UnityEngine.XR.XRSettings.isDeviceActive && RecifeGtaSaHudAndMenu.Instance != null)
                        return;
                    if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame) NavigateMenuVertical(1);
                    if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame) NavigateMenuVertical(-1);
                    if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) NavigateMenuHorizontal(1);
                    if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) NavigateMenuHorizontal(-1);
                    if (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) ExecuteMenuSelection();
                    return;
                }

                if (kb.f2Key.wasPressedThisFrame)
                {
                    mouseLookLocked = !mouseLookLocked;
                    Cursor.lockState = mouseLookLocked ? CursorLockMode.Locked : CursorLockMode.None;
                    Cursor.visible = !mouseLookLocked;
                }

                if (kb.vKey.wasPressedThisFrame) CycleNextLocomotionMode();
                if (kb.pKey.wasPressedThisFrame) ToggleCameraPerspective();
                if (kb.kKey.wasPressedThisFrame) CyclePlayerSkin();
                if (kb.gKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame) ToggleCapybaraQuadrupedStance();
                if (kb.tKey.wasPressedThisFrame) { if (RecifeSunSkyController.Instance != null) RecifeSunSkyController.Instance.CycleNextPreset(); UpdateMenuDisplay(); }
                if (kb.f9Key.wasPressedThisFrame) { if (RecifeCinematicModes.Instance != null) RecifeCinematicModes.Instance.CycleNextCinematicMode(); UpdateMenuDisplay(); }
                if (kb.fKey.wasPressedThisFrame) { TryHijackOrToggleVehicle(); }
                if (!editorActive && !overlayPanelOpen && (kb.eKey.wasPressedThisFrame || kb.cKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame))
                {
                    TryContextInteract();
                }
                if (kb.rKey.wasPressedThisFrame && IsTralaleroSkinActive()) { TriggerTralaleroBite(); }
                if (kb.lKey.wasPressedThisFrame) { if (RecifeCinematicFilter.Instance != null) RecifeCinematicFilter.Instance.ToggleLetterboxBars(); UpdateMenuDisplay(); }
                if (kb.bKey.wasPressedThisFrame && isGameActive) { if (RecifeTrafficSystem.Instance != null) RecifeTrafficSystem.Instance.SetTrafficActive(!RecifeTrafficSystem.Instance.trafficEnabled); UpdateMenuDisplay(); }

                // Teleportes rápidos agora exigem ALT + 1..7 para nunca teleportar por engano durante o jogo!
                if (kb.leftAltKey.isPressed || kb.rightAltKey.isPressed)
                {
                    if (kb.digit1Key.wasPressedThisFrame) TeleportTo(new Vector3(16f, 0.2f, -6f), -32f); // Marco Zero
                    if (kb.digit2Key.wasPressedThisFrame) TeleportTo(new Vector3(206f, 2.5f, -98f), 25f); // Torre de Cristal de Brennand
                    if (kb.digit3Key.wasPressedThisFrame) TeleportTo(new Vector3(-305.16f, 1.0f, 2.93f), -90f); // Bandepe 222
                    if (kb.digit4Key.wasPressedThisFrame) TeleportTo(new Vector3(-243f, 1.0f, 46f), -90f); // Banco do Brasil
                    if (kb.digit5Key.wasPressedThisFrame) TeleportTo(new Vector3(-80f, 1.0f, 120f), 45f); // Bom Jesus
                    if (kb.digit6Key.wasPressedThisFrame) TeleportTo(new Vector3(-180f, 4.0f, -120f), 110f); // Ponte Maurício de Nassau
                    if (kb.digit7Key.wasPressedThisFrame) TeleportTo(new Vector3(-297f, 3.5f, 75f), 135f); // Ponte Buarque de Macedo
                }
            }

            // Mouse & Trackpad Look 360° no PC/Mac
            if (isGameActive && !UnityEngine.XR.XRSettings.isDeviceActive)
            {
                if (overlayPanelOpen)
                {
                    mouseLookLocked = false;
                    if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
                    if (!Cursor.visible) Cursor.visible = true;
                }
                else
                {
                    bool pistolArmed = (RecifeCapybaraPistol.Instance != null && RecifeCapybaraPistol.Instance.isPistolEquipped);
                    // Clique esquerdo quando desarmado também coleta lixo / interage com o casarão!
                    if (mouse != null && mouse.leftButton.wasPressedThisFrame && !pistolArmed && !editorActive)
                    {
                        TryContextInteract();
                    }
                    if (IsTralaleroSkinActive() && mouse != null)
                    {
                        if (mouse.rightButton.wasPressedThisFrame || (!pistolArmed && mouseLookLocked && mouse.leftButton.wasPressedThisFrame))
                            TriggerTralaleroBite();
                    }
                    // Garante que TrackedPoseDriver não sobrescreva a câmera no PC/Mac
                    var tpdDesktop = cameraTransform != null ? cameraTransform.GetComponent<TrackedPoseDriver>() : null;
                    if (tpdDesktop != null && tpdDesktop.enabled) tpdDesktop.enabled = false;

                    // Clicar na janela de jogo ativa o mouse-look 360° automaticamente
                    if (mouse != null && mouse.leftButton.wasPressedThisFrame && !mouseLookLocked && !editorActive)
                    {
                        mouseLookLocked = true;
                        Cursor.lockState = CursorLockMode.Locked;
                        Cursor.visible = false;
                    }

                    bool lookActive = mouseLookLocked || (mouse != null && (mouse.rightButton.isPressed || (mouse.leftButton.isPressed && !editorActive)));
                    if (lookActive && mouse != null)
                    {
                    Vector2 delta = mouse.delta.ReadValue();
                    if (delta.sqrMagnitude > 0.0001f)
                    {
                        transform.Rotate(0f, delta.x * mouseSensitivity * 1.35f, 0f);
                        float ySign = invertMouseY ? 1f : -1f;
                        pitch = Mathf.Clamp(pitch + ySign * delta.y * mouseSensitivity * 1.35f, -82f, 82f);
                        if (cameraTransform != null)
                        {
                            cameraTransform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
                        }
                    }
                    }
                }

                // Giro 360° também pelo teclado (Q/E segurado por >0.18s ou Setas Esq/Dir no modo Pedestre/Carro)
                if (kb != null && currentMode != LocomotionMode.Modo_Voo_Drone_360)
                {
                    float keyYaw = 0f;
                    if (kb.qKey.isPressed) keyYaw -= 1f;
                    if (kb.eKey.isPressed)
                    {
                        eKeyHoldTimer += Time.deltaTime;
                        if (currentMode != LocomotionMode.Pedestre_1aPessoa_1_70m || eKeyHoldTimer >= 0.18f)
                            keyYaw += 1f;
                    }
                    else
                    {
                        eKeyHoldTimer = 0f;
                    }
                    if (Mathf.Abs(keyYaw) > 0.01f)
                    {
                        transform.Rotate(0f, keyYaw * vrTurnSpeed * Time.deltaTime, 0f);
                    }
                }
            }
#endif
        }

        private Vector2 GetMoveInput()
        {
            Vector2 input = Vector2.zero;

            // Analógico Esquerdo do Quest
            InputDevice leftHand = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            if (leftHand.isValid)
            {
                Vector2 lAxis = Vector2.zero;
                if (leftHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out lAxis))
                {
                    if (lAxis.sqrMagnitude > 0.02f) input = lAxis;
                }
            }

#if ENABLE_INPUT_SYSTEM
            // Analógico Esquerdo do Xbox One S
            var gamepad = Gamepad.current;
            if (gamepad != null)
            {
                Vector2 gAxis = gamepad.leftStick.ReadValue();
                if (gAxis.sqrMagnitude > 0.02f) input = gAxis;
            }

            // Teclado WASD
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) input.y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) input.y -= 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) input.x -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) input.x += 1f;
            }
#endif
            Vector2 result = Vector2.ClampMagnitude(input, 1f);
            if (result.sqrMagnitude > 0.05f && RecifeCinematicModes.Instance != null && RecifeCinematicModes.Instance.isCinematicActive)
            {
                RecifeCinematicModes.Instance.SetCinematicMode(CinematicCameraMode.Modo_Livre);
                UpdateMenuDisplay();
            }
            return result;
        }

        private void UpdatePedestrianMovement()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (crashCooldownTimer > 0f) crashCooldownTimer -= dt;
            if (cameraShakeTimer > 0f) cameraShakeTimer -= dt;
            if (slipFallTimer > 0f) slipFallTimer = Mathf.Max(0f, slipFallTimer - dt);

            Vector2 input = IsSlipping ? Vector2.zero : GetMoveInput();
            bool isSprinting = !IsSlipping && (input.magnitude > 0.82f);

#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null && kb.leftShiftKey.isPressed) isSprinting = true;
            var gp = Gamepad.current;
            if (gp != null && gp.rightShoulder.isPressed) isSprinting = true;
#endif

            // 1. Verifica entrada/saída na água do Rio Capibaribe & Estuário!
            bool inWaterNow = false;
            float waterSurfY = -0.22f;
            if (RecifeWaterSystem.Instance != null)
            {
                inWaterNow = RecifeWaterSystem.Instance.IsInWater(transform.position, out waterSurfY);
            }

            if (inWaterNow != isSwimming)
            {
                isSwimming = inWaterNow;
                if (isSwimming && RecifeWaterSystem.Instance != null)
                {
                    RecifeWaterSystem.Instance.TriggerSplash(transform.position, 1.15f, true);
                    verticalVelocity = Mathf.Max(verticalVelocity * 0.25f, -0.8f);
                }
                UpdateVisualsAndCamera();
            }

            bool isCapy = IsCapybaraSkinActive();
            float baseWalk = (isCapy && isQuadrupedMode) ? quadWalkSpeed : walkSpeed;
            float baseRun  = (isCapy && isQuadrupedMode) ? quadSprintSpeed : sprintSpeed;
            float speed = isSwimming
                ? (isSprinting ? fastSwimSpeed : swimSpeed)
                : (isSprinting ? baseRun : baseWalk);

            Vector3 moveDir = transform.forward * input.y + transform.right * input.x;
            Vector3 horizontalMove = moveDir * speed + pedestrianKnockbackVel;
            currentPlanarSpeed = new Vector2(horizontalMove.x, horizontalMove.z).magnitude;
            pedestrianKnockbackVel = Vector3.MoveTowards(pedestrianKnockbackVel, Vector3.zero, 12f * dt);

            // Verifica se algum ônibus/carro do trânsito autônomo atropelou o jogador na pista!
            if (!isSwimming && crashCooldownTimer <= 0f && RecifeTrafficSystem.Instance != null)
            {
                var fleet = RecifeTrafficSystem.Instance.activeVehicles;
                for (int i = 0; i < fleet.Count; i++)
                {
                    var v = fleet[i];
                    if (v == null || v.currentSpeed < 3.5f) continue;
                    Vector3 d = transform.position - v.transform.position;
                    d.y = 0f;
                    float hitDist = (v.vehicleType == RecifeVehicleType.OnibusGrandeRecife) ? 3.2f : 2.1f;
                    if (d.magnitude < hitDist && Vector3.Dot(d.normalized, v.transform.forward) > 0.35f)
                    {
                        pedestrianKnockbackVel = v.transform.forward * (v.currentSpeed * 0.95f) + Vector3.Cross(Vector3.up, v.transform.forward) * 2.5f;
                        verticalVelocity = 4.2f;
                        crashCooldownTimer = 1.2f;
                        cameraShakeTimer = 0.35f;
                        RecifeVehicle.PlayCrashSoundAt(transform.position, 0.75f, true);
                        if (RecifeCitizenSystem.Instance != null)
                            RecifeCitizenSystem.Instance.ApplyDamage(16f, "ATROPELADO PELO TRANSITO! (-16 VIDA)");
                        break;
                    }
                }
            }

            float inputMag = Mathf.Clamp01(input.magnitude);
            if (inputMag > 0.06f)
            {
                targetAnimSpeedParam = isSprinting ? Mathf.Lerp(1.1f, 2.0f, inputMag) : Mathf.Lerp(0.25f, 1.0f, inputMag);
                float desiredLocalYaw = Mathf.Atan2(input.x, input.y) * Mathf.Rad2Deg;
                avatarLocalYaw = Mathf.LerpAngle(avatarLocalYaw, desiredLocalYaw, dt * 11f);
            }
            else
            {
                targetAnimSpeedParam = 0f;
                avatarLocalYaw = Mathf.LerpAngle(avatarLocalYaw, 0f, dt * 6f);
            }

            if (isSwimming)
            {
                // Empuxo hidrostático (flutuação suave na superfície do rio, tanto para a Capivara quanto para o Boneco Humano!)
                float targetBodyY = isCapy ? (waterSurfY - 0.14f) : (waterSurfY - 0.22f);
                float buoyError = targetBodyY - transform.position.y;
                verticalVelocity = Mathf.Lerp(verticalVelocity, buoyError * 6.5f, dt * 7f);

                // Pular na água dá impulso para subir escadas do cais, muretas baixas ou subir nos barquinhos!
#if ENABLE_INPUT_SYSTEM
                if ((kb != null && kb.spaceKey.wasPressedThisFrame) ||
                    (gp != null && gp.aButton.wasPressedThisFrame && isGameActive))
                {
                    verticalVelocity = 5.4f;
                    if (RecifeWaterSystem.Instance != null)
                        RecifeWaterSystem.Instance.TriggerSplash(transform.position, 0.85f, true);
                }
#endif
                swimRippleTimer -= dt;
                if (swimRippleTimer <= 0f && RecifeWaterSystem.Instance != null)
                {
                    swimRippleTimer = (inputMag > 0.1f) ? 0.32f : 0.85f;
                    RecifeWaterSystem.Instance.TriggerSwimStrokeRipple(transform.position, inputMag > 0.1f);
                }
            }
            else if (cc.isGrounded)
            {
                verticalVelocity = -1.5f;
#if ENABLE_INPUT_SYSTEM
                if ((kb != null && kb.spaceKey.wasPressedThisFrame) ||
                    (gp != null && gp.aButton.wasPressedThisFrame && isGameActive))
                {
                    verticalVelocity = jumpForce;
                }
#endif
            }
            else
            {
                verticalVelocity = Mathf.Max(verticalVelocity + Physics.gravity.y * 1.8f * dt, -16f);
            }

            cc.Move((horizontalMove + Vector3.up * verticalVelocity) * dt);
            ApplyCameraShakeIfNeeded();
        }

        private void ApplyCameraShakeIfNeeded()
        {
            if (cameraTransform == null || UnityEngine.XR.XRSettings.isDeviceActive)
                return;

            if (slipFallTimer > 0f)
            {
                // Efeito físico de escorregão e queda no Desktop (sem girar HMD em VR para conforto total)
                float rollTilt = Mathf.Sin(Mathf.Clamp01(slipFallTimer / 1.25f) * Mathf.PI) * 26f;
                cameraTransform.localRotation = Quaternion.Euler(pitch + 14f * Mathf.Clamp01(slipFallTimer), 0f, rollTilt);
                return;
            }

            if (cameraShakeTimer > 0f)
            {
                float s = cameraShakeTimer * 4.5f;
                cameraTransform.localRotation = Quaternion.Euler(
                    pitch + UnityEngine.Random.Range(-s, s),
                    UnityEngine.Random.Range(-s, s),
                    UnityEngine.Random.Range(-s * 0.6f, s * 0.6f));
            }
        }

        private void UpdateCharacterSkinAnimations()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            currentAnimSpeedParam = Mathf.MoveTowards(currentAnimSpeedParam, targetAnimSpeedParam, dt * 7.5f);
            bool grounded = isSwimming || (cc == null) || cc.isGrounded || (verticalVelocity <= 0.1f && transform.position.y < 0.65f);

            // 1. Animação Esquelética de qualquer Skin de Capivara ativa (Low-Poly Carpincho OU Capivara 2): Bípede <-> Quadrúpede + Nado + Pulo!
            GameObject activeCapyVis = GetActiveCapybaraVisual();
            if (activeCapyVis != null && activeCapyVis.activeSelf)
            {
                if (currentMode == LocomotionMode.Pedestre_1aPessoa_1_70m)
                {
                    activeCapyVis.transform.localPosition = Vector3.zero;
                    activeCapyVis.transform.localRotation = Quaternion.Euler(0f, avatarLocalYaw, 0f);
                }
                Animator activeAnim = (activeCapyVis == capybaraLowPolyVisual) ? capybaraLowPolyAnimator : capybaraAnimator;
                if (activeAnim == null)
                    activeAnim = activeCapyVis.GetComponentInChildren<Animator>(true);

                if (activeAnim != null && activeAnim.runtimeAnimatorController != null)
                {
                    bool riding = (currentMode == LocomotionMode.Veiculo_Urbano_Recife);
                    activeAnim.SetFloat("Speed", riding ? 0f : currentAnimSpeedParam);
                    activeAnim.SetBool("IsGrounded", grounded || riding);
                    activeAnim.SetBool("IsQuadruped", !riding && isQuadrupedMode);
                    activeAnim.SetBool("IsSwimming", !riding && isSwimming);
                }
            }

            // 1B. Animação da Skin Tralalero Tralala (idle / walk / sprint / swim)!
            if (tralaleroAvatarVisual != null && tralaleroAvatarVisual.activeSelf)
            {
                if (currentMode == LocomotionMode.Pedestre_1aPessoa_1_70m)
                {
                    if (isSwimming)
                    {
                        tralaleroAvatarVisual.transform.localPosition = new Vector3(0f, 0.14f, 0f);
                        tralaleroAvatarVisual.transform.localRotation = Quaternion.Euler(22f, avatarLocalYaw, 0f);
                    }
                    else
                    {
                        tralaleroAvatarVisual.transform.localPosition = Vector3.zero;
                        tralaleroAvatarVisual.transform.localRotation = Quaternion.Euler(0f, avatarLocalYaw, 0f);
                    }
                }
                if (tralaleroAnimator != null && tralaleroAnimator.runtimeAnimatorController != null)
                {
                    bool riding = (currentMode == LocomotionMode.Veiculo_Urbano_Recife);
                    tralaleroAnimator.enabled = !riding;
                    if (!riding)
                    {
                        tralaleroAnimator.SetFloat("Speed", isSwimming ? Mathf.Max(0.8f, currentAnimSpeedParam) : currentAnimSpeedParam);
                        tralaleroAnimator.SetBool("IsGrounded", grounded);
                    }
                }
            }

            // 2. Animação Procedural do Boneco Humano (1.75m): Caminhada, Corrida e NATAÇÃO (Crawl/Peito) na Água!
            if (humanAvatarVisual != null && humanAvatarVisual.activeSelf)
            {
                if (isSwimming)
                {
                    // Corpo humano flutua horizontalmente na superfície da água com cabeça erguida e braçadas de nado!
                    humanAvatarVisual.transform.localPosition = new Vector3(0f, 0.24f, -0.45f);
                    humanAvatarVisual.transform.localRotation = Quaternion.Euler(78f, avatarLocalYaw, 0f);
                    if (humanHead != null) humanHead.localRotation = Quaternion.Euler(-66f, 0f, 0f);

                    humanWalkCyclePhase += dt * (currentAnimSpeedParam > 0.1f ? 9.5f : 3.2f);
                    float stroke = Mathf.Sin(humanWalkCyclePhase);
                    float strokeCos = Mathf.Cos(humanWalkCyclePhase);
                    if (humanArmL != null) humanArmL.localRotation = Quaternion.Euler(-135f + stroke * 52f, 0f, -18f - strokeCos * 14f);
                    if (humanArmR != null) humanArmR.localRotation = Quaternion.Euler(-135f - stroke * 52f, 0f,  18f + strokeCos * 14f);
                    if (humanLegL != null) humanLegL.localRotation = Quaternion.Euler(stroke * 26f, 0f, 0f);
                    if (humanLegR != null) humanLegR.localRotation = Quaternion.Euler(-stroke * 26f, 0f, 0f);
                }
                else
                {
                    humanAvatarVisual.transform.localPosition = Vector3.zero;
                    humanAvatarVisual.transform.localRotation = Quaternion.Euler(0f, avatarLocalYaw, 0f);
                    if (humanHead != null) humanHead.localRotation = Quaternion.identity;

                    if (currentAnimSpeedParam > 0.05f)
                    {
                        humanWalkCyclePhase += dt * Mathf.Lerp(6.5f, 12.5f, Mathf.Clamp01(currentAnimSpeedParam - 0.8f));
                        float swing = Mathf.Sin(humanWalkCyclePhase) * Mathf.Clamp(currentAnimSpeedParam * 28f, 0f, 42f);
                        if (humanLegL != null) humanLegL.localRotation = Quaternion.Euler(swing, 0f, 0f);
                        if (humanLegR != null) humanLegR.localRotation = Quaternion.Euler(-swing, 0f, 0f);
                        if (humanArmL != null) humanArmL.localRotation = Quaternion.Euler(-swing * 0.8f, 0f, 0f);
                        if (humanArmR != null) humanArmR.localRotation = Quaternion.Euler(swing * 0.8f, 0f, 0f);
                    }
                    else
                    {
                        if (humanLegL != null) humanLegL.localRotation = Quaternion.Slerp(humanLegL.localRotation, Quaternion.identity, dt * 8f);
                        if (humanLegR != null) humanLegR.localRotation = Quaternion.Slerp(humanLegR.localRotation, Quaternion.identity, dt * 8f);
                        if (humanArmL != null) humanArmL.localRotation = Quaternion.Slerp(humanArmL.localRotation, Quaternion.identity, dt * 8f);
                        if (humanArmR != null) humanArmR.localRotation = Quaternion.Slerp(humanArmL.localRotation, Quaternion.identity, dt * 8f);
                    }
                }
            }
        }

        private void UpdateVehicleMovement()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (crashCooldownTimer > 0f) crashCooldownTimer -= dt;
            if (cameraShakeTimer > 0f) cameraShakeTimer -= dt;

            Vector2 input = GetMoveInput();
            float throttle = input.y;
            float steer = input.x;

#if ENABLE_INPUT_SYSTEM
            var gp = Gamepad.current;
            if (gp != null)
            {
                float rt = gp.rightTrigger.ReadValue();
                float lt = gp.leftTrigger.ReadValue();
                if (rt > 0.05f) throttle = rt;
                else if (lt > 0.05f) throttle = -lt;
            }
#endif

            float preSpeed = currentVehicleSpeed;
            float topSpeed = activeVehicleType switch
            {
                ActiveVehicleType.Moto => 22.5f,
                ActiveVehicleType.Bicycle => 10.8f,
                ActiveVehicleType.ElectricScooter => 9.2f,
                _ => vehicleMaxSpeed
            };
            float accel = activeVehicleType switch
            {
                ActiveVehicleType.Moto => 13.8f,
                ActiveVehicleType.Bicycle => 8.8f,
                ActiveVehicleType.ElectricScooter => 10.2f,
                _ => vehicleAcceleration
            };
            float turnSpd = activeVehicleType switch
            {
                ActiveVehicleType.Moto => 104f,
                ActiveVehicleType.Bicycle => 118f,
                ActiveVehicleType.ElectricScooter => 132f,
                _ => vehicleTurnSpeed
            };

            if (Mathf.Abs(throttle) > 0.05f)
            {
                currentVehicleSpeed = Mathf.MoveTowards(currentVehicleSpeed, throttle * topSpeed, accel * dt);
            }
            else
            {
                currentVehicleSpeed = Mathf.MoveTowards(currentVehicleSpeed, 0f, vehicleBrakeDecel * dt);
            }

            if (Mathf.Abs(currentVehicleSpeed) > 0.2f && Mathf.Abs(steer) > 0.05f)
            {
                float turnFactor = Mathf.Sign(currentVehicleSpeed) * steer;
                transform.Rotate(0f, turnFactor * turnSpd * dt, 0f);
            }

            currentSteerAngle = Mathf.Lerp(currentSteerAngle, -steer * 95f, dt * 8f);
            if (steeringWheelTransform != null)
                steeringWheelTransform.localRotation = Quaternion.Euler(22f, 0f, currentSteerAngle);

            // Animação dinâmica de inclinação (lean), guidão e giro de rodas para Moto, Bike e Patinete!
            float targetRoll = (activeVehicleType != ActiveVehicleType.Car && Mathf.Abs(currentVehicleSpeed) > 0.8f)
                ? -steer * Mathf.Clamp(Mathf.Abs(currentVehicleSpeed) / 14f, 0.35f, 1.0f) * (activeVehicleType == ActiveVehicleType.Moto ? 18f : 11f)
                : 0f;
            currentTwoWheelerRoll = Mathf.Lerp(currentTwoWheelerRoll, targetRoll, dt * 8f);
            wheelSpinAngle += currentVehicleSpeed * 185f * dt;

            if (activeVehicleType == ActiveVehicleType.Moto && motoVisualRoot != null)
            {
                if (motoChassisPivot != null) motoChassisPivot.localRotation = Quaternion.Euler(0f, 0f, currentTwoWheelerRoll);
                if (motoHandlebarPivot != null) motoHandlebarPivot.localRotation = Quaternion.Euler(0f, steer * 24f, 0f);
                if (motoFrontWheel != null) motoFrontWheel.Rotate(Vector3.up, currentVehicleSpeed * 185f * dt, Space.Self);
                if (motoRearWheel != null) motoRearWheel.Rotate(Vector3.up, currentVehicleSpeed * 185f * dt, Space.Self);
            }
            else if (activeVehicleType == ActiveVehicleType.Bicycle && bicycleVisualRoot != null)
            {
                bicycleVisualRoot.transform.localRotation = Quaternion.Euler(0f, 0f, currentTwoWheelerRoll);
                if (bikeHandlebarPivot != null) bikeHandlebarPivot.localRotation = Quaternion.Euler(0f, steer * 28f, 0f);
                if (bikeFrontWheel != null) bikeFrontWheel.Rotate(Vector3.up, currentVehicleSpeed * 185f * dt, Space.Self);
                if (bikeRearWheel != null) bikeRearWheel.Rotate(Vector3.up, currentVehicleSpeed * 185f * dt, Space.Self);
                if (bikePedalCrank != null) bikePedalCrank.localRotation = Quaternion.Euler(wheelSpinAngle * 0.65f, 0f, 0f);
            }
            else if (activeVehicleType == ActiveVehicleType.ElectricScooter && scooterVisualRoot != null)
            {
                scooterVisualRoot.transform.localRotation = Quaternion.Euler(0f, 0f, currentTwoWheelerRoll);
                if (scootHandlebarPivot != null) scootHandlebarPivot.localRotation = Quaternion.Euler(0f, steer * 30f, 0f);
                if (scootFrontWheel != null) scootFrontWheel.Rotate(Vector3.up, currentVehicleSpeed * 420f * dt, Space.Self);
                if (scootRearWheel != null) scootRearWheel.Rotate(Vector3.up, currentVehicleSpeed * 420f * dt, Space.Self);
            }

            if (isThirdPerson && !UnityEngine.XR.XRSettings.isDeviceActive && cameraTransform != null && cameraShakeTimer <= 0f)
            {
                pitch = Mathf.Lerp(pitch, 10f, dt * 4f);
                cameraTransform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }

            // =========================================================================
            // LÓGICA DE BATIDA DE CARRO, ATROPELAMENTO DE PEDESTRES E QUEDA DE BICICLETA
            // =========================================================================
            Vector3 carVelocity = transform.forward * currentVehicleSpeed + carCrashKnockbackVel;
            carCrashKnockbackVel = Vector3.MoveTowards(carCrashKnockbackVel, Vector3.zero, 14f * dt);

            if (Mathf.Abs(currentVehicleSpeed) > 1.8f)
            {
                Vector3 bumperCenter = transform.position + transform.forward * (Mathf.Sign(currentVehicleSpeed) * 1.95f);

                // 1. Atropelamento de Pedestres & Derrubada de Ciclistas / Patinetes!
                if (RecifeCityLifeSystem.Instance != null)
                {
                    int hitCount = RecifeCityLifeSystem.Instance.CheckVehicleRunOver(bumperCenter, transform.forward * currentVehicleSpeed, 1.65f);
                    if (hitCount > 0)
                    {
                        cameraShakeTimer = Mathf.Max(cameraShakeTimer, 0.22f);
                        currentVehicleSpeed *= 0.82f;
                        if (RecifeCitizenSystem.Instance != null)
                            RecifeCitizenSystem.Instance.PenalizeNpcAttack(hitCount);
                    }
                }

                // 2. Batida contra Ônibus, Carros, Táxis e Motos do Trânsito Autônomo!
                if (crashCooldownTimer <= 0f && RecifeTrafficSystem.Instance != null)
                {
                    var fleet = RecifeTrafficSystem.Instance.activeVehicles;
                    for (int i = 0; i < fleet.Count; i++)
                    {
                        var ov = fleet[i];
                        if (ov == null) continue;
                        Vector3 localToCar = ov.transform.InverseTransformPoint(bumperCenter);
                        float halfW = (ov.vehicleType == RecifeVehicleType.OnibusGrandeRecife) ? 1.55f : (ov.vehicleType == RecifeVehicleType.Moto160cc ? 0.85f : 1.25f);
                        float halfL = (ov.vehicleType == RecifeVehicleType.OnibusGrandeRecife) ? 6.30f : (ov.vehicleType == RecifeVehicleType.Moto160cc ? 1.45f : 2.55f);

                        if (Mathf.Abs(localToCar.x) <= halfW && Mathf.Abs(localToCar.z) <= halfL)
                        {
                            Vector3 hitPt = (bumperCenter + ov.transform.position) * 0.5f + Vector3.up * 0.65f;
                            ov.ApplyCollisionOrBulletImpact(hitPt, transform.forward * currentVehicleSpeed * 1.15f, false);

                            Vector3 pushBack = (transform.position - ov.transform.position);
                            pushBack.y = 0f;
                            if (pushBack.sqrMagnitude < 0.01f) pushBack = -transform.forward;
                            carCrashKnockbackVel = pushBack.normalized * Mathf.Clamp(Mathf.Abs(currentVehicleSpeed) * 0.65f, 4.5f, 11f);
                            currentVehicleSpeed = -preSpeed * 0.30f;
                            crashCooldownTimer = 0.55f;
                            cameraShakeTimer = 0.40f;
                            break;
                        }
                    }
                }

                // 3. Batida frontal contra Prédios, Muros ou Postes!
                if (crashCooldownTimer <= 0f && Mathf.Abs(preSpeed) > 6.5f)
                {
                    Vector3 rayOrg = transform.position + Vector3.up * 0.65f;
                    Vector3 rayDir = transform.forward * Mathf.Sign(preSpeed);
                    if (Physics.Raycast(rayOrg, rayDir, out RaycastHit wallHit, 2.35f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        if (wallHit.collider != null && wallHit.collider.transform.root != transform && wallHit.normal.y < 0.35f)
                        {
                            RecifeVehicle.PlayCrashSoundAt(wallHit.point, 0.80f, false);
                            if (RecifeCapybaraPistol.Instance != null)
                                RecifeCapybaraPistol.Instance.SpawnSparkBurst(wallHit.point, wallHit.normal, 12, 1.35f);
                            carCrashKnockbackVel = wallHit.normal * Mathf.Clamp(Mathf.Abs(preSpeed) * 0.55f, 3.5f, 9f);
                            currentVehicleSpeed = -preSpeed * 0.28f;
                            crashCooldownTimer = 0.55f;
                            cameraShakeTimer = 0.35f;
                        }
                    }
                }
            }

            carVelocity.y = cc.isGrounded ? -2.0f : Mathf.Max(verticalVelocity + Physics.gravity.y * 2.0f * dt, -16f);
            verticalVelocity = carVelocity.y;
            cc.Move(carVelocity * dt);
            ApplyCameraShakeIfNeeded();
        }

        private void UpdateFlightMovement()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            Vector2 input = GetMoveInput();
            float verticalInput = 0f;

#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.eKey.isPressed || kb.spaceKey.isPressed) verticalInput += 1f;
                if (kb.qKey.isPressed || kb.leftCtrlKey.isPressed) verticalInput -= 1f;
            }
            var gp = Gamepad.current;
            if (gp != null)
            {
                verticalInput += gp.rightTrigger.ReadValue();
                verticalInput -= gp.leftTrigger.ReadValue();
            }
#endif

            bool turbo = (input.magnitude > 0.85f);
            float maxSpeed = turbo ? flightTurboSpeed : flightBaseSpeed;

            Vector3 camFwd = (cameraTransform != null) ? cameraTransform.forward : transform.forward;
            Vector3 camRight = (cameraTransform != null) ? cameraTransform.right : transform.right;

            Vector3 wishDir = (camFwd * input.y + camRight * input.x + Vector3.up * verticalInput);
            if (wishDir.sqrMagnitude > 1f) wishDir.Normalize();

            float targetSpeed = wishDir.magnitude * maxSpeed;
            currentFlightSpeed = Mathf.MoveTowards(currentFlightSpeed, targetSpeed, 22.0f * dt);
            Vector3 delta = wishDir * currentFlightSpeed * dt;
            if (transform.position.y + delta.y < 0.60f && delta.y < 0f) delta.y = 0f;
            cc.Move(delta);
        }

        public void TeleportTo(Vector3 targetPosition, float yawAngle, bool useGtaTransition = true)
        {
            currentVehicleSpeed = 0f;
            currentFlightSpeed = 0f;
            verticalVelocity = 0f;
            pitch = 0f;

            if (useGtaTransition && RecifeGTACameraTransition.Instance != null &&
                Vector3.Distance(transform.position, targetPosition) > 15f)
            {
                currentMenuState = MenuState.InGame;
                isGameActive = true;
                if (headLockedMenuRoot != null) headLockedMenuRoot.SetActive(false);

                RecifeGTACameraTransition.Instance.PlayTeleportSwitch(transform.position, targetPosition, yawAngle, () =>
                {
                    pitch = 0f;
                    verticalVelocity = 0f;
                    AlignMenuImmediatelyWithView();
                });
                return;
            }

            cc.enabled = false;
            float safeY = Mathf.Max(targetPosition.y, 0.45f);
            if (Physics.Raycast(new Vector3(targetPosition.x, 45f, targetPosition.z), Vector3.down, out RaycastHit hit, 80f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider != null && hit.collider.transform.root != transform)
                    safeY = Mathf.Max(safeY, hit.point.y + 0.25f);
            }
            targetPosition.y = safeY;
            transform.position = targetPosition;
            transform.rotation = Quaternion.Euler(0f, yawAngle, 0f);
            cc.enabled = true;
            AlignMenuImmediatelyWithView();
        }

        private void HandleBuildingInspection()
        {
#if ENABLE_INPUT_SYSTEM
            var gp = Gamepad.current;
            var mouse = Mouse.current;
            bool inspectRequested = (mouse != null && mouse.leftButton.wasPressedThisFrame) ||
                                   (gp != null && gp.xButton.wasPressedThisFrame && isGameActive);

            if (inspectRequested && cameraTransform != null)
            {
                Ray ray = new Ray(cameraTransform.position, cameraTransform.forward);
                if (Physics.Raycast(ray, out RaycastHit hit, 350f))
                {
                    var meta = hit.collider.GetComponentInParent<RecifeBuildingMetadata>();
                    if (meta != null) selectedBuilding = meta;
                }
            }
#endif
        }

        void OnGUI()
        {
            // Interface Desktop 100% gerenciada pelo RecifeGtaSaHudAndMenu (menu legado desativado permanentemente)
            return;

            // 1. PAINEL INTERATIVO DE INÍCIO & CONFIGURAÇÕES (MOUSE + TECLADO)
            if (!isGameActive)
            {
                float w = 520f, h = 470f;
                float x = (Screen.width - w) * 0.5f;
                float y0 = (Screen.height - h) * 0.5f;

                GUI.Box(new Rect(x, y0, w, h), "RECIFE MARCO ZERO VR 1:1 — MENU & CONFIGURAÇÕES");
                float y = y0 + 36f;

                GUI.color = new Color(0.35f, 1.0f, 0.55f);
                if (GUI.Button(new Rect(x + 20, y, 232, 36), "▶ JOGAR / EXPLORAR"))
                    ResumeGame();

                GUI.color = new Color(1.0f, 0.85f, 0.25f);
                if (GUI.Button(new Rect(x + 268, y, 232, 36), "★ MODO EDITOR CREATIVE"))
                {
                    if (RecifeCreativeEditor.Instance != null) RecifeCreativeEditor.Instance.SetEditorActive(true);
                    currentMode = LocomotionMode.Modo_Voo_Drone_360;
                    UpdateVisualsAndCamera();
                    ResumeGame();
                }
                GUI.color = Color.white;
                y += 48f;

                // Controle Contínuo de Hora do Jogo & Posição do Sol
                if (RecifeSunSkyController.Instance != null)
                {
                    var sun = RecifeSunSkyController.Instance;
                    GUI.Label(new Rect(x + 20, y, w - 40, 22), $"Hora do Jogo & Posição do Sol: {sun.GetCurrentTimeFormatted()}");
                    y += 22f;
                    float newTime = GUI.HorizontalSlider(new Rect(x + 20, y, w - 40, 20), sun.timeOfDay, 0f, 23.95f);
                    if (Mathf.Abs(newTime - sun.timeOfDay) > 0.01f)
                    {
                        sun.SetTimeOfDay(newTime);
                        UpdateMenuDisplay();
                    }
                    y += 24f;

                    // Presets rápidos de horário
                    if (GUI.Button(new Rect(x + 20, y, 90, 24), "05:30 Nascer")) { sun.SetTimeOfDay(5.5f); UpdateMenuDisplay(); }
                    if (GUI.Button(new Rect(x + 116, y, 90, 24), "09:00 Manhã")) { sun.SetTimeOfDay(9.0f); UpdateMenuDisplay(); }
                    if (GUI.Button(new Rect(x + 212, y, 90, 24), "12:00 Meio-Dia")) { sun.SetTimeOfDay(12.0f); UpdateMenuDisplay(); }
                    if (GUI.Button(new Rect(x + 308, y, 90, 24), "17:30 Pôr Sol")) { sun.SetTimeOfDay(17.5f); UpdateMenuDisplay(); }
                    if (GUI.Button(new Rect(x + 404, y, 96, 24), "21:00 Noite")) { sun.SetTimeOfDay(21.0f); UpdateMenuDisplay(); }
                    y += 32f;

                    sun.autoAdvanceTime = GUI.Toggle(new Rect(x + 20, y, 240, 22), sun.autoAdvanceTime, " Ciclo Automático Dia/Noite");
                    GUI.Label(new Rect(x + 270, y, 230, 22), sun.GetSunAngleSummary());
                    y += 30f;
                }

                // Seletor de Controle (Joystick VR vs Mouse + Teclado)
                GUI.Label(new Rect(x + 20, y, 160, 24), "Modo de Controle:");
                GUI.color = controlScheme == InputControlScheme.Auto_Detectar ? Color.cyan : Color.white;
                if (GUI.Button(new Rect(x + 165, y, 95, 24), "Auto")) { controlScheme = InputControlScheme.Auto_Detectar; UpdateMenuDisplay(); }
                GUI.color = controlScheme == InputControlScheme.Joystick_VR_Xbox ? Color.cyan : Color.white;
                if (GUI.Button(new Rect(x + 266, y, 112, 24), "Joystick / VR")) { controlScheme = InputControlScheme.Joystick_VR_Xbox; UpdateMenuDisplay(); }
                GUI.color = controlScheme == InputControlScheme.Mouse_E_Teclado ? Color.cyan : Color.white;
                if (GUI.Button(new Rect(x + 384, y, 116, 24), "Mouse+Teclado")) { controlScheme = InputControlScheme.Mouse_E_Teclado; UpdateMenuDisplay(); }
                GUI.color = Color.white;
                y += 34f;

                // Locomoção, Câmera, Trânsito e Cinema
                if (GUI.Button(new Rect(x + 20, y, 154, 28), $"Locomoção: {currentMode.ToString().Split('_')[0]}")) { CycleNextLocomotionMode(); UpdateMenuDisplay(); }
                if (GUI.Button(new Rect(x + 182, y, 154, 28), isThirdPerson ? "Câmera: 3ª Pessoa" : "Câmera: 1ª Pessoa")) { ToggleCameraPerspective(); UpdateMenuDisplay(); }
                bool trOn = RecifeTrafficSystem.Instance != null && RecifeTrafficSystem.Instance.trafficEnabled;
                if (GUI.Button(new Rect(x + 344, y, 156, 28), trOn ? "Trânsito: ATIVO" : "Trânsito: PAUSADO"))
                {
                    if (RecifeTrafficSystem.Instance != null) RecifeTrafficSystem.Instance.SetTrafficActive(!trOn);
                    UpdateMenuDisplay();
                }
                y += 36f;

                // Servidor Upload 3D Wi-Fi
                if (RecifeRuntimeObjImporter.Instance != null)
                {
                    bool srv = RecifeRuntimeObjImporter.Instance.isServerRunning;
                    string srvLabel = srv
                        ? $"Parar Upload 3D Wi-Fi (http://{RecifeRuntimeObjImporter.Instance.localIpAddress}:8088)"
                        : "Ligar Servidor Upload 3D (.OBJ) via Wi-Fi (porta 8088)";
                    if (GUI.Button(new Rect(x + 20, y, w - 40, 28), srvLabel))
                        RecifeRuntimeObjImporter.Instance.ToggleUploadServer();
                    y += 36f;
                }

                // Teleportes Rápidos
                GUI.Label(new Rect(x + 20, y, w - 40, 20), "Teleportes Rápidos:"); y += 22f;
                if (GUI.Button(new Rect(x + 20, y, 115, 24), "Marco Zero")) { TeleportTo(new Vector3(16f, 0.2f, -6f), -32f); ResumeGame(); }
                if (GUI.Button(new Rect(x + 141, y, 115, 24), "Coluna Cristal")) { TeleportTo(new Vector3(250f, 2.5f, -6f), 22f); ResumeGame(); }
                if (GUI.Button(new Rect(x + 262, y, 115, 24), "Ponte Buarque")) { TeleportTo(new Vector3(-297f, 3.5f, 75f), 135f); ResumeGame(); }
                if (GUI.Button(new Rect(x + 383, y, 117, 24), "Ponte Nassau")) { TeleportTo(new Vector3(-180f, 4.0f, -120f), 110f); ResumeGame(); }
                y += 32f;

                GUI.Label(new Rect(x + 20, y, w - 40, 24), "Mouse+Teclado: Segure Botão Direito (ou F2) para olhar 360° | WASD: Mover | F1: Editor");
                return;
            }

            // 2. BARRA INFERIOR COMPACTA EM JOGO (DESKTOP)
            GUIStyle boxStyle = new GUIStyle(GUI.skin.box);
            boxStyle.fontSize = 12;
            boxStyle.alignment = TextAnchor.MiddleLeft;
            boxStyle.normal.textColor = Color.white;

            string modeStr = currentMode switch
            {
                LocomotionMode.Pedestre_1aPessoa_1_70m => "PEDESTRE 1:1",
                LocomotionMode.Veiculo_Urbano_Recife => $"CARRO ({Mathf.Abs(currentVehicleSpeed * 3.6f):F0} km/h)",
                _ => $"VOO ({Mathf.Abs(currentFlightSpeed * 3.6f):F0} km/h | Y:{transform.position.y:F1}m)"
            };

            string edStr = (RecifeCreativeEditor.Instance != null && RecifeCreativeEditor.Instance.isEditorActive) ? " | [EDITOR ATIVO]" : "";
            string timeStr = (RecifeSunSkyController.Instance != null) ? RecifeSunSkyController.Instance.GetCurrentTimeFormatted() : "";
            string text = $"[Recife VR] {modeStr}{edStr} | {timeStr} | Controle: {GetControlSchemeLabel()} | [ESC] Menu | [F1] Editor | [Botão Dir/F2] Olhar Mouse";
            GUI.Box(new Rect(10, Screen.height - 46, Screen.width - 20, 36), text, boxStyle);
        }
    }
}
