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

        private class VultureNpc
        {
            public Transform root;
            public Transform headPivot;
            public Transform leftWing;
            public Transform rightWing;
            public TextMesh labelMesh;
            public Vector3 worldPos;
            public string zoneName;
            public int quoteCursor;
        }

        private class FishingSpotInfo
        {
            public string label;
            public Vector3 pierPos;
            public Vector3 waterBobberPos;
            public Transform bobberTr;
        }

        public const int MAX_LITTER_POOL = 180;
        public const int MAX_CRABS_POOL = 24;
        private const int FULL_POLLUTION_LITTER_COUNT = 135;
        private const int FULL_MANGROVE_POLLUTION_COUNT = 28;

        [Header("Métricas em Tempo Real")]
        public int activeStreetLitterCount = 0;
        public int activeMangroveLitterCount = 0;
        public int aliveCrabsCount = 0;
        public int fishCaughtCount = 0;

        // Diálogo ativo com o Urubu do Mangue ("Fui no mangue catar lixo, pegar caranguejo, conversar com urubu!")
        private string activeVultureDialogSpeaker = "";
        private string activeVultureDialogBody = "";
        private float activeVultureDialogTimer = 0f;
        private float fishingCooldownTimer = 0f;

        private readonly List<VultureNpc> vultures = new List<VultureNpc>();
        private readonly List<FishingSpotInfo> fishingSpots = new List<FishingSpotInfo>();
        private Material matVultureBlack;
        private Material matVultureHeadGrey;
        private Material matWoodPost;
        private Material matBambooRod;
        private Material matBobberRed;
        private AudioClip sfxFishCatch;
        private AudioClip sfxVultureCroak;
        private Texture2D dialogBgTex;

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
            BuildMangroveVulturesAndFishingSpots();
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

            matVultureBlack = MakeInstanced(lit, new Color(0.09f, 0.09f, 0.11f), 0.38f);
            matVultureHeadGrey = MakeInstanced(lit, new Color(0.32f, 0.31f, 0.34f), 0.22f);
            matWoodPost = MakeInstanced(lit, new Color(0.38f, 0.26f, 0.16f), 0.12f);
            matBambooRod = MakeInstanced(lit, new Color(0.76f, 0.64f, 0.28f), 0.34f);
            matBobberRed = MakeInstanced(lit, new Color(0.95f, 0.18f, 0.12f), 0.65f);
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
            sfxFishCatch = MakeToneClip("SFX_FishCatch", 0.28f, 390f, 940f, 0.55f);
            sfxVultureCroak = MakeToneClip("SFX_VultureTalk", 0.24f, 195f, 145f, 0.50f);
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

        private void BuildMangroveVulturesAndFishingSpots()
        {
            GameObject vRoot = new GameObject("Urubus_Do_Mangue_Manguetown");
            vRoot.transform.SetParent(ecologyRoot, false);

            (Vector3 pos, float yaw, string zone)[] vultureSpecs = new (Vector3, float, string)[]
            {
                (new Vector3(-191.5f, 0.15f, -157.5f),  25f, "Rua da Moeda (Chico Science)"),
                (new Vector3(  22.2f, 0.15f,  -22.5f), -65f, "Orla do Marco Zero"),
                (new Vector3(-348.0f, 0.15f, -112.0f),  80f, "Mangue Cais da Alfandega"),
                (new Vector3(-303.5f, 0.15f,  114.0f),  95f, "Mangue Ponte Buarque"),
                (new Vector3(-285.5f, 0.15f,  214.0f),  88f, "Mangue Cais do Apolo"),
                (new Vector3(  -8.5f, 0.15f,  183.0f), 175f, "Praca do Arsenal / Bom Jesus")
            };

            for (int i = 0; i < vultureSpecs.Length; i++)
            {
                var sp = vultureSpecs[i];
                GameObject holder = new GameObject($"Urubu_Mangue_{i + 1}");
                holder.transform.SetParent(vRoot.transform, false);
                holder.transform.position = sp.pos;
                holder.transform.rotation = Quaternion.Euler(0f, sp.yaw, 0f);

                // Estaca de madeira de mangue onde o urubu fica empoleirado (com colisor físico!)
                GameObject post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                post.name = "Estaca_Mangue";
                post.transform.SetParent(holder.transform, false);
                post.transform.localPosition = new Vector3(0f, 0.62f, 0f);
                post.transform.localScale = new Vector3(0.22f, 0.62f, 0.22f);
                post.GetComponent<Renderer>().sharedMaterial = matWoodPost;

                Transform bird = new GameObject("Corpo_Urubu").transform;
                bird.SetParent(holder.transform, false);
                bird.localPosition = new Vector3(0f, 1.38f, 0f);

                CreatePrimNoCollider(bird, "Torso", PrimitiveType.Sphere, new Vector3(0f, 0.06f, -0.03f), new Vector3(0.28f, 0.36f, 0.34f), matVultureBlack)
                    .localRotation = Quaternion.Euler(24f, 0f, 0f);
                CreatePrimNoCollider(bird, "Cauda", PrimitiveType.Cube, new Vector3(0f, -0.10f, -0.22f), new Vector3(0.16f, 0.05f, 0.24f), matVultureBlack)
                    .localRotation = Quaternion.Euler(-22f, 0f, 0f);

                Transform lWing = new GameObject("Asa_E").transform;
                lWing.SetParent(bird, false);
                lWing.localPosition = new Vector3(-0.14f, 0.08f, -0.02f);
                CreatePrimNoCollider(lWing, "Penas_E", PrimitiveType.Cube, new Vector3(-0.04f, -0.06f, -0.03f), new Vector3(0.07f, 0.32f, 0.22f), matVultureBlack)
                    .localRotation = Quaternion.Euler(18f, 0f, -10f);

                Transform rWing = new GameObject("Asa_D").transform;
                rWing.SetParent(bird, false);
                rWing.localPosition = new Vector3(0.14f, 0.08f, -0.02f);
                CreatePrimNoCollider(rWing, "Penas_D", PrimitiveType.Cube, new Vector3(0.04f, -0.06f, -0.03f), new Vector3(0.07f, 0.32f, 0.22f), matVultureBlack)
                    .localRotation = Quaternion.Euler(18f, 0f, 10f);

                Transform headPiv = new GameObject("Cabeca_Pivot").transform;
                headPiv.SetParent(bird, false);
                headPiv.localPosition = new Vector3(0f, 0.26f, 0.08f);
                CreatePrimNoCollider(headPiv, "Pescoco", PrimitiveType.Cylinder, new Vector3(0f, -0.04f, -0.02f), new Vector3(0.09f, 0.07f, 0.09f), matVultureHeadGrey);
                CreatePrimNoCollider(headPiv, "Cranio", PrimitiveType.Sphere, new Vector3(0f, 0.04f, 0.02f), new Vector3(0.13f, 0.12f, 0.15f), matVultureHeadGrey);
                CreatePrimNoCollider(headPiv, "Bico_Curvo", PrimitiveType.Cube, new Vector3(0f, 0.02f, 0.12f), new Vector3(0.045f, 0.048f, 0.11f), matVultureHeadGrey)
                    .localRotation = Quaternion.Euler(18f, 0f, 0f);

                GameObject lblGo = new GameObject("Label_Urubu");
                lblGo.transform.SetParent(holder.transform, false);
                lblGo.transform.localPosition = new Vector3(0f, 2.02f, 0f);
                lblGo.transform.localScale = Vector3.one * 0.032f;
                TextMesh tm = lblGo.AddComponent<TextMesh>();
                tm.fontSize = 32;
                tm.fontStyle = FontStyle.Bold;
                tm.anchor = TextAnchor.MiddleCenter;
                tm.alignment = TextAlignment.Center;
                tm.color = new Color(0.95f, 0.84f, 0.42f);
                tm.text = "URUBU DO MANGUE\n[E / C] Conversar";

                vultures.Add(new VultureNpc
                {
                    root = holder.transform,
                    headPivot = headPiv,
                    leftWing = lWing,
                    rightWing = rWing,
                    labelMesh = tm,
                    worldPos = sp.pos,
                    zoneName = sp.zone,
                    quoteCursor = i
                });
            }

            // Pontos de Pesca sinalizados na beira do Rio Capibaribe & Estuário
            GameObject fRoot = new GameObject("Pontos_De_Pesca_Rio_Capibaribe");
            fRoot.transform.SetParent(ecologyRoot, false);

            (string lbl, Vector3 pier, Vector3 waterDir)[] fishSpecs = new (string, Vector3, Vector3)[]
            {
                ("Cais do Marco Zero",           new Vector3(  24.2f, 0.15f,   -4.5f), new Vector3( 1f, 0f,  0f)),
                ("Orla Cais do Sertao",          new Vector3(  52.0f, 0.15f,  136.0f), new Vector3( 1f, 0f,  0f)),
                ("Beira-Rio Sul / Rua da Moeda", new Vector3(-135.0f, 0.15f, -195.0f), new Vector3( 0f, 0f, -1f)),
                ("Cais da Alfandega (Paco)",     new Vector3(-354.0f, 0.15f, -158.0f), new Vector3(-1f, 0f,  0f)),
                ("Mangue Ponte Buarque",         new Vector3(-305.0f, 0.15f,  104.0f), new Vector3(-1f, 0f,  0f)),
                ("Mangue Cais do Apolo",         new Vector3(-286.5f, 0.15f,  222.0f), new Vector3(-1f, 0f,  0f))
            };

            for (int i = 0; i < fishSpecs.Length; i++)
            {
                var fs = fishSpecs[i];
                GameObject spotGo = new GameObject($"Ponto_Pesca_{i + 1}");
                spotGo.transform.SetParent(fRoot.transform, false);
                spotGo.transform.position = fs.pier;
                spotGo.transform.rotation = Quaternion.LookRotation(fs.waterDir.normalized, Vector3.up);

                GameObject bucket = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                bucket.name = "Balde_Pesca";
                bucket.transform.SetParent(spotGo.transform, false);
                bucket.transform.localPosition = new Vector3(0f, 0.22f, 0f);
                bucket.transform.localScale = new Vector3(0.34f, 0.22f, 0.34f);
                bucket.GetComponent<Renderer>().sharedMaterial = matBottlePet;

                Transform rod = CreatePrimNoCollider(spotGo.transform, "Vara_De_Bambu", PrimitiveType.Cylinder,
                    new Vector3(0.08f, 0.95f, 0.85f), new Vector3(0.035f, 1.35f, 0.035f), matBambooRod);
                rod.localRotation = Quaternion.Euler(52f, 0f, 0f);

                Vector3 bobPos = fs.pier + fs.waterDir.normalized * 3.4f;
                bobPos.y = -0.18f;
                Transform bobber = CreatePrimNoCollider(fRoot.transform, $"Boia_Pesca_{i + 1}", PrimitiveType.Sphere,
                    bobPos, new Vector3(0.18f, 0.18f, 0.18f), matBobberRed);

                GameObject fLbl = new GameObject("Placa_Pescaria");
                fLbl.transform.SetParent(spotGo.transform, false);
                fLbl.transform.localPosition = new Vector3(0f, 1.55f, 0f);
                fLbl.transform.localScale = Vector3.one * 0.030f;
                TextMesh ftm = fLbl.AddComponent<TextMesh>();
                ftm.fontSize = 30;
                ftm.fontStyle = FontStyle.Bold;
                ftm.anchor = TextAnchor.MiddleCenter;
                ftm.alignment = TextAlignment.Center;
                ftm.color = new Color(0.45f, 0.92f, 1.0f);
                ftm.text = "PONTO DE PESCA\n[E / J] Pescar Peixe";

                fishingSpots.Add(new FishingSpotInfo
                {
                    label = fs.lbl,
                    pierPos = fs.pier,
                    waterBobberPos = bobPos,
                    bobberTr = bobber
                });
            }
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
            if (fishingCooldownTimer > 0f) fishingCooldownTimer -= dt;
            if (activeVultureDialogTimer > 0f) activeVultureDialogTimer -= dt;

#if ENABLE_INPUT_SYSTEM
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.jKey.wasPressedThisFrame)
            {
                TryFishAtWaterEdge(player.transform.position, allowAnywhereNearWater: true);
            }
#endif

            // 1. Atualiza população e animação procedural dos caranguejos-uçá (SEMPRE ativos no manguezal!)
            crabPopulationTickTimer += dt;
            if (crabPopulationTickTimer >= 1.25f)
            {
                crabPopulationTickTimer = 0f;
                SyncCrabPopulationWithMangroveHealth(forceImmediate: false);
            }
            UpdateCrabsAnimationAndMovement(player.transform.position, dt);
            UpdateVulturesAndBobbersAnimation(player.transform.position, dt);

            // 2. Verifica escorregão e queda em acúmulo de lixo nas calçadas
            CheckPlayerSlipOnAccumulatedLitter(player);
        }

        private void UpdateVulturesAndBobbersAnimation(Vector3 playerPos, float dt)
        {
            float t = Time.time;
            Camera cam = Camera.main;
            for (int i = 0; i < vultures.Count; i++)
            {
                var v = vultures[i];
                if (v.root == null) continue;
                float dSq = (v.worldPos - playerPos).sqrMagnitude;
                if (v.labelMesh != null)
                {
                    bool showLbl = dSq <= (18f * 18f);
                    if (v.labelMesh.gameObject.activeSelf != showLbl)
                        v.labelMesh.gameObject.SetActive(showLbl);
                    if (showLbl && cam != null)
                    {
                        Vector3 look = v.labelMesh.transform.position - cam.transform.position;
                        look.y = 0f;
                        if (look.sqrMagnitude > 0.01f)
                            v.labelMesh.transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
                    }
                }
                if (dSq > 55f * 55f) continue;
                if (v.headPivot != null)
                    v.headPivot.localRotation = Quaternion.Euler(Mathf.Sin(t * 1.8f + i) * 10f, Mathf.Sin(t * 1.1f + i * 2.1f) * 32f, 0f);
                float wingFlap = Mathf.Max(0f, Mathf.Sin(t * 2.4f + i * 1.7f) - 0.72f) * 45f;
                if (v.leftWing != null) v.leftWing.localRotation = Quaternion.Euler(0f, 0f, -wingFlap);
                if (v.rightWing != null) v.rightWing.localRotation = Quaternion.Euler(0f, 0f, wingFlap);
            }

            if (RecifeWaterSystem.Instance != null)
            {
                for (int i = 0; i < fishingSpots.Count; i++)
                {
                    var fs = fishingSpots[i];
                    if (fs.bobberTr == null) continue;
                    float wy = RecifeWaterSystem.Instance.GetWaterSurfaceY(fs.waterBobberPos.x, fs.waterBobberPos.z);
                    fs.bobberTr.position = new Vector3(fs.waterBobberPos.x, wy + 0.03f, fs.waterBobberPos.z);
                }
            }
        }

        private void SyncCrabPopulationWithMangroveHealth(bool forceImmediate)
        {
            float mangPol = MangrovePollutionNormalized;

            // Os caranguejos-uçá ficam SEMPRE ativos no manguezal (mínimo 14 vivos mesmo com alguma sujeira, até 24 no mangue limpo!)
            int desiredCrabs = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(MAX_CRABS_POOL, 14f, mangPol)), 14, MAX_CRABS_POOL);

            if (forceImmediate)
                desiredCrabs = Mathf.Max(desiredCrabs, 20);

            if (aliveCrabsCount < desiredCrabs)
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
            // Só escorrega se passar correndo em alta velocidade (> 5.6 m/s) sobre um monte grande, permitindo caminhar até o lixo para limpá-lo!
            if (player.isSwimming || player.CurrentPlanarSpeed < 5.6f) return;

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
            if (RecifeMysteryInvestigation.Instance != null)
            {
                string cluePrompt = RecifeMysteryInvestigation.Instance.GetNearbyCluePrompt(playerPos);
                if (!string.IsNullOrEmpty(cluePrompt))
                    return cluePrompt;
            }

            if (FindNearestVultureIndex(playerPos, 4.6f) >= 0)
                return "APERTE [E], [C] OU CLIQUE: Conversar com o Urubu do Mangue";

            if (FindNearestCrabIndex(playerPos, 3.8f) >= 0)
                return "APERTE [E], [C] OU CLIQUE: Cacar e Comer Caranguejo-Uca (+48% Saciedade | +22 Vida)";

            if (FindNearestFishingSpotIndex(playerPos, 5.2f) >= 0 || IsNearRiverEdgeForFishing(playerPos))
                return "APERTE [E], [J] OU CLIQUE: Pescar Peixe no Rio Capibaribe (+45% Saciedade | +18 Vida)";

            int litterIdx = FindNearestLitterIndex(playerPos, 4.5f);
            if (litterIdx >= 0)
            {
                var it = litterPool[litterIdx];
                if (it.ownerBuildingOsmId != 0 && RecifeBuildingRevitalizer.Instance != null)
                {
                    int rem = CountActiveLitterForBuilding(it.ownerBuildingOsmId);
                    return $"PASSO 1/2 — APERTE [E], [C] OU CLIQUE: Retirar escombros da ruina (faltam {rem})";
                }
                bool mang = it.inMangrove;
                return mang
                    ? "APERTE [E], [C] OU CLIQUE: Limpar Lixo do Mangue (+Bom Cidadao)"
                    : "APERTE [E], [C] OU CLIQUE: Coletar Lixo da Rua (+Bom Cidadao)";
            }
            return null;
        }

        /// <summary>
        /// Tenta interagir com Pista do Mistério, Urubu, Caranguejo-Uçá, Pescaria ou Lixo próximo.
        /// </summary>
        public bool TryInteractWithEcology(Vector3 playerPos)
        {
            // 0. Pista / Escritura do Modo Mistério
            if (RecifeMysteryInvestigation.Instance != null && RecifeMysteryInvestigation.Instance.TryCollectNearbyClue(playerPos))
                return true;

            // 1. Conversar com o Urubu do Mangue ("Fui no mangue catar lixo, pegar caranguejo, conversar com urubu!")
            int vultIdx = FindNearestVultureIndex(playerPos, 4.6f);
            if (vultIdx >= 0)
            {
                TalkToVulture(vultures[vultIdx]);
                return true;
            }

            // 2. Prioridade: Caranguejo-uçá próximo
            int crabIdx = FindNearestCrabIndex(playerPos, 3.8f);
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
                    RecifeGtaSaHudAndMenu.Instance.ShowHudToast("Caranguejo-Uca cacado no mangue! (+48% SACIEDADE | +22 VIDA)");

                return true;
            }

            // 3. Pescaria em Ponto de Pesca (se não houver lixo de fachada muito mais perto)
            int litterClose = FindNearestLitterIndex(playerPos, 3.0f);
            if (litterClose < 0 && TryFishAtWaterEdge(playerPos, allowAnywhereNearWater: true))
            {
                return true;
            }

            // 4. Coleta de lixo (rua, fachada ociosa ou mangue) com raio confortável de 4.5m
            int firstIdx = FindNearestLitterIndex(playerPos, 4.5f);
            if (firstIdx >= 0)
            {
                int collectedNow = 0;
                bool anyMangrove = false;
                long touchedBuilding = 0;

                // Coleta o item alvo + até 4 vizinhos próximos (< 3.8m) num único comando!
                for (int pass = 0; pass < 5; pass++)
                {
                    int idx = (pass == 0) ? firstIdx : FindNearestLitterIndex(playerPos, 3.8f);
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

        private int FindNearestVultureIndex(Vector3 pos, float maxRadius)
        {
            float bestSq = maxRadius * maxRadius;
            int best = -1;
            for (int i = 0; i < vultures.Count; i++)
            {
                float dx = vultures[i].worldPos.x - pos.x;
                float dz = vultures[i].worldPos.z - pos.z;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestSq) { bestSq = dSq; best = i; }
            }
            return best;
        }

        private int FindNearestFishingSpotIndex(Vector3 pos, float maxRadius)
        {
            float bestSq = maxRadius * maxRadius;
            int best = -1;
            for (int i = 0; i < fishingSpots.Count; i++)
            {
                float dx = fishingSpots[i].pierPos.x - pos.x;
                float dz = fishingSpots[i].pierPos.z - pos.z;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestSq) { bestSq = dSq; best = i; }
            }
            return best;
        }

        private bool IsNearRiverEdgeForFishing(Vector3 pos)
        {
            if (RecifeWaterSystem.Instance == null) return false;
            Vector3[] probes = new Vector3[]
            {
                new Vector3( 3.6f, -0.35f,  0f),
                new Vector3(-3.6f, -0.35f,  0f),
                new Vector3( 0f,   -0.35f,  3.6f),
                new Vector3( 0f,   -0.35f, -3.6f)
            };
            for (int i = 0; i < probes.Length; i++)
            {
                if (RecifeWaterSystem.Instance.IsInWater(pos + probes[i], out _))
                    return true;
            }
            return false;
        }

        public bool TryFishAtWaterEdge(Vector3 playerPos, bool allowAnywhereNearWater)
        {
            if (fishingCooldownTimer > 0f) return false;

            int spotIdx = FindNearestFishingSpotIndex(playerPos, 5.5f);
            bool nearEdge = allowAnywhereNearWater && IsNearRiverEdgeForFishing(playerPos);
            if (spotIdx < 0 && !nearEdge) return false;

            fishingCooldownTimer = 1.15f;
            fishCaughtCount++;

            Vector3 splashPos = (spotIdx >= 0) ? fishingSpots[spotIdx].waterBobberPos : (playerPos + Vector3.right * 2.5f);
            if (RecifeWaterSystem.Instance != null)
                RecifeWaterSystem.Instance.TriggerSplash(splashPos, 1.1f, loudSplash: true);

            if (sfxFishCatch != null)
                AudioSource.PlayClipAtPoint(sfxFishCatch, playerPos + Vector3.up * 1.0f, 0.85f);

            string[] recifeFishes = { "Camorim (Robalo) do Capibaribe", "Tainha Fresca do Estuario", "Cioba do Arrecife", "Carapeba Prateada" };
            string caughtName = recifeFishes[fishCaughtCount % recifeFishes.Length];

            if (RecifeCitizenSystem.Instance != null)
                RecifeCitizenSystem.Instance.HealAndFeedFromFish(18f, 45f);

            if (RecifeGtaSaHudAndMenu.Instance != null)
                RecifeGtaSaHudAndMenu.Instance.ShowHudToast($"Pescou e comeu {caughtName}! (+45% SACIEDADE | +18 VIDA)");

            return true;
        }

        private void TalkToVulture(VultureNpc v)
        {
            if (sfxVultureCroak != null)
                AudioSource.PlayClipAtPoint(sfxVultureCroak, v.worldPos + Vector3.up * 1.4f, 0.85f);

            if (RecifeCitizenSystem.Instance != null)
                RecifeCitizenSystem.Instance.ModifyCitizenIndex(6f, false);

            activeVultureDialogSpeaker = $"URUBU DO MANGUE — {v.zoneName.ToUpperInvariant()}";

            if (RecifeMysteryInvestigation.Instance != null &&
                RecifeGameModeManager.Instance != null &&
                RecifeGameModeManager.Instance.currentMode == RecifeGameModeManager.GameMode.Misterio)
            {
                string clueAdvice = RecifeMysteryInvestigation.Instance.GetVultureHintForCurrentClue();
                if (!string.IsNullOrEmpty(clueAdvice))
                {
                    activeVultureDialogBody = clueAdvice;
                    activeVultureDialogTimer = 9.0f;
                    return;
                }
            }

            string[] mangueQuotes = new string[]
            {
                "\"Fui no mangue catar lixo, pegar caranguejo, conversar com urubu...\" — Quando bater a fome, desca nas margens oeste (Cais do Apolo / Alfandega) p/ cacar caranguejo-uca ou pesque na beira do cais com [E] ou [J]!",
                "\"Da lama ao caos, do caos a lama: um caranguejo com cerebro!\" — Cada ruina abandonada que voce limpa e restaura com placa de VENDE-SE abre espaco para um novo Recife!",
                "\"O Capibaribe respira pela mare!\" — Os peixes Camorim e Tainha estao pulando perto das boias vermelhas na beira do cais. Chegue na borda d'agua e aperte [E] ou [J] para pescar!",
                "\"La de cima eu vejo tudo na ilha!\" — Experimente abrir a Camera CTTU [H] em qualquer rua: ela sintoniza automaticamente a camera mais perto de voce!"
            };
            activeVultureDialogBody = mangueQuotes[v.quoteCursor % mangueQuotes.Length];
            v.quoteCursor++;
            activeVultureDialogTimer = 8.0f;
        }

        void OnGUI()
        {
            if (UnityEngine.XR.XRSettings.isDeviceActive || activeVultureDialogTimer <= 0f) return;
            var player = RecifeVRPlayerController.Instance;
            if (player == null || !player.isGameActive) return;

            if (dialogBgTex == null)
            {
                dialogBgTex = new Texture2D(1, 1);
                dialogBgTex.SetPixel(0, 0, new Color(0.05f, 0.06f, 0.09f, 0.94f));
                dialogBgTex.Apply();
            }

            float hs = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.50f, 1.15f);
            float boxW = Mathf.Min(Screen.width - 40f, 640f * hs);
            float boxH = Mathf.Max(76f, 98f * hs);
            Rect box = new Rect((Screen.width - boxW) * 0.5f, Screen.height - boxH - 52f * hs, boxW, boxH);

            GUI.DrawTexture(box, dialogBgTex);
            Color prev = GUI.color;
            GUI.color = new Color(0.95f, 0.72f, 0.22f, 1f);
            GUI.DrawTexture(new Rect(box.x, box.y, box.width, 3f), Texture2D.whiteTexture);
            GUI.color = prev;

            GUIStyle headSt = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(11, Mathf.RoundToInt(14f * hs)),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };
            headSt.normal.textColor = new Color(0.98f, 0.78f, 0.28f);
            GUI.Label(new Rect(box.x + 14f, box.y + 6f, box.width - 28f, 22f), $"URUBU DO MANGUE // {activeVultureDialogSpeaker}", headSt);

            GUIStyle bodySt = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(10, Mathf.RoundToInt(13f * hs)),
                fontStyle = FontStyle.Normal,
                wordWrap = true,
                alignment = TextAnchor.UpperLeft
            };
            bodySt.normal.textColor = new Color(0.93f, 0.95f, 0.97f);
            GUI.Label(new Rect(box.x + 14f, box.y + 28f, box.width - 28f, box.height - 34f), activeVultureDialogBody, bodySt);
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

