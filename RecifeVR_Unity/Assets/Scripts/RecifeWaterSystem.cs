using UnityEngine;
using System.Collections.Generic;

namespace RecifeVR
{
    /// <summary>
    /// Sistema Completo de Física e Lógica de Água do Rio Capibaribe & Estuário do Marco Zero:
    /// - Ondas dinâmicas sincronizadas, empuxo (buoyancy), anéis de espuma 3D e áudio procedural de mergulho/braçadas;
    /// - Suporte a natação tanto para a Capivara quanto para o Boneco Humano;
    /// - Frota autônoma de Barquinhos Básicos (Catraias de travessia, Barcos Pesqueiros e Veleiros) navegando no rio!
    /// </summary>
    public class RecifeWaterSystem : MonoBehaviour
    {
        public static RecifeWaterSystem Instance { get; private set; }

        [Header("Nível e Ondas do Rio Capibaribe")]
        public float baseWaterLevelY = -0.22f;
        public float waveAmplitude = 0.055f;
        public float waveFrequency = 1.35f;

        /// <summary>
        /// Coordenadas geodésicas oficiais das margens do estuário / manguezal do Rio Capibaribe
        /// (alinhadas com BuildCaisWaterfrontSegment em RecifeVRSceneSetup.cs) usadas pelo RecifeMangroveEcology
        /// para spawn de caranguejos-uçá e monitoramento da limpeza do mangue.
        /// </summary>
        public static readonly Vector3[][] MangroveShoreSegments = new Vector3[][]
        {
            new Vector3[] { new Vector3(-306.5f, 0.15f,  99.0f), new Vector3(-288.0f, 0.15f, 220.0f) },
            new Vector3[] { new Vector3(-288.0f, 0.15f, 220.0f), new Vector3(-273.5f, 0.15f, 335.0f) },
            new Vector3[] { new Vector3(-373.0f, 0.15f, -52.0f), new Vector3(-315.5f, 0.15f,  76.5f) }
        };

        [Header("Fauna Marinha (Tubarões & Peixinhos Soltos)")]
        public GameObject sharkPrefabTemplate;
        public RuntimeAnimatorController sharkAnimatorController;

        private Transform boatsRoot;
        private Transform fxRoot;
        private Transform marineLifeRoot;

        private class RiverBoatAgent
        {
            public Transform root;
            public List<Vector3> waypoints;
            public int wpIndex;
            public float speed;
            public float phaseOffset;
            public Transform wakeQuad;
        }

        private class FoamRing
        {
            public Transform tr;
            public Renderer rend;
            public Material mat;
            public float age;
            public float maxLife;
            public float startScale;
            public float endScale;
        }

        private class SharkAgent
        {
            public Transform root;
            public Transform visualRoot;
            public Animator anim;
            public Transform jawBone;
            public Transform spineMidBone;
            public Transform tail1Bone;
            public Transform tail2Bone;
            public List<Vector3> waypoints;
            public int wpIndex;
            public float speed;
            public float phaseOffset;
            public string state = "Swim"; // "Swim", "Bite", "JumpDive", "JumpAir"
            public float stateTimer;
            public float biteCooldown;
            public float jumpCooldown;
            public float jumpVelY;
            public float verticalOffsetY;
            public bool airExitedWater;
        }

        private class LooseFishAgent
        {
            public Transform root;
            public Transform tailPivot;
            public Vector3 homeCenter;
            public Vector3 targetPos;
            public float wanderRadius;
            public float speed;
            public float baseDepth;
            public float phaseOffset;
            public float jumpTimer;
            public float jumpCooldown;
        }

        private readonly List<RiverBoatAgent> boats = new List<RiverBoatAgent>();
        private readonly List<FoamRing> foamRings = new List<FoamRing>();
        private readonly List<SharkAgent> sharks = new List<SharkAgent>();
        private readonly List<LooseFishAgent> looseFish = new List<LooseFishAgent>();

        private AudioSource waterAudio;
        private AudioClip splashClip;
        private AudioClip paddleClip;
        private AudioClip sharkBiteClip;
        private float lastPaddleSoundTime = -10f;

        private Texture2D ringTex;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }

            GameObject bRoot = new GameObject("08_Frota_Barquinhos_Rio_Capibaribe");
            bRoot.transform.SetParent(null, false);
            boatsRoot = bRoot.transform;

            GameObject fRoot = new GameObject("08_Efeitos_Espuma_E_Marolas_Agua");
            fRoot.transform.SetParent(null, false);
            fxRoot = fRoot.transform;

            GameObject mRoot = new GameObject("08_Fauna_Marinha_Tubaroes_E_Peixes");
            mRoot.transform.SetParent(null, false);
            marineLifeRoot = mRoot.transform;

            CreateWaterAudioAndTextures();
            CreateFoamPool(32);
            SpawnRiverBoatsFleet();
            SpawnSharksFleet();
            SpawnLooseFishSchool();
        }

        public float GetWaterSurfaceY(float worldX, float worldZ)
        {
            float t = Time.time * waveFrequency;
            float w1 = Mathf.Sin(t + worldX * 0.08f + worldZ * 0.06f) * waveAmplitude;
            float w2 = Mathf.Cos(t * 0.78f - worldX * 0.05f + worldZ * 0.09f) * (waveAmplitude * 0.5f);
            return baseWaterLevelY + w1 + w2;
        }

        /// <summary>
        /// Verifica se uma posição no mundo está dentro da água navegável/nadável (fora da terra seca, pontes e conveses).
        /// </summary>
        public bool IsInWater(Vector3 worldPos, out float surfaceY)
        {
            surfaceY = GetWaterSurfaceY(worldPos.x, worldPos.z);

            // Se está claramente acima da cota das ruas/calçadas (> +0.02m), não está nadando
            if (worldPos.y > 0.01f)
                return false;

            // Verifica se existe chão seco (ilha, rua, ponte, escada ou convés de barco) imediatamente acima do nível da água nesse XZ
            Vector3 rayStart = new Vector3(worldPos.x, 12.0f, worldPos.z);
            RaycastHit[] hits = Physics.RaycastAll(rayStart, Vector3.down, 14.0f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider c = hits[i].collider;
                if (c == null) continue;
                if (c is CharacterController) continue;
                string n = c.gameObject.name;
                if (n.Contains("Player") || n.Contains("Seguranca_AntiQueda")) continue;

                // Se há superfície sólida acima da água (Y >= -0.04m) e o jogador está acima ou apoiado nela, é terra seca/convés!
                if (hits[i].point.y >= -0.04f && worldPos.y >= hits[i].point.y - 0.18f)
                    return false;
            }

            return true;
        }

        public void TriggerSplash(Vector3 worldPos, float sizeMultiplier = 1.0f, bool loudSplash = true)
        {
            float sy = GetWaterSurfaceY(worldPos.x, worldPos.z);
            SpawnFoamRing(new Vector3(worldPos.x, sy + 0.025f, worldPos.z), 0.35f * sizeMultiplier, 2.4f * sizeMultiplier, 0.95f);
            if (loudSplash && waterAudio != null && splashClip != null)
            {
                AudioSource.PlayClipAtPoint(splashClip, new Vector3(worldPos.x, sy, worldPos.z), Mathf.Clamp01(0.65f * sizeMultiplier));
            }
        }

        public void TriggerSwimStrokeRipple(Vector3 worldPos, bool Moving)
        {
            float sy = GetWaterSurfaceY(worldPos.x, worldPos.z);
            SpawnFoamRing(new Vector3(worldPos.x, sy + 0.022f, worldPos.z), 0.24f, Moving ? 1.55f : 0.95f, 0.75f);
            if (Moving && Time.time - lastPaddleSoundTime > 0.42f && paddleClip != null)
            {
                lastPaddleSoundTime = Time.time;
                AudioSource.PlayClipAtPoint(paddleClip, new Vector3(worldPos.x, sy, worldPos.z), 0.35f);
            }
        }

        private void SpawnFoamRing(Vector3 pos, float s0, float s1, float life)
        {
            for (int i = 0; i < foamRings.Count; i++)
            {
                var r = foamRings[i];
                if (!r.tr.gameObject.activeSelf)
                {
                    r.tr.position = pos;
                    r.tr.localScale = new Vector3(s0, s0, 1f);
                    r.age = 0f;
                    r.maxLife = life;
                    r.startScale = s0;
                    r.endScale = s1;
                    r.mat.color = new Color(0.92f, 0.98f, 1.0f, 0.80f);
                    r.tr.gameObject.SetActive(true);
                    return;
                }
            }
        }

        private void CreateWaterAudioAndTextures()
        {
            waterAudio = gameObject.AddComponent<AudioSource>();
            waterAudio.playOnAwake = false;
            waterAudio.spatialBlend = 0f;

            // Textura procedural de anel de espuma branca na água
            int S = 64;
            ringTex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            float half = S * 0.5f;
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(half, half)) / half;
                    float ring1 = Mathf.Exp(-Mathf.Pow((d - 0.78f) / 0.11f, 2f));
                    float ring2 = 0.55f * Mathf.Exp(-Mathf.Pow((d - 0.46f) / 0.10f, 2f));
                    float a = d <= 1.0f ? Mathf.Clamp01(ring1 + ring2) : 0f;
                    ringTex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            ringTex.Apply();

            splashClip = SynthesizeWaterClip(0.48f, 520f, 140f, 0.85f);
            paddleClip = SynthesizeWaterClip(0.24f, 340f, 180f, 0.45f);
            sharkBiteClip = SynthesizeWaterClip(0.28f, 195f, 70f, 0.95f);
        }

        private AudioClip SynthesizeWaterClip(float dur, float f0, float f1, float amp)
        {
            int sr = 22050;
            int n = Mathf.CeilToInt(sr * dur);
            float[] data = new float[n];
            System.Random rng = new System.Random((int)(dur * 1000));
            float lp = 0f;
            float ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float env = Mathf.Sin(Mathf.Min(1f, t * 4f) * Mathf.PI * 0.5f) * Mathf.Exp(-t * 4.2f);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                float cut = Mathf.Lerp(0.28f, 0.05f, t);
                lp += (noise - lp) * cut;
                float bubFreq = Mathf.Lerp(f0, f1, t) + Mathf.Sin(t * 45f) * 55f;
                ph += 2f * Mathf.PI * bubFreq / sr;
                data[i] = Mathf.Clamp((lp * 0.75f + Mathf.Sin(ph) * 0.28f) * env * amp, -1f, 1f);
            }
            AudioClip c = AudioClip.Create("Water_SFX", n, 1, sr, false);
            c.SetData(data, 0);
            return c;
        }

        private void CreateFoamPool(int count)
        {
            Shader s = RecifeShaderHelper.GetTransparentShader();
            for (int i = 0; i < count; i++)
            {
                GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = $"FoamRing_{i}";
                q.transform.SetParent(fxRoot, false);
                q.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                Destroy(q.GetComponent<Collider>());
                Material m = new Material(s);
                m.mainTexture = ringTex;
                m.color = new Color(1f, 1f, 1f, 0f);
                Renderer rd = q.GetComponent<Renderer>();
                rd.sharedMaterial = m;
                q.SetActive(false);

                foamRings.Add(new FoamRing { tr = q.transform, rend = rd, mat = m });
            }
        }

        private void SpawnRiverBoatsFleet()
        {
            Shader std = RecifeShaderHelper.GetLitShader();
            Shader spr = RecifeShaderHelper.GetTransparentShader();

            Color[] hullColors = new Color[]
            {
                new Color(0.14f, 0.46f, 0.82f), // Azul Atlântico
                new Color(0.86f, 0.22f, 0.18f), // Vermelho Coral
                new Color(0.16f, 0.65f, 0.42f), // Verde Esmeralda
                new Color(0.94f, 0.72f, 0.14f), // Amarelo Sol
                new Color(0.92f, 0.45f, 0.12f), // Laranja Frevo
                new Color(0.22f, 0.58f, 0.78f)  // Ciano Recife
            };
            Material matWood = new Material(std) { color = new Color(0.56f, 0.38f, 0.22f) };
            Material matWhite = new Material(std) { color = new Color(0.95f, 0.95f, 0.93f) };
            Material matWake = new Material(spr) { mainTexture = ringTex, color = new Color(0.92f, 0.98f, 1f, 0.42f) };

            // 1. Estuário do Marco Zero <-> Parque das Esculturas de Brennand (4 barquinhos de travessia e passeio!)
            var routeMarcoZeroEstuario1 = new List<Vector3>
            {
                new Vector3( 42f, baseWaterLevelY,  -12f),
                new Vector3(115f, baseWaterLevelY,  -20f),
                new Vector3(192f, baseWaterLevelY,  -12f),
                new Vector3(195f, baseWaterLevelY,   28f),
                new Vector3(118f, baseWaterLevelY,   32f),
                new Vector3( 45f, baseWaterLevelY,   22f)
            };
            var routeMarcoZeroEstuario2 = new List<Vector3>
            {
                new Vector3( 52f, baseWaterLevelY,  -45f),
                new Vector3(130f, baseWaterLevelY,  -85f),
                new Vector3(195f, baseWaterLevelY, -110f),
                new Vector3(188f, baseWaterLevelY,  -55f),
                new Vector3(110f, baseWaterLevelY,  -35f)
            };

            // 2. Rio Capibaribe — Bacia Central (entre Ponte Buarque de Macedo e Ponte Maurício de Nassau, sem colidir com pontes!)
            var routeCapibaribeCentro = new List<Vector3>
            {
                new Vector3(-395f, baseWaterLevelY,  58f),
                new Vector3(-435f, baseWaterLevelY,  52f),
                new Vector3(-448f, baseWaterLevelY,  -8f),
                new Vector3(-432f, baseWaterLevelY, -44f),
                new Vector3(-392f, baseWaterLevelY, -38f),
                new Vector3(-382f, baseWaterLevelY,  12f)
            };

            // 3. Rio Capibaribe — Bacia Norte (Cais do Apolo / Porto Digital / Rua da Aurora)
            var routeCapibaribeNorte = new List<Vector3>
            {
                new Vector3(-340f, baseWaterLevelY, 128f),
                new Vector3(-385f, baseWaterLevelY, 155f),
                new Vector3(-355f, baseWaterLevelY, 245f),
                new Vector3(-310f, baseWaterLevelY, 295f),
                new Vector3(-280f, baseWaterLevelY, 265f),
                new Vector3(-312f, baseWaterLevelY, 185f)
            };

            // 4. Rio Capibaribe — Bacia Sul (Cais da Alfândega / Paço Alfândega / Santa Rita)
            var routeCapibaribeSul = new List<Vector3>
            {
                new Vector3(-378f, baseWaterLevelY, -125f),
                new Vector3(-425f, baseWaterLevelY, -155f),
                new Vector3(-395f, baseWaterLevelY, -255f),
                new Vector3(-348f, baseWaterLevelY, -285f),
                new Vector3(-335f, baseWaterLevelY, -210f)
            };

            SpawnSimpleBoat(routeMarcoZeroEstuario1, 0, hullColors[0], matWood, matWhite, matWake, true,  false, 3.6f, 0);
            SpawnSimpleBoat(routeMarcoZeroEstuario1, 3, hullColors[3], matWood, matWhite, matWake, true,  false, 3.4f, 1);
            SpawnSimpleBoat(routeMarcoZeroEstuario2, 0, hullColors[1], matWood, matWhite, matWake, false, true,  3.1f, 2);
            SpawnSimpleBoat(routeMarcoZeroEstuario2, 2, hullColors[2], matWood, matWhite, matWake, false, false, 2.9f, 3);

            SpawnSimpleBoat(routeCapibaribeCentro, 0, hullColors[4], matWood, matWhite, matWake, false, false, 2.8f, 4);
            SpawnSimpleBoat(routeCapibaribeCentro, 3, hullColors[5], matWood, matWhite, matWake, true,  false, 3.0f, 5);

            SpawnSimpleBoat(routeCapibaribeNorte, 0, hullColors[0], matWood, matWhite, matWake, false, true,  3.2f, 6);
            SpawnSimpleBoat(routeCapibaribeNorte, 3, hullColors[2], matWood, matWhite, matWake, false, false, 2.9f, 7);

            SpawnSimpleBoat(routeCapibaribeSul, 0, hullColors[1], matWood, matWhite, matWake, true,  false, 3.1f, 8);
            SpawnSimpleBoat(routeCapibaribeSul, 2, hullColors[3], matWood, matWhite, matWake, false, true,  2.8f, 9);
        }

        private void SpawnSimpleBoat(List<Vector3> route, int startIdx, Color hullCol, Material matWood, Material matWhite, Material matWake, bool hasCanopy, bool hasSail, float speed, int id)
        {
            Shader std = RecifeShaderHelper.GetLitShader();
            Material matHull = RecifeShaderHelper.CreateLitMaterial(hullCol, 0.45f, 0.05f);

            Vector3 p0 = route[startIdx % route.Count];
            Vector3 p1 = route[(startIdx + 1) % route.Count];

            GameObject boat = new GameObject($"Barquinho_Rio_Recife_{id + 1}");
            boat.transform.SetParent(boatsRoot, false);
            boat.transform.position = p0;
            Vector3 initDir = p1 - p0; initDir.y = 0f;
            if (initDir.sqrMagnitude > 0.01f) boat.transform.rotation = Quaternion.LookRotation(initDir.normalized, Vector3.up);

            // Casco central + proa afilada + bancos de madeira (barquinho clássico recifense!)
            MakeBoatPart(boat.transform, "Casco", PrimitiveType.Cube, new Vector3(0f, 0.22f, -0.2f), new Vector3(1.85f, 0.52f, 4.4f), matHull);
            Transform prow = MakeBoatPart(boat.transform, "Proa", PrimitiveType.Cube, new Vector3(0f, 0.26f, 2.15f), new Vector3(1.28f, 0.48f, 1.28f), matHull);
            prow.localRotation = Quaternion.Euler(0f, 45f, 0f);
            MakeBoatPart(boat.transform, "Friso_Branco", PrimitiveType.Cube, new Vector3(0f, 0.48f, -0.1f), new Vector3(1.94f, 0.09f, 4.5f), matWhite);
            MakeBoatPart(boat.transform, "Conves_Madeira", PrimitiveType.Cube, new Vector3(0f, 0.36f, -0.2f), new Vector3(1.68f, 0.08f, 4.1f), matWood);
            MakeBoatPart(boat.transform, "Banco_1", PrimitiveType.Cube, new Vector3(0f, 0.48f, 0.85f), new Vector3(1.62f, 0.08f, 0.36f), matWood);
            MakeBoatPart(boat.transform, "Banco_2", PrimitiveType.Cube, new Vector3(0f, 0.48f, -0.35f), new Vector3(1.62f, 0.08f, 0.36f), matWood);
            MakeBoatPart(boat.transform, "Banco_Popa", PrimitiveType.Cube, new Vector3(0f, 0.48f, -1.65f), new Vector3(1.62f, 0.08f, 0.42f), matWood);

            if (hasCanopy)
            {
                MakeBoatPart(boat.transform, "Toldo", PrimitiveType.Cube, new Vector3(0f, 1.58f, -0.2f), new Vector3(1.80f, 0.07f, 2.9f), matWhite);
                MakeBoatPart(boat.transform, "Haste_FE", PrimitiveType.Cylinder, new Vector3(-0.78f, 1.02f,  1.05f), new Vector3(0.05f, 0.55f, 0.05f), matWood);
                MakeBoatPart(boat.transform, "Haste_FD", PrimitiveType.Cylinder, new Vector3( 0.78f, 1.02f,  1.05f), new Vector3(0.05f, 0.55f, 0.05f), matWood);
                MakeBoatPart(boat.transform, "Haste_TE", PrimitiveType.Cylinder, new Vector3(-0.78f, 1.02f, -1.45f), new Vector3(0.05f, 0.55f, 0.05f), matWood);
                MakeBoatPart(boat.transform, "Haste_TD", PrimitiveType.Cylinder, new Vector3( 0.78f, 1.02f, -1.45f), new Vector3(0.05f, 0.55f, 0.05f), matWood);
            }
            else if (hasSail)
            {
                MakeBoatPart(boat.transform, "Mastro", PrimitiveType.Cylinder, new Vector3(0f, 1.85f, 0.25f), new Vector3(0.08f, 1.45f, 0.08f), matWood);
                Transform sail = MakeBoatPart(boat.transform, "Vela_Jangada", PrimitiveType.Cube, new Vector3(0.05f, 1.95f, -0.35f), new Vector3(0.05f, 2.15f, 1.55f), matWhite);
                sail.localRotation = Quaternion.Euler(0f, 8f, 0f);
            }

            // Esteira de espuma na popa
            GameObject wake = GameObject.CreatePrimitive(PrimitiveType.Quad);
            wake.name = "Esteira_Espuma_Popa";
            wake.transform.SetParent(boat.transform, false);
            wake.transform.localPosition = new Vector3(0f, 0.04f, -3.1f);
            wake.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            wake.transform.localScale = new Vector3(1.8f, 2.8f, 1f);
            Destroy(wake.GetComponent<Collider>());
            wake.GetComponent<Renderer>().sharedMaterial = matWake;

            // Colisor sólido para poder subir no barco ou colidir com ele!
            BoxCollider bc = boat.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, 0.34f, 0.1f);
            bc.size = new Vector3(1.90f, 0.62f, 5.4f);

            boats.Add(new RiverBoatAgent
            {
                root = boat.transform,
                waypoints = route,
                wpIndex = (startIdx + 1) % route.Count,
                speed = speed,
                phaseOffset = id * 1.37f,
                wakeQuad = wake.transform
            });
        }

        private Transform MakeBoatPart(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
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

        void Update()
        {
            float dt = Time.deltaTime;
            float t = Time.time;

            // 1. Atualiza navegação e flutuação física dos barquinhos no rio
            for (int i = 0; i < boats.Count; i++)
            {
                var b = boats[i];
                if (b.root == null) continue;

                Vector3 target = b.waypoints[b.wpIndex];
                Vector3 toTarget = target - b.root.position;
                toTarget.y = 0f;
                if (toTarget.magnitude < 2.8f)
                {
                    b.wpIndex = (b.wpIndex + 1) % b.waypoints.Count;
                    target = b.waypoints[b.wpIndex];
                    toTarget = target - b.root.position;
                    toTarget.y = 0f;
                }

                Vector3 dir = toTarget.sqrMagnitude > 0.01f ? toTarget.normalized : b.root.forward;
                Vector3 nextPos = b.root.position + dir * (b.speed * dt);
                nextPos.y = GetWaterSurfaceY(nextPos.x, nextPos.z) + 0.03f;
                b.root.position = nextPos;

                Quaternion yawRot = Quaternion.LookRotation(dir, Vector3.up);
                float roll = Mathf.Sin(t * 1.3f + b.phaseOffset) * 2.8f;
                float pitch = Mathf.Cos(t * 1.6f + b.phaseOffset) * 1.8f - 1.2f; // Proa levemente erguida cortando a água
                Quaternion desiredRot = yawRot * Quaternion.Euler(pitch, 0f, roll);
                b.root.rotation = Quaternion.Slerp(b.root.rotation, desiredRot, dt * 2.4f);

                if (b.wakeQuad != null)
                {
                    float pulse = 1.0f + 0.14f * Mathf.Sin(t * 5.5f + b.phaseOffset);
                    b.wakeQuad.localScale = new Vector3(1.75f * pulse, 2.8f * pulse, 1f);
                }
            }

            // 2. Atualiza anéis de espuma 3D na superfície da água
            for (int i = 0; i < foamRings.Count; i++)
            {
                var r = foamRings[i];
                if (!r.tr.gameObject.activeSelf) continue;

                r.age += dt;
                if (r.age >= r.maxLife)
                {
                    r.tr.gameObject.SetActive(false);
                    continue;
                }

                float u = r.age / r.maxLife;
                float sc = Mathf.Lerp(r.startScale, r.endScale, 1f - Mathf.Pow(1f - u, 2f));
                r.tr.localScale = new Vector3(sc, sc, 1f);
                r.mat.color = new Color(0.92f, 0.98f, 1f, (1f - u) * 0.78f);
            }

            // 3. Atualiza Tubarões (Nadar, Mordida e Pulo para fora da Água!)
            UpdateSharks(Mathf.Min(dt, 0.05f), t);

            // 4. Atualiza Peixinhos Soltos no Estuário e Rio Capibaribe
            UpdateLooseFish(Mathf.Min(dt, 0.05f), t);
        }

        private void SpawnSharksFleet()
        {
            var sharkRouteMarcoZero = new List<Vector3>
            {
                new Vector3( 48f, baseWaterLevelY, -28f),
                new Vector3(110f, baseWaterLevelY, -54f),
                new Vector3(165f, baseWaterLevelY, -10f),
                new Vector3(122f, baseWaterLevelY,  32f),
                new Vector3( 52f, baseWaterLevelY,  14f)
            };
            var sharkRouteSulBrennand = new List<Vector3>
            {
                new Vector3( 62f, baseWaterLevelY,  50f),
                new Vector3(140f, baseWaterLevelY,  65f),
                new Vector3(172f, baseWaterLevelY, 118f),
                new Vector3( 95f, baseWaterLevelY, 112f)
            };
            var sharkRouteCapibaribe = new List<Vector3>
            {
                new Vector3(-396f, baseWaterLevelY,  45f),
                new Vector3(-438f, baseWaterLevelY,  12f),
                new Vector3(-428f, baseWaterLevelY, -38f),
                new Vector3(-390f, baseWaterLevelY, -22f)
            };

            SpawnSharkAgent(sharkRouteMarcoZero, 0, 5.2f, 0, 4.5f, 3.0f);
            SpawnSharkAgent(sharkRouteSulBrennand, 1, 4.8f, 1, 9.0f, 7.5f);
            SpawnSharkAgent(sharkRouteCapibaribe, 0, 4.6f, 2, 13.0f, 10.5f);
        }

        private void SpawnSharkAgent(List<Vector3> route, int startIdx, float speed, int id, float initialJumpDelay, float initialBiteDelay)
        {
            Vector3 p0 = route[startIdx % route.Count];
            Vector3 p1 = route[(startIdx + 1) % route.Count];
            GameObject sharkGo = new GameObject($"Tubarao_Recife_{id + 1}");
            sharkGo.transform.SetParent(marineLifeRoot, false);
            sharkGo.transform.position = p0 + new Vector3(0f, -0.16f, 0f);
            Vector3 dir = (p1 - p0); dir.y = 0f;
            if (dir.sqrMagnitude > 0.01f) sharkGo.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);

            GameObject visual;
            if (sharkPrefabTemplate != null)
            {
                visual = Instantiate(sharkPrefabTemplate, sharkGo.transform, false);
                visual.name = "Shark_3D_Model";
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                visual.transform.localScale = Vector3.one * 1.15f;
                foreach (var c in visual.GetComponentsInChildren<Collider>(true)) Destroy(c);
            }
            else
            {
                visual = BuildFallbackSharkModel(sharkGo.transform);
            }

            Animator anim = visual.GetComponentInChildren<Animator>(true);
            if (anim != null)
            {
                if (sharkAnimatorController != null) anim.runtimeAnimatorController = sharkAnimatorController;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                anim.applyRootMotion = false;
            }

            Transform jawB = null, midB = null, t1B = null, t2B = null;
            foreach (var tr in visual.GetComponentsInChildren<Transform>(true))
            {
                if (tr.name == "Jaw") jawB = tr;
                else if (tr.name == "SpineMid") midB = tr;
                else if (tr.name == "Tail1") t1B = tr;
                else if (tr.name == "Tail2") t2B = tr;
            }

            sharks.Add(new SharkAgent
            {
                root = sharkGo.transform,
                visualRoot = visual.transform,
                anim = anim,
                jawBone = jawB,
                spineMidBone = midB,
                tail1Bone = t1B,
                tail2Bone = t2B,
                waypoints = route,
                wpIndex = (startIdx + 1) % route.Count,
                speed = speed,
                phaseOffset = id * 2.1f,
                state = "Swim",
                jumpCooldown = initialJumpDelay,
                biteCooldown = initialBiteDelay,
                verticalOffsetY = -0.16f
            });
        }

        private GameObject BuildFallbackSharkModel(Transform parent)
        {
            GameObject go = new GameObject("Shark_Fallback_3D");
            go.transform.SetParent(parent, false);
            Material mGrey = RecifeShaderHelper.CreateLitMaterial(new Color(0.28f, 0.34f, 0.40f), 0.55f, 0.05f);
            Material mBelly = RecifeShaderHelper.CreateLitMaterial(new Color(0.86f, 0.89f, 0.92f), 0.35f, 0f);
            MakeBoatPart(go.transform, "Corpo", PrimitiveType.Sphere, Vector3.zero, new Vector3(0.75f, 0.72f, 2.8f), mGrey);
            MakeBoatPart(go.transform, "Barriga", PrimitiveType.Sphere, new Vector3(0f, -0.12f, 0.1f), new Vector3(0.62f, 0.55f, 2.3f), mBelly);
            MakeBoatPart(go.transform, "Barbatana_Dorsal", PrimitiveType.Cube, new Vector3(0f, 0.52f, -0.1f), new Vector3(0.08f, 0.65f, 0.45f), mGrey);
            return go;
        }

        private void UpdateSharks(float dt, float t)
        {
            Vector3 playerPos = RecifeVRPlayerController.Instance != null ? RecifeVRPlayerController.Instance.transform.position : new Vector3(0f, 100f, 0f);
            bool playerInWater = RecifeVRPlayerController.Instance != null && RecifeVRPlayerController.Instance.isSwimming;

            for (int i = 0; i < sharks.Count; i++)
            {
                var sh = sharks[i];
                if (sh.root == null) continue;

                sh.stateTimer -= dt;
                sh.biteCooldown -= dt;
                sh.jumpCooldown -= dt;

                // Se jogador está nadando perto, tubarão persegue brevemente ou morde perto dele!
                float distPlayer = Vector3.Distance(sh.root.position, playerPos);
                Vector3 target = sh.waypoints[sh.wpIndex];
                if (playerInWater && distPlayer < 26f)
                {
                    target = playerPos;
                }
                else
                {
                    Vector3 toWp = target - sh.root.position;
                    toWp.y = 0f;
                    if (toWp.magnitude < 4.5f)
                    {
                        sh.wpIndex = (sh.wpIndex + 1) % sh.waypoints.Count;
                        target = sh.waypoints[sh.wpIndex];
                    }
                }

                Vector3 moveDir = target - sh.root.position;
                moveDir.y = 0f;
                Vector3 dir = moveDir.sqrMagnitude > 0.01f ? moveDir.normalized : sh.root.forward;

                // Transições de comportamento: Pulo para fora da água (Breach) e Mordida (Bite)
                if (sh.state == "Swim")
                {
                    if ((playerInWater && distPlayer < 5.5f && sh.biteCooldown <= 0f) || sh.biteCooldown <= 0f)
                    {
                        sh.state = "Bite";
                        sh.stateTimer = 0.85f;
                        sh.biteCooldown = UnityEngine.Random.Range(8.5f, 14.0f);
                        if (sh.anim != null) sh.anim.SetTrigger("Bite");
                        TriggerSplash(sh.root.position + dir * 1.4f, 1.35f, true);
                        if (sharkBiteClip != null) AudioSource.PlayClipAtPoint(sharkBiteClip, sh.root.position, 0.72f);
                        ScatterFishNear(sh.root.position, 9.0f);

                        if (playerInWater && distPlayer < 4.2f && RecifeCitizenSystem.Instance != null)
                        {
                            RecifeCitizenSystem.Instance.ApplyDamage(24f, "MORDIDA DE TUBARAO NO CAPIBARIBE! (-24 VIDA)");
                        }
                    }
                    else if (sh.jumpCooldown <= 0f)
                    {
                        sh.state = "JumpDive";
                        sh.stateTimer = 0.75f;
                        sh.jumpCooldown = UnityEngine.Random.Range(11.0f, 17.5f);
                        sh.airExitedWater = false;
                    }
                }
                else if (sh.state == "Bite")
                {
                    if (sh.stateTimer <= 0f) sh.state = "Swim";
                }
                else if (sh.state == "JumpDive")
                {
                    sh.verticalOffsetY = Mathf.Lerp(sh.verticalOffsetY, -0.85f, dt * 3.5f);
                    if (sh.stateTimer <= 0f)
                    {
                        sh.state = "JumpAir";
                        sh.jumpVelY = 10.6f; // Sobe ~4.4m acima d'água!
                        sh.airExitedWater = false;
                        if (sh.anim != null) sh.anim.SetTrigger("Jump");
                        TriggerSplash(sh.root.position, 1.85f, true);
                    }
                }
                else if (sh.state == "JumpAir")
                {
                    sh.jumpVelY -= 12.8f * dt;
                    sh.verticalOffsetY += sh.jumpVelY * dt;
                    if (sh.verticalOffsetY > 0.15f) sh.airExitedWater = true;

                    if (sh.verticalOffsetY <= -0.20f && sh.jumpVelY < 0f && sh.airExitedWater)
                    {
                        sh.verticalOffsetY = -0.18f;
                        sh.state = "Swim";
                        TriggerSplash(sh.root.position, 2.25f, true);
                        ScatterFishNear(sh.root.position, 12.0f);
                    }
                }

                float curSpeed = sh.speed;
                if (sh.state == "Bite") curSpeed *= 2.05f;
                else if (sh.state == "JumpDive" || sh.state == "JumpAir") curSpeed *= 1.55f;
                else if (sh.state == "Swim") sh.verticalOffsetY = Mathf.Lerp(sh.verticalOffsetY, -0.14f + Mathf.Sin(t * 1.4f + sh.phaseOffset) * 0.06f, dt * 3f);

                Vector3 nextPos = sh.root.position + dir * (curSpeed * dt);
                float surfY = GetWaterSurfaceY(nextPos.x, nextPos.z);
                nextPos.y = surfY + sh.verticalOffsetY;
                sh.root.position = nextPos;

                Quaternion yawRot = Quaternion.LookRotation(dir, Vector3.up);
                float pitchDeg = 0f;
                float rollDeg = Mathf.Sin(t * 2.2f + sh.phaseOffset) * 4.0f;
                if (sh.state == "JumpDive") pitchDeg = 18f;
                else if (sh.state == "JumpAir") pitchDeg = Mathf.Clamp(-sh.jumpVelY * 4.5f, -44f, 48f);
                else if (sh.state == "Bite") pitchDeg = -8f;

                sh.root.rotation = Quaternion.Slerp(sh.root.rotation, yawRot * Quaternion.Euler(pitchDeg, 0f, rollDeg), dt * 6.5f);

                // Marola contínua da barbatana cortando a superfície
                if (sh.state == "Swim" && UnityEngine.Random.value < dt * 2.6f)
                {
                    SpawnFoamRing(new Vector3(nextPos.x, surfY + 0.025f, nextPos.z), 0.25f, 1.45f, 0.75f);
                }

                // Fallback/Reforço Procedural nos ossos caso não tenha Animator Controller ativo
                if ((sh.anim == null || sh.anim.runtimeAnimatorController == null) && sh.spineMidBone != null)
                {
                    float w = Mathf.Sin(t * (sh.state == "Bite" ? 11f : 5.2f) + sh.phaseOffset);
                    sh.spineMidBone.localRotation = Quaternion.Euler(0f, 0f, w * 10f);
                    if (sh.tail1Bone != null) sh.tail1Bone.localRotation = Quaternion.Euler(0f, 0f, -w * 16f);
                    if (sh.tail2Bone != null) sh.tail2Bone.localRotation = Quaternion.Euler(0f, 0f, w * 22f);
                    if (sh.jawBone != null)
                    {
                        float jawAng = (sh.state == "Bite") ? Mathf.Sin(Mathf.Clamp01(1f - sh.stateTimer / 0.85f) * Mathf.PI) * 38f
                                     : (sh.state == "JumpAir" ? 20f : 4f);
                        sh.jawBone.localRotation = Quaternion.Euler(jawAng, 0f, 0f);
                    }
                }
            }
        }

        private void SpawnLooseFishSchool()
        {
            Vector3[] anchorZones = new Vector3[]
            {
                new Vector3( 36f, baseWaterLevelY,  -4f),  // Beira do Marco Zero Norte
                new Vector3( 44f, baseWaterLevelY, -28f),  // Beira do Marco Zero Sul
                new Vector3( 66f, baseWaterLevelY,  24f),  // Estuário Brennand
                new Vector3( 85f, baseWaterLevelY, 210f),  // Píer Cais do Sertão
                new Vector3(-398f, baseWaterLevelY, 18f),  // Capibaribe Ponte Buarque
                new Vector3(-420f, baseWaterLevelY, -22f)  // Capibaribe Maurício de Nassau
            };

            Color[] fishColors = new Color[]
            {
                new Color(0.75f, 0.84f, 0.92f), // Prata (Tainha do Recife)
                new Color(0.95f, 0.65f, 0.14f), // Dourado / Amarelo
                new Color(0.92f, 0.34f, 0.16f), // Laranja Pargo
                new Color(0.18f, 0.72f, 0.78f), // Azul-Turquesa Tropical
                new Color(0.86f, 0.82f, 0.32f)  // Sargentinho
            };

            Material[] fishMats = new Material[fishColors.Length];
            for (int m = 0; m < fishColors.Length; m++)
                fishMats[m] = RecifeShaderHelper.CreateLitMaterial(fishColors[m], 0.68f, 0.18f);
            Material finMat = RecifeShaderHelper.CreateLitMaterial(new Color(0.94f, 0.94f, 0.96f), 0.4f, 0f);

            for (int i = 0; i < 28; i++)
            {
                Vector3 center = anchorZones[i % anchorZones.Length];
                float rad = UnityEngine.Random.Range(6f, 18f);
                float ang = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                Vector3 pos = center + new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);

                GameObject f = new GameObject($"Peixinho_Recife_{i + 1}");
                f.transform.SetParent(marineLifeRoot, false);
                f.transform.position = pos;

                float scale = UnityEngine.Random.Range(0.28f, 0.48f);
                Material fMat = fishMats[i % fishMats.Length];
                MakeBoatPart(f.transform, "Corpo_Peixe", PrimitiveType.Sphere, Vector3.zero, new Vector3(scale * 0.42f, scale * 0.56f, scale * 1.25f), fMat);

                GameObject tailPivot = new GameObject("Cauda_Pivot");
                tailPivot.transform.SetParent(f.transform, false);
                tailPivot.transform.localPosition = new Vector3(0f, 0f, -scale * 0.56f);
                MakeBoatPart(tailPivot.transform, "Barbatana_Cauda", PrimitiveType.Cube, new Vector3(0f, 0f, -scale * 0.18f), new Vector3(scale * 0.07f, scale * 0.46f, scale * 0.38f), finMat);

                looseFish.Add(new LooseFishAgent
                {
                    root = f.transform,
                    tailPivot = tailPivot.transform,
                    homeCenter = center,
                    targetPos = center + new Vector3(UnityEngine.Random.Range(-14f, 14f), 0f, UnityEngine.Random.Range(-14f, 14f)),
                    wanderRadius = 16f,
                    speed = UnityEngine.Random.Range(1.4f, 2.7f),
                    baseDepth = UnityEngine.Random.Range(-0.22f, -0.07f),
                    phaseOffset = i * 0.85f,
                    jumpCooldown = UnityEngine.Random.Range(2f, 12f)
                });
            }
        }

        private void ScatterFishNear(Vector3 threatPos, float radius)
        {
            for (int i = 0; i < looseFish.Count; i++)
            {
                var f = looseFish[i];
                if (f.root == null) continue;
                Vector3 away = f.root.position - threatPos;
                away.y = 0f;
                if (away.magnitude < radius)
                {
                    if (away.sqrMagnitude < 0.01f) away = Vector3.right;
                    f.targetPos = f.root.position + away.normalized * 12f;
                    f.jumpTimer = 0.42f;
                }
            }
        }

        private void UpdateLooseFish(float dt, float t)
        {
            for (int i = 0; i < looseFish.Count; i++)
            {
                var f = looseFish[i];
                if (f.root == null) continue;

                Vector3 toTgt = f.targetPos - f.root.position;
                toTgt.y = 0f;
                if (toTgt.magnitude < 1.2f)
                {
                    float a = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                    float r = UnityEngine.Random.Range(3f, f.wanderRadius);
                    f.targetPos = f.homeCenter + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                    toTgt = f.targetPos - f.root.position;
                    toTgt.y = 0f;
                }

                f.jumpCooldown -= dt;
                if (f.jumpCooldown <= 0f)
                {
                    f.jumpTimer = 0.45f;
                    f.jumpCooldown = UnityEngine.Random.Range(6f, 16f);
                    SpawnFoamRing(new Vector3(f.root.position.x, GetWaterSurfaceY(f.root.position.x, f.root.position.z) + 0.02f, f.root.position.z), 0.10f, 0.55f, 0.5f);
                }

                float jumpY = 0f;
                if (f.jumpTimer > 0f)
                {
                    f.jumpTimer -= dt;
                    float u = 1f - Mathf.Clamp01(f.jumpTimer / 0.45f);
                    jumpY = Mathf.Sin(u * Mathf.PI) * 0.48f;
                }

                Vector3 dir = toTgt.sqrMagnitude > 0.001f ? toTgt.normalized : f.root.forward;
                Vector3 nextPos = f.root.position + dir * (f.speed * dt);
                nextPos.y = GetWaterSurfaceY(nextPos.x, nextPos.z) + f.baseDepth + jumpY;
                f.root.position = nextPos;
                f.root.rotation = Quaternion.Slerp(f.root.rotation, Quaternion.LookRotation(dir, Vector3.up), dt * 6f);

                if (f.tailPivot != null)
                {
                    float wag = Mathf.Sin(t * 14f + f.phaseOffset) * 28f;
                    f.tailPivot.localRotation = Quaternion.Euler(0f, wag, 0f);
                }
            }
        }
    }
}
