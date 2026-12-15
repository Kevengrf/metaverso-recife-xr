using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.XR;
using System.Collections;
using System.Collections.Generic;
using InputDevice = UnityEngine.XR.InputDevice;
using CommonUsages = UnityEngine.XR.CommonUsages;
using InputDevices = UnityEngine.XR.InputDevices;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace RecifeVR
{
    /// <summary>
    /// Sistema Estilo WATCH DOGS (ctOS Camera Hack) + Câmeras Reais da Prefeitura do Recife (CTTU / Serttel).
    /// - Coloca ícones de câmera flutuantes nos locais exatos do mapa (e no radar/minimapa).
    /// - Quando o jogador APONTA a mira (ou laser VR) para o ícone de uma câmera:
    ///     • Aparece a linha ciano de conexão estilo Watch Dogs ligando o jogador à câmera + lock-on quadrado.
    /// - Quando o jogador ATIRA (Clique Esquerdo do Mouse / Gatilho RT no Xbox / Gatilho no Quest VR):
    ///     • Dispara o pulso de hack e ABRE A CAIXA COM AS IMAGENS AO VIVO DA CÂMERA LOCAL!
    /// </summary>
    public class RecifeCttuLiveCameras : MonoBehaviour
    {
        public static RecifeCttuLiveCameras Instance { get; private set; }

        [System.Serializable]
        public class CttuCameraInfo
        {
            public int idCamera;
            public string codigo;
            public string tituloCurto;
            public string endereco;
            public Vector3 unityPos;
            public Vector3 iconWorldPos;
            public float lookYaw;
            public bool hasOfficialExactPole = true;
            public Texture2D lastSnapshot;
            public string lastStatus = "CONECTANDO AO SINAL...";
            public float lastFetchTime = -999f;
            [HideInInspector] public Transform iconBillboard;
            [HideInInspector] public Renderer iconBgRenderer;
        }

        public bool cttuSensorsVisible = false; // Inicia DESATIVADO; usuário ativa no Menu!
        public bool showLiveMonitor = false;
        public bool autoFollowPlayerLocation = true; // Seleciona automaticamente a câmera mais próxima do jogador!
        public bool showLocal3DCctvFeed = false;     // Alterna entre feed HTTP Serttel Real e lente 3D do poste na rua!
        public int selectedCameraIndex = 0;
        public int lockedCameraIndex = -1;
        public float refreshIntervalSeconds = 5.0f;
        public float maxAimDistance = 480f;

        private Camera localPoleCctvCam;
        private RenderTexture localPoleRenderTex;
        private float autoNearestCheckTimer = 0f;

        public List<CttuCameraInfo> cameras = new List<CttuCameraInfo>();

        private Transform propsRoot;
        private bool isFetching = false;
        private Material ledBlinkMat;
        private Texture2D whiteTex;
        private Texture2D cameraDiamondIconTex;

        // Linha 3D estilo Watch Dogs (ctOS connection line) + Laser de disparo
        private LineRenderer hackLine;
        private float shotFlashTimer = 0f;
        private int lastLockedIndex = -1;

        // Painel 3D World-Space para Meta Quest VR
        private GameObject vrMonitorRoot;
        private Renderer vrMonitorScreenRenderer;
        private TextMesh vrMonitorHeaderText;
        private TextMesh vrMonitorSubText;

        // Áudio procedural estilo Watch Dogs (lock-on beep + hack trigger)
        private AudioSource sfxSource;
        private AudioClip clipLockOn;
        private AudioClip clipHackOpen;
        private AudioClip clipClose;

        private bool triggerWasPressed = false;

        // Cores estilo Watch Dogs ctOS
        private static readonly Color WD_CYAN = new Color(0.00f, 0.88f, 1.00f, 1.0f);
        private static readonly Color WD_DARK_BG = new Color(0.02f, 0.05f, 0.09f, 0.94f);
        private static readonly Color WD_WHITE = new Color(0.96f, 0.98f, 1.00f, 1.0f);

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }

            CreateProceduralIconAndAudio();
            InitOfficialCameras();
            Build3DCamerasIconsAndSigns();
            BuildWatchDogsLineAndVrMonitor();
            SetSensorsVisibleFromMenu(cttuSensorsVisible);
        }

        public void SetSensorsVisibleFromMenu(bool visible)
        {
            cttuSensorsVisible = visible;
            if (!visible)
            {
                lockedCameraIndex = -1;
                if (hackLine != null) hackLine.enabled = false;
            }
            for (int i = 0; i < cameras.Count; i++)
            {
                if (cameras[i].iconBillboard != null)
                    cameras[i].iconBillboard.gameObject.SetActive(visible);
            }
        }

        private void InitOfficialCameras()
        {
            cameras.Clear();

            // 1. Marco Zero / Av. Alfredo Lisboa (Oficial Serttel IdCamera=263)
            cameras.Add(new CttuCameraInfo
            {
                idCamera = 263,
                codigo = "CAMFT009",
                tituloCurto = "MARCO ZERO • AV. ALFREDO LISBOA",
                endereco = "Av. Alfredo Lisboa - Marco Zero (Serttel #263 • Mão Única Sul -> Norte)",
                unityPos = new Vector3(0.2f, 0.16f, 21.5f),
                lookYaw = 185f,
                hasOfficialExactPole = true
            });

            // 2. Av. Rio Branco x Rua Dona Maria César (Oficial Serttel IdCamera=197 / CTTU #38)
            cameras.Add(new CttuCameraInfo
            {
                idCamera = 197,
                codigo = "CAM-LB14",
                tituloCurto = "AV. RIO BRANCO • DONA MARIA CESAR",
                endereco = "Av. Rio Branco x Rua Dona Maria César (Serttel #197 / CTTU #38)",
                unityPos = new Vector3(-150.1f, 0.16f, 45.9f),
                lookYaw = 110f,
                hasOfficialExactPole = true
            });

            // 3. Rua da Moeda x Rua Mariz e Barros / Estátua Chico Science (Setor Sul — Serttel #196 + Lente Local Rua da Moeda)
            cameras.Add(new CttuCameraInfo
            {
                idCamera = 196,
                codigo = "CAM-MD01",
                tituloCurto = "RUA DA MOEDA • POLO CHICO SCIENCE",
                endereco = "Rua da Moeda x Rua Mariz e Barros (Feed Sul Serttel #196 + CCTV Local)",
                unityPos = new Vector3(-176.0f, 0.16f, -155.0f),
                lookYaw = 95f,
                hasOfficialExactPole = false
            });

            // 4. Shopping Paço Alfândega / Cais da Alfândega & Acesso Sul (Oficial Serttel IdCamera=196)
            cameras.Add(new CttuCameraInfo
            {
                idCamera = 196,
                codigo = "CAM-LB13",
                tituloCurto = "CAIS DA ALFANDEGA • ACESSO SUL",
                endereco = "Cais da Alfândega / Acesso Sul Cais de Santa Rita (Serttel #196)",
                unityPos = new Vector3(-306.0f, 0.16f, -172.0f),
                lookYaw = 35f,
                hasOfficialExactPole = true
            });

            // 5. Av. Marquês de Olinda x Rua Madre de Deus (Corredor Central — Serttel #197 + CCTV Local)
            cameras.Add(new CttuCameraInfo
            {
                idCamera = 197,
                codigo = "CAM-MO01",
                tituloCurto = "AV. MARQUES DE OLINDA • CENTRAL",
                endereco = "Av. Marquês de Olinda x Madre de Deus (Setor Serttel #197 + CCTV Local)",
                unityPos = new Vector3(-162.0f, 0.16f, -34.0f),
                lookYaw = 90f,
                hasOfficialExactPole = false
            });

            // 6. Rua do Bom Jesus x Sinagoga / Praça do Arsenal (Setor Histórico Norte — Serttel #263 + CCTV Local)
            cameras.Add(new CttuCameraInfo
            {
                idCamera = 263,
                codigo = "CAM-BJ01",
                tituloCurto = "RUA DO BOM JESUS • PRACA DO ARSENAL",
                endereco = "Rua do Bom Jesus / Praça do Arsenal (Setor Leste Serttel #263 + CCTV Local)",
                unityPos = new Vector3(-14.0f, 0.16f, 148.0f),
                lookYaw = 195f,
                hasOfficialExactPole = false
            });

            // 7. Cruzamento Ponte Buarque x Cais do Apolo / Porto Digital (Oficial Serttel IdCamera=262)
            cameras.Add(new CttuCameraInfo
            {
                idCamera = 262,
                codigo = "CTTU-AP01",
                tituloCurto = "CAIS DO APOLO x PONTE BUARQUE",
                endereco = "Cruzamento Cais do Apolo x Ponte Buarque de Macedo (Serttel #262)",
                unityPos = new Vector3(-296.0f, 0.16f, 88.5f),
                lookYaw = 125f,
                hasOfficialExactPole = true
            });

            // 8. Prefeitura do Recife - Av. Cais do Apolo Norte (Oficial Serttel IdCamera=262)
            cameras.Add(new CttuCameraInfo
            {
                idCamera = 262,
                codigo = "CAMFT008",
                tituloCurto = "PREFEITURA • CAIS DO APOLO NORTE",
                endereco = "Av. Cais do Apolo - Sede da Prefeitura do Recife (Serttel #262)",
                unityPos = new Vector3(-92.0f, 0.16f, 979.9f),
                lookYaw = 200f,
                hasOfficialExactPole = true
            });
        }

        public int FindNearestCameraIndex(Vector3 worldPos)
        {
            if (cameras == null || cameras.Count == 0) return 0;
            int best = 0;
            float bestSq = float.MaxValue;
            for (int i = 0; i < cameras.Count; i++)
            {
                float dx = cameras[i].unityPos.x - worldPos.x;
                float dz = cameras[i].unityPos.z - worldPos.z;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    best = i;
                }
            }
            return best;
        }

        public void SyncToNearestCameraOfPlayer(RecifeVRPlayerController player = null, bool forceFetch = false)
        {
            var p = player ?? RecifeVRPlayerController.Instance ?? FindFirstObjectByType<RecifeVRPlayerController>();
            Vector3 refPos = p != null ? p.transform.position : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);
            int nearest = FindNearestCameraIndex(refPos);
            if (nearest != selectedCameraIndex || forceFetch)
            {
                selectedCameraIndex = nearest;
                cameras[selectedCameraIndex].lastFetchTime = -999f;
            }
            UpdateLocalPoleCctvTransform();
        }

        private void EnsureLocalPoleCctvCamera()
        {
            if (localPoleRenderTex == null)
            {
                localPoleRenderTex = new RenderTexture(512, 300, 16, RenderTextureFormat.ARGB32);
                localPoleRenderTex.Create();
            }
            if (localPoleCctvCam == null)
            {
                GameObject camGo = new GameObject("CTTU_LocalPole_CCTV_Sensor");
                camGo.transform.SetParent(propsRoot != null ? propsRoot : transform, false);
                localPoleCctvCam = camGo.AddComponent<Camera>();
                localPoleCctvCam.fieldOfView = 64f;
                localPoleCctvCam.nearClipPlane = 0.3f;
                localPoleCctvCam.farClipPlane = 340f;
                localPoleCctvCam.targetTexture = localPoleRenderTex;
                localPoleCctvCam.enabled = false;
            }
        }

        private void UpdateLocalPoleCctvTransform()
        {
            if (cameras == null || cameras.Count == 0) return;
            EnsureLocalPoleCctvCamera();
            var c = cameras[Mathf.Clamp(selectedCameraIndex, 0, cameras.Count - 1)];
            localPoleCctvCam.transform.position = c.unityPos + new Vector3(0.45f, 5.75f, 0f);
            var p = RecifeVRPlayerController.Instance;
            if (p != null && Vector3.Distance(p.transform.position, c.unityPos) < 95f)
            {
                Vector3 lookDir = (p.transform.position + Vector3.up * 1.1f) - localPoleCctvCam.transform.position;
                if (lookDir.sqrMagnitude > 0.5f)
                    localPoleCctvCam.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
            }
            else
            {
                localPoleCctvCam.transform.rotation = Quaternion.Euler(20f, c.lookYaw, 0f);
            }
        }

        /// <summary>
        /// Gera textura nítida 128x128 com Losango Watch Dogs + Ícone de Câmera de Segurança no centro,
        /// além dos efeitos sonoros digitais de Lock-On e Hack!
        /// </summary>
        private void CreateProceduralIconAndAudio()
        {
            whiteTex = Texture2D.whiteTexture;

            int S = 128;
            cameraDiamondIconTex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            float half = (S - 1) * 0.5f;

            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float nx = (x - half) / half; // -1..1
                    float ny = (y - half) / half; // -1..1
                    float manhattan = Mathf.Abs(nx) + Mathf.Abs(ny); // Losango estilo Watch Dogs!

                    Color c = Color.clear;
                    if (manhattan <= 0.94f)
                    {
                        // Borda externa brilhante do losango ctOS
                        if (manhattan >= 0.80f)
                        {
                            c = Color.white;
                        }
                        else
                        {
                            // Fundo escuro translúcido dentro do losango
                            c = new Color(0.03f, 0.07f, 0.12f, 0.90f);

                            // Desenhar silhueta branca nítida de CÂMERA CCTV no centro:
                            // Corpo retangular da câmera (-0.34..0.14 em X, -0.18..0.18 em Y)
                            bool camBody = (nx >= -0.34f && nx <= 0.14f && ny >= -0.18f && ny <= 0.18f);
                            // Lente trapezoidal na direita (0.14..0.36 em X, abrindo em Y)
                            float lensHalfH = Mathf.Lerp(0.08f, 0.21f, Mathf.InverseLerp(0.14f, 0.36f, nx));
                            bool camLens = (nx > 0.14f && nx <= 0.36f && Mathf.Abs(ny) <= lensHalfH);
                            // Recorte interno da lente/detalhe para ficar elegante
                            bool innerCut = (nx >= -0.24f && nx <= -0.14f && ny >= 0.04f && ny <= 0.11f);

                            if ((camBody || camLens) && !innerCut)
                                c = Color.white;
                        }
                    }
                    cameraDiamondIconTex.SetPixel(x, y, c);
                }
            }
            cameraDiamondIconTex.Apply();

            // Sons procedurais estilo ctOS Watch Dogs
            sfxSource = gameObject.AddComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.spatialBlend = 0f;
            sfxSource.volume = 0.55f;

            clipLockOn = MakeBeepClip(0.055f, 1180f, 1480f, 0.35f);
            clipHackOpen = MakeBeepClip(0.14f, 680f, 1760f, 0.55f);
            clipClose = MakeBeepClip(0.08f, 920f, 420f, 0.35f);
        }

        private AudioClip MakeBeepClip(float dur, float f0, float f1, float amp)
        {
            int sr = 44100;
            int n = Mathf.Max(64, Mathf.RoundToInt(dur * sr));
            float[] data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float f = Mathf.Lerp(f0, f1, t);
                phase += (2f * Mathf.PI * f) / sr;
                float env = (1f - t) * Mathf.Clamp01(t * 14f);
                data[i] = Mathf.Sin(phase) * amp * env;
            }
            AudioClip clip = AudioClip.Create("WD_SFX", n, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void Build3DCamerasIconsAndSigns()
        {
            GameObject root = new GameObject("06_CTTU_Cameras_WatchDogs_E_Sinalizacao");
            root.transform.SetParent(null, false);
            propsRoot = root.transform;

            Shader std = RecifeShaderHelper.GetLitShader();
            Shader unlitCol = RecifeShaderHelper.GetUnlitShader();
            Shader spriteSh = RecifeShaderHelper.GetTransparentShader();

            Material matPole = new Material(std) { color = new Color(0.20f, 0.23f, 0.27f) };
            Material matCttuBlue = new Material(std) { color = new Color(0.05f, 0.32f, 0.72f) };
            Material matDomeWhite = new Material(std) { color = new Color(0.94f, 0.95f, 0.96f) };
            Material matLensDark = new Material(std) { color = new Color(0.06f, 0.07f, 0.09f) };
            Material matSignRed = new Material(std) { color = new Color(0.82f, 0.10f, 0.10f) };
            Material matSignWhite = new Material(std) { color = new Color(0.96f, 0.96f, 0.96f) };
            ledBlinkMat = new Material(unlitCol) { color = new Color(1.0f, 0.15f, 0.10f) };

            for (int i = 0; i < cameras.Count; i++)
            {
                var cam = cameras[i];
                GameObject cGo = new GameObject($"Camera_CTTU_{cam.codigo}");
                cGo.transform.SetParent(propsRoot, false);
                cGo.transform.position = cam.unityPos;

                // Poste metálico + Domo PTZ 360° da CTTU
                CreateCyl(cGo.transform, "Poste_CTTU", new Vector3(0f, 3.1f, 0f), new Vector3(0.16f, 3.1f, 0f + 0.16f), matPole);
                CreateBox(cGo.transform, "Faixa_Azul_CTTU", new Vector3(0f, 2.4f, 0f), new Vector3(0.20f, 0.45f, 0.20f), matCttuBlue);
                CreateBox(cGo.transform, "Braco_PTZ", new Vector3(0.45f, 6.05f, 0f), new Vector3(0.95f, 0.10f, 0.10f), matPole);
                CreateCyl(cGo.transform, "Cupula_Superior", new Vector3(0.85f, 5.88f, 0f), new Vector3(0.36f, 0.14f, 0.36f), matDomeWhite);
                CreateSphere(cGo.transform, "Lente_Domo_360", new Vector3(0.85f, 5.72f, 0f), new Vector3(0.28f, 0.28f, 0.28f), matLensDark);
                CreateSphere(cGo.transform, "LED_Ativo", new Vector3(0.85f, 6.06f, 0f), new Vector3(0.09f, 0.09f, 0.09f), ledBlinkMat);

                // --- ÍCONE FLUTUANTE ESTILO WATCH DOGS ACIMA DO POSTE (ALVO DE TIRO / HACK!) ---
                cam.iconWorldPos = cam.unityPos + new Vector3(0.45f, 7.55f, 0f);
                GameObject iconRoot = new GameObject($"WatchDogs_CamTarget_{i}_{cam.codigo}");
                iconRoot.transform.SetParent(cGo.transform, false);
                iconRoot.transform.position = cam.iconWorldPos;

                // Colisor generoso para raycast de tiro funcionar com precisão tanto de perto quanto de longe!
                SphereCollider sc = iconRoot.AddComponent<SphereCollider>();
                sc.radius = 2.8f;
                sc.isTrigger = true;
                var tagComp = iconRoot.AddComponent<RecifeCttuCameraTarget>();
                tagComp.cameraIndex = i;

                GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.name = "Icone_Losango_Camera";
                quad.transform.SetParent(iconRoot.transform, false);
                quad.transform.localScale = new Vector3(1.85f, 1.85f, 1f);
                DestroyImmediate(quad.GetComponent<Collider>());

                Material iconMat = new Material(spriteSh);
                iconMat.mainTexture = cameraDiamondIconTex;
                iconMat.color = WD_CYAN;
                quad.GetComponent<Renderer>().sharedMaterial = iconMat;

                cam.iconBillboard = iconRoot.transform;
                cam.iconBgRenderer = quad.GetComponent<Renderer>();

                // Placa física no poste
                CreateSignBoard(cGo.transform, new Vector3(0f, 3.35f, 0f), cam.lookYaw, $"CTTU • {cam.codigo}\nAPONTE E ATIRE", matCttuBlue, Color.white);
            }

            // Placas de Regulamentação Oficial de Fluxo Viário da CTTU nas Pontes e Corredores
            CreateTrafficRulePost("Placa_CTTU_Ponte_Mauricio_De_Nassau", new Vector3(-364f, 0.18f, -63.5f), -80f,
                "PONTE MAURICIO DE NASSAU\nMAO UNICA -> ILHA (30 KM/H)\nPRIORIDADE ONIBUS / TAXI (06H-20H)", matCttuBlue, matPole);
            CreateTrafficRulePost("Placa_CTTU_Ponte_Buarque_De_Macedo", new Vector3(-303f, 0.18f, 92.5f), 105f,
                "PONTE BUARQUE DE MACEDO\nMAO UNICA -> CENTRO (SAIDA)\nPROIBIDO VOLTAR PELA PONTE", matSignRed, matPole);
            CreateTrafficRulePost("Placa_CTTU_Av_Rio_Branco_Pedonal", new Vector3(-41f, 0.18f, 15.5f), 108f,
                "AV. RIO BRANCO\n100% PEDESTRES E CICLOVIA\nPROIBIDO VEICULOS AUTOMOTORES", matSignRed, matPole);
            CreateTrafficRulePost("Placa_CTTU_Cais_Do_Apolo_Sul", new Vector3(-305f, 0.18f, 76.0f), 15f,
                "CAIS DO APOLO (TRECHO SUL)\nMAO UNICA SENTIDO SUL (30 KM/H)\nNORTE: SUBIR PELA MADRE DE DEUS", matCttuBlue, matPole);
            CreateTrafficRulePost("Placa_CTTU_Ponte_12_De_Setembro", new Vector3(-254f, 0.18f, -384.0f), 38f,
                "PONTE 12 DE SETEMBRO\nMAO DUPLA DIVIDIDA (60 KM/H)\nACESSO AV. ALFREDO LISBOA", matCttuBlue, matPole);
            CreateTrafficRulePost("Placa_CTTU_Rua_Mariz_E_Barros", new Vector3(-184f, 0.18f, -155.0f), 170f,
                "RUA MARIZ E BARROS\nMAO UNICA SUL -> NORTE (30 KM/H)\nRUA DA MOEDA: PEDONAL", matSignWhite, matPole, darkText: true);
        }

        private void BuildWatchDogsLineAndVrMonitor()
        {
            Shader unlitCol = RecifeShaderHelper.GetTransparentShader();

            // 1. Linha de conexão ctOS (liga jogador -> ícone da câmera sob a mira)
            GameObject lineGo = new GameObject("WatchDogs_ctOS_HackLine");
            lineGo.transform.SetParent(null, false);
            hackLine = lineGo.AddComponent<LineRenderer>();
            hackLine.positionCount = 2;
            hackLine.startWidth = 0.025f;
            hackLine.endWidth = 0.045f;
            hackLine.material = new Material(unlitCol) { color = new Color(0f, 0.9f, 1f, 0.85f) };
            hackLine.enabled = false;

            // 2. Monitor Flutuante 3D para Meta Quest 3S VR (abre no ar quando atira com o gatilho VR!)
            vrMonitorRoot = new GameObject("WatchDogs_VR_CameraFeedBox");
            vrMonitorRoot.transform.SetParent(null, false);

            GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.transform.SetParent(vrMonitorRoot.transform, false);
            bg.transform.localScale = new Vector3(1.55f, 1.05f, 1f);
            DestroyImmediate(bg.GetComponent<Collider>());
            bg.GetComponent<Renderer>().sharedMaterial = new Material(unlitCol) { color = WD_DARK_BG };

            GameObject borderTop = GameObject.CreatePrimitive(PrimitiveType.Quad);
            borderTop.transform.SetParent(vrMonitorRoot.transform, false);
            borderTop.transform.localPosition = new Vector3(0f, 0.51f, -0.004f);
            borderTop.transform.localScale = new Vector3(1.55f, 0.03f, 1f);
            DestroyImmediate(borderTop.GetComponent<Collider>());
            borderTop.GetComponent<Renderer>().sharedMaterial = new Material(unlitCol) { color = WD_CYAN };

            GameObject screen = GameObject.CreatePrimitive(PrimitiveType.Quad);
            screen.transform.SetParent(vrMonitorRoot.transform, false);
            screen.transform.localPosition = new Vector3(0f, -0.04f, -0.008f);
            screen.transform.localScale = new Vector3(1.42f, 0.78f, 1f);
            DestroyImmediate(screen.GetComponent<Collider>());
            vrMonitorScreenRenderer = screen.GetComponent<Renderer>();
            vrMonitorScreenRenderer.sharedMaterial = new Material(unlitCol) { color = Color.white };

            vrMonitorHeaderText = MakeVrText(vrMonitorRoot.transform, new Vector3(-0.72f, 0.44f, -0.01f), 0.015f, 24, TextAnchor.MiddleLeft, WD_CYAN);
            vrMonitorSubText = MakeVrText(vrMonitorRoot.transform, new Vector3(0f, -0.47f, -0.01f), 0.012f, 20, TextAnchor.MiddleCenter, WD_WHITE);

            vrMonitorRoot.SetActive(false);
        }

        private TextMesh MakeVrText(Transform parent, Vector3 pos, float sc, int fs, TextAnchor anc, Color col)
        {
            GameObject go = new GameObject("VR_WD_Text");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = Vector3.one * sc;
            var tm = go.AddComponent<TextMesh>();
            tm.fontSize = fs;
            tm.fontStyle = FontStyle.Bold;
            tm.anchor = anc;
            tm.color = col;
            return tm;
        }

        void Update()
        {
            if (ledBlinkMat != null)
            {
                bool on = Mathf.FloorToInt(Time.unscaledTime * 2.5f) % 2 == 0;
                ledBlinkMat.color = on ? new Color(1.0f, 0.12f, 0.08f) : new Color(0.25f, 0.03f, 0.03f);
            }

            if (shotFlashTimer > 0f) shotFlashTimer -= Time.unscaledDeltaTime;

            var player = FindFirstObjectByType<RecifeVRPlayerController>();
            bool inActiveGameplay = (player == null || player.isGameActive);
            Camera cam = Camera.main ?? FindFirstObjectByType<Camera>();

            // 1. Rotacionar ícones 3D das câmeras sempre de frente para o jogador (billboard) + pulsar no lock-on
            if (cam != null)
            {
                float pulse = 1.0f + 0.08f * Mathf.Sin(Time.unscaledTime * 4.5f);
                for (int i = 0; i < cameras.Count; i++)
                {
                    var ci = cameras[i];
                    if (ci.iconBillboard == null) continue;
                    Vector3 dirToCam = ci.iconBillboard.position - cam.transform.position;
                    if (dirToCam.sqrMagnitude > 0.01f)
                        ci.iconBillboard.rotation = Quaternion.LookRotation(dirToCam.normalized, Vector3.up);

                    bool isLocked = (i == lockedCameraIndex);
                    float dist = dirToCam.magnitude;
                    // Escala adaptativa para ser visível até de longe (estilo Watch Dogs!)
                    float distScale = Mathf.Clamp(dist * 0.022f, 1.5f, 6.5f) * (isLocked ? 1.28f : pulse);
                    ci.iconBillboard.GetChild(0).localScale = new Vector3(distScale, distScale, 1f);
                    if (ci.iconBgRenderer != null)
                        ci.iconBgRenderer.sharedMaterial.color = isLocked ? Color.white : WD_CYAN;
                }
            }

            // 2. Detectar MIRA sobre ícone de câmera (somente quando sensores CTTU estiverem ativados no Menu!)
            lockedCameraIndex = -1;
            Vector3 rayOrigin = Vector3.zero;
            Vector3 rayDir = Vector3.forward;
            bool hasAimRay = cttuSensorsVisible && GetAimRay(cam, out rayOrigin, out rayDir);

            if (inActiveGameplay && hasAimRay)
            {
                lockedCameraIndex = FindLockedCameraAlongRay(rayOrigin, rayDir);

                if (lockedCameraIndex != lastLockedIndex)
                {
                    if (lockedCameraIndex >= 0 && sfxSource != null && clipLockOn != null)
                        sfxSource.PlayOneShot(clipLockOn);
                    lastLockedIndex = lockedCameraIndex;
                }
            }

            // 3. Atualizar Linha 3D de Conexão estilo Watch Dogs (ctOS Hack Line)
            if (hackLine != null)
            {
                if (inActiveGameplay && lockedCameraIndex >= 0 && cam != null)
                {
                    hackLine.enabled = true;
                    Vector3 startPt = GetLineStartOrigin(cam, player);
                    hackLine.SetPosition(0, startPt);
                    hackLine.SetPosition(1, cameras[lockedCameraIndex].iconWorldPos);
                    bool flash = (shotFlashTimer > 0f);
                    hackLine.startWidth = flash ? 0.075f : 0.022f;
                    hackLine.endWidth = flash ? 0.11f : 0.038f;
                    hackLine.material.color = flash ? Color.white : new Color(0f, 0.90f, 1f, 0.82f);
                }
                else
                {
                    hackLine.enabled = false;
                }
            }

            // 4. Detectar TIRO / DISPARO (Clique Esquerdo / Gatilho Xbox RT / Gatilho Quest VR) para ABRIR A CÂMERA!
            if (inActiveGameplay)
            {
                bool firePressed = CheckFireOrShootInput();
                if (firePressed && lockedCameraIndex >= 0)
                {
                    // Hackeou a câmera apontada! Abre a caixa com as imagens da câmera local!
                    selectedCameraIndex = lockedCameraIndex;
                    autoFollowPlayerLocation = false;
                    showLiveMonitor = true;
                    shotFlashTimer = 0.22f;
                    cameras[selectedCameraIndex].lastFetchTime = -999f; // Força download imediato!
                    if (sfxSource != null && clipHackOpen != null) sfxSource.PlayOneShot(clipHackOpen);

                    if (!XRSettings.isDeviceActive)
                    {
                        Cursor.lockState = CursorLockMode.None;
                        Cursor.visible = true;
                    }
                }

                // Fechar rapidamente com Botão Direito do Mouse, Tecla C, ou Botão B no Gamepad/VR
                if (showLiveMonitor && CheckCloseMonitorInput())
                {
                    CloseMonitorAndRestoreLock(player);
                }
            }

            // Atalho manual Tecla [H] (Hack Camera CTTU da rua atual!) sem conflitar com [C] de Coletar!
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame)
                ToggleMonitor(player);
#else
            if (Input.GetKeyDown(KeyCode.H))
                ToggleMonitor(player);
#endif

            // Auto-troca para a câmera da rua onde o jogador estiver andando!
            if (showLiveMonitor && autoFollowPlayerLocation && cameras.Count > 0)
            {
                autoNearestCheckTimer += Time.unscaledDeltaTime;
                if (autoNearestCheckTimer >= 1.0f)
                {
                    autoNearestCheckTimer = 0f;
                    SyncToNearestCameraOfPlayer(player, forceFetch: false);
                }
            }

            if (showLiveMonitor && localPoleCctvCam != null)
            {
                bool need3DRender = showLocal3DCctvFeed || !cameras[selectedCameraIndex].hasOfficialExactPole;
                if (localPoleCctvCam.enabled != need3DRender)
                    localPoleCctvCam.enabled = need3DRender;
                if (need3DRender)
                    UpdateLocalPoleCctvTransform();
            }
            else if (localPoleCctvCam != null && localPoleCctvCam.enabled)
            {
                localPoleCctvCam.enabled = false;
            }

            // 5. Atualizar stream JPEG ao vivo da câmera aberta
            if (showLiveMonitor && cameras.Count > 0 && !isFetching)
            {
                var cur = cameras[selectedCameraIndex];
                if (Time.unscaledTime - cur.lastFetchTime >= refreshIntervalSeconds)
                {
                    StartCoroutine(FetchSnapshotCoroutine(selectedCameraIndex));
                }
            }

            // 6. Atualizar painel VR 3D se estiver no Meta Quest 3S
            UpdateVrMonitorPanel(cam);
        }

        private bool GetAimRay(Camera cam, out Vector3 origin, out Vector3 dir)
        {
            // Se estiver no Meta Quest 3S VR com controle na mão direita, usa o laser da mão!
            if (XRSettings.isDeviceActive)
            {
                InputDevice rHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
                if (rHand.isValid &&
                    rHand.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 hPos) &&
                    rHand.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion hRot) &&
                    Camera.main != null && Camera.main.transform.parent != null)
                {
                    Transform rig = Camera.main.transform.parent;
                    origin = rig.TransformPoint(hPos);
                    dir = (rig.rotation * hRot) * Vector3.forward;
                    return true;
                }
            }

            if (cam != null)
            {
                // Se a caixa estiver aberta e o cursor solto no PC, permite apontar com o próprio cursor do mouse para outra câmera!
                if (showLiveMonitor && !XRSettings.isDeviceActive && Cursor.lockState == CursorLockMode.None)
                {
#if ENABLE_INPUT_SYSTEM
                    Vector2 mp = Mouse.current != null ? Mouse.current.position.ReadValue() : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
#else
                    Vector2 mp = Input.mousePosition;
#endif
                    Ray r = cam.ScreenPointToRay(mp);
                    origin = r.origin;
                    dir = r.direction;
                    return true;
                }

                origin = cam.transform.position;
                dir = cam.transform.forward;
                return true;
            }

            origin = Vector3.zero;
            dir = Vector3.forward;
            return false;
        }

        private Vector3 GetLineStartOrigin(Camera cam, RecifeVRPlayerController player)
        {
            if (player != null)
                return player.transform.position + Vector3.up * 1.15f + cam.transform.right * 0.28f;
            return cam.transform.position - Vector3.up * 0.35f + cam.transform.right * 0.25f;
        }

        /// <summary>
        /// Combina Raycast físico no colisor do ícone + magnetismo angular estilo Watch Dogs (~5.5°)
        /// para que apontar para o ícone da câmera seja super gostoso e responsivo até de longe!
        /// </summary>
        private int FindLockedCameraAlongRay(Vector3 origin, Vector3 dir)
        {
            // 1. Checagem direta no SphereCollider do ícone
            if (Physics.Raycast(origin, dir, out RaycastHit hit, maxAimDistance))
            {
                var target = hit.collider.GetComponent<RecifeCttuCameraTarget>();
                if (target != null) return target.cameraIndex;
            }

            // 2. Magnetismo angular estilo Watch Dogs (cone de 5.5° dentro do campo de visão)
            int bestIdx = -1;
            float bestAngle = 5.5f;
            for (int i = 0; i < cameras.Count; i++)
            {
                Vector3 toIcon = cameras[i].iconWorldPos - origin;
                float dist = toIcon.magnitude;
                if (dist > maxAimDistance || dist < 1.5f) continue;

                float ang = Vector3.Angle(dir, toIcon / dist);
                if (ang < bestAngle)
                {
                    bestAngle = ang;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        private bool CheckFireOrShootInput()
        {
            bool fired = false;
#if ENABLE_INPUT_SYSTEM
            // Não disparar se o clique foi dentro da própria janela aberta do monitor!
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            {
                if (!showLiveMonitor || !GetMonitorWindowRect().Contains(GuiMousePos()))
                    fired = true;
            }
            if (Keyboard.current != null && (Keyboard.current.fKey.wasPressedThisFrame || Keyboard.current.eKey.wasPressedThisFrame))
                fired = true;

            if (Gamepad.current != null)
            {
                bool rt = Gamepad.current.rightTrigger.ReadValue() > 0.60f || Gamepad.current.xButton.wasPressedThisFrame || Gamepad.current.rightShoulder.wasPressedThisFrame;
                if (rt && !triggerWasPressed) fired = true;
                triggerWasPressed = rt;
            }
#else
            if (Input.GetMouseButtonDown(0))
            {
                if (!showLiveMonitor || !GetMonitorWindowRect().Contains(GuiMousePos()))
                    fired = true;
            }
            if (Input.GetKeyDown(KeyCode.F) || Input.GetKeyDown(KeyCode.E)) fired = true;
#endif
            // Gatilho do controle VR (Meta Quest 3S)
            if (XRSettings.isDeviceActive)
            {
                InputDevice rHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
                if (rHand.isValid && rHand.TryGetFeatureValue(CommonUsages.triggerButton, out bool vrTrig))
                {
                    if (vrTrig && !triggerWasPressed) fired = true;
                    triggerWasPressed = vrTrig;
                }
            }
            return fired;
        }

        private bool CheckCloseMonitorInput()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame) return true;
            if (Gamepad.current != null && Gamepad.current.bButton.wasPressedThisFrame) return true;
#else
            if (Input.GetMouseButtonDown(1)) return true;
#endif
            if (XRSettings.isDeviceActive)
            {
                InputDevice rHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
                if (rHand.isValid && rHand.TryGetFeatureValue(CommonUsages.secondaryButton, out bool bBtn) && bBtn)
                    return true;
            }
            return false;
        }

        private Vector2 GuiMousePos()
        {
#if ENABLE_INPUT_SYSTEM
            Vector2 mp = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
#else
            Vector2 mp = Input.mousePosition;
#endif
            return new Vector2(mp.x, Screen.height - mp.y);
        }

        private Rect GetMonitorWindowRect()
        {
            float hs = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.48f, 1.15f);
            float topSafe = Mathf.Min(96f * hs, Screen.height * 0.22f);
            float w = Mathf.Min(520f, Screen.width - 28f);
            float h = Mathf.Clamp(Screen.height - topSafe - 16f, 205f, 405f);
            float x = Mathf.Max(14f, Screen.width - w - 18f);
            float y = Mathf.Clamp(topSafe, 12f, Mathf.Max(12f, Screen.height - h - 12f));
            return new Rect(x, y, w, h);
        }

        public bool IsMonitorOpen => showLiveMonitor;

        public void CloseMonitorPublic(RecifeVRPlayerController player = null)
        {
            if (showLiveMonitor)
                CloseMonitorAndRestoreLock(player ?? FindFirstObjectByType<RecifeVRPlayerController>());
        }

        public void ToggleMonitor(RecifeVRPlayerController player = null)
        {
            if (showLiveMonitor)
                CloseMonitorAndRestoreLock(player ?? FindFirstObjectByType<RecifeVRPlayerController>());
            else
                OpenMonitorFromMenu();
        }

        public void OpenMonitorFromMenu()
        {
            showLiveMonitor = true;
            autoFollowPlayerLocation = true;
            SyncToNearestCameraOfPlayer(null, forceFetch: true);
            if (!XRSettings.isDeviceActive)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            if (sfxSource != null && clipHackOpen != null) sfxSource.PlayOneShot(clipHackOpen);
            if (!isFetching && cameras.Count > 0)
                StartCoroutine(FetchSnapshotCoroutine(selectedCameraIndex));
        }

        private void CloseMonitorAndRestoreLock(RecifeVRPlayerController player)
        {
            showLiveMonitor = false;
            if (sfxSource != null && clipClose != null) sfxSource.PlayOneShot(clipClose);
            if (!XRSettings.isDeviceActive && (player == null || player.isGameActive))
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void UpdateVrMonitorPanel(Camera cam)
        {
            if (vrMonitorRoot == null) return;
            bool showVr = showLiveMonitor && XRSettings.isDeviceActive && cam != null;
            vrMonitorRoot.SetActive(showVr);
            if (!showVr) return;

            Vector3 targetPos = cam.transform.position + cam.transform.forward * 1.85f + cam.transform.right * 0.35f;
            vrMonitorRoot.transform.position = Vector3.Lerp(vrMonitorRoot.transform.position, targetPos, Time.unscaledDeltaTime * 10f);
            vrMonitorRoot.transform.rotation = Quaternion.LookRotation(vrMonitorRoot.transform.position - cam.transform.position, Vector3.up);

            var ci = cameras[selectedCameraIndex];
            vrMonitorHeaderText.text = $"● ctOS // CTTU {ci.codigo} — {ci.tituloCurto}";
            vrMonitorSubText.text = $"{ci.lastStatus}  |  Botão B: Fechar";
            if (ci.lastSnapshot != null)
                vrMonitorScreenRenderer.sharedMaterial.mainTexture = ci.lastSnapshot;
        }

        private IEnumerator FetchSnapshotCoroutine(int camIdx)
        {
            if (camIdx < 0 || camIdx >= cameras.Count) yield break;
            isFetching = true;
            var cam = cameras[camIdx];
            cam.lastFetchTime = Time.unscaledTime;
            cam.lastStatus = "HACKEANDO FEED SERTTEL / CTTU...";

            long ts = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string url = $"https://transito-recife.serttel.com.br/Index?handler=Snapshot&Codigo={cam.idCamera}&_={ts}";

            using (UnityWebRequest uwr = UnityWebRequest.Get(url))
            {
                uwr.timeout = 10;
                uwr.SetRequestHeader("User-Agent", "Mozilla/5.0 RecifeVR-CTTU");
                yield return uwr.SendWebRequest();

                if (uwr.result == UnityWebRequest.Result.Success && uwr.downloadHandler != null && uwr.downloadHandler.data != null && uwr.downloadHandler.data.Length > 256)
                {
                    Texture2D tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
                    if (ImageConversion.LoadImage(tex, uwr.downloadHandler.data) && tex.width > 16)
                    {
                        if (cam.lastSnapshot != null) Destroy(cam.lastSnapshot);
                        cam.lastSnapshot = tex;
                        cam.lastStatus = $"SINAL AO VIVO • {System.DateTime.Now:HH:mm:ss}";
                    }
                    else
                    {
                        Destroy(tex);
                        cam.lastStatus = "SINAL INDISPONÍVEL NESTE INSTANTE";
                    }
                }
                else
                {
                    cam.lastStatus = $"FALHA DE REDE ({uwr.error})";
                }
            }
            isFetching = false;
        }

        void OnGUI()
        {
            if (XRSettings.isDeviceActive) return;
            var player = FindFirstObjectByType<RecifeVRPlayerController>();
            if (player != null && !player.isGameActive) return; // Oculta quando o Menu de Pausa GTA está aberto

            if (whiteTex == null) whiteTex = Texture2D.whiteTexture;
            Camera cam = Camera.main ?? FindFirstObjectByType<Camera>();

            // -----------------------------------------------------------------
            // 1. ÍCONES 2D FLUTUANTES NO CAMPO DE VISÃO + RETÍCULA WATCH DOGS (apenas se ativado no Menu)
            // -----------------------------------------------------------------
            if (cam != null && cttuSensorsVisible)
            {
                for (int i = 0; i < cameras.Count; i++)
                {
                    var ci = cameras[i];
                    Vector3 vp = cam.WorldToViewportPoint(ci.iconWorldPos);
                    if (vp.z <= 1f || vp.z > maxAimDistance) continue;
                    if (vp.x < 0.02f || vp.x > 0.98f || vp.y < 0.02f || vp.y > 0.98f) continue;

                    float sx = vp.x * Screen.width;
                    float sy = (1f - vp.y) * Screen.height;
                    bool locked = (i == lockedCameraIndex);
                    float sz = locked ? 44f : 30f;

                    // Desenha o ícone de câmera estilo Watch Dogs na posição exata do poste no mapa!
                    GUI.color = locked ? Color.white : WD_CYAN;
                    GUI.DrawTexture(new Rect(sx - sz * 0.5f, sy - sz * 0.5f, sz, sz), cameraDiamondIconTex);

                    if (locked)
                    {
                        // Cantoneiras de Lock-On estilo Watch Dogs + instrução de tiro!
                        DrawWatchDogsBrackets(new Rect(sx - 28f, sy - 28f, 56f, 56f), WD_CYAN, 2f, 10f);

                        string prompt = $"[ {ci.codigo} ]  {ci.tituloCurto}\nATIRAR (CLIQUE ESQ / RT)  ->  ABRIR CAMERA";
                        Rect lblR = new Rect(sx - 170f, sy + 30f, 340f, 40f);
                        GUI.color = new Color(0.02f, 0.05f, 0.09f, 0.88f);
                        GUI.DrawTexture(lblR, whiteTex);
                        GUIStyle pSt = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                        pSt.normal.textColor = WD_CYAN;
                        GUI.color = Color.white;
                        GUI.Label(lblR, prompt, pSt);
                    }
                }

                // Retícula central minimalista estilo Watch Dogs (quando o cursor está travado mirando)
                if (!showLiveMonitor || Cursor.lockState == CursorLockMode.Locked)
                {
                    float cx = Screen.width * 0.5f;
                    float cy = Screen.height * 0.5f;
                    Color retCol = (lockedCameraIndex >= 0) ? WD_CYAN : new Color(1f, 1f, 1f, 0.65f);
                    GUI.color = retCol;
                    GUI.DrawTexture(new Rect(cx - 8f, cy - 1f, 6f, 2f), whiteTex);
                    GUI.DrawTexture(new Rect(cx + 2f, cy - 1f, 6f, 2f), whiteTex);
                    GUI.DrawTexture(new Rect(cx - 1f, cy - 8f, 2f, 6f), whiteTex);
                    GUI.DrawTexture(new Rect(cx - 1f, cy + 2f, 2f, 6f), whiteTex);
                    GUI.color = Color.white;
                }
            }

            // -----------------------------------------------------------------
            // 2. CAIXA FLUTUANTE ESTILO WATCH DOGS (ctOS LIVE CAMERA FEED)
            // -----------------------------------------------------------------
            if (!showLiveMonitor || cameras.Count == 0) return;

            Rect win = GetMonitorWindowRect();
            var activeCam = cameras[selectedCameraIndex];

            // Fundo dark-tech ctOS + barra superior ciano + cantoneiras técnicas
            GUI.color = WD_DARK_BG;
            GUI.DrawTexture(win, whiteTex);
            GUI.color = WD_CYAN;
            GUI.DrawTexture(new Rect(win.x, win.y, win.width, 3f), whiteTex);
            DrawWatchDogsBrackets(win, WD_CYAN, 2f, 14f);
            GUI.color = Color.white;

            float distToPlayer = player != null ? Vector3.Distance(player.transform.position, activeCam.unityPos) : 0f;
            GUIStyle headSt = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Clip };
            headSt.normal.textColor = WD_CYAN;
            GUI.Label(new Rect(win.x + 12f, win.y + 6f, win.width - 196f, 24f),
                $"● ctOS // {activeCam.codigo} — {activeCam.tituloCurto} ({distToPlayer:F0}m)", headSt);

            if (GUI.Button(new Rect(win.x + win.width - 180f, win.y + 7f, 82f, 23f), showLocal3DCctvFeed ? "SERTTEL" : "RUA 3D"))
            {
                showLocal3DCctvFeed = !showLocal3DCctvFeed;
                UpdateLocalPoleCctvTransform();
            }

            if (GUI.Button(new Rect(win.x + win.width - 94f, win.y + 7f, 82f, 23f), "FECHAR [X]"))
            {
                CloseMonitorAndRestoreLock(player);
                return;
            }

            GUIStyle addrSt = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = false, clipping = TextClipping.Clip };
            addrSt.normal.textColor = new Color(0.82f, 0.88f, 0.94f);
            string autoTag = autoFollowPlayerLocation ? "[AUTO-LOCAL ON: segue sua rua]" : "[MODO MANUAL]";
            GUI.Label(new Rect(win.x + 14f, win.y + 31f, win.width - 28f, 18f), $"{autoTag}  {activeCam.endereco}", addrSt);

            GUIStyle stSt = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Clip };
            stSt.normal.textColor = new Color(0.45f, 0.95f, 0.65f);
            GUI.Label(new Rect(win.x + 14f, win.y + 48f, win.width - 28f, 18f),
                $"{activeCam.lastStatus}   |   transito-recife.serttel.com.br", stSt);

            // Quadro da imagem ao vivo da câmera local (Serttel HTTP Real + Mini-PiP 3D nas ruas internas ou Visão 3D Tela Cheia!)
            Rect imgR = new Rect(win.x + 14f, win.y + 70f, win.width - 28f, win.height - 116f);
            GUI.color = Color.black;
            GUI.DrawTexture(imgR, whiteTex);
            GUI.color = Color.white;

            if (showLocal3DCctvFeed && localPoleRenderTex != null)
            {
                GUI.DrawTexture(imgR, localPoleRenderTex, ScaleMode.ScaleToFit);
                DrawWatchDogsBrackets(imgR, new Color(0f, 0.88f, 1f, 0.55f), 1f, 10f);
            }
            else if (activeCam.lastSnapshot != null)
            {
                GUI.DrawTexture(imgR, activeCam.lastSnapshot, ScaleMode.ScaleToFit);
                DrawWatchDogsBrackets(imgR, new Color(0f, 0.88f, 1f, 0.45f), 1f, 10f);

                // Em ruas pedonais internas (ex: Rua da Moeda / Bom Jesus), exibe também um mini-quadro PiP ao vivo do poste 3D exatamente na sua rua!
                if (!activeCam.hasOfficialExactPole && localPoleRenderTex != null)
                {
                    float pipW = Mathf.Min(155f, imgR.width * 0.36f);
                    float pipH = pipW * 0.60f;
                    Rect pipR = new Rect(imgR.xMax - pipW - 6f, imgR.yMax - pipH - 6f, pipW, pipH);
                    GUI.color = Color.black;
                    GUI.DrawTexture(new Rect(pipR.x - 2f, pipR.y - 2f, pipR.width + 4f, pipR.height + 4f), whiteTex);
                    GUI.color = Color.white;
                    GUI.DrawTexture(pipR, localPoleRenderTex, ScaleMode.ScaleAndCrop);
                    DrawWatchDogsBrackets(pipR, WD_CYAN, 1f, 6f);
                }
            }
            else
            {
                GUIStyle wSt = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                wSt.normal.textColor = WD_CYAN;
                GUI.Label(imgR, activeCam.lastStatus, wSt);
            }

            // Barra inferior de ações rápidas (inclui botão PERTO DE MIM + rastreio de pista do Modo Mistério!)
            float by = win.y + win.height - 38f;
            float bw = (win.width - 28f - 16f) / 5f;
            if (GUI.Button(new Rect(win.x + 14f, by, bw, 26f), "< ANT."))
            {
                autoFollowPlayerLocation = false;
                selectedCameraIndex = (selectedCameraIndex - 1 + cameras.Count) % cameras.Count;
                cameras[selectedCameraIndex].lastFetchTime = -999f;
            }
            if (GUI.Button(new Rect(win.x + 14f + (bw + 4f) * 1, by, bw, 26f), "PROX. >"))
            {
                autoFollowPlayerLocation = false;
                selectedCameraIndex = (selectedCameraIndex + 1) % cameras.Count;
                cameras[selectedCameraIndex].lastFetchTime = -999f;
            }
            if (GUI.Button(new Rect(win.x + 14f + (bw + 4f) * 2, by, bw, 26f), autoFollowPlayerLocation ? "LOCAL: ON" : "MINHA RUA"))
            {
                autoFollowPlayerLocation = true;
                SyncToNearestCameraOfPlayer(player, forceFetch: true);
            }
            if (GUI.Button(new Rect(win.x + 14f + (bw + 4f) * 3, by, bw, 26f), "PISTA/SYNC"))
            {
                CloseMonitorAndRestoreLock(player);
                if (RecifeMysteryInvestigation.Instance != null && RecifeMysteryInvestigation.Instance.TryGiveCttuHint(activeCam.unityPos))
                {
                    return;
                }
                if (RecifeBuildingRevitalizer.Instance != null)
                {
                    RecifeBuildingRevitalizer.Instance.TrySyncFromCttuCamera(activeCam.unityPos);
                }
            }
            if (GUI.Button(new Rect(win.x + 14f + (bw + 4f) * 4, by, bw, 26f), "IR ATE LA"))
            {
                if (player != null)
                {
                    player.TeleportTo(activeCam.unityPos + new Vector3(-4f, 0.6f, -4f), activeCam.lookYaw);
                    CloseMonitorAndRestoreLock(player);
                }
            }
        }

        private void DrawWatchDogsBrackets(Rect r, Color col, float thick, float len)
        {
            Color prev = GUI.color;
            GUI.color = col;
            // Canto Sup Esq
            GUI.DrawTexture(new Rect(r.x, r.y, len, thick), whiteTex);
            GUI.DrawTexture(new Rect(r.x, r.y, thick, len), whiteTex);
            // Canto Sup Dir
            GUI.DrawTexture(new Rect(r.xMax - len, r.y, len, thick), whiteTex);
            GUI.DrawTexture(new Rect(r.xMax - thick, r.y, thick, len), whiteTex);
            // Canto Inf Esq
            GUI.DrawTexture(new Rect(r.x, r.yMax - thick, len, thick), whiteTex);
            GUI.DrawTexture(new Rect(r.x, r.yMax - len, thick, len), whiteTex);
            // Canto Inf Dir
            GUI.DrawTexture(new Rect(r.xMax - len, r.yMax - thick, len, thick), whiteTex);
            GUI.DrawTexture(new Rect(r.xMax - thick, r.yMax - len, thick, len), whiteTex);
            GUI.color = prev;
        }

        private void CreateTrafficRulePost(string name, Vector3 pos, float yaw, string text, Material boardMat, Material poleMat, bool darkText = false)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(propsRoot, false);
            go.transform.position = pos;
            CreateCyl(go.transform, "Haste", new Vector3(0f, 1.45f, 0f), new Vector3(0.08f, 1.45f, 0.08f), poleMat);
            CreateSignBoard(go.transform, new Vector3(0f, 2.55f, 0f), yaw, text, boardMat, darkText ? new Color(0.1f, 0.12f, 0.15f) : Color.white);
        }

        private void CreateSignBoard(Transform parent, Vector3 localPos, float yaw, string label, Material boardMat, Color textColor)
        {
            GameObject b = CreateBox(parent, "Placa_Fundo", localPos, new Vector3(1.55f, 0.68f, 0.05f), boardMat);
            b.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);

            for (int side = -1; side <= 1; side += 2)
            {
                GameObject tGo = new GameObject("Texto_Placa");
                tGo.transform.SetParent(b.transform, false);
                tGo.transform.localPosition = new Vector3(0f, 0f, side * 0.56f);
                if (side > 0) tGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                tGo.transform.localScale = new Vector3(0.014f / 1.55f, 0.014f / 0.68f, 1f);
                TextMesh tm = tGo.AddComponent<TextMesh>();
                tm.text = label;
                tm.fontSize = 26;
                tm.fontStyle = FontStyle.Bold;
                tm.alignment = TextAlignment.Center;
                tm.anchor = TextAnchor.MiddleCenter;
                tm.color = textColor;
            }
        }

        private GameObject CreateBox(Transform p, string n, Vector3 pos, Vector3 sz, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = n; g.transform.SetParent(p, false); g.transform.localPosition = pos; g.transform.localScale = sz;
            DestroyImmediate(g.GetComponent<Collider>()); g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }

        private GameObject CreateCyl(Transform p, string n, Vector3 pos, Vector3 sz, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            g.name = n; g.transform.SetParent(p, false); g.transform.localPosition = pos; g.transform.localScale = sz;
            DestroyImmediate(g.GetComponent<Collider>()); g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }

        private GameObject CreateSphere(Transform p, string n, Vector3 pos, Vector3 sz, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            g.name = n; g.transform.SetParent(p, false); g.transform.localPosition = pos; g.transform.localScale = sz;
            DestroyImmediate(g.GetComponent<Collider>()); g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }
    }

    /// <summary>
    /// Componente marcador para identificar o colisor 3D de cada câmera CTTU ao mirar e atirar.
    /// </summary>
    public class RecifeCttuCameraTarget : MonoBehaviour
    {
        public int cameraIndex;
    }
}
