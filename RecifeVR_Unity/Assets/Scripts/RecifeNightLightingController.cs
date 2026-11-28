using UnityEngine;
using System.Collections.Generic;

namespace RecifeVR
{
    /// <summary>
    /// Controlador de Iluminação Noturna & Semáforos 100% INDEPENDENTE do Protagonista.
    /// - NENHUMA luz segue ou depende da distância do jogador!
    /// - A partir das 17:40 até 05:40:
    ///   1. TODOS os postes públicos de toda a ilha acendem simultaneamente (globos emissivos + poças de luz radial no chão GPU-instanced);
    ///   2. Janelas dos prédios da Avenida Rio Branco acendem com luz quente dourada (resto da ilha só iluminação pública);
    ///   3. Luzes fixas permanentes na Av. Rio Branco e Marco Zero acendem sem depender da posição do jogador;
    /// - O tempo todo (dia e noite):
    ///   4. TODOS os semáforos da ilha alternam automaticamente Verde -> Amarelo -> Vermelho de forma independente!
    /// </summary>
    public class RecifeNightLightingController : MonoBehaviour
    {
        public static RecifeNightLightingController Instance { get; private set; }

        [Header("Materiais Emissivos de Iluminação Pública (Toda a Ilha)")]
        public Material lampLedMaterial;
        public Material lampSodiumMaterial;

        [Header("Poças de Luz no Chão sob os Postes (100% Globais, Visíveis de Longe)")]
        public Material lampGroundPoolLedMaterial;
        public Material lampGroundPoolSodiumMaterial;
        public GameObject lampLightPoolsContainer;

        [Header("Materiais de Janelas Acesas (EXCLUSIVO Avenida Rio Branco)")]
        public List<Material> rioBrancoLitMaterials = new List<Material>();

        [Header("Semáforos Ativos em Toda a Ilha (Ciclo Verde -> Amarelo -> Vermelho)")]
        public Material trafficRedMaterial;
        public Material trafficYellowMaterial;
        public Material trafficGreenMaterial;

        [Header("Luzes Fixas Permanentes (Marco Zero e Av. Rio Branco — Nunca Seguem o Jogador!)")]
        public List<Vector3> lampLightPositions = new List<Vector3>();
        public List<bool> lampIsLedFlags = new List<bool>();
        private readonly List<Light> fixedLandmarkLights = new List<Light>();

        private float lastLampFactor = -1f;
        private float lastWindowFactor = -1f;
        private int lastTrafficPhase = -1;

        private static readonly Color LED_DAY = new Color(0.85f, 0.88f, 0.90f);
        private static readonly Color SODIUM_DAY = new Color(0.88f, 0.82f, 0.72f);
        private static readonly Color LED_EMISSION = new Color(1.00f, 0.96f, 0.86f) * 2.8f;
        private static readonly Color SODIUM_EMISSION = new Color(1.00f, 0.70f, 0.25f) * 2.6f;
        private static readonly Color RIO_BRANCO_WINDOW_EMISSION = new Color(1.00f, 0.84f, 0.36f) * 1.90f;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }

            CreateFixedLandmarkLights();
            // Evita varrer dezenas de milhares de MeshRenderers no Awake quando a lista já foi pré-populada no build da cena
            if (rioBrancoLitMaterials == null || rioBrancoLitMaterials.Count == 0)
                EnsureAllEmissionMaterialsRegistered();
        }

        /// <summary>
        /// Failsafe: garante que TODOS os materiais de fachada com _EmissionMap na cena estejam na lista
        /// (mesmo após hot-reload ou alteração de cena), garantindo janelas acesas das 17:40 às 03:00!
        /// </summary>
        private void EnsureAllEmissionMaterialsRegistered()
        {
            var set = new HashSet<Material>(rioBrancoLitMaterials);
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (r == null) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null || set.Contains(m)) continue;
                    if (m.HasProperty("_EmissionMap") && m.GetTexture("_EmissionMap") != null)
                    {
                        set.Add(m);
                        rioBrancoLitMaterials.Add(m);
                    }
                }
            }
        }

        void Start()
        {
            ApplyLightingForCurrentTime(force: true);
            UpdateTrafficLightCycle();
        }

        void Update()
        {
            ApplyLightingForCurrentTime(force: false);
            UpdateTrafficLightCycle();
        }

        /// <summary>
        /// Cria PointLights FIXAS em pontos permanentes da Av. Rio Branco e Marco Zero (NUNCA se movem com o jogador!).
        /// </summary>
        private void CreateFixedLandmarkLights()
        {
            if (fixedLandmarkLights.Count > 0) return;
            GameObject root = new GameObject("Luzes_Fixas_Permanentes_RioBranco_MarcoZero");
            root.transform.SetParent(transform, false);

            // Luzes fixas permanentes (incluindo iluminação arquitetural invisível branca + amarela na área circular do Marco Zero!)
            Vector3[] fixedSpots = new Vector3[]
            {
                new Vector3(  2f, 15f,   0f), // Marco Zero / Rosa dos Ventos — Branco Principal (cobre todo o círculo 43m)
                new Vector3(-13f, 12f,  11f), // Marco Zero / Rosa dos Ventos — Amarelo Quente (Noroeste)
                new Vector3( 15f, 12f, -11f), // Marco Zero / Rosa dos Ventos — Amarelo Quente (Sudeste)
                new Vector3(-65f,  8f,  18f), // Av. Rio Branco (Início)
                new Vector3(-135f, 8f,  38f), // Av. Rio Branco (Meio 1)
                new Vector3(-205f, 8f,  58f), // Av. Rio Branco (Meio 2)
                new Vector3(-275f, 8f,  78f), // Av. Rio Branco x Cais do Apolo
                new Vector3(-245f, 9f, 175f), // Porto Digital / Cais do Apolo
                new Vector3(  25f, 13f, 258f), // Fachada da Torre Malakoff (Praça do Arsenal)
                new Vector3( -40f, 12f, 202f), // Fachada do Museu Paço do Frevo (Praça do Arsenal)
                new Vector3( -18f, 10f, 235f), // Jardins de Burle Marx & Bares da Praça do Arsenal
                new Vector3( -12f, 10f,  42f), // Caixa Cultural Recife (Fachada Neoclássica Marco Zero)
                new Vector3( -32f,  8f, 104f), // Rua do Bom Jesus Sul (Embaixada dos Bonecos / Marta Almeida)
                new Vector3( -14f,  8f, 148f), // Rua do Bom Jesus Norte (Sinagoga Kahal Zur Israel)
                new Vector3( -44f, 12f, -24f), // Edifício Maurício de Nassau / Sul América (Esquina Marco Zero)
                new Vector3( -54f, 12f,   4f), // Wedge Marco Zero / Santander Cultural & Marquês de Olinda 58
                new Vector3( -38f, 12f,  36f), // Associação Comercial de Pernambuco - ACP
                new Vector3(-235f, 12f,  74f), // Edifício Sede do Banco do Brasil / Ponto BB (Av. Rio Branco 240)
                new Vector3(-335f, 10f, -184f), // Shopping Paço Alfândega / Cais da Alfândega
                new Vector3( -95f,  8f,  152f), // Rua da Guia Sul / Central (Boi Voador & Barracão da Guia)
                new Vector3( -64f,  8f,  212f), // Rua da Guia Norte / As Galerias & Praça do Arsenal
                new Vector3(-155f,  9f,  -30f), // Av. Marquês de Olinda Central (Citibank & Bradesco)
                new Vector3(-250f,  9f,  -46f), // Av. Marquês de Olinda Oeste (Francisco Amorim & Ponte Nassau)
                new Vector3(-175f, 10f,  415f), // Av. Cais do Apolo / Caixa & CESAR School
                new Vector3(-190f, 12f,  512f), // TRF5 / Justiça Federal Cais do Apolo
                new Vector3(-158f, 10f,  808f), // TRT 6ª Região / Cais do Apolo 739
                new Vector3(-118f, 12f,  955f), // Prefeitura do Recife / Palácio Capibaribe & BRT Forte do Brum
                new Vector3(  22f,  7f,   14f), // Letreiro "RECIFE" & Armazéns do Porto no Marco Zero
                new Vector3(  66f, 12f,  165f), // Museu Cais do Sertão & Centro de Artesanato (Alfredo Lisboa)
                new Vector3(-195f, 14f, -275f), // Mirante do Paço & Armazém 14 / Itaipava Catorze (Sul Alfredo Lisboa)
                new Vector3( 112f, 16f,  468f), // Moinho Recife & Moendo na Laje / Av. Alfredo Lisboa 810
                new Vector3(-104f, 11f,  475f), // Praça Tiradentes, EMPREL (Rua do Brum 123) & CESAR
                new Vector3( -26f, 12f,  355f)  // Campo Gramado & Quadra Poliesportiva Azul
            };

            Color[] fixedColors = new Color[]
            {
                new Color(1.00f, 0.99f, 0.96f), // Branco puro (Marco Zero)
                new Color(1.00f, 0.84f, 0.45f), // Amarelo quente (Marco Zero)
                new Color(1.00f, 0.84f, 0.45f), // Amarelo quente (Marco Zero)
                new Color(1.00f, 0.90f, 0.72f),
                new Color(1.00f, 0.90f, 0.72f),
                new Color(1.00f, 0.90f, 0.72f),
                new Color(1.00f, 0.90f, 0.72f),
                new Color(1.00f, 0.90f, 0.72f),
                new Color(0.98f, 0.96f, 0.90f), // Torre Malakoff
                new Color(1.00f, 0.86f, 0.66f), // Paço do Frevo
                new Color(1.00f, 0.82f, 0.50f), // Jardins e Bares Arsenal
                new Color(1.00f, 0.90f, 0.64f), // Caixa Cultural
                new Color(1.00f, 0.84f, 0.54f), // Rua do Bom Jesus Sul
                new Color(1.00f, 0.86f, 0.58f), // Sinagoga Kahal Zur Israel
                new Color(0.98f, 0.94f, 0.86f), // Sul América
                new Color(1.00f, 0.88f, 0.62f), // Wedge Santander / Marquês 58
                new Color(1.00f, 0.92f, 0.76f), // ACP
                new Color(1.00f, 0.92f, 0.68f), // Banco do Brasil / Ponto BB
                new Color(1.00f, 0.84f, 0.56f), // Shopping Paço Alfândega
                new Color(1.00f, 0.83f, 0.52f), // Rua da Guia Sul/Central
                new Color(1.00f, 0.85f, 0.54f), // Rua da Guia Norte / As Galerias
                new Color(1.00f, 0.90f, 0.68f), // Av. Marquês de Olinda Central
                new Color(1.00f, 0.89f, 0.66f), // Av. Marquês de Olinda Oeste
                new Color(1.00f, 0.90f, 0.70f), // Cais do Apolo CESAR/Caixa
                new Color(0.95f, 0.95f, 1.00f), // TRF5
                new Color(0.95f, 0.92f, 0.82f), // TRT-6
                new Color(1.00f, 0.94f, 0.78f), // Prefeitura do Recife
                new Color(1.00f, 0.95f, 0.80f), // Letreiro RECIFE & Armazéns
                new Color(1.00f, 0.88f, 0.56f), // Cais do Sertão & Artesanato
                new Color(0.98f, 0.90f, 0.72f), // Mirante do Paço & Armazém 14
                new Color(0.92f, 0.94f, 1.00f), // Moinho Recife & Moendo na Laje
                new Color(1.00f, 0.89f, 0.62f), // Praça Tiradentes, EMPREL & CESAR
                new Color(0.94f, 0.98f, 0.90f)  // Campo Gramado & Quadra Azul
            };

            float[] fixedRanges = new float[] { 48f, 36f, 36f, 42f, 42f, 42f, 42f, 42f, 46f, 42f, 48f, 44f, 44f, 44f, 42f, 42f, 42f, 52f, 52f, 44f, 44f, 48f, 48f, 48f, 55f, 50f, 65f, 38f, 58f, 62f, 65f, 58f, 52f };

            for (int i = 0; i < fixedSpots.Length; i++)
            {
                GameObject lObj = new GameObject($"Luz_Fixa_Recife_{i + 1}");
                lObj.transform.SetParent(root.transform, false);
                lObj.transform.position = fixedSpots[i];
                Light l = lObj.AddComponent<Light>();
                l.type = LightType.Point;
                l.range = fixedRanges[i];
                l.color = fixedColors[i];
                l.intensity = 0f;
                l.shadows = LightShadows.None;
                l.enabled = false;
                fixedLandmarkLights.Add(l);
            }
        }

        public float ComputeNightFactor() => ComputeLampNightFactor();

        /// <summary>
        /// Postes públicos e poças de luz: ligam às 17:40 e apagam exatamente às 05:00 AM!
        /// </summary>
        public float ComputeLampNightFactor()
        {
            var sun = RecifeSunSkyController.Instance ?? FindFirstObjectByType<RecifeSunSkyController>();
            if (sun == null) return 0f;
            float h = sun.timeOfDay;

            const float LAMP_ON_HOUR = 17f + (40f / 60f); // 17:40
            const float LAMP_OFF_HOUR = 5.0f;             // 05:00 AM

            if (h >= LAMP_ON_HOUR || h < LAMP_OFF_HOUR) return 1.0f;
            return 0.0f;
        }

        /// <summary>
        /// Luzes das janelas de TODOS os edifícios (Rio Branco, Porto Digital e 20% da ilha):
        /// ligam às 17:40 e apagam TODAS exatamente às 03:00 AM!
        /// </summary>
        public float ComputeBuildingWindowNightFactor()
        {
            var sun = RecifeSunSkyController.Instance ?? FindFirstObjectByType<RecifeSunSkyController>();
            if (sun == null) return 0f;
            float h = sun.timeOfDay;

            const float WIN_ON_HOUR = 17f + (40f / 60f); // 17:40
            const float WIN_OFF_HOUR = 3.0f;             // 03:00 AM

            if (h >= WIN_ON_HOUR || h < WIN_OFF_HOUR) return 1.0f;
            return 0.0f;
        }

        public void ApplyLightingForCurrentTime(bool force)
        {
            float lampNight = ComputeLampNightFactor();
            float winNight = ComputeBuildingWindowNightFactor();

            bool lampChanged = force || Mathf.Abs(lampNight - lastLampFactor) >= 0.01f;
            bool winChanged = force || Mathf.Abs(winNight - lastWindowFactor) >= 0.01f;
            if (!lampChanged && !winChanged) return;

            if (lampChanged)
            {
                lastLampFactor = lampNight;
                bool lampsOn = (lampNight > 0.02f);

                // 1. TODOS os Postes Públicos de TODA a ilha (17:40 -> 05:00 AM)
                SetEmission(lampLedMaterial, LED_DAY, LED_EMISSION, lampNight);
                SetEmission(lampSodiumMaterial, SODIUM_DAY, SODIUM_EMISSION, lampNight);

                // 2. TODAS as poças de luz no chão sob os postes (17:40 -> 05:00 AM)
                if (lampLightPoolsContainer != null)
                {
                    lampLightPoolsContainer.SetActive(lampsOn);
                }

                // 3. Iluminação noturna sombria e cinematográfica em TODA a ilha (igual à Rua da Moeda!):
                //    apenas um toque bem sutil no Marco Zero (0.45f) e ZERO holofotes estourando a Av. Rio Branco/Cais do Apolo!
                for (int i = 0; i < fixedLandmarkLights.Count; i++)
                {
                    Light l = fixedLandmarkLights[i];
                    if (l == null) continue;
                    bool keepSubtleMarcoZero = (i == 0);
                    l.enabled = lampsOn && keepSubtleMarcoZero;
                    l.intensity = (lampsOn && keepSubtleMarcoZero) ? 0.45f * lampNight : 0f;
                }
            }

            if (winChanged)
            {
                lastWindowFactor = winNight;
                bool windowsOn = (winNight > 0.02f);

                // 4. Janelas de TODOS os edifícios (17:40 -> 03:00 AM — às 03:00 todas apagam!)
                for (int i = 0; i < rioBrancoLitMaterials.Count; i++)
                {
                    Material m = rioBrancoLitMaterials[i];
                    if (m == null) continue;
                    if (windowsOn)
                    {
                        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                        m.EnableKeyword("_EMISSION");
                        if (m.HasProperty("_EmissionColor"))
                            m.SetColor("_EmissionColor", RIO_BRANCO_WINDOW_EMISSION * winNight);
                    }
                    else
                    {
                        if (m.HasProperty("_EmissionColor"))
                            m.SetColor("_EmissionColor", Color.black);
                        m.DisableKeyword("_EMISSION");
                    }
                }
            }
        }

        /// <summary>
        /// Alterna automaticamente os semáforos reais de toda a ilha (Verde 8s -> Amarelo 2s -> Vermelho 7s).
        /// </summary>
        private void UpdateTrafficLightCycle()
        {
            if (trafficRedMaterial == null || trafficYellowMaterial == null || trafficGreenMaterial == null) return;

            float cycle = Time.time % 17f;
            int phase = (cycle < 8f) ? 0 : (cycle < 10f ? 1 : 2); // 0=Verde, 1=Amarelo, 2=Vermelho
            if (phase == lastTrafficPhase) return;
            lastTrafficPhase = phase;

            SetTrafficBulb(trafficGreenMaterial, new Color(0.08f, 0.22f, 0.10f), new Color(0.10f, 1.0f, 0.35f) * 2.5f, phase == 0);
            SetTrafficBulb(trafficYellowMaterial, new Color(0.24f, 0.20f, 0.05f), new Color(1.0f, 0.85f, 0.10f) * 2.5f, phase == 1);
            SetTrafficBulb(trafficRedMaterial, new Color(0.24f, 0.06f, 0.06f), new Color(1.0f, 0.15f, 0.10f) * 2.6f, phase == 2);
        }

        private void SetTrafficBulb(Material mat, Color offCol, Color onEmission, bool isOn)
        {
            if (mat == null) return;
            if (isOn)
            {
                mat.color = onEmission;
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", onEmission);
            }
            else
            {
                mat.color = offCol;
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
                mat.DisableKeyword("_EMISSION");
            }
        }

        private void SetEmission(Material mat, Color dayColor, Color nightEmission, float nightFactor)
        {
            if (mat == null) return;
            if (nightFactor > 0.02f)
            {
                mat.color = Color.Lerp(dayColor, Color.white, nightFactor);
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor"))
                    mat.SetColor("_EmissionColor", nightEmission * nightFactor);
            }
            else
            {
                mat.color = dayColor;
                if (mat.HasProperty("_EmissionColor"))
                    mat.SetColor("_EmissionColor", Color.black);
                mat.DisableKeyword("_EMISSION");
            }
        }
    }
}
