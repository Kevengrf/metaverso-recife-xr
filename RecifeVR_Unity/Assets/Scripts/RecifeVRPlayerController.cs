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
        public enum LocomotionMode
        {
            Pedestre_1aPessoa_1_70m = 0,
            Veiculo_Urbano_Recife = 1,
            Modo_Voo_Drone_360 = 2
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
            Capivara_Em_Pe_0_82m = 2
        }

        [Header("Estado do Jogo e Menus")]
        public MenuState currentMenuState = MenuState.StartMenu;
        public bool isGameActive = false;

        [Header("Esquema de Controle")]
        public InputControlScheme controlScheme = InputControlScheme.Auto_Detectar;
        public bool mouseLookLocked = false;

        [Header("Modos, Câmeras e Skins")]
        public LocomotionMode currentMode = LocomotionMode.Pedestre_1aPessoa_1_70m;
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
        public GameObject vehicleVisualRoot;
        public GameObject vehicleInteriorRoot;
        private Transform steeringWheelTransform;
        private float currentSteerAngle = 0f;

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

        void Awake()
        {
            cc = GetComponent<CharacterController>();
            if (cc != null)
            {
                cc.height = 1.80f;
                cc.center = new Vector3(0f, 0.90f, 0f);
                cc.radius = 0.38f;
                cc.stepOffset = 0.35f;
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

        public bool IsCapybaraSkinActive()
        {
            return currentSkin == PlayerSkin.Capivara_Carpincho_LowPoly
                || currentSkin == PlayerSkin.Capivara_Em_Pe_0_82m;
        }

        public GameObject GetActiveCapybaraVisual()
        {
            if (currentSkin == PlayerSkin.Capivara_Carpincho_LowPoly && capybaraLowPolyVisual != null)
                return capybaraLowPolyVisual;
            if (currentSkin == PlayerSkin.Capivara_Em_Pe_0_82m && capybaraAvatarVisual != null)
                return capybaraAvatarVisual;
            return capybaraLowPolyVisual != null ? capybaraLowPolyVisual : capybaraAvatarVisual;
        }

        public string GetCurrentSkinLabel()
        {
            return currentSkin switch
            {
                PlayerSkin.Capivara_Carpincho_LowPoly => "CAPIVARA LOW-POLY (0.82M)",
                PlayerSkin.Capivara_Em_Pe_0_82m => "CAPIVARA 2 (0.82M)",
                _ => "HUMANO (1.75M)"
            };
        }

        public void SetPlayerSkin(PlayerSkin newSkin, bool switchToThirdPersonOnFoot = true)
        {
            currentSkin = newSkin;
            SetupCapybaraAvatarLookup();

            if (switchToThirdPersonOnFoot && IsCapybaraSkinActive())
            {
                if (currentMode != LocomotionMode.Pedestre_1aPessoa_1_70m)
                    currentMode = LocomotionMode.Pedestre_1aPessoa_1_70m;
                isThirdPerson = true;
                pitch = 12f;
            }

            UpdateVisualsAndCamera();
            UpdateMenuDisplay();
        }

        public void CyclePlayerSkin()
        {
            int nextIdx = ((int)currentSkin + 1) % 3;
            PlayerSkin next = (PlayerSkin)nextIdx;
            if (next == PlayerSkin.Humano_1_75m) isQuadrupedMode = false;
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

                    Material matRed = new Material(s) { color = new Color(0.84f, 0.14f, 0.16f) };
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
            if (currentMode == LocomotionMode.Veiculo_Urbano_Recife) return isThirdPerson ? 3 : 2;
            return 4; // Voando (Modo Deus)
        }

        public void SetExplorationModeIndex(int idx)
        {
            idx = ((idx % 5) + 5) % 5;
            switch (idx)
            {
                case 0: currentMode = LocomotionMode.Pedestre_1aPessoa_1_70m; isThirdPerson = false; break;
                case 1: currentMode = LocomotionMode.Pedestre_1aPessoa_1_70m; isThirdPerson = true;  break;
                case 2: currentMode = LocomotionMode.Veiculo_Urbano_Recife;   isThirdPerson = false; break;
                case 3: currentMode = LocomotionMode.Veiculo_Urbano_Recife;   isThirdPerson = true;  break;
                default: currentMode = LocomotionMode.Modo_Voo_Drone_360;     isThirdPerson = false; break;
            }
            currentVehicleSpeed = 0f;
            currentFlightSpeed = 0f;
            verticalVelocity = 0f;
            pitch = (idx == 1) ? 8f : (idx == 3 ? 10f : 0f);
            UpdateVisualsAndCamera();
        }

        public void CycleNextLocomotionMode()
        {
            SetExplorationModeIndex(GetExplorationModeIndex() + 1);
        }

        private void UpdateVisualsAndCamera()
        {
            bool isCar = (currentMode == LocomotionMode.Veiculo_Urbano_Recife);
            bool isPedestrian = (currentMode == LocomotionMode.Pedestre_1aPessoa_1_70m);
            bool isFlight = (currentMode == LocomotionMode.Modo_Voo_Drone_360);
            bool isCarpinchoLP = (currentSkin == PlayerSkin.Capivara_Carpincho_LowPoly && capybaraLowPolyVisual != null);
            bool isCapyClassic = (currentSkin == PlayerSkin.Capivara_Em_Pe_0_82m && capybaraAvatarVisual != null);
            bool isCapybara = isCarpinchoLP || isCapyClassic;

            // Ajusta o CharacterController para o tamanho real da Capivara em pé (0.82m), Quadrúpede (0.52m) ou Humano (1.75m)!
            if (cc != null)
            {
                if (isPedestrian && isCapybara)
                {
                    if (isQuadrupedMode || isSwimming)
                    {
                        cc.height = 0.56f;
                        cc.center = new Vector3(0f, 0.28f, 0f);
                        cc.radius = 0.25f;
                        cc.stepOffset = 0.25f;
                    }
                    else
                    {
                        cc.height = 0.84f;
                        cc.center = new Vector3(0f, 0.42f, 0f);
                        cc.radius = 0.26f;
                        cc.stepOffset = 0.28f;
                    }
                }
                else
                {
                    cc.height = 1.80f;
                    cc.center = new Vector3(0f, 0.90f, 0f);
                    cc.radius = 0.38f;
                    cc.stepOffset = 0.35f;
                }
            }

            // Carro 3ª Pessoa mostra carroceria inteira com 4 rodas; Carro 1ª Pessoa mostra painel + volante!
            if (vehicleVisualRoot != null) vehicleVisualRoot.SetActive(isCar && isThirdPerson);
            if (vehicleInteriorRoot != null) vehicleInteriorRoot.SetActive(isCar && !isThirdPerson);

            // Em Pedestre 3ª Pessoa: mostra a Skin ativa (Humano 1.75m, Capivara Low-Poly Carpincho 0.82m OU Capivara 2 0.82m)!
            if (humanAvatarVisual != null) humanAvatarVisual.SetActive(isPedestrian && isThirdPerson && !isCapybara);
            if (capybaraLowPolyVisual != null) capybaraLowPolyVisual.SetActive(isPedestrian && isThirdPerson && isCarpinchoLP);
            if (capybaraAvatarVisual != null) capybaraAvatarVisual.SetActive(isPedestrian && isThirdPerson && isCapyClassic);

            if (cameraRigOffset != null)
            {
                if (!isThirdPerson || isFlight)
                {
                    if (isCar)
                        cameraRigOffset.localPosition = new Vector3(0f, 1.24f, 0.08f);
                    else if (isFlight)
                        cameraRigOffset.localPosition = new Vector3(0f, 1.30f, 0f);
                    else
                    {
                        float eyeY = isCapybara ? (isQuadrupedMode ? capybaraQuadEyeHeight : capybaraEyeHeight) : humanEyeHeight;
                        if (isSwimming) eyeY = isCapybara ? 0.38f : 0.45f;
                        cameraRigOffset.localPosition = new Vector3(0f, eyeY, 0f);
                    }
                }
                else
                {
                    float dist = isCar ? 6.2f : (isCapybara ? Mathf.Min(thirdPersonDistance, 2.55f) : thirdPersonDistance);
                    float height = isCar ? 2.65f : (isCapybara ? (isQuadrupedMode ? 1.05f : 1.22f) : (isSwimming ? 1.45f : 2.25f));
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
                // Quando jogando com a Capivara a pé, alterna entre Andar em Pé (Bípede) <-> Quadrúpede (4 Patas)!
                if (gamepad.yButton.wasPressedThisFrame)
                {
                    if (IsCapybaraSkinActive() && currentMode == LocomotionMode.Pedestre_1aPessoa_1_70m)
                        ToggleCapybaraQuadrupedStance();
                    else
                        ToggleCameraPerspective();
                }

                // Pressionar o analógico direito (R3) sempre alterna 1ª <-> 3ª Pessoa mesmo jogando de Capivara!
                if (gamepad.rightStickButton.wasPressedThisFrame) ToggleCameraPerspective();

                // Botão B / Círculo: Ciclar Modo de Locomoção
                if (gamepad.bButton.wasPressedThisFrame) CycleNextLocomotionMode();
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
            }

            // 3. TECLADO & MOUSE PC
#if ENABLE_INPUT_SYSTEM
            var kb = allowMouseKb ? Keyboard.current : null;
            var mouse = allowMouseKb ? Mouse.current : null;

            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame || kb.mKey.wasPressedThisFrame)
                {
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
                if (kb.cKey.wasPressedThisFrame) { if (RecifeCinematicModes.Instance != null) RecifeCinematicModes.Instance.CycleNextCinematicMode(); UpdateMenuDisplay(); }
                if (kb.fKey.wasPressedThisFrame) { if (RecifeCinematicFilter.Instance != null) RecifeCinematicFilter.Instance.ToggleLetterboxBars(); UpdateMenuDisplay(); }
                if (kb.bKey.wasPressedThisFrame && isGameActive) { if (RecifeTrafficSystem.Instance != null) RecifeTrafficSystem.Instance.SetTrafficActive(!RecifeTrafficSystem.Instance.trafficEnabled); UpdateMenuDisplay(); }

                // Teleportes 1 a 7
                if (kb.digit1Key.wasPressedThisFrame) TeleportTo(new Vector3(16f, 0.2f, -6f), -32f); // Marco Zero
                if (kb.digit2Key.wasPressedThisFrame) TeleportTo(new Vector3(206f, 2.5f, -98f), 25f); // Torre de Cristal de Brennand
                if (kb.digit3Key.wasPressedThisFrame) TeleportTo(new Vector3(-305.16f, 1.0f, 2.93f), -90f); // Bandepe 222
                if (kb.digit4Key.wasPressedThisFrame) TeleportTo(new Vector3(-243f, 1.0f, 46f), -90f); // Banco do Brasil
                if (kb.digit5Key.wasPressedThisFrame) TeleportTo(new Vector3(-80f, 1.0f, 120f), 45f); // Bom Jesus
                if (kb.digit6Key.wasPressedThisFrame) TeleportTo(new Vector3(-180f, 4.0f, -120f), 110f); // Ponte Maurício de Nassau
                if (kb.digit7Key.wasPressedThisFrame) TeleportTo(new Vector3(-297f, 3.5f, 75f), 135f); // Ponte Buarque de Macedo
            }

            // Mouse & Trackpad Look 360° no PC/Mac (movimento livre com cursor travado, clique/arraste no trackpad ou teclas Q/E e Setas!)
            if (isGameActive && !UnityEngine.XR.XRSettings.isDeviceActive)
            {
                // Garante que TrackedPoseDriver não sobrescreva a câmera no PC/Mac
                var tpdDesktop = cameraTransform != null ? cameraTransform.GetComponent<TrackedPoseDriver>() : null;
                if (tpdDesktop != null && tpdDesktop.enabled) tpdDesktop.enabled = false;

                // Clicar na janela de jogo ativa o mouse-look 360° automaticamente (super prático no Trackpad do Mac!)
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

                // Giro 360° também pelo teclado (Q/E ou Setas Esq/Dir no modo Pedestre/Carro)
                if (kb != null && currentMode != LocomotionMode.Modo_Voo_Drone_360)
                {
                    float keyYaw = 0f;
                    if (kb.qKey.isPressed) keyYaw -= 1f;
                    if (kb.eKey.isPressed) keyYaw += 1f;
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

            Vector2 input = GetMoveInput();
            bool isSprinting = (input.magnitude > 0.82f);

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
            if (cameraShakeTimer > 0f && cameraTransform != null && !UnityEngine.XR.XRSettings.isDeviceActive)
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
                activeCapyVis.transform.localRotation = Quaternion.Euler(0f, avatarLocalYaw, 0f);
                Animator activeAnim = (activeCapyVis == capybaraLowPolyVisual) ? capybaraLowPolyAnimator : capybaraAnimator;
                if (activeAnim == null)
                    activeAnim = activeCapyVis.GetComponentInChildren<Animator>(true);

                if (activeAnim != null && activeAnim.runtimeAnimatorController != null)
                {
                    activeAnim.SetFloat("Speed", currentAnimSpeedParam);
                    activeAnim.SetBool("IsGrounded", grounded);
                    activeAnim.SetBool("IsQuadruped", isQuadrupedMode);
                    activeAnim.SetBool("IsSwimming", isSwimming);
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
            if (Mathf.Abs(throttle) > 0.05f)
            {
                currentVehicleSpeed = Mathf.MoveTowards(currentVehicleSpeed, throttle * vehicleMaxSpeed, vehicleAcceleration * dt);
            }
            else
            {
                currentVehicleSpeed = Mathf.MoveTowards(currentVehicleSpeed, 0f, vehicleBrakeDecel * dt);
            }

            if (Mathf.Abs(currentVehicleSpeed) > 0.2f && Mathf.Abs(steer) > 0.05f)
            {
                float turnFactor = Mathf.Sign(currentVehicleSpeed) * steer;
                transform.Rotate(0f, turnFactor * vehicleTurnSpeed * dt, 0f);
            }

            currentSteerAngle = Mathf.Lerp(currentSteerAngle, -steer * 95f, dt * 8f);
            if (steeringWheelTransform != null)
                steeringWheelTransform.localRotation = Quaternion.Euler(22f, 0f, currentSteerAngle);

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
