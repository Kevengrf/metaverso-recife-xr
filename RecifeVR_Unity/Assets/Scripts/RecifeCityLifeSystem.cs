using UnityEngine;
using System.Collections.Generic;

namespace RecifeVR
{
    /// <summary>
    /// Sistema de Vida Urbana do Recife 1:1 com Física Dinâmica de Atropelamento e Queda de Bicicleta / Patinete:
    /// - Pedestres atingidos por carros ou disparos são arremessados com gravidade/quique, caem no chão e depois se levantam;
    /// - Ciclistas (Bike PE / Urbanas) e Patinetes atingidos CAEM DA BICICLETA: o ciclista é ejetado separadamente para o asfalto
    ///   enquanto o quadro da bicicleta tomba de lado (85°) e derrapa sozinho com barulho metálico!
    /// </summary>
    public class RecifeCityLifeSystem : MonoBehaviour
    {
        public static RecifeCityLifeSystem Instance { get; private set; }

        public enum CitizenKind { Pedestrian, Cyclist, ElectricScooter }

        private class CitizenAgent
        {
            public Transform root;
            public Transform humanSubRoot;
            public Transform bikeSubRoot;
            public Transform leftLeg;
            public Transform rightLeg;
            public Transform leftArm;
            public Transform rightArm;
            public Transform frontWheel;
            public Transform rearWheel;
            public GameObject nightHeadlight;
            public CitizenKind kind;
            public List<Vector3> route;
            public int wpIndex;
            public float speed;
            public float animPhase;
            public float pauseTimer;
            public bool nightOnlyMoeda;
            public bool isParkedEmpty;
            public Color vehicleColor;

            // Descarte periódico de lixo nas calçadas e margens do manguezal
            public bool isLitterer;
            public float litterDropCooldown;
            public int litterSeed;

            // Estado físico de Atropelamento / Queda de Bicicleta (Ragdoll Tumble)
            public Collider bodyCollider;
            public bool isKnockedDown;
            public float knockdownTimer;
            public Vector3 bodyWorldPos;
            public Vector3 bodyVelocity;
            public Vector3 bodySpinVel;
            public Vector3 bodyEuler;
            public Vector3 bikeWorldPos;
            public Vector3 bikeVelocity;
            public float bikeFallSideSign;
            public float bikeCurrentRoll;
        }

        public bool cityLifeEnabled = true;

        private Transform lifeRoot;
        private readonly List<CitizenAgent> agents = new List<CitizenAgent>();

        private Material matSkin1, matSkin2, matSkin3;
        private Material matPantsDark, matPantsJeans;
        private Material matBikeOrange, matBikeBlue, matScooterDark, matTire, matLedFront, matLedRear;
        private Material[] shirtMaterials;

        private AudioClip thudYelpClip;
        private AudioClip bikeClatterClip;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }

            GameObject rootGo = new GameObject("07_Vida_Urbana_Autonoma_Pedestres_Bikes_Patinetes");
            rootGo.transform.SetParent(null, false);
            lifeRoot = rootGo.transform;

            InitSharedMaterials();
            InitImpactAudio();
            SpawnAllCitizens();
        }

        private void InitImpactAudio()
        {
            int sr = 22050;

            // Som de impacto + exclamação curta de atropelamento
            int n1 = Mathf.CeilToInt(sr * 0.34f);
            float[] d1 = new float[n1];
            float p = 0f;
            for (int i = 0; i < n1; i++)
            {
                float t = i / (float)n1;
                float thud = Mathf.Sin(i * 0.045f) * Mathf.Exp(-t * 16f) * 0.85f;
                float voiceF = Mathf.Lerp(480f, 290f, t);
                p += 2f * Mathf.PI * voiceF / sr;
                float yelp = Mathf.Sin(p) * Mathf.Sin(Mathf.Clamp01(t * 2.5f) * Mathf.PI) * 0.35f;
                d1[i] = Mathf.Clamp(thud + yelp, -1f, 1f);
            }
            thudYelpClip = AudioClip.Create("Pedestrian_Hit_SFX", n1, 1, sr, false);
            thudYelpClip.SetData(d1, 0);

            // Barulho metálico da bicicleta tombando e ralando no chão
            int n2 = Mathf.CeilToInt(sr * 0.48f);
            float[] d2 = new float[n2];
            System.Random rng = new System.Random(404);
            float lp = 0f;
            for (int i = 0; i < n2; i++)
            {
                float t = i / (float)n2;
                float nz = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (nz - lp) * 0.32f;
                float ring = (Mathf.Sin(i * 0.58f) + Mathf.Sin(i * 0.91f)) * 0.32f;
                d2[i] = Mathf.Clamp((lp * 0.65f + ring) * Mathf.Exp(-t * 5.8f) * 0.8f, -1f, 1f);
            }
            bikeClatterClip = AudioClip.Create("Bike_Fall_Clatter", n2, 1, sr, false);
            bikeClatterClip.SetData(d2, 0);
        }

        private void InitSharedMaterials()
        {
            Shader std = RecifeShaderHelper.GetLitShader();
            Shader unlit = RecifeShaderHelper.GetUnlitShader();

            matSkin1 = MakeInstanced(std, new Color(0.84f, 0.66f, 0.52f), 0.18f);
            matSkin2 = MakeInstanced(std, new Color(0.62f, 0.43f, 0.30f), 0.18f);
            matSkin3 = MakeInstanced(std, new Color(0.38f, 0.25f, 0.18f), 0.18f);
            matPantsDark = MakeInstanced(std, new Color(0.14f, 0.16f, 0.20f), 0.15f);
            matPantsJeans = MakeInstanced(std, new Color(0.18f, 0.30f, 0.48f), 0.15f);

            matBikeOrange = MakeInstanced(std, new Color(0.96f, 0.44f, 0.08f), 0.50f);
            matBikeBlue = MakeInstanced(std, new Color(0.12f, 0.45f, 0.85f), 0.50f);
            matScooterDark = MakeInstanced(std, new Color(0.16f, 0.18f, 0.22f), 0.55f);
            matTire = MakeInstanced(std, new Color(0.10f, 0.10f, 0.11f), 0.15f);

            matLedFront = new Material(unlit) { color = new Color(1.0f, 0.98f, 0.88f), enableInstancing = true };
            matLedRear = new Material(unlit) { color = new Color(1.0f, 0.15f, 0.10f), enableInstancing = true };

            Color[] shirts = new Color[]
            {
                new Color(0.92f, 0.92f, 0.92f),
                new Color(0.15f, 0.52f, 0.88f),
                new Color(0.88f, 0.24f, 0.22f),
                new Color(0.95f, 0.76f, 0.18f),
                new Color(0.18f, 0.68f, 0.42f),
                new Color(0.62f, 0.28f, 0.78f),
                new Color(0.95f, 0.48f, 0.20f),
                new Color(0.22f, 0.26f, 0.32f)
            };
            shirtMaterials = new Material[shirts.Length];
            for (int i = 0; i < shirts.Length; i++)
                shirtMaterials[i] = MakeInstanced(std, shirts[i], 0.20f);
        }

        private Material MakeInstanced(Shader s, Color c, float gloss)
        {
            Material m = new Material(s);
            RecifeShaderHelper.ApplyPbrProperties(m, c, null, gloss, 0f);
            m.enableInstancing = true;
            return m;
        }

        private void SpawnAllCitizens()
        {
            var routeMarcoZero = new List<Vector3>
            {
                new Vector3( 14f, 0.16f, -18f), new Vector3( 16f, 0.16f,  12f),
                new Vector3( -4f, 0.16f,  22f), new Vector3(-18f, 0.16f,   6f),
                new Vector3(-12f, 0.16f, -16f), new Vector3(  6f, 0.16f, -22f)
            };

            var routeRioBrancoNorth = new List<Vector3>
            {
                new Vector3( -42f, 0.16f, 18f), new Vector3(-110f, 0.16f, 38f),
                new Vector3(-190f, 0.16f, 61f), new Vector3(-275f, 0.16f, 85f),
                new Vector3(-278f, 0.16f, 75f), new Vector3(-195f, 0.16f, 51f),
                new Vector3(-115f, 0.16f, 28f), new Vector3( -46f, 0.16f,  8f)
            };

            var routeBomJesus = new List<Vector3>
            {
                new Vector3(-50f, 0.18f,  66f), // Entrada Sul (Galeria Ranulpho / Caixa Cultural)
                new Vector3(-37f, 0.18f,  98f), // Marta Almeida / Calçadão Palmeiras
                new Vector3(-25f, 0.18f, 126f), // Embaixada dos Bonecos Gigantes / Cafeteria
                new Vector3(-13f, 0.18f, 152f), // Sinagoga Kahal Zur Israel
                new Vector3( -2f, 0.18f, 178f), // Venda Bom Jesus / Praça do Arsenal
                new Vector3(  1f, 0.18f, 160f), // Calçadão Leste (Sobrados Coloridos Pares)
                new Vector3(-16f, 0.18f, 124f), // Calçadão Leste (Frente Edifício Bom Jesus)
                new Vector3(-34f, 0.18f,  86f), // Frente Sobrado 152 / Caixa Cultural
                new Vector3(-24f, 0.18f,  46f)  // Frente da Caixa Cultural (Marco Zero)
            };

            var routeCaisApoloSidewalk = new List<Vector3>
            {
                new Vector3(-298f, 0.16f,  95f), new Vector3(-276f, 0.16f, 138f),
                new Vector3(-252f, 0.16f, 182f), new Vector3(-224f, 0.16f, 232f),
                new Vector3(-195f, 0.16f, 282f), new Vector3(-202f, 0.16f, 286f),
                new Vector3(-232f, 0.16f, 236f), new Vector3(-284f, 0.16f, 142f)
            };

            var routeBikeLane = new List<Vector3>
            {
                new Vector3(  18f, 0.16f, -10f), new Vector3( -40f, 0.16f,  12f),
                new Vector3(-150f, 0.16f,  43f), new Vector3(-286f, 0.16f,  82f),
                new Vector3(-262f, 0.16f, 145f), new Vector3(-218f, 0.16f, 225f),
                new Vector3(-226f, 0.16f, 228f), new Vector3(-270f, 0.16f, 148f),
                new Vector3(-292f, 0.16f,  84f), new Vector3(-152f, 0.16f,  40f),
                new Vector3( -42f, 0.16f,   9f)
            };

            var routeRuaDaMoeda = new List<Vector3>
            {
                new Vector3(-254f, 0.16f, -167f), new Vector3(-206f, 0.16f, -161f),
                new Vector3(-152f, 0.16f, -154f), new Vector3(-106f, 0.16f, -151f),
                new Vector3(-152f, 0.16f, -157f), new Vector3(-206f, 0.16f, -163f)
            };

            var routePracaDoArsenal = new List<Vector3>
            {
                new Vector3( -38f, 0.18f, 212f), // Em frente ao Paço do Frevo
                new Vector3(  -4f, 0.18f, 200f), // Esquina Venda Bom Jesus
                new Vector3(  10f, 0.18f, 256f), // Frente à Torre Malakoff
                new Vector3( -24f, 0.18f, 266f), // Borda Norte (Observatório)
                new Vector3( -38f, 0.18f, 236f), // Calçadão dos Bares / Mamulengo
                new Vector3( -16f, 0.18f, 232f)  // Passeio central dos jardins de Burle Marx
            };

            var routeCaisMangueWaterfront = new List<Vector3>
            {
                new Vector3(-307f, 0.16f, 102f), new Vector3(-297f, 0.16f, 165f),
                new Vector3(-288f, 0.16f, 224f), new Vector3(-277f, 0.16f, 305f),
                new Vector3(-287f, 0.16f, 224f), new Vector3(-296f, 0.16f, 165f)
            };

            List<Vector3>[] pedRoutes = new[] { routeMarcoZero, routeRioBrancoNorth, routeBomJesus, routeCaisApoloSidewalk, routePracaDoArsenal, routeCaisMangueWaterfront };

            for (int i = 0; i < 68; i++)
                SpawnCitizen(CitizenKind.Pedestrian, pedRoutes[i % pedRoutes.Length], i % pedRoutes[i % pedRoutes.Length].Count, i, false);
            for (int m = 0; m < 28; m++)
                SpawnCitizen(CitizenKind.Pedestrian, routeRuaDaMoeda, m % routeRuaDaMoeda.Count, 300 + m, true);
            for (int i = 0; i < 18; i++)
                SpawnCitizen(CitizenKind.Cyclist, (i % 2 == 0) ? routeBikeLane : routeRioBrancoNorth, (i * 2) % 8, 100 + i);
            for (int i = 0; i < 14; i++)
            {
                var r = (i % 3 == 0) ? routeMarcoZero : ((i % 3 == 1) ? routeRioBrancoNorth : routeCaisApoloSidewalk);
                SpawnCitizen(CitizenKind.ElectricScooter, r, (i * 2 + 1) % r.Count, 200 + i);
            }

            // 1 Bike PE e 1 Patinete estacionados no Marco Zero (prontos para roubar/pegar com [F] a qualquer hora!)
            SpawnParkedTwoWheeler(CitizenKind.Cyclist, new Vector3(10.5f, 0.0f, -2.5f), -42f, 901);
            SpawnParkedTwoWheeler(CitizenKind.ElectricScooter, new Vector3(8.5f, 0.0f, -10.5f), -20f, 902);
        }

        private void SpawnParkedTwoWheeler(CitizenKind kind, Vector3 pos, float yawDeg, int seed)
        {
            GameObject go = new GameObject($"Parked_{kind}_{seed}");
            go.transform.SetParent(lifeRoot, false);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

            GameObject humanSub = new GameObject("Corpo_Humano");
            humanSub.transform.SetParent(go.transform, false);
            humanSub.SetActive(false);

            CitizenAgent ag = new CitizenAgent
            {
                root = go.transform,
                humanSubRoot = humanSub.transform,
                kind = kind,
                isParkedEmpty = true
            };

            if (kind == CitizenKind.ElectricScooter)
            {
                GameObject scootSub = new GameObject("Patinete_3D");
                scootSub.transform.SetParent(go.transform, false);
                ag.bikeSubRoot = scootSub.transform;
                BuildScooterVisual(scootSub.transform, ag);
                ag.vehicleColor = new Color(0.14f, 0.16f, 0.20f);
            }
            else
            {
                GameObject bikeSub = new GameObject("Bicicleta_3D");
                bikeSub.transform.SetParent(go.transform, false);
                ag.bikeSubRoot = bikeSub.transform;
                BuildBicycleVisual(bikeSub.transform, ag, matBikeOrange);
                ag.vehicleColor = matBikeOrange.color;
            }
            BoxCollider parkedCol = go.AddComponent<BoxCollider>();
            parkedCol.center = new Vector3(0f, 0.52f, 0f);
            parkedCol.size = new Vector3(0.44f, 1.04f, 1.38f);
            ag.bodyCollider = parkedCol;
            agents.Add(ag);
        }

        private void SpawnCitizen(CitizenKind kind, List<Vector3> route, int startIdx, int seed, bool nightOnlyMoeda = false)
        {
            Vector3 p0 = route[startIdx];
            Vector3 p1 = route[(startIdx + 1) % route.Count];
            float t = ((seed * 37) % 100) / 100f;
            Vector3 startPos = Vector3.Lerp(p0, p1, t);
            Vector3 lateral = Vector3.Cross(Vector3.up, (p1 - p0).normalized) * (((seed % 5) - 2) * 0.75f);
            startPos += lateral;

            GameObject go = new GameObject($"{kind}_{seed}");
            go.transform.SetParent(lifeRoot, false);
            go.transform.position = startPos;
            Vector3 dir = (p1 - p0); dir.y = 0f;
            if (dir.sqrMagnitude > 0.01f) go.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);

            // Separa o Corpo Humano da Bicicleta/Patinete em sub-raízes próprias para que a pessoa caia separada da bicicleta!
            GameObject humanSub = new GameObject("Corpo_Humano");
            humanSub.transform.SetParent(go.transform, false);

            Material skin = (seed % 3 == 0) ? matSkin1 : ((seed % 3 == 1) ? matSkin2 : matSkin3);
            Material shirt = shirtMaterials[seed % shirtMaterials.Length];
            Material pants = (seed % 2 == 0) ? matPantsDark : matPantsJeans;

            CitizenAgent ag = new CitizenAgent
            {
                root = go.transform,
                humanSubRoot = humanSub.transform,
                kind = kind,
                route = route,
                wpIndex = (startIdx + 1) % route.Count,
                animPhase = seed * 1.1f,
                nightOnlyMoeda = nightOnlyMoeda,
                isLitterer = (kind == CitizenKind.Pedestrian) && (seed % 5 == 0 || seed % 5 == 2),
                litterDropCooldown = 14f + (seed % 11) * 3.8f,
                litterSeed = seed
            };

            float bodyOffsetY = 0f;
            if (kind == CitizenKind.ElectricScooter)
            {
                ag.speed = 4.8f + (seed % 3) * 0.6f;
                bodyOffsetY = 0.16f;
                GameObject scootSub = new GameObject("Patinete_3D");
                scootSub.transform.SetParent(go.transform, false);
                ag.bikeSubRoot = scootSub.transform;
                BuildScooterVisual(scootSub.transform, ag);
                ag.vehicleColor = new Color(0.14f, 0.16f, 0.20f);
            }
            else if (kind == CitizenKind.Cyclist)
            {
                ag.speed = 5.6f + (seed % 3) * 0.7f;
                bodyOffsetY = 0.25f;
                GameObject bikeSub = new GameObject("Bicicleta_3D");
                bikeSub.transform.SetParent(go.transform, false);
                ag.bikeSubRoot = bikeSub.transform;
                Material bMat = seed % 2 == 0 ? matBikeOrange : matBikeBlue;
                BuildBicycleVisual(bikeSub.transform, ag, bMat);
                ag.vehicleColor = bMat.color;
            }
            else
            {
                ag.speed = 1.25f + (seed % 4) * 0.18f;
            }

            humanSub.transform.localPosition = new Vector3(0f, bodyOffsetY, 0f);

            AddLimb(humanSub.transform, "Cabeca", new Vector3(0f, 1.58f, 0f), new Vector3(0.24f, 0.26f, 0.24f), PrimitiveType.Sphere, skin);
            AddLimb(humanSub.transform, "Tronco", new Vector3(0f, 1.12f, 0f), new Vector3(0.42f, 0.56f, 0.22f), PrimitiveType.Cube, shirt);

            ag.leftArm = AddLimb(humanSub.transform, "Braco_E", new Vector3(-0.28f, 1.10f, kind == CitizenKind.Pedestrian ? 0f : 0.22f), new Vector3(0.11f, 0.50f, 0.11f), PrimitiveType.Cube, skin);
            ag.rightArm = AddLimb(humanSub.transform, "Braco_D", new Vector3(0.28f, 1.10f, kind == CitizenKind.Pedestrian ? 0f : 0.22f), new Vector3(0.11f, 0.50f, 0.11f), PrimitiveType.Cube, skin);
            ag.leftLeg = AddLimb(humanSub.transform, "Perna_E", new Vector3(-0.11f, 0.44f, 0f), new Vector3(0.14f, 0.76f, 0.14f), PrimitiveType.Cube, pants);
            ag.rightLeg = AddLimb(humanSub.transform, "Perna_D", new Vector3(0.11f, 0.44f, 0f), new Vector3(0.14f, 0.76f, 0.14f), PrimitiveType.Cube, pants);

            if (kind != CitizenKind.Pedestrian)
            {
                ag.leftArm.localRotation = Quaternion.Euler(-55f, 0f, 0f);
                ag.rightArm.localRotation = Quaternion.Euler(-55f, 0f, 0f);
            }

            CapsuleCollider bodyCol = go.AddComponent<CapsuleCollider>();
            bodyCol.center = new Vector3(0f, 0.90f, 0f);
            bodyCol.radius = (kind == CitizenKind.Pedestrian) ? 0.35f : 0.44f;
            bodyCol.height = 1.78f;
            bodyCol.isTrigger = false;
            ag.bodyCollider = bodyCol;

            agents.Add(ag);
        }

        /// <summary>
        /// Verifica atropelamento por veículo (Carro do Jogador ou Trânsito Autônomo).
        /// </summary>
        public int CheckVehicleRunOver(Vector3 vehicleCenter, Vector3 vehicleVelocity, float hitRadius)
        {
            int hits = 0;
            float rSq = hitRadius * hitRadius;
            for (int i = 0; i < agents.Count; i++)
            {
                var ag = agents[i];
                if (ag.root == null || !ag.root.gameObject.activeSelf || ag.isKnockedDown) continue;

                Vector3 diff = ag.root.position - vehicleCenter;
                diff.y = 0f;
                if (diff.sqrMagnitude <= rSq)
                {
                    TriggerKnockdown(ag, vehicleVelocity);
                    hits++;
                }
            }
            return hits;
        }

        /// <summary>
        /// Verifica se um disparo da pistolinha da Capivara atingiu algum pedestre ou ciclista!
        /// </summary>
        public bool TryApplyBulletHit(Ray ray, float maxDist, out Vector3 hitPoint)
        {
            hitPoint = Vector3.zero;
            CitizenAgent bestAg = null;
            float bestT = maxDist;

            for (int i = 0; i < agents.Count; i++)
            {
                var ag = agents[i];
                if (ag.root == null || !ag.root.gameObject.activeSelf || ag.isKnockedDown) continue;

                Vector3 center = ag.root.position + Vector3.up * 0.95f;
                Vector3 toCenter = center - ray.origin;
                float proj = Vector3.Dot(toCenter, ray.direction);
                if (proj < 0.3f || proj > bestT) continue;

                Vector3 closest = ray.origin + ray.direction * proj;
                Vector3 d = closest - center;
                // Hitbox cilíndrica de 0.48m de raio x 1.85m de altura
                if (Mathf.Abs(d.y) < 0.98f && (d.x * d.x + d.z * d.z) < (0.48f * 0.48f))
                {
                    bestT = proj;
                    bestAg = ag;
                    hitPoint = closest;
                }
            }

            if (bestAg != null)
            {
                TriggerKnockdown(bestAg, ray.direction * 7.5f);
                if (RecifeCitizenSystem.Instance != null)
                    RecifeCitizenSystem.Instance.PenalizeNpcAttack(1);
                return true;
            }
            return false;
        }

        private void TriggerKnockdown(CitizenAgent ag, Vector3 impactVelocity)
        {
            ag.isKnockedDown = true;
            ag.knockdownTimer = 5.8f;
            if (ag.bodyCollider != null) ag.bodyCollider.enabled = false;

            Vector3 flatDir = impactVelocity;
            flatDir.y = 0f;
            if (flatDir.sqrMagnitude < 0.1f) flatDir = ag.root.forward;
            else flatDir.Normalize();

            float speedMag = Mathf.Clamp(impactVelocity.magnitude, 4.0f, 15.0f);

            ag.bodyWorldPos = ag.humanSubRoot.position;
            ag.bodyEuler = ag.root.eulerAngles;

            if (ag.kind == CitizenKind.Pedestrian)
            {
                // Atropelamento de pedestre: lançado para cima e para frente com giro no ar!
                ag.bodyVelocity = flatDir * (speedMag * 0.72f) + Vector3.up * Mathf.Clamp(speedMag * 0.42f, 2.8f, 5.2f);
                ag.bodySpinVel = new Vector3(Random.Range(240f, 380f), Random.Range(-150f, 150f), Random.Range(-90f, 90f));
                if (thudYelpClip != null) AudioSource.PlayClipAtPoint(thudYelpClip, ag.root.position, 0.85f);
            }
            else
            {
                // GENTE CAINDO DE BICICLETA / PATINETE:
                // O ciclista é ejetado para um lado enquanto a bicicleta tomba e derrapa para o outro!
                ag.bikeFallSideSign = (Random.value > 0.5f) ? 1f : -1f;
                Vector3 sideVec = Vector3.Cross(Vector3.up, flatDir) * ag.bikeFallSideSign;

                ag.bodyVelocity = flatDir * (speedMag * 0.58f) - sideVec * 2.4f + Vector3.up * 3.6f;
                ag.bodySpinVel = new Vector3(260f, Random.Range(-120f, 120f), -ag.bikeFallSideSign * 220f);

                ag.bikeWorldPos = ag.bikeSubRoot != null ? ag.bikeSubRoot.position : ag.root.position;
                ag.bikeVelocity = flatDir * (speedMag * 0.75f) + sideVec * 1.4f;
                ag.bikeCurrentRoll = 0f;

                if (bikeClatterClip != null) AudioSource.PlayClipAtPoint(bikeClatterClip, ag.root.position, 0.90f);
                if (thudYelpClip != null) AudioSource.PlayClipAtPoint(thudYelpClip, ag.root.position, 0.75f);
                if (RecifeCapybaraPistol.Instance != null)
                    RecifeCapybaraPistol.Instance.SpawnSparkBurst(ag.root.position + Vector3.up * 0.35f, Vector3.up, 8, 1.0f);
            }
        }

        private void UpdateKnockedDownAgent(CitizenAgent ag, float dt)
        {
            ag.knockdownTimer -= dt;
            float groundY = 0.16f;

            // 1. Física de voo, quique e queda do corpo humano no chão
            if (ag.bodyWorldPos.y > groundY + 0.14f || ag.bodyVelocity.y > 0f)
            {
                ag.bodyVelocity.y -= 14.5f * dt;
                ag.bodyWorldPos += ag.bodyVelocity * dt;
                ag.bodyEuler += ag.bodySpinVel * dt;

                // Braços e pernas agitando no ar durante a queda!
                float flail = Mathf.Sin(Time.time * 22f) * 55f;
                if (ag.leftArm != null) ag.leftArm.localRotation = Quaternion.Euler(-110f + flail, 0f, -25f);
                if (ag.rightArm != null) ag.rightArm.localRotation = Quaternion.Euler(-110f - flail, 0f, 25f);
                if (ag.leftLeg != null) ag.leftLeg.localRotation = Quaternion.Euler(flail * 0.7f, 0f, -12f);
                if (ag.rightLeg != null) ag.rightLeg.localRotation = Quaternion.Euler(-flail * 0.7f, 0f, 12f);

                // Quique ao tocar o asfalto
                if (ag.bodyWorldPos.y <= groundY + 0.14f && ag.bodyVelocity.y < 0f)
                {
                    ag.bodyWorldPos.y = groundY + 0.14f;
                    if (ag.bodyVelocity.y < -2.4f)
                    {
                        ag.bodyVelocity.y = -ag.bodyVelocity.y * 0.28f;
                        ag.bodyVelocity.x *= 0.55f;
                        ag.bodyVelocity.z *= 0.55f;
                    }
                    else
                    {
                        ag.bodyVelocity.y = 0f;
                    }
                }
            }
            else
            {
                // Deslizando e caído estendido no chão (pitch = 88 graus horizontal!)
                ag.bodyWorldPos.y = groundY + 0.14f;
                ag.bodyVelocity = Vector3.MoveTowards(ag.bodyVelocity, Vector3.zero, 9.5f * dt);
                ag.bodyWorldPos += new Vector3(ag.bodyVelocity.x, 0f, ag.bodyVelocity.z) * dt;
                ag.bodyEuler.x = Mathf.LerpAngle(ag.bodyEuler.x, 88f, dt * 9f);
                ag.bodyEuler.z = Mathf.LerpAngle(ag.bodyEuler.z, 0f, dt * 9f);

                if (ag.leftArm != null) ag.leftArm.localRotation = Quaternion.Slerp(ag.leftArm.localRotation, Quaternion.Euler(0f, 0f, -45f), dt * 6f);
                if (ag.rightArm != null) ag.rightArm.localRotation = Quaternion.Slerp(ag.rightArm.localRotation, Quaternion.Euler(0f, 0f, 45f), dt * 6f);
                if (ag.leftLeg != null) ag.leftLeg.localRotation = Quaternion.Slerp(ag.leftLeg.localRotation, Quaternion.Euler(0f, 0f, -15f), dt * 6f);
                if (ag.rightLeg != null) ag.rightLeg.localRotation = Quaternion.Slerp(ag.rightLeg.localRotation, Quaternion.Euler(0f, 0f, 15f), dt * 6f);
            }

            // Se estiver nos últimos 0.6s, levanta-se suavemente!
            if (ag.knockdownTimer < 0.65f)
            {
                float u = 1f - Mathf.Clamp01(ag.knockdownTimer / 0.65f);
                ag.bodyEuler.x = Mathf.LerpAngle(88f, 0f, u);
            }

            ag.humanSubRoot.position = ag.bodyWorldPos;
            ag.humanSubRoot.rotation = Quaternion.Euler(ag.bodyEuler);

            // 2. Física separada da Bicicleta / Patinete tombada no asfalto!
            if (ag.bikeSubRoot != null)
            {
                ag.bikeVelocity = Vector3.MoveTowards(ag.bikeVelocity, Vector3.zero, 8.0f * dt);
                ag.bikeWorldPos += new Vector3(ag.bikeVelocity.x, 0f, ag.bikeVelocity.z) * dt;
                ag.bikeWorldPos.y = groundY + 0.06f;

                float targetRoll = (ag.knockdownTimer < 0.65f) ? 0f : (ag.bikeFallSideSign * 84f);
                ag.bikeCurrentRoll = Mathf.Lerp(ag.bikeCurrentRoll, targetRoll, dt * 8.5f);

                ag.bikeSubRoot.position = ag.bikeWorldPos;
                ag.bikeSubRoot.rotation = Quaternion.Euler(0f, ag.root.eulerAngles.y, ag.bikeCurrentRoll);

                // Roda dianteira continua girando por inércia enquanto a bike está caída!
                if (ag.frontWheel != null && ag.knockdownTimer > 1.5f)
                    ag.frontWheel.Rotate(Vector3.up, 220f * dt * (ag.knockdownTimer / 5.8f), Space.Self);
            }

            // 3. Recuperação completa: remonta na bike (ou volta a caminhar assustado mais rápido!)
            if (ag.knockdownTimer <= 0f)
            {
                ag.isKnockedDown = false;
                if (ag.bodyCollider != null) ag.bodyCollider.enabled = true;
                ag.root.position = new Vector3(ag.bodyWorldPos.x, groundY, ag.bodyWorldPos.z);

                float bodyOffsetY = ag.kind == CitizenKind.Cyclist ? 0.25f : (ag.kind == CitizenKind.ElectricScooter ? 0.16f : 0f);
                ag.humanSubRoot.localPosition = new Vector3(0f, bodyOffsetY, 0f);
                ag.humanSubRoot.localRotation = Quaternion.identity;

                if (ag.bikeSubRoot != null)
                {
                    ag.bikeSubRoot.localPosition = Vector3.zero;
                    ag.bikeSubRoot.localRotation = Quaternion.identity;
                    ag.leftArm.localRotation = Quaternion.Euler(-55f, 0f, 0f);
                    ag.rightArm.localRotation = Quaternion.Euler(-55f, 0f, 0f);
                }
            }
        }

        private void BuildBicycleVisual(Transform parent, CitizenAgent ag, Material frameMat)
        {
            AddLimb(parent, "Tubo_Superior", new Vector3(0f, 0.72f, 0.02f), new Vector3(0.045f, 0.045f, 0.76f), PrimitiveType.Cube, frameMat);
            Transform downTube = AddLimb(parent, "Tubo_Diagonal", new Vector3(0f, 0.52f, 0.14f), new Vector3(0.045f, 0.045f, 0.72f), PrimitiveType.Cube, frameMat);
            downTube.localRotation = Quaternion.Euler(35f, 0f, 0f);
            AddLimb(parent, "Canote_Selim", new Vector3(0f, 0.62f, -0.22f), new Vector3(0.045f, 0.56f, 0.045f), PrimitiveType.Cube, frameMat);
            AddLimb(parent, "Selim_Bike", new Vector3(0f, 0.90f, -0.24f), new Vector3(0.16f, 0.06f, 0.28f), PrimitiveType.Cube, matScooterDark);
            Transform fork = AddLimb(parent, "Garfo_Frente", new Vector3(0f, 0.64f, 0.44f), new Vector3(0.05f, 0.62f, 0.05f), PrimitiveType.Cube, frameMat);
            fork.localRotation = Quaternion.Euler(-16f, 0f, 0f);
            AddLimb(parent, "Guidao_Bike", new Vector3(0f, 0.95f, 0.39f), new Vector3(0.56f, 0.045f, 0.045f), PrimitiveType.Cube, matScooterDark);

            ag.frontWheel = AddLimb(parent, "Roda_Frente", new Vector3(0f, 0.33f, 0.54f), new Vector3(0.64f, 0.035f, 0.64f), PrimitiveType.Cylinder, matTire);
            ag.frontWheel.localRotation = Quaternion.Euler(0f, 0f, 90f);
            AddLimb(ag.frontWheel, "Aro_Frente", Vector3.zero, new Vector3(0.76f, 1.15f, 0.76f), PrimitiveType.Cylinder, matScooterDark);

            ag.rearWheel = AddLimb(parent, "Roda_Tras", new Vector3(0f, 0.33f, -0.52f), new Vector3(0.64f, 0.035f, 0.64f), PrimitiveType.Cylinder, matTire);
            ag.rearWheel.localRotation = Quaternion.Euler(0f, 0f, 90f);
            AddLimb(ag.rearWheel, "Aro_Tras", Vector3.zero, new Vector3(0.76f, 1.15f, 0.76f), PrimitiveType.Cylinder, matScooterDark);

            Transform hl = AddLimb(parent, "Farol_Bike", new Vector3(0f, 0.90f, 0.48f), new Vector3(0.08f, 0.08f, 0.10f), PrimitiveType.Sphere, matLedFront);
            ag.nightHeadlight = hl.gameObject;
        }

        private void BuildScooterVisual(Transform parent, CitizenAgent ag)
        {
            AddLimb(parent, "Deck_Patinete", new Vector3(0f, 0.12f, 0.05f), new Vector3(0.20f, 0.05f, 0.92f), PrimitiveType.Cube, matScooterDark);
            Transform stem = AddLimb(parent, "Haste_Patinete", new Vector3(0f, 0.62f, 0.45f), new Vector3(0.05f, 0.96f, 0.05f), PrimitiveType.Cube, matScooterDark);
            stem.localRotation = Quaternion.Euler(-10f, 0f, 0f);
            AddLimb(parent, "Guidao_Patinete", new Vector3(0f, 1.08f, 0.38f), new Vector3(0.46f, 0.045f, 0.045f), PrimitiveType.Cube, matBikeOrange);

            ag.frontWheel = AddLimb(parent, "Roda_Patinete_F", new Vector3(0f, 0.11f, 0.46f), new Vector3(0.22f, 0.03f, 0.22f), PrimitiveType.Cylinder, matTire);
            ag.frontWheel.localRotation = Quaternion.Euler(0f, 0f, 90f);
            ag.rearWheel = AddLimb(parent, "Roda_Patinete_T", new Vector3(0f, 0.11f, -0.38f), new Vector3(0.22f, 0.03f, 0.22f), PrimitiveType.Cylinder, matTire);
            ag.rearWheel.localRotation = Quaternion.Euler(0f, 0f, 90f);

            Transform hl = AddLimb(parent, "Farol_Patinete", new Vector3(0f, 1.02f, 0.46f), new Vector3(0.09f, 0.07f, 0.09f), PrimitiveType.Sphere, matLedFront);
            AddLimb(parent, "Lanterna_Patinete", new Vector3(0f, 0.16f, -0.44f), new Vector3(0.08f, 0.06f, 0.06f), PrimitiveType.Cube, matLedRear);
            ag.nightHeadlight = hl.gameObject;
        }

        private Transform AddLimb(Transform parent, string name, Vector3 pos, Vector3 scale, PrimitiveType type, Material mat)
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
            if (!cityLifeEnabled) return;
            float dt = Time.deltaTime;
            bool isLampTime = RecifeNightLightingController.Instance != null && RecifeNightLightingController.Instance.ComputeNightFactor() > 0.5f;
            bool isMoedaBarTime = RecifeRuaDaMoedaSchedule.IsMoedaBarTime();

            for (int i = 0; i < agents.Count; i++)
            {
                CitizenAgent ag = agents[i];
                if (ag.root == null) continue;

                if (ag.nightOnlyMoeda)
                {
                    if (ag.root.gameObject.activeSelf != isMoedaBarTime)
                        ag.root.gameObject.SetActive(isMoedaBarTime);
                    if (!isMoedaBarTime) continue;
                }

                if (ag.nightHeadlight != null && ag.nightHeadlight.activeSelf != isLampTime)
                    ag.nightHeadlight.SetActive(isLampTime);

                if (ag.isKnockedDown)
                {
                    UpdateKnockedDownAgent(ag, dt);
                    continue;
                }

                if (ag.isParkedEmpty || ag.route == null || ag.route.Count == 0)
                    continue;

                if (ag.pauseTimer > 0f)
                {
                    ag.pauseTimer -= dt;
                    continue;
                }

                Vector3 target = ag.route[ag.wpIndex];
                Vector3 toTarget = target - ag.root.position;
                toTarget.y = 0f;
                float dist = toTarget.magnitude;

                if (dist < 1.8f)
                {
                    ag.wpIndex = (ag.wpIndex + 1) % ag.route.Count;
                    if (ag.kind == CitizenKind.Pedestrian && (i + ag.wpIndex) % 5 == 0)
                        ag.pauseTimer = 2.0f;
                    continue;
                }

                Vector3 dir = toTarget / dist;

                // Evita que pedestres/ciclistas atravessem o jogador como fantasmas quando o jogador estiver parado na calçada!
                var playerCtrl = RecifeVRPlayerController.Instance;
                if (playerCtrl != null && playerCtrl.isGameActive &&
                    playerCtrl.currentMode == RecifeVRPlayerController.LocomotionMode.Pedestre_1aPessoa_1_70m &&
                    Mathf.Abs(playerCtrl.transform.position.y - ag.root.position.y) < 1.8f)
                {
                    Vector3 toPlayer = playerCtrl.transform.position - ag.root.position;
                    toPlayer.y = 0f;
                    float pDistSq = toPlayer.sqrMagnitude;
                    float minClearance = (ag.kind == CitizenKind.Pedestrian) ? 0.86f : 1.05f;
                    if (pDistSq < (minClearance + 0.55f) * (minClearance + 0.55f) && pDistSq > 0.0001f)
                    {
                        float pDist = Mathf.Sqrt(pDistSq);
                        Vector3 pDir = toPlayer / pDist;
                        if (pDist < minClearance)
                        {
                            ag.root.position -= pDir * ((minClearance - pDist) + 0.02f);
                        }
                        if (Vector3.Dot(dir, pDir) > 0.25f)
                        {
                            if (ag.kind == CitizenKind.Pedestrian && pDist < minClearance + 0.20f)
                            {
                                ag.pauseTimer = 0.35f;
                                continue;
                            }
                            Vector3 side = Vector3.Cross(Vector3.up, pDir) * ((i % 2 == 0) ? 1f : -1f);
                            dir = (dir * 0.35f + side * 0.85f).normalized;
                        }
                    }
                }

                ag.root.position += dir * ag.speed * dt;
                Quaternion targetRot = Quaternion.LookRotation(dir, Vector3.up);
                ag.root.rotation = Quaternion.Slerp(ag.root.rotation, targetRot, dt * 5.0f);

                ag.animPhase += dt * ag.speed * 3.8f;
                if (ag.kind == CitizenKind.Pedestrian)
                {
                    float swing = Mathf.Sin(ag.animPhase) * 28f;
                    if (ag.leftLeg != null) ag.leftLeg.localRotation = Quaternion.Euler(swing, 0f, 0f);
                    if (ag.rightLeg != null) ag.rightLeg.localRotation = Quaternion.Euler(-swing, 0f, 0f);
                    if (ag.leftArm != null) ag.leftArm.localRotation = Quaternion.Euler(-swing * 0.7f, 0f, 0f);
                    if (ag.rightArm != null) ag.rightArm.localRotation = Quaternion.Euler(swing * 0.7f, 0f, 0f);

                    // Poluição urbana: pedestres só descartam lixo durante gameplay ativo (nunca enquanto o menu inicial/pausa estiver aberto!)
                    var activePlayer = RecifeVRPlayerController.Instance;
                    if (ag.isLitterer && RecifeMangroveEcology.Instance != null && activePlayer != null && activePlayer.isGameActive)
                    {
                        ag.litterDropCooldown -= dt;
                        if (ag.litterDropCooldown <= 0f)
                        {
                            ag.litterDropCooldown = UnityEngine.Random.Range(55f, 110f);
                            ag.litterSeed++;
                            Vector3 dropSide = ag.root.right * ((ag.litterSeed % 2 == 0) ? 0.65f : -0.65f);
                            Vector3 dropPos = ag.root.position + dropSide;
                            dropPos.y = 0.15f;
                            var lKind = (RecifeMangroveEcology.LitterKind)(ag.litterSeed % 3);
                            RecifeMangroveEcology.Instance.SpawnLitter(dropPos, lKind, forceMangroveFlag: false, ownerBuildingOsm: 0);
                        }
                    }
                }
                else if (ag.kind == CitizenKind.Cyclist)
                {
                    float pedal = Mathf.Sin(ag.animPhase * 1.3f) * 26f;
                    if (ag.leftLeg != null) ag.leftLeg.localRotation = Quaternion.Euler(pedal, 0f, 0f);
                    if (ag.rightLeg != null) ag.rightLeg.localRotation = Quaternion.Euler(-pedal, 0f, 0f);
                    if (ag.frontWheel != null) ag.frontWheel.Rotate(Vector3.up, ag.speed * 140f * dt, Space.Self);
                    if (ag.rearWheel != null) ag.rearWheel.Rotate(Vector3.up, ag.speed * 140f * dt, Space.Self);
                }
                else
                {
                    if (ag.frontWheel != null) ag.frontWheel.Rotate(Vector3.up, ag.speed * 260f * dt, Space.Self);
                    if (ag.rearWheel != null) ag.rearWheel.Rotate(Vector3.up, ag.speed * 260f * dt, Space.Self);
                }
            }
        }

        public bool GetNearestStealableVehicleInfo(Vector3 playerPos, float maxDist, out CitizenKind kind, out Vector3 vehPos)
            {
                kind = CitizenKind.Cyclist;
                vehPos = Vector3.zero;
                float bestSq = maxDist * maxDist;
                bool found = false;
                for (int i = 0; i < agents.Count; i++)
                {
                    var ag = agents[i];
                    if (ag.root == null || !ag.root.gameObject.activeSelf) continue;
                    if (ag.kind != CitizenKind.Cyclist && ag.kind != CitizenKind.ElectricScooter) continue;
                    if (ag.bikeSubRoot == null || !ag.bikeSubRoot.gameObject.activeSelf) continue;
                    Vector3 p = ag.isKnockedDown ? ag.bikeWorldPos : ag.root.position;
                    float dx = p.x - playerPos.x;
                    float dz = p.z - playerPos.z;
                    float sq = dx * dx + dz * dz;
                    if (sq <= bestSq)
                    {
                        bestSq = sq;
                        kind = ag.kind;
                        vehPos = p;
                        found = true;
                    }
                }
                return found;
            }

            public bool TryHijackNearestTwoWheeler(Vector3 playerPos, float maxDist, out CitizenKind stolenKind, out Vector3 stolenPos, out Quaternion stolenRot, out Color stolenColor)
            {
                stolenKind = CitizenKind.Cyclist;
                stolenPos = playerPos;
                stolenRot = Quaternion.identity;
                stolenColor = new Color(0.92f, 0.42f, 0.08f);

                CitizenAgent best = null;
                float bestSq = maxDist * maxDist;
                for (int i = 0; i < agents.Count; i++)
                {
                    var ag = agents[i];
                    if (ag.root == null || !ag.root.gameObject.activeSelf) continue;
                    if (ag.kind != CitizenKind.Cyclist && ag.kind != CitizenKind.ElectricScooter) continue;
                    if (ag.bikeSubRoot == null || !ag.bikeSubRoot.gameObject.activeSelf) continue;
                    Vector3 p = ag.isKnockedDown ? ag.bikeWorldPos : ag.root.position;
                    float dx = p.x - playerPos.x;
                    float dz = p.z - playerPos.z;
                    float sq = dx * dx + dz * dz;
                    if (sq <= bestSq)
                    {
                        bestSq = sq;
                        best = ag;
                    }
                }

                if (best == null) return false;

                stolenKind = best.kind;
                stolenPos = best.isKnockedDown ? best.bikeWorldPos : best.root.position;
                stolenRot = best.root.rotation;
                stolenColor = best.vehicleColor.a > 0.1f ? best.vehicleColor : (stolenKind == CitizenKind.Cyclist ? new Color(0.92f, 0.42f, 0.08f) : new Color(0.14f, 0.16f, 0.20f));

                if (best.isParkedEmpty)
                {
                    best.bikeSubRoot.gameObject.SetActive(false);
                    best.root.gameObject.SetActive(false);
                    if (bikeClatterClip != null) AudioSource.PlayClipAtPoint(bikeClatterClip, stolenPos, 0.45f);
                    return true;
                }

                // Derruba/expulsa o dono da bike ou patinete no estilo GTA!
                Vector3 ejectDir = (-best.root.right + Vector3.up * 0.45f).normalized;
                best.isKnockedDown = true;
                if (best.bodyCollider != null) best.bodyCollider.enabled = false;
                best.knockdownTimer = 3.8f;
                best.bodyWorldPos = best.root.position + Vector3.up * 0.35f;
                best.bodyVelocity = ejectDir * 4.5f;
                best.bodySpinVel = new Vector3(140f, 180f, 110f);
                best.bodyEuler = best.root.eulerAngles;
                best.bikeSubRoot.gameObject.SetActive(false);
                best.kind = CitizenKind.Pedestrian; // Passa a andar a pé depois que levantar!

                if (thudYelpClip != null) AudioSource.PlayClipAtPoint(thudYelpClip, stolenPos, 0.70f);
                if (bikeClatterClip != null) AudioSource.PlayClipAtPoint(bikeClatterClip, stolenPos, 0.55f);
                return true;
            }
        }
    }
