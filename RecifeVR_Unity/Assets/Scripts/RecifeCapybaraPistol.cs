using UnityEngine;
using System.Collections.Generic;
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
    /// Pistola 3D Funcional Universal (para HUMANO e CAPIVARA, em 1ª PESSOA e 3ª PESSOA!):
    /// - Em 3ª Pessoa: vive em espaço mundial (SetParent(null), escala 1:1 travada — NUNCA herda scale 100x de osso FBX nem distorção de cubo!),
    ///   acompanhando a mão direita do Humano (18cm) ou a patinha direita da Capivara (14cm), erguendo o braço ao mirar/atirar!
    /// - Em 1ª Pessoa: exibe o Viewmodel 3D no canto inferior direito da câmera com recuo do ferrolho prateado e clarão 3D!
    /// - Balística real interagindo com Pedestres, Ciclistas (derruba da bike!), Carros de Trânsito, Água (splash!) e Câmeras CTTU!
    /// </summary>
    public class RecifeCapybaraPistol : MonoBehaviour
    {
        public static RecifeCapybaraPistol Instance { get; private set; }

        [Header("Equipamento (Spawna sem arma; jogador equipa no Menu)")]
        public bool isPistolEquipped = false;

        public float fireCooldown = 0.16f;
        public float maxRange = 220f;

        private RecifeVRPlayerController player;
        private GameObject trackedCapyVisual;
        private Transform capyHandR;
        private Transform capyShoulderR;
        private Transform capyUpperArmR;

        // Pistola 3D em 3ª pessoa (SEMPRE SetParent(null) em World Space para escala 100% exata!)
        private GameObject tpPistolRoot;
        private Transform tpSlide;
        private Transform tpMuzzlePoint;
        private GameObject tpMuzzleFlash;

        // Pistola Viewmodel em 1ª pessoa (filha da câmera, que tem escala 1,1,1)
        private GameObject fpPistolRoot;
        private Transform fpSlide;
        private Transform fpMuzzlePoint;
        private GameObject fpMuzzleFlash;

        private LineRenderer tracerLine;
        private float tracerTimer = 0f;
        private float flashTimer = 0f;
        private float recoilOffset = 0f;
        private float aimPoseTimer = 0f;
        private float lastFireTime = -10f;
        private bool vrTriggerWasPressed = false;
        private bool padTriggerWasPressed = false;

        private struct ImpactSpark
        {
            public Transform tr;
            public Vector3 vel;
            public float life;
        }
        private readonly List<ImpactSpark> sparks = new List<ImpactSpark>();

        private AudioSource gunAudio;
        private AudioClip shotClip;
        private AudioClip ricochetClip;
        private Texture2D reticleTex;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(this); return; }

            player = GetComponent<RecifeVRPlayerController>();
            CreateAudioAndReticle();
            BuildTracerAndSparkPool();
        }

        void OnDestroy()
        {
            if (tpPistolRoot != null) Destroy(tpPistolRoot);
        }

        private void EnsurePistolVisualsAttached()
        {
            if (player == null) player = GetComponent<RecifeVRPlayerController>();
            if (player == null) return;

            // 1. Pistola 3ª Pessoa criada em ESPAÇO MUNDIAL (SetParent(null)) -> imune a qualquer escala de pai/osso FBX!
            if (tpPistolRoot == null)
            {
                tpPistolRoot = BuildCompactPistolModel("Pistola_3D_WorldSpace_TP", 1.0f, out tpSlide, out tpMuzzlePoint, out tpMuzzleFlash);
                tpPistolRoot.transform.SetParent(null, false);
                tpPistolRoot.transform.localScale = Vector3.one;
            }

            // 2. Pistola 1ª Pessoa (Viewmodel na Câmera — funciona tanto para Humano 1ª pessoa quanto Capivara 1ª pessoa!)
            if (fpPistolRoot == null && player.cameraTransform != null)
            {
                fpPistolRoot = BuildCompactPistolModel("Pistola_3D_Viewmodel_FP", 1.28f, out fpSlide, out fpMuzzlePoint, out fpMuzzleFlash);
                fpPistolRoot.transform.SetParent(player.cameraTransform, false);
                fpPistolRoot.transform.localPosition = new Vector3(0.22f, -0.17f, 0.40f);
                fpPistolRoot.transform.localRotation = Quaternion.identity;
                fpPistolRoot.transform.localScale = Vector3.one * 1.28f;
            }

            // 3. Atualiza referência aos ossos da Capivara ativa quando jogando de Capivara
            if (player.IsCapybaraSkinActive())
            {
                GameObject activeCapy = player.GetActiveCapybaraVisual();
                if (activeCapy != trackedCapyVisual)
                {
                    trackedCapyVisual = activeCapy;
                    capyHandR = null;
                    capyShoulderR = null;
                    capyUpperArmR = null;
                }

                if (capyHandR == null && trackedCapyVisual != null)
                {
                    foreach (var t in trackedCapyVisual.GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name == "Hand.R") capyHandR = t;
                        else if (t.name == "Shoulder.R") capyShoulderR = t;
                        else if (t.name == "UpperArm.R") capyUpperArmR = t;
                    }
                }
            }
        }

        private GameObject BuildCompactPistolModel(string rootName, float scaleMul, out Transform slideOut, out Transform muzzleOut, out GameObject flashOut)
        {
            Shader std = RecifeShaderHelper.GetLitShader();
            Shader unlit = RecifeShaderHelper.GetUnlitShader();

            Material matGunDark = RecifeShaderHelper.CreateLitMaterial(new Color(0.14f, 0.15f, 0.18f), 0.62f, 0.65f);
            Material matSlideSilver = RecifeShaderHelper.CreateLitMaterial(new Color(0.74f, 0.77f, 0.81f), 0.78f, 0.88f);
            Material matGripBrown = RecifeShaderHelper.CreateLitMaterial(new Color(0.28f, 0.16f, 0.10f), 0.25f, 0f);
            Material matFlash = new Material(unlit) { color = new Color(1.0f, 0.86f, 0.22f) };

            GameObject root = new GameObject(rootName);
            root.transform.localScale = Vector3.one * scaleMul;

            // Cabo (empunhadura)
            Transform grip = MakePart(root.transform, "Cabo_Pistola", PrimitiveType.Cube, new Vector3(0f, -0.036f, -0.032f), new Vector3(0.026f, 0.082f, 0.036f), matGripBrown);
            grip.localRotation = Quaternion.Euler(16f, 0f, 0f);

            // Corpo inferior + guarda-mato
            MakePart(root.transform, "Frame_Pistola", PrimitiveType.Cube, new Vector3(0f, 0.008f, 0.018f), new Vector3(0.028f, 0.024f, 0.135f), matGunDark);
            MakePart(root.transform, "Guarda_Mato", PrimitiveType.Cube, new Vector3(0f, -0.014f, 0.006f), new Vector3(0.012f, 0.022f, 0.042f), matGunDark);

            // Ferrolho prateado móvel (recua a cada disparo!)
            slideOut = MakePart(root.transform, "Ferrolho_Slide", PrimitiveType.Cube, new Vector3(0f, 0.028f, 0.020f), new Vector3(0.030f, 0.028f, 0.142f), matSlideSilver);
            MakePart(slideOut, "Massa_Mira", PrimitiveType.Cube, new Vector3(0f, 0.58f, 0.44f), new Vector3(0.22f, 0.25f, 0.08f), matGunDark);

            // Cano frontal
            MakePart(root.transform, "Cano_Pistola", PrimitiveType.Cylinder, new Vector3(0f, 0.026f, 0.098f), new Vector3(0.015f, 0.018f, 0.015f), matGunDark).localRotation = Quaternion.Euler(90f, 0f, 0f);

            GameObject mz = new GameObject("Muzzle_Point");
            mz.transform.SetParent(root.transform, false);
            mz.transform.localPosition = new Vector3(0f, 0.028f, 0.118f);
            muzzleOut = mz.transform;

            flashOut = new GameObject("Muzzle_Flash_3D");
            flashOut.transform.SetParent(muzzleOut, false);
            MakePart(flashOut.transform, "Flash_A", PrimitiveType.Cube, new Vector3(0f, 0f, 0.03f), new Vector3(0.09f, 0.022f, 0.09f), matFlash);
            MakePart(flashOut.transform, "Flash_B", PrimitiveType.Cube, new Vector3(0f, 0f, 0.03f), new Vector3(0.022f, 0.09f, 0.09f), matFlash);
            flashOut.SetActive(false);

            return root;
        }

        private Transform MakePart(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            Destroy(go.GetComponent<Collider>());
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go.transform;
        }

        private void BuildTracerAndSparkPool()
        {
            Shader unlit = RecifeShaderHelper.GetTransparentShader();

            GameObject trObj = new GameObject("Player_Pistol_BulletTracer");
            trObj.transform.SetParent(null);
            tracerLine = trObj.AddComponent<LineRenderer>();
            tracerLine.positionCount = 2;
            tracerLine.startWidth = 0.028f;
            tracerLine.endWidth = 0.008f;
            tracerLine.material = new Material(unlit) { color = new Color(1.0f, 0.92f, 0.35f, 0.95f) };
            tracerLine.enabled = false;

            Material sparkMat = new Material(unlit) { color = new Color(1.0f, 0.78f, 0.18f) };
            GameObject poolRoot = new GameObject("09_Pool_Faiscas_Tiros_E_Batidas");
            poolRoot.transform.SetParent(null);
            for (int i = 0; i < 36; i++)
            {
                GameObject sp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                sp.name = $"Spark_{i}";
                sp.transform.SetParent(poolRoot.transform, false);
                sp.transform.localScale = Vector3.one * 0.055f;
                Destroy(sp.GetComponent<Collider>());
                sp.GetComponent<Renderer>().sharedMaterial = sparkMat;
                sp.SetActive(false);
                sparks.Add(new ImpactSpark { tr = sp.transform, vel = Vector3.zero, life = 0f });
            }
        }

        public void SpawnSparkBurst(Vector3 pos, Vector3 normal, int count = 8, float speedMul = 1.0f)
        {
            int spawned = 0;
            for (int i = 0; i < sparks.Count && spawned < count; i++)
            {
                if (sparks[i].life <= 0f)
                {
                    var s = sparks[i];
                    s.tr.position = pos + normal * 0.05f;
                    s.tr.localScale = Vector3.one * Random.Range(0.035f, 0.075f);
                    s.vel = (normal * 2.8f + Random.insideUnitSphere * 3.8f) * speedMul;
                    s.vel.y = Mathf.Abs(s.vel.y) + 1.5f;
                    s.life = Random.Range(0.18f, 0.38f);
                    s.tr.gameObject.SetActive(true);
                    sparks[i] = s;
                    spawned++;
                }
            }
        }

        private void CreateAudioAndReticle()
        {
            gunAudio = gameObject.AddComponent<AudioSource>();
            gunAudio.playOnAwake = false;
            gunAudio.spatialBlend = 0f;

            int sr = 44100;
            int n = Mathf.CeilToInt(sr * 0.22f);
            float[] data = new float[n];
            System.Random rng = new System.Random(777);
            float ph = 0f, lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float env = Mathf.Exp(-t * 18f);
                float tail = Mathf.Exp(-t * 6.5f) * 0.35f;
                float f = Mathf.Lerp(260f, 58f, Mathf.Pow(t, 0.35f));
                ph += 2f * Mathf.PI * f / sr;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (noise - lp) * Mathf.Lerp(0.65f, 0.08f, t);
                data[i] = Mathf.Clamp((Mathf.Sin(ph) * 0.75f + lp * 0.95f) * env + lp * tail, -1f, 1f);
            }
            shotClip = AudioClip.Create("Pistol_Shot_SFX", n, 1, sr, false);
            shotClip.SetData(data, 0);

            int nr = Mathf.CeilToInt(sr * 0.14f);
            float[] rdata = new float[nr];
            float rph = 0f;
            for (int i = 0; i < nr; i++)
            {
                float t = i / (float)nr;
                float rf = Mathf.Lerp(1950f, 3100f, t);
                rph += 2f * Mathf.PI * rf / sr;
                rdata[i] = Mathf.Sin(rph) * Mathf.Exp(-t * 14f) * 0.45f;
            }
            ricochetClip = AudioClip.Create("Bullet_Ricochet", nr, 1, sr, false);
            ricochetClip.SetData(rdata, 0);

            reticleTex = Texture2D.whiteTexture;
        }

        public void TogglePistolEquipped()
        {
            isPistolEquipped = !isPistolEquipped;
            if (!isPistolEquipped)
            {
                if (tpPistolRoot != null) tpPistolRoot.SetActive(false);
                if (fpPistolRoot != null) fpPistolRoot.SetActive(false);
            }
        }

        /// <summary>
        /// Habilitado quando equipado no Menu para Humano (1.75m) E Capivara (0.82m), tanto em 1ª Pessoa quanto em 3ª Pessoa (fora d'água)!
        /// </summary>
        private bool IsPistolArmedActive()
        {
            if (!isPistolEquipped || player == null || !player.isGameActive) return false;
            if (player.isSwimming) return false;
            if (player.currentMode == RecifeVRPlayerController.LocomotionMode.Pedestre_1aPessoa_1_70m) return true;
            // Drive-by com a pistola enquanto pilota Moto, Bike ou Patinete!
            return player.currentMode == RecifeVRPlayerController.LocomotionMode.Veiculo_Urbano_Recife
                && player.activeVehicleType != RecifeVRPlayerController.ActiveVehicleType.Car;
        }

        void Update()
        {
            EnsurePistolVisualsAttached();

            float dt = Time.deltaTime;
            bool armed = IsPistolArmedActive();

            if (tpPistolRoot != null)
                tpPistolRoot.SetActive(armed && player.isThirdPerson);
            if (fpPistolRoot != null)
            {
                fpPistolRoot.SetActive(armed && !player.isThirdPerson);
                if (armed && !player.isThirdPerson)
                {
                    float fpScale = player.IsCapybaraSkinActive() ? 1.15f : 1.32f;
                    fpPistolRoot.transform.localScale = Vector3.one * fpScale;
                    fpPistolRoot.transform.localPosition = player.IsCapybaraSkinActive()
                        ? new Vector3(0.19f, -0.15f, 0.36f - recoilOffset * 0.8f)
                        : new Vector3(0.23f, -0.18f, 0.42f - recoilOffset * 0.8f);
                }
            }

            if (recoilOffset > 0f) recoilOffset = Mathf.MoveTowards(recoilOffset, 0f, dt * 0.28f);
            if (aimPoseTimer > 0f) aimPoseTimer -= dt;

            if (tpSlide != null) tpSlide.localPosition = new Vector3(0f, 0.028f, 0.020f - recoilOffset);
            if (fpSlide != null)
            {
                fpSlide.localPosition = new Vector3(0f, 0.028f, 0.020f - recoilOffset);
                fpPistolRoot.transform.localRotation = Quaternion.Euler(-recoilOffset * 420f, 0f, 0f);
            }

            if (flashTimer > 0f)
            {
                flashTimer -= dt;
                if (flashTimer <= 0f)
                {
                    if (tpMuzzleFlash != null) tpMuzzleFlash.SetActive(false);
                    if (fpMuzzleFlash != null) fpMuzzleFlash.SetActive(false);
                }
            }

            if (tracerTimer > 0f)
            {
                tracerTimer -= dt;
                if (tracerTimer <= 0f && tracerLine != null) tracerLine.enabled = false;
            }

            for (int i = 0; i < sparks.Count; i++)
            {
                if (sparks[i].life > 0f)
                {
                    var s = sparks[i];
                    s.life -= dt;
                    if (s.life <= 0f)
                    {
                        s.tr.gameObject.SetActive(false);
                    }
                    else
                    {
                        s.vel.y -= 12.5f * dt;
                        s.tr.position += s.vel * dt;
                    }
                    sparks[i] = s;
                }
            }

            if (!armed) return;

            // Se a mira estiver travada num ícone de câmera Watch Dogs (CTTU), o clique abre a câmera local!
            var cttu = RecifeCttuLiveCameras.Instance;
            if (cttu != null && (cttu.showLiveMonitor || cttu.lockedCameraIndex >= 0))
                return;

            bool firePressed = false;
#if ENABLE_INPUT_SYSTEM
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && player.mouseLookLocked)
                firePressed = true;

            var gp = Gamepad.current;
            if (gp != null)
            {
                bool rt = gp.rightTrigger.ReadValue() > 0.55f;
                if (rt && !padTriggerWasPressed) firePressed = true;
                padTriggerWasPressed = rt;
                if (gp.leftTrigger.ReadValue() > 0.35f) aimPoseTimer = Mathf.Max(aimPoseTimer, 0.25f);
            }
            if (mouse != null && mouse.rightButton.isPressed)
                aimPoseTimer = Mathf.Max(aimPoseTimer, 0.25f);
#endif
            InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (rightHand.isValid && rightHand.TryGetFeatureValue(CommonUsages.triggerButton, out bool vrTrig))
            {
                if (vrTrig && !vrTriggerWasPressed) firePressed = true;
                vrTriggerWasPressed = vrTrig;
            }

            if (firePressed && Time.time - lastFireTime >= fireCooldown)
            {
                FireShot();
            }
        }

        void LateUpdate()
        {
            if (player == null || !IsPistolArmedActive() || !player.isThirdPerson || tpPistolRoot == null || !tpPistolRoot.activeSelf)
                return;

            Vector3 camFwd = player.cameraTransform != null ? player.cameraTransform.forward : player.transform.forward;

            // 0. MODO TRALALERO TRALALA 3ª PESSOA (a pé OU pilotando Moto/Bike/Patinete!):
            if (player.IsTralaleroSkinActive() && player.tralaleroAvatarVisual != null)
            {
                tpPistolRoot.transform.localScale = Vector3.one * 1.15f;
                Transform trArmR = player.tralaArmRPublic;
                Vector3 fwd = (aimPoseTimer > 0f) ? camFwd : player.tralaleroAvatarVisual.transform.forward;
                if (aimPoseTimer > 0f && trArmR != null)
                {
                    Quaternion aimRot = Quaternion.LookRotation(camFwd, Vector3.up) * Quaternion.Euler(-85f - recoilOffset * 340f, 0f, 0f);
                    trArmR.rotation = Quaternion.Slerp(trArmR.rotation, aimRot, Mathf.Clamp01(aimPoseTimer * 6f));
                }
                Vector3 anchor = (trArmR != null)
                    ? trArmR.position + player.tralaleroAvatarVisual.transform.right * 0.14f + fwd * 0.18f + Vector3.up * 0.04f
                    : player.tralaleroAvatarVisual.transform.position + Vector3.up * 0.56f + player.tralaleroAvatarVisual.transform.right * 0.24f + fwd * 0.28f;
                tpPistolRoot.transform.position = anchor;
                tpPistolRoot.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(-recoilOffset * 350f, 0f, 0f);
                return;
            }

            // A. MODO HUMANO 3ª PESSOA: ergue o braço direito do boneco humano ao mirar/atirar e segura a pistola 18cm na mão!
            if (!player.IsCapybaraSkinActive())
            {
                tpPistolRoot.transform.localScale = Vector3.one * 1.28f; // ~18cm (tamanho real de pistola humana!)
                Transform armR = player.humanArmRPublic;
                if (armR != null)
                {
                    if (aimPoseTimer > 0f)
                    {
                        // Pivot_Braco_Dir aponta para -Y quando parado; girar -90° em X aponta o braço para frente na direção da mira!
                        Quaternion aimRot = Quaternion.LookRotation(camFwd, Vector3.up) * Quaternion.Euler(-90f - recoilOffset * 380f, 0f, 0f);
                        armR.rotation = Quaternion.Slerp(armR.rotation, aimRot, Mathf.Clamp01(aimPoseTimer * 6f));
                    }

                    // Ponta da mão direita do boneco humano (0.58m ao longo de -armR.up a partir do ombro)
                    Vector3 handPos = armR.position - armR.up * 0.56f;
                    Vector3 gunFwd = (aimPoseTimer > 0f) ? camFwd : -armR.up;
                    if (aimPoseTimer <= 0f && player.humanAvatarVisual != null)
                        gunFwd = (player.humanAvatarVisual.transform.forward * 0.75f - Vector3.up * 0.65f).normalized;

                    tpPistolRoot.transform.position = handPos + gunFwd * 0.05f;
                    tpPistolRoot.transform.rotation = Quaternion.LookRotation(gunFwd, Vector3.up) * Quaternion.Euler(-recoilOffset * 350f, 0f, 0f);
                }
                return;
            }

            // B. MODO CAPIVARA 3ª PESSOA (escala 1.0 = 14cm proporcional à Capivara de 0.82m!)
            tpPistolRoot.transform.localScale = Vector3.one;
            GameObject activeCapy = player.GetActiveCapybaraVisual();
            if (activeCapy == null) return;

            if (player.isQuadrupedMode)
            {
                // No modo Quadrúpede (4 patas): fica acoplada taticamente ao lado do ombro direito apontando para frente!
                Vector3 anchor = (capyShoulderR != null)
                    ? capyShoulderR.position + activeCapy.transform.right * 0.06f + Vector3.up * 0.06f
                    : activeCapy.transform.position + Vector3.up * 0.34f + activeCapy.transform.right * 0.11f;
                Vector3 fwd = (aimPoseTimer > 0f) ? camFwd : activeCapy.transform.forward;
                tpPistolRoot.transform.position = anchor;
                tpPistolRoot.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(-recoilOffset * 350f, 0f, 0f);
            }
            else
            {
                // No modo Em Pé (Bípede): segura na patinha direita (Hand.R) e ergue o braço ao atirar!
                if (aimPoseTimer > 0f && capyUpperArmR != null)
                {
                    float blend = Mathf.Clamp01(aimPoseTimer * 5f);
                    Quaternion aimRot = Quaternion.LookRotation(camFwd, Vector3.up) * Quaternion.Euler(-90f - recoilOffset * 380f, 0f, 0f);
                    capyUpperArmR.rotation = Quaternion.Slerp(capyUpperArmR.rotation, aimRot, blend * 0.85f);
                }

                Vector3 fwd = (aimPoseTimer > 0f) ? camFwd : activeCapy.transform.forward;
                Vector3 handWorld = (capyHandR != null)
                    ? capyHandR.position + fwd * 0.045f + Vector3.up * 0.015f
                    : activeCapy.transform.position + Vector3.up * 0.44f + activeCapy.transform.right * 0.14f + fwd * 0.14f;

                tpPistolRoot.transform.position = handWorld;
                tpPistolRoot.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(-recoilOffset * 350f, 0f, 0f);
            }
        }

        private void FireShot()
        {
            lastFireTime = Time.time;
            recoilOffset = 0.032f;
            aimPoseTimer = 1.45f;
            flashTimer = 0.048f;

            if (player.isThirdPerson && tpMuzzleFlash != null) tpMuzzleFlash.SetActive(true);
            else if (!player.isThirdPerson && fpMuzzleFlash != null) fpMuzzleFlash.SetActive(true);

            if (gunAudio != null && shotClip != null)
                gunAudio.PlayOneShot(shotClip, 0.72f);

            Transform camT = player.cameraTransform != null ? player.cameraTransform : Camera.main?.transform;
            if (camT == null) return;

            Ray ray = new Ray(camT.position + camT.forward * 0.35f, camT.forward);
            Vector3 muzzleWorld = (player.isThirdPerson && tpMuzzlePoint != null)
                ? tpMuzzlePoint.position
                : (fpMuzzlePoint != null ? fpMuzzlePoint.position : camT.position + camT.right * 0.20f - camT.up * 0.14f + camT.forward * 0.42f);

            Vector3 endPoint = ray.origin + ray.direction * maxRange;
            bool hitHandled = false;

            // 1. Verifica acerto direto em Pedestres, Ciclistas ou Patinetes
            if (RecifeCityLifeSystem.Instance != null &&
                RecifeCityLifeSystem.Instance.TryApplyBulletHit(ray, maxRange, out Vector3 citizenHitPos))
            {
                endPoint = citizenHitPos;
                SpawnSparkBurst(citizenHitPos, -ray.direction, 7, 0.9f);
                hitHandled = true;
            }

            // 2. Raycast físico contra Carros, Barcos, Prédios, Postes e Chão
            if (!hitHandled && Physics.Raycast(ray, out RaycastHit hit, maxRange, ~0, QueryTriggerInteraction.Collide))
            {
                if (hit.collider.transform.root != transform)
                {
                    endPoint = hit.point;

                    var camTarget = hit.collider.GetComponent<RecifeCttuCameraTarget>();
                    if (camTarget != null && RecifeCttuLiveCameras.Instance != null)
                    {
                        RecifeCttuLiveCameras.Instance.lockedCameraIndex = camTarget.cameraIndex;
                        RecifeCttuLiveCameras.Instance.OpenMonitorFromMenu();
                    }
                    else
                    {
                        var veh = hit.collider.GetComponentInParent<RecifeVehicle>();
                        if (veh != null)
                        {
                            veh.ApplyCollisionOrBulletImpact(hit.point, ray.direction * 7.5f, true);
                            SpawnSparkBurst(hit.point, hit.normal, 12, 1.3f);
                            AudioSource.PlayClipAtPoint(ricochetClip, hit.point, 0.65f);
                        }
                        else if (RecifeWaterSystem.Instance != null && RecifeWaterSystem.Instance.IsInWater(hit.point, out _))
                        {
                            RecifeWaterSystem.Instance.TriggerSplash(hit.point, 0.65f, true);
                        }
                        else
                        {
                            SpawnSparkBurst(hit.point, hit.normal, 9, 1.0f);
                            if (hit.collider.gameObject.name.Contains("Poste") || hit.collider.gameObject.name.Contains("Semaforo"))
                                AudioSource.PlayClipAtPoint(ricochetClip, hit.point, 0.55f);
                        }
                    }
                    hitHandled = true;
                }
            }

            // 3. Splash ao atirar na água do Rio Capibaribe
            if (!hitHandled && RecifeWaterSystem.Instance != null && ray.direction.y < -0.01f)
            {
                float waterY = RecifeWaterSystem.Instance.baseWaterLevelY;
                float tWater = (waterY - ray.origin.y) / ray.direction.y;
                if (tWater > 0.5f && tWater < maxRange)
                {
                    Vector3 waterHit = ray.origin + ray.direction * tWater;
                    if (RecifeWaterSystem.Instance.IsInWater(waterHit, out _))
                    {
                        endPoint = waterHit;
                        RecifeWaterSystem.Instance.TriggerSplash(waterHit, 0.75f, true);
                    }
                }
            }

            if (tracerLine != null)
            {
                tracerLine.SetPosition(0, muzzleWorld);
                tracerLine.SetPosition(1, endPoint);
                tracerLine.enabled = true;
                tracerTimer = 0.065f;
            }
        }

        void OnGUI()
        {
            if (UnityEngine.XR.XRSettings.isDeviceActive || !IsPistolArmedActive()) return;
            if (RecifeCttuLiveCameras.Instance != null && RecifeCttuLiveCameras.Instance.showLiveMonitor) return;

            float cx = Screen.width * 0.5f;
            float cy = Screen.height * 0.5f;
            float spread = 5f + recoilOffset * 260f;
            Color prev = GUI.color;
            GUI.color = new Color(1f, 0.92f, 0.35f, 0.90f);
            GUI.DrawTexture(new Rect(cx - spread - 7f, cy - 1f, 7f, 2f), reticleTex);
            GUI.DrawTexture(new Rect(cx + spread, cy - 1f, 7f, 2f), reticleTex);
            GUI.DrawTexture(new Rect(cx - 1f, cy - spread - 7f, 2f, 7f), reticleTex);
            GUI.DrawTexture(new Rect(cx - 1f, cy + spread, 2f, 7f), reticleTex);
            GUI.color = prev;
        }
    }
}
