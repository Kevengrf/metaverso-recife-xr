using UnityEngine;

namespace RecifeVR
{
    public enum CinematicCameraMode
    {
        Modo_Livre = 0,
        Cinema_Amanhecer_MarcoZero = 1,
        Cinema_Avenida_RioBranco = 2,
        Cinema_Ponte_Buarque_Transito = 3,
        Cinema_Cais_Do_Apolo_PortoDigital = 4,
        Cinema_Travessia_Fluvial_Brennand = 5,
        Cinema_Orbita_Aerea_Ilha = 6
    }

    /// <summary>
    /// Controlador dos Modos de Cinema com Enquadramentos 1:1 e Transições Suaves.
    /// Permite vivenciar a Ilha do Recife como um filme com planos de travelling,
    /// travessia fluvial, observação do fluxo viário e nascer do sol cinematográfico.
    /// </summary>
    public class RecifeCinematicModes : MonoBehaviour
    {
        public static RecifeCinematicModes Instance { get; private set; }

        public CinematicCameraMode currentMode = CinematicCameraMode.Modo_Livre;
        public bool isCinematicActive = false;

        [Header("Configurações Cinemáticas")]
        public float cinematicFov = 62.0f;
        public float cameraMoveSpeed = 1.8f;
        public float cameraRotationSpeed = 8.0f;

        private Camera targetCamera;
        private Vector3 savedCamLocalPos;
        private Quaternion savedCamLocalRot;
        private bool hasSavedCamLocal = false;
        private float savedFov;
        private float cinematicTimer = 0f;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }
        }

        void Start()
        {
            if (targetCamera == null)
            {
                targetCamera = Camera.main;
            }
        }

        /// <summary>
        /// Alterna para o próximo modo cinematográfico ou sai para o modo livre.
        /// </summary>
        public void CycleNextCinematicMode()
        {
            int next = ((int)currentMode + 1) % 7;
            SetCinematicMode((CinematicCameraMode)next);
        }

        public void SetCinematicMode(CinematicCameraMode mode)
        {
            currentMode = mode;
            cinematicTimer = 0f;

            if (mode == CinematicCameraMode.Modo_Livre)
            {
                isCinematicActive = false;
                if (targetCamera != null)
                {
                    if (savedFov > 10f) targetCamera.fieldOfView = savedFov;
                    if (hasSavedCamLocal)
                    {
                        targetCamera.transform.localPosition = savedCamLocalPos;
                        targetCamera.transform.localRotation = savedCamLocalRot;
                    }
                }
            }
            else
            {
                if (!isCinematicActive && targetCamera != null)
                {
                    savedFov = targetCamera.fieldOfView;
                    savedCamLocalPos = targetCamera.transform.localPosition;
                    savedCamLocalRot = targetCamera.transform.localRotation;
                    hasSavedCamLocal = true;
                }
                isCinematicActive = true;
                if (targetCamera != null)
                {
                    targetCamera.fieldOfView = cinematicFov;
                }

                // Se o modo for amanhecer, ajusta automaticamente o sol para 05:30
                if (mode == CinematicCameraMode.Cinema_Amanhecer_MarcoZero)
                {
                    if (RecifeSunSkyController.Instance != null)
                    {
                        RecifeSunSkyController.Instance.SetPreset(RecifeSunSkyController.TimePreset.NascerDoSol_05h30);
                    }
                }
                else if (mode == CinematicCameraMode.Cinema_Ponte_Buarque_Transito)
                {
                    if (RecifeSunSkyController.Instance != null)
                    {
                        RecifeSunSkyController.Instance.SetPreset(RecifeSunSkyController.TimePreset.PorDoSolDourado_17h30);
                    }
                }
            }
        }

        void LateUpdate()
        {
            if (!isCinematicActive || targetCamera == null) return;

#if ENABLE_INPUT_SYSTEM
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && (kb.wKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame ||
                kb.dKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame ||
                kb.eKey.wasPressedThisFrame || kb.cKey.wasPressedThisFrame))
            {
                SetCinematicMode(CinematicCameraMode.Modo_Livre);
                return;
            }
#endif

            cinematicTimer += Time.deltaTime;
            UpdateCinematicCamera(currentMode, cinematicTimer);
        }

        private void UpdateCinematicCamera(CinematicCameraMode mode, float t)
        {
            Transform camT = targetCamera.transform;

            switch (mode)
            {
                case CinematicCameraMode.Cinema_Amanhecer_MarcoZero:
                    // Enquadramento: Começa rente à Rosa dos Ventos e sobe suavemente enquanto contempla o Sol
                    // nascendo diretamente atrás da Coluna de Cristal de Brennand (Azimute ~144.6°)
                    float yPos1 = Mathf.Lerp(1.2f, 4.5f, Mathf.PingPong(t * 0.08f, 1.0f));
                    Vector3 camPos1 = new Vector3(8.0f - Mathf.Sin(t * 0.06f) * 6f, yPos1, -4.0f + Mathf.Cos(t * 0.06f) * 4f);
                    Vector3 lookTarget1 = new Vector3(260.0f, 32.0f, -363.0f); // Coluna de Cristal
                    camT.position = Vector3.Lerp(camT.position, camPos1, Time.deltaTime * 3.5f);
                    Quaternion rot1 = Quaternion.LookRotation(lookTarget1 - camT.position);
                    camT.rotation = Quaternion.Slerp(camT.rotation, rot1, Time.deltaTime * 3.5f);
                    break;

                case CinematicCameraMode.Cinema_Avenida_RioBranco:
                    // Travelling cinematográfico suave pelas ondas de pedra portuguesa da Rio Branco
                    // entre a Caixa Cultural e a Associação Comercial
                    float zProg2 = Mathf.PingPong(t * 2.8f, 110f);
                    Vector3 camPos2 = new Vector3(-20f - Mathf.Sin(t * 0.1f) * 2f, 1.85f, -10f + zProg2);
                    Vector3 lookTarget2 = camPos2 + new Vector3(0.1f, 0.05f, 15.0f);
                    camT.position = Vector3.Lerp(camT.position, camPos2, Time.deltaTime * 3.0f);
                    camT.rotation = Quaternion.Slerp(camT.rotation, Quaternion.LookRotation(lookTarget2 - camT.position), Time.deltaTime * 3.0f);
                    break;

                case CinematicCameraMode.Cinema_Ponte_Buarque_Transito:
                    // Câmera posicionada na calçada da Ponte Buarque de Macedo observando o fluxo contínuo
                    // de ônibus, táxis e carros entrando no Recife Antigo
                    Vector3 camPos3 = new Vector3(-305.0f, 2.3f, 85.0f);
                    Vector3 lookTarget3 = new Vector3(-235.0f + Mathf.Sin(t * 0.2f) * 15f, 3.5f, 55.0f);
                    camT.position = Vector3.Lerp(camT.position, camPos3, Time.deltaTime * 3.5f);
                    camT.rotation = Quaternion.Slerp(camT.rotation, Quaternion.LookRotation(lookTarget3 - camT.position), Time.deltaTime * 2.5f);
                    break;

                case CinematicCameraMode.Cinema_Cais_Do_Apolo_PortoDigital:
                    // Travelling pelo Cais do Apolo acompanhando o trânsito em frente aos prédios 183 e 222
                    float zProg4 = Mathf.PingPong(t * 3.5f, 180f);
                    Vector3 camPos4 = new Vector3(-315.0f, 2.4f, 70f + zProg4);
                    Vector3 lookTarget4 = camPos4 + new Vector3(18f, 12f, 25f); // Enquadra as fachadas do Porto Digital
                    camT.position = Vector3.Lerp(camT.position, camPos4, Time.deltaTime * 2.8f);
                    camT.rotation = Quaternion.Slerp(camT.rotation, Quaternion.LookRotation(lookTarget4 - camT.position), Time.deltaTime * 2.5f);
                    break;

                case CinematicCameraMode.Cinema_Travessia_Fluvial_Brennand:
                    // Câmera a bordo do catamarã flutuando sobre as águas entre o Marco Zero e o arrecife
                    Vector3 boatPos = new Vector3(25.5f, 0.4f, 4.0f);
                    float bobbingY = Mathf.Sin(t * 1.5f) * 0.15f;
                    Vector3 camPos5 = boatPos + new Vector3(Mathf.Sin(t * 0.1f) * 5f, 1.4f + bobbingY, Mathf.Cos(t * 0.1f) * 5f);
                    Vector3 lookTarget5 = new Vector3(216.5f, 18.0f, -91.3f);
                    camT.position = Vector3.Lerp(camT.position, camPos5, Time.deltaTime * 4.0f);
                    camT.rotation = Quaternion.Slerp(camT.rotation, Quaternion.LookRotation(lookTarget5 - camT.position), Time.deltaTime * 3.0f);
                    break;

                case CinematicCameraMode.Cinema_Orbita_Aerea_Ilha:
                    // Órbita panorâmica aérea em helicóptero sobre a Ilha do Recife
                    float orbitRadius = 240f;
                    float angle = t * 0.05f;
                    Vector3 camPos6 = new Vector3(Mathf.Cos(angle) * orbitRadius, 85f + Mathf.Sin(t * 0.08f) * 15f, Mathf.Sin(angle) * orbitRadius);
                    Vector3 lookTarget6 = new Vector3(-80f, 10f, 50f); // Centro da ilha
                    camT.position = Vector3.Lerp(camT.position, camPos6, Time.deltaTime * 2.0f);
                    camT.rotation = Quaternion.Slerp(camT.rotation, Quaternion.LookRotation(lookTarget6 - camT.position), Time.deltaTime * 2.0f);
                    break;
            }
        }

        public string GetCurrentModeName()
        {
            return currentMode switch
            {
                CinematicCameraMode.Modo_Livre => "🎮 MODO LIVRE (Controle 100% Interativo)",
                CinematicCameraMode.Cinema_Amanhecer_MarcoZero => "🎬 CINEMA 1: Amanhecer no Marco Zero & Brennand",
                CinematicCameraMode.Cinema_Avenida_RioBranco => "🎬 CINEMA 2: Travelling Av. Rio Branco",
                CinematicCameraMode.Cinema_Ponte_Buarque_Transito => "🎬 CINEMA 3: Fluxo da Ponte Buarque de Macedo",
                CinematicCameraMode.Cinema_Cais_Do_Apolo_PortoDigital => "🎬 CINEMA 4: Cais do Apolo & Porto Digital",
                CinematicCameraMode.Cinema_Travessia_Fluvial_Brennand => "🎬 CINEMA 5: Travessia Fluvial de Barco",
                CinematicCameraMode.Cinema_Orbita_Aerea_Ilha => "🎬 CINEMA 6: Órbita Aérea 360° da Ilha",
                _ => "MODO CINEMA"
            };
        }
    }
}

