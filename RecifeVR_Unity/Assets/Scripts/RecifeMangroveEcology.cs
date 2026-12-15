using System.Collections.Generic;
using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Ecossistema Vivo da Ilha do Recife & Manguezal do Capibaribe (ativo em MISTÉRIO e CAOS):
    /// - Object Pooling completo (zero Instantiate/Destroy em runtime, zero Colliders extras para 72/90 FPS no Meta Quest 3S):
    ///   * Pool de Lixo (180 itens low-poly: garrafas PET, sacolas plásticas e caixas/entulho) descartados por NPCs
    ///     nas calçadas e margens do Rio Capibaribe / mangue ou acumulados na frente de prédios ociosos.
    ///   * Pool de Caranguejos-Uçá (24 caranguejos low-poly fiéis à referência visual: carapaça ocre-amarelada,
    ///     patas arroxeadas-escuras com cerdas avermelhadas e pinças articuladas) nas margens do manguezal.
    /// - Risco Físico nas Ruas: Acúmulo de lixo na calçada (>= 3 itens próximos) provoca escorregão e queda ao passar correndo/andando.
    /// - Dinâmica Ecológica: Se a poluição do mangue subir demais (> 68%), os caranguejos morrem e param de dar spawn;
    ///   limpar o mangue restaura o habitat dos caranguejos-uçá.
    /// - Coleta/Alimentação ([E] ou [X] no Teclado / [B] no Gamepad / Grip no Meta Quest):
    ///   * Catar lixo devolve ao pool e sobe Bom Cidadão.
    ///   * Coletar/comer caranguejo-uçá recupera Barra de Vida e sacia a fome.
    /// </summary>
    [DisallowMultipleComponent]
    public class RecifeMangroveEcology : MonoBehaviour
    {
        public static RecifeMangroveEcology Instance { get; private set; }

        public enum LitterKind
        {
            Bottle = 0,
            PlasticBag = 1,
            DebrisBox = 2
        }

        private class LitterItem
        {
            public Transform root;
            public GameObject bottleVis;
            public GameObject bagVis;
            public GameObject debrisVis;
            public bool active;
            public bool inMangrove;
            public long ownerBuildingOsmId; // 0 = lixo solto de rua/mangue; >0 = lixo de fachada ociosa
            public Vector3 worldPos;
        }

        private class UcaCrabAgent
        {
            public Transform root;
            public Transform leftClaw;
            public Transform rightClaw;
            public Transform[] legs;
            public bool alive;
            public int segmentIndex;
            public float segmentT;
            public float lateralOffset;
            public float moveDir;
            public float speed;
            public float animPhase;
        }

        public const int MAX_LITTER_POOL = 180;
        public const int MAX_CRABS_POOL = 24;
        private const int FULL_POLLUTION_LITTER_COUNT = 135;
        private const int FULL_MANGROVE_POLLUTION_COUNT = 28;

        [Header("Métricas em Tempo Real")]
        public int activeStreetLitterCount = 0;
        public int activeMangroveLitterCount = 0;
        public int aliveCrabsCount = 0;

        public float GlobalPollutionNormalized =>
            Mathf.Clamp01((activeStreetLitterCount + activeMangroveLitterCount * 1.5f) / FULL_POLLUTION_LITTER_COUNT);

        public float MangrovePollutionNormalized =>
            Mathf.Clamp01(activeMangroveLitterCount / (float)FULL_MANGROVE_POLLUTION_COUNT);

        private Transform ecologyRoot;
        private Transform litterPoolRoot;
        private Transform crabsPoolRoot;

        private readonly List<LitterItem> litterPool = new List<LitterItem>(MAX_LITTER_POOL);
        private readonly List<UcaCrabAgent> crabsPool = new List<UcaCrabAgent>(MAX_CRABS_POOL);

        // Materiais compartilhados com GPU Instancing (URP Lit)
        private Material matBottlePet;
        private Material matBottleCap;
        private Material matPlasticBag;
        private Material matDebrisCardboard;
        private Material matCrabCarapaceOchre;
        private Material matCrabLegsPurple;
        private Material matCrabBristlesRust;
        private Material matCrabEyesDark;

        // Áudio procedural leve (coleta, crocância/comer caranguejo e escorregão)
        private AudioClip sfxPickupTrash;
        private AudioClip sfxEatCrab;
        private AudioClip sfxSlipFall;

        private float crabPopulationTickTimer = 0f;
        private float playerSlipCooldown = 0f;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(this); return; }

            GameObject rootGo = new GameObject("09A_Ecossistema_Lixo_E_Caranguejos_Uca");
            rootGo.transform.SetParent(null, false);
            ecologyRoot = rootGo.transform;

            GameObject lRoot = new GameObject("Pool_Lixo_Urbano_E_Mangue");
            lRoot.transform.SetParent(ecologyRoot, false);
            litterPoolRoot = lRoot.transform;

            GameObject cRoot = new GameObject("Pool_Caranguejos_Uca_Capibaribe");
            cRoot.transform.SetParent(ecologyRoot, false);
            crabsPoolRoot = cRoot.transform;

            InitSharedMaterials();
            InitProceduralAudio();
            PreallocateLitterPool();
            PreallocateCrabsPool();
        }

        void Start()
        {
            SeedInitialMangroveAndStreetState();
        }

        private void InitSharedMaterials()
        {
            Shader lit = RecifeShaderHelper.GetLitShader();

            matBottlePet = MakeInstanced(lit, new Color(0.24f, 0.68f, 0.56f), 0.72f);
            matBottleCap = MakeInstanced(lit, new Color(0.90f, 0.18f, 0.14f), 0.45f);
            matPlasticBag = MakeInstanced(lit, new Color(0.86f, 0.88f, 0.84f), 0.30f);
            matDebrisCardboard = MakeInstanced(lit, new Color(0.52f, 0.39f, 0.24f), 0.14f);

            // Paleta fiel ao Caranguejo-Uçá (Ucides cordatus) da foto de referência do manguezal:
            // carapaça amarelo-ocre/alaranjada, patas roxo-amarronzado escuro e cerdas ferrugem
            matCrabCarapaceOchre = MakeInstanced(lit, new Color(0.83f, 0.58f, 0.19f), 0.52f);
            matCrabLegsPurple = MakeInstanced(lit, new Color(0.27f, 0.16f, 0.22f), 0.36f);
            matCrabBristlesRust = MakeInstanced(lit, new Color(0.54f, 0.26f, 0.11f), 0.22f);
            matCrabEyesDark = MakeInstanced(lit, new Color(0.08f, 0.08f, 0.09f), 0.80f);
        }

        private Material MakeInstanced(Shader s, Color c, float smoothness)
        {
            Material m = new Material(s);
            RecifeShaderHelper.ApplyPbrProperties(m, c, null, smoothness, 0f);
            m.enableInstancing = true;
            return m;
        }

        private void InitProceduralAudio()
        {
            sfxPickupTrash = MakeToneClip("SFX_PickupTrash", 0.12f, 520f, 880f, 0.45f);
            sfxEatCrab = MakeToneClip("SFX_EatCrab", 0.20f, 340f, 620f, 0.55f);
            sfxSlipFall = MakeToneClip("SFX_SlipFall", 0.36f, 460f, 115f, 0.75f);
        }

        private AudioClip MakeToneClip(string name, float dur, float f0, float f1, float amp)
        {
            int sr = 22050;
            int n = Mathf.Max(64, Mathf.RoundToInt(sr * dur));
            float[] data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float freq = Mathf.Lerp(f0, f1, t);
                phase += 2f * Mathf.PI * freq / sr;
                float env = (1f - t) * Mathf.Sin(Mathf.Clamp01(t * 6f) * Mathf.PI * 0.5f);
                data[i] = Mathf.Sin(phase) * amp * env;
            }
            AudioClip clip = AudioClip.Create(name, n, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void PreallocateLitterPool()
        {
            for (int i = 0; i < MAX_LITTER_POOL; i++)
            {
                GameObject itemGo = new GameObject($"Litter_{i:D3}");
                itemGo.transform.SetParent(litterPoolRoot, false);

                // 1. Garrafa PET amassada
                GameObject bottleRoot = new GameObject("Garrafa");
                bottleRoot.transform.SetParent(itemGo.transform, false);
                Transform bBody = CreatePrimNoCollider(bottleRoot.transform, "Corpo", PrimitiveType.Cylinder,
                    new Vector3(0f, 0.06f, 0f), new Vector3(0.11f, 0.16f, 0.11f), matBottlePet);
                bBody.localRotation = Quaternion.Euler(86f, 20f, 0f);
                CreatePrimNoCollider(bottleRoot.transform, "Tampa", PrimitiveType.Cylinder,
                    new Vector3(0.05f, 0.065f, 0.14f), new Vector3(0.05f, 0.025f, 0.05f), matBottleCap)
                    .localRotation = Quaternion.Euler(86f, 20f, 0f);

                // 2. Sacola plástica descartada
                GameObject bagRoot = new GameObject("Sacola");
                bagRoot.transform.SetParent(itemGo.transform, false);
                CreatePrimNoCollider(bagRoot.transform, "Volume", PrimitiveType.Sphere,
                    new Vector3(0f, 0.09f, 0f), new Vector3(0.30f, 0.19f, 0.26f), matPlasticBag);
                CreatePrimNoCollider(bagRoot.transform, "Alca", PrimitiveType.Cube,
                    new Vector3(0f, 0.19f, 0f), new Vector3(0.12f, 0.07f, 0.04f), matPlasticBag);

                // 3. Entulho / caixa de papelão úmida
                GameObject debrisRoot = new GameObject("Entulho");
                debrisRoot.transform.SetParent(itemGo.transform, false);
                CreatePrimNoCollider(debrisRoot.transform, "Caixa", PrimitiveType.Cube,
                    new Vector3(0f, 0.11f, 0f), new Vector3(0.36f, 0.22f, 0.28f), matDebrisCardboard)
                    .localRotation = Quaternion.Euler(4f, 14f, -6f);

                itemGo.SetActive(false);

                litterPool.Add(new LitterItem
                {
                    root = itemGo.transform,
                    bottleVis = bottleRoot,
                    bagVis = bagRoot,
                    debrisVis = debrisRoot,
                    active = false
                });
            }
        }

        private void PreallocateCrabsPool()
        {
            for (int i = 0; i < MAX_CRABS_POOL; i++)
            {
                GameObject crabGo = new GameObject($"Caranguejo_Uca_{i:D2}");
                crabGo.transform.SetParent(crabsPoolRoot, false);

                // Escala visível e fiel em gameplay (~0.32m de envergadura total com patas para boa leitura em VR/PC)
                CreatePrimNoCollider(crabGo.transform, "Carapaca_Ocre", PrimitiveType.Sphere,
                    new Vector3(0f, 0.085f, 0f), new Vector3(0.20f, 0.11f, 0.155f), matCrabCarapaceOchre);

                // Pedúnculos oculares erguidos (típicos do caranguejo-uçá)
                CreatePrimNoCollider(crabGo.transform, "Olho_E", PrimitiveType.Cylinder,
                    new Vector3(-0.042f, 0.145f, 0.062f), new Vector3(0.018f, 0.025f, 0.018f), matCrabEyesDark);
                CreatePrimNoCollider(crabGo.transform, "Olho_D", PrimitiveType.Cylinder,
                    new Vector3(0.042f, 0.145f, 0.062f), new Vector3(0.018f, 0.025f, 0.018f), matCrabEyesDark);

                // Pinças (quelípodos assimétricos arroxeados com pontas claras)
                Transform lClaw = new GameObject("Pinca_Esq").transform;
                lClaw.SetParent(crabGo.transform, false);
                lClaw.localPosition = new Vector3(-0.10f, 0.095f, 0.06f);
                CreatePrimNoCollider(lClaw, "Braco_E", PrimitiveType.Cube,
                    new Vector3(-0.055f, 0.01f, 0.045f), new Vector3(0.11f, 0.042f, 0.042f), matCrabLegsPurple)
                    .localRotation = Quaternion.Euler(0f, -28f, 14f);
                CreatePrimNoCollider(lClaw, "Garra_E", PrimitiveType.Cube,
                    new Vector3(-0.115f, 0.03f, 0.095f), new Vector3(0.095f, 0.048f, 0.036f), matCrabCarapaceOchre)
                    .localRotation = Quaternion.Euler(0f, 18f, 22f);

                Transform rClaw = new GameObject("Pinca_Dir").transform;
                rClaw.SetParent(crabGo.transform, false);
                rClaw.localPosition = new Vector3(0.10f, 0.095f, 0.06f);
                CreatePrimNoCollider(rClaw, "Braco_D", PrimitiveType.Cube,
                    new Vector3(0.065f, 0.02f, 0.05f), new Vector3(0.13f, 0.048f, 0.045f), matCrabLegsPurple)
                    .localRotation = Quaternion.Euler(0f, 28f, -18f);
                CreatePrimNoCollider(rClaw, "Garra_D", PrimitiveType.Cube,
                    new Vector3(0.14f, 0.055f, 0.10f), new Vector3(0.12f, 0.056f, 0.040f), matCrabCarapaceOchre)
                    .localRotation = Quaternion.Euler(0f, -20f, -26f);

                // 6 patas locomotoras arroxeadas com cerdas ferrugem
                Transform[] legs = new Transform[6];
                for (int l = 0; l < 6; l++)
                {
                    int side = (l < 3) ? -1 : 1;
                    int idx = l % 3;
                    float zOff = 0.035f - idx * 0.045f;
                    Transform legPivot = new GameObject($"Pata_{l}").transform;
                    legPivot.SetParent(crabGo.transform, false);
                    legPivot.localPosition = new Vector3(side * 0.088f, 0.075f, zOff);

                    CreatePrimNoCollider(legPivot, "Femur", PrimitiveType.Cube,
                        new Vector3(side * 0.07f, -0.01f, 0f), new Vector3(0.14f, 0.026f, 0.026f), matCrabLegsPurple)
                        .localRotation = Quaternion.Euler(0f, 0f, side * -18f);
                    CreatePrimNoCollider(legPivot, "Tibia_Peluda", PrimitiveType.Cube,
                        new Vector3(side * 0.145f, -0.055f, 0f), new Vector3(0.028f, 0.095f, 0.028f), matCrabBristlesRust)
                        .localRotation = Quaternion.Euler(0f, 0f, side * 16f);

                    legs[l] = legPivot;
                }

                crabGo.SetActive(false);

                crabsPool.Add(new UcaCrabAgent
                {
                    root = crabGo.transform,
                    leftClaw = lClaw,
                    rightClaw = rClaw,
                    legs = legs,
                    alive = false,
                    segmentIndex = i % RecifeWaterSystem.MangroveShoreSegments.Length,
                    segmentT = ((i * 37) % 100) / 100f,
                    lateralOffset = ((i % 3) - 1) * 0.85f,
                    moveDir = (i % 2 == 0) ? 1f : -1f,
                    speed = 0.35f + (i % 4) * 0.10f,
                    animPhase = i * 0.9f
                });
            }
        }

        private Transform CreatePrimNoCollider(Transform parent, string name, PrimitiveType type, Vector3 localPos, Vector3 localScale, Material sharedMat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            Collider c = go.GetComponent<Collider>();
            if (c != null) Destroy(c);
            go.GetComponent<Renderer>().sharedMaterial = sharedMat;
            return go.transform;
        }

        public void ResetEcologyForNewRun()
        {
            for (int i = 0; i < litterPool.Count; i++)
            {
                if (litterPool[i].active)
                {
                    litterPool[i].active = false;
                    litterPool[i].ownerBuildingOsmId = 0;
                    litterPool[i].root.gameObject.SetActive(false);
                }
            }
            activeStreetLitterCount = 0;
            activeMangroveLitterCount = 0;

            for (int i = 0; i < crabsPool.Count; i++)
            {
                crabsPool[i].alive = false;
                crabsPool[i].root.gameObject.SetActive(false);
            }
            aliveCrabsCount = 0;

            SeedInitialMangroveAndStreetState();
        }

        private void SeedInitialMangroveAndStreetState()
        {
            // Popula inicialmente 18 caranguejos-uçá saudáveis nas margens do mangue do Capibaribe
            SyncCrabPopulationWithMangroveHealth(forceImmediate: true);

            // Algumas peças iniciais de lixo perto do mangue e calçadas para ensinar visualmente a mecânica
            var segs = RecifeWaterSystem.MangroveShoreSegments;
            for (int s = 0; s < segs.Length; s++)
            {
                for (int k = 0; k < 2; k++)
                {
                    float t = 0.22f + k * 0.52f;
                    Vector3 pos = Vector3.Lerp(segs[s][0], segs[s][1], t);
                    pos.y = 0.15f;
                    SpawnLitter(pos, (LitterKind)((s + k) % 3), forceMangroveFlag: true, ownerBuildingOsm: 0);
                }
            }
        }

        void Update()
        {
            var player = RecifeVRPlayerController.Instance;
            if (player == null || !player.isGameActive) return;

            float dt = Time.deltaTime;
            if (playerSlipCooldown > 0f) playerSlipCooldown -= dt;

            // 1. Atualiza população e animação procedural dos caranguejos-uçá (culling por distância p/ Quest 3S)
            crabPopulationTickTimer += dt;
            if (crabPopulationTickTimer >= 1.25f)
            {
                crabPopulationTickTimer = 0f;
                SyncCrabPopulationWithMangroveHealth(forceImmediate: false);
            }
            UpdateCrabsAnimationAndMovement(player.transform.position, dt);

            // 2. Verifica escorregão e queda em acúmulo de lixo nas calçadas
            CheckPlayerSlipOnAccumulatedLitter(player);
        }

        private void SyncCrabPopulationWithMangroveHealth(bool forceImmediate)
        {
            float mangPol = MangrovePollutionNormalized;

            // Se o mangue estiver muito poluído (>= 70%), caranguejos morrem e param de dar spawn!
            int desiredCrabs = (mangPol >= 0.70f)
                ? 0
                : Mathf.Clamp(Mathf.RoundToInt(MAX_CRABS_POOL * (1f - mangPol * 1.15f)), 0, MAX_CRABS_POOL);

            if (forceImmediate)
                desiredCrabs = Mathf.Max(desiredCrabs, 18);

            if (aliveCrabsCount < desiredCrabs && mangPol < 0.70f)
            {
                int toSpawn = forceImmediate ? (desiredCrabs - aliveCrabsCount) : 1;
                for (int i = 0; i < crabsPool.Count && toSpawn > 0; i++)
                {
                    var crab = crabsPool[i];
                    if (crab.alive) continue;
                    ActivateCrabOnShore(crab, i);
                    toSpawn--;
                }
            }
            else if (aliveCrabsCount > desiredCrabs)
            {
                int toKill = forceImmediate ? (aliveCrabsCount - desiredCrabs) : 1;
                for (int i = crabsPool.Count - 1; i >= 0 && toKill > 0; i--)
                {
                    var crab = crabsPool[i];
                    if (!crab.alive) continue;
                    crab.alive = false;
                    crab.root.gameObject.SetActive(false);
                    aliveCrabsCount = Mathf.Max(0, aliveCrabsCount - 1);
                    toKill--;
                }
            }
        }

        private void ActivateCrabOnShore(UcaCrabAgent crab, int seed)
        {
            var segs = RecifeWaterSystem.MangroveShoreSegments;
            if (segs == null || segs.Length == 0) return;

            crab.segmentIndex = seed % segs.Length;
            crab.segmentT = Mathf.Repeat(0.08f + seed * 0.137f + Time.time * 0.01f, 0.86f) + 0.07f;
            crab.alive = true;
            crab.root.position = ComputeCrabWorldPos(crab, out Quaternion rot);
            crab.root.rotation = rot;
            crab.root.gameObject.SetActive(true);
            aliveCrabsCount++;
        }

        private Vector3 ComputeCrabWorldPos(UcaCrabAgent crab, out Quaternion rot)
        {
            var seg = RecifeWaterSystem.MangroveShoreSegments[crab.segmentIndex];
            Vector3 a = seg[0];
            Vector3 b = seg[1];
            Vector3 dir = (b - a);
            dir.y = 0f;
            Vector3 fwd = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);

            // Posiciona na calçada/margem acessível do manguezal (Y = 0.15m) para o jogador ver e coletar
            Vector3 pos = Vector3.Lerp(a, b, crab.segmentT) + right * crab.lateralOffset;
            pos.y = 0.15f;
            // Caranguejo anda de lado: olha perpendicularmente ao deslocamento ao longo da margem
            rot = Quaternion.LookRotation(-right, Vector3.up);
            return pos;
        }

        private void UpdateCrabsAnimationAndMovement(Vector3 playerPos, float dt)
        {
            var segs = RecifeWaterSystem.MangroveShoreSegments;
            for (int i = 0; i < crabsPool.Count; i++)
            {
                var crab = crabsPool[i];
                if (!crab.alive || crab.root == null) continue;

                float distSq = (crab.root.position - playerPos).sqrMagnitude;
                // Otimização Quest 3S: além de 145m, oculta renderização; além de 50m, congela pose de patas
                bool withinRender = distSq <= (145f * 145f);
                if (crab.root.gameObject.activeSelf != withinRender)
                    crab.root.gameObject.SetActive(withinRender);

                if (!withinRender || distSq > (50f * 50f))
                    continue;

                float segLen = Vector3.Distance(segs[crab.segmentIndex][0], segs[crab.segmentIndex][1]);
                if (segLen < 1f) segLen = 20f;

                crab.segmentT += (crab.moveDir * crab.speed * dt) / segLen;
                if (crab.segmentT > 0.94f) { crab.segmentT = 0.94f; crab.moveDir = -1f; }
                else if (crab.segmentT < 0.06f) { crab.segmentT = 0.06f; crab.moveDir = 1f; }

                crab.root.position = ComputeCrabWorldPos(crab, out Quaternion rot);
                crab.root.rotation = rot;

                crab.animPhase += dt * 10.5f;
                float clawWave = Mathf.Sin(crab.animPhase * 0.5f) * 18f;
                if (crab.rightClaw != null)
                    crab.rightClaw.localRotation = Quaternion.Euler(0f, 0f, Mathf.Max(0f, clawWave));
                if (crab.leftClaw != null)
                    crab.leftClaw.localRotation = Quaternion.Euler(0f, 0f, -Mathf.Max(0f, -clawWave * 0.6f));

                for (int l = 0; l < crab.legs.Length; l++)
                {
                    float w = Mathf.Sin(crab.animPhase + l * 1.15f) * 14f;
                    crab.legs[l].localRotation = Quaternion.Euler(w, 0f, 0f);
                }
            }
        }

        private void CheckPlayerSlipOnAccumulatedLitter(RecifeVRPlayerController player)
        {
            if (playerSlipCooldown > 0f || player.IsSlipping) return;
            if (player.currentMode != RecifeVRPlayerController.LocomotionMode.Pedestre_1aPessoa_1_70m) return;
            if (player.isSwimming || player.CurrentPlanarSpeed < 2.2f) return;

            Vector3 p = player.transform.position;
            int nearbyClusterCount = 0;
            bool steppedDirectlyOnTrash = false;

            for (int i = 0; i < litterPool.Count; i++)
            {
                var item = litterPool[i];
                if (!item.active) continue;

                float dx = item.worldPos.x - p.x;
                float dz = item.worldPos.z - p.z;
                float dSq = dx * dx + dz * dz;
                if (dSq <= 9.0f) // Raio de 3.0m define acúmulo na calçada
                {
                    nearbyClusterCount++;
                    if (dSq <= 0.85f) // Pisou diretamente sobre o lixo (< 0.92m)
                        steppedDirectlyOnTrash = true;
                }
            }

            if (steppedDirectlyOnTrash && nearbyClusterCount >= 3)
            {
                playerSlipCooldown = 4.5f;
                player.TriggerSlipFall(1.25f);
                if (sfxSlipFall != null)
                    AudioSource.PlayClipAtPoint(sfxSlipFall, p + Vector3.up * 0.8f, 0.85f);

                if (RecifeCitizenSystem.Instance != null)
                    RecifeCitizenSystem.Instance.ApplyDamage(6f, "ESCORREGOU NO LIXO ACUMULADO! Cate com [E] ou [X]!");
            }
        }

        /// <summary>
        /// Descarta um item de lixo do pool no chão (usado por pedestres NPCs e fachadas de prédios ociosos).
        /// </summary>
        public bool SpawnLitter(Vector3 worldPos, LitterKind kind, bool forceMangroveFlag = false, long ownerBuildingOsm = 0)
        {
            // Se não for lixo inicial de prédio ocioso, respeita zonas protegidas de prédios já revitalizados
            if (ownerBuildingOsm == 0 && RecifeBuildingRevitalizer.Instance != null &&
                RecifeBuildingRevitalizer.Instance.IsInsideProtectedZone(worldPos))
            {
                return false;
            }

            LitterItem freeItem = null;
            for (int i = 0; i < litterPool.Count; i++)
            {
                if (!litterPool[i].active)
                {
                    freeItem = litterPool[i];
                    break;
                }
            }
            if (freeItem == null) return false; // Pool cheio = teto de segurança p/ FPS

            bool isMangrove = forceMangroveFlag || IsNearMangroveShore(worldPos, 18f);
            Vector3 finalPos = new Vector3(worldPos.x, Mathf.Max(0.14f, worldPos.y), worldPos.z);

            freeItem.active = true;
            freeItem.inMangrove = isMangrove;
            freeItem.ownerBuildingOsmId = ownerBuildingOsm;
            freeItem.worldPos = finalPos;

            freeItem.bottleVis.SetActive(kind == LitterKind.Bottle);
            freeItem.bagVis.SetActive(kind == LitterKind.PlasticBag);
            freeItem.debrisVis.SetActive(kind == LitterKind.DebrisBox);

            freeItem.root.position = finalPos;
            freeItem.root.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            freeItem.root.gameObject.SetActive(true);

            if (isMangrove) activeMangroveLitterCount++;
            else activeStreetLitterCount++;

            return true;
        }

        public int CountActiveLitterForBuilding(long osmId)
        {
            int count = 0;
            for (int i = 0; i < litterPool.Count; i++)
            {
                if (litterPool[i].active && litterPool[i].ownerBuildingOsmId == osmId)
                    count++;
            }
            return count;
        }

        public bool IsNearMangroveShore(Vector3 pos, float maxDist)
        {
            var segs = RecifeWaterSystem.MangroveShoreSegments;
            float maxSq = maxDist * maxDist;
            Vector2 p = new Vector2(pos.x, pos.z);
            for (int i = 0; i < segs.Length; i++)
            {
                Vector2 a = new Vector2(segs[i][0].x, segs[i][0].z);
                Vector2 b = new Vector2(segs[i][1].x, segs[i][1].z);
                Vector2 ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(0.01f, ab.sqrMagnitude));
                Vector2 closest = a + ab * t;
                if ((p - closest).sqrMagnitude <= maxSq)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Retorna texto de prompt contextual caso haja caranguejo-uçá ou lixo alcançável pelo jogador.
        /// </summary>
        public string GetNearbyEcologyPrompt(Vector3 playerPos)
        {
            if (FindNearestCrabIndex(playerPos, 2.65f) >= 0)
                return "[E / X] Comer Caranguejo-Uca (+Vida)";

            int litterIdx = FindNearestLitterIndex(playerPos, 2.65f);
            if (litterIdx >= 0)
            {
                bool mang = litterPool[litterIdx].inMangrove;
                return mang ? "[E / X] Limpar Lixo do Mangue (+Cidadao)" : "[E / X] Catar Lixo da Rua (+Cidadao)";
            }
            return null;
        }

        /// <summary>
        /// Tenta interagir com caranguejo-uçá ou lixo próximo (retorna true se consumiu a ação).
        /// Coleta até 3 itens de lixo de uma vez num raio curto para tornar a limpeza fluida e gostosa!
        /// </summary>
        public bool TryInteractWithEcology(Vector3 playerPos)
        {
            // 1. Prioridade: Caranguejo-uçá próximo (se vida < 99 ou fome > 18)
            int crabIdx = FindNearestCrabIndex(playerPos, 2.65f);
            if (crabIdx >= 0)
            {
                var crab = crabsPool[crabIdx];
                crab.alive = false;
                crab.root.gameObject.SetActive(false);
                aliveCrabsCount = Mathf.Max(0, aliveCrabsCount - 1);

                if (sfxEatCrab != null)
                    AudioSource.PlayClipAtPoint(sfxEatCrab, playerPos + Vector3.up * 0.9f, 0.8f);

                if (RecifeCitizenSystem.Instance != null)
                    RecifeCitizenSystem.Instance.HealAndFeedFromCrab(22f, 48f);

                if (RecifeGtaSaHudAndMenu.Instance != null)
                    RecifeGtaSaHudAndMenu.Instance.ShowHudToast("Caranguejo-Uca fresquinho! (+22 VIDA | Fome saciada)");

                return true;
            }

            // 2. Coleta de lixo (rua, fachada ociosa ou mangue)
            int firstIdx = FindNearestLitterIndex(playerPos, 2.75f);
            if (firstIdx >= 0)
            {
                int collectedNow = 0;
                bool anyMangrove = false;
                long touchedBuilding = 0;

                // Coleta o item alvo + até 2 vizinhos colados (< 1.9m) num único toque
                for (int pass = 0; pass < 3; pass++)
                {
                    int idx = (pass == 0) ? firstIdx : FindNearestLitterIndex(playerPos, 1.95f);
                    if (idx < 0) break;

                    var item = litterPool[idx];
                    anyMangrove |= item.inMangrove;
                    if (item.ownerBuildingOsmId != 0) touchedBuilding = item.ownerBuildingOsmId;

                    ReturnLitterToPool(item);
                    collectedNow++;

                    if (RecifeCitizenSystem.Instance != null)
                        RecifeCitizenSystem.Instance.RewardTrashCollected(item.inMangrove);
                }

                if (sfxPickupTrash != null)
                    AudioSource.PlayClipAtPoint(sfxPickupTrash, playerPos + Vector3.up * 0.8f, 0.75f);

                if (touchedBuilding != 0 && RecifeBuildingRevitalizer.Instance != null)
                {
                    RecifeBuildingRevitalizer.Instance.NotifyBuildingLitterUpdated(touchedBuilding);
                }
                else if (RecifeGtaSaHudAndMenu.Instance != null)
                {
                    string local = anyMangrove ? "Mangue limpo" : "Calcada limpa";
                    RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"{local}! (+{collectedNow} lixo recolhido)");
                }
                return true;
            }

            return false;
        }

        private void ReturnLitterToPool(LitterItem item)
        {
            if (!item.active) return;
            item.active = false;
            if (item.inMangrove) activeMangroveLitterCount = Mathf.Max(0, activeMangroveLitterCount - 1);
            else activeStreetLitterCount = Mathf.Max(0, activeStreetLitterCount - 1);
            item.ownerBuildingOsmId = 0;
            item.root.gameObject.SetActive(false);
        }

        private int FindNearestLitterIndex(Vector3 pos, float maxRadius)
        {
            float bestSq = maxRadius * maxRadius;
            int best = -1;
            for (int i = 0; i < litterPool.Count; i++)
            {
                var it = litterPool[i];
                if (!it.active) continue;
                float dx = it.worldPos.x - pos.x;
                float dz = it.worldPos.z - pos.z;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    best = i;
                }
            }
            return best;
        }

        private int FindNearestCrabIndex(Vector3 pos, float maxRadius)
        {
            float bestSq = maxRadius * maxRadius;
            int best = -1;
            for (int i = 0; i < crabsPool.Count; i++)
            {
                var c = crabsPool[i];
                if (!c.alive || c.root == null) continue;
                float dx = c.root.position.x - pos.x;
                float dz = c.root.position.z - pos.z;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    best = i;
                }
            }
            return best;
        }
    }
}

