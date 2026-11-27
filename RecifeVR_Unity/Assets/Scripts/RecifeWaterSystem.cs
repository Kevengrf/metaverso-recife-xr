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

        private Transform boatsRoot;
        private Transform fxRoot;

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

        private readonly List<RiverBoatAgent> boats = new List<RiverBoatAgent>();
        private readonly List<FoamRing> foamRings = new List<FoamRing>();

        private AudioSource waterAudio;
        private AudioClip splashClip;
        private AudioClip paddleClip;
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

            CreateWaterAudioAndTextures();
            CreateFoamPool(24);
            SpawnRiverBoatsFleet();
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
            Shader s = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Standard");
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
            Shader std = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit");
            Shader spr = Shader.Find("Sprites/Default") ?? std;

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
            Shader std = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit");
            Material matHull = new Material(std) { color = hullCol };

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
        }
    }
}
